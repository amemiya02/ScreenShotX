using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Text;
using System.Text.Unicode;

namespace ScreenShotX.Core;

/// <summary>One decoded symbol: its text and the bounding box of the symbol in picture pixels.</summary>
public sealed record QrCode(string Text, RectI Bounds);

/// <summary>
/// Reads QR codes (ISO/IEC 18004 model 2, versions 1 to 40) in a screenshot.
/// </summary>
/// <remarks>
/// The picture is turned into dark and light by local thresholds, every row is searched for the
/// 1:1:3:1:1 runs of a finder pattern, three finder patterns that lie like a right angle give a
/// symbol's position, and its fixed patterns (timing, alignment, finder) are used to fit a grid
/// that may be turned and in perspective. A symbol is returned only when its format information,
/// its Reed-Solomon error correction and its segments are all in order, so ordinary screen content
/// gives nothing. The work is bounded by counts, not by a clock: the same picture always gives
/// the same result.
/// </remarks>
public static class QrReader
{
    private const int SmallestSize = 21, LargestSize = 177, LargestVersion = 40;

    /// <summary>
    /// Every readable QR code in a top-down BGRA picture (alpha ignored), top to bottom then left
    /// to right. Never throws for any picture content; symbols without any text are left out.
    /// </summary>
    /// <param name="decode">
    /// Turns bytes in a Windows code page (0: the system's own) into text, or null when they are
    /// not valid in it. Core has no code pages. Symbols that need it are left out when it is null
    /// or returns null.
    /// </param>
    public static IReadOnlyList<QrCode> Read(ReadOnlySpan<byte> bgra, int width, int height, Func<int, byte[], string?>? decode = null)
    {
        if (width < SmallestSize || height < SmallestSize || (long)width * height > bgra.Length / 4) return [];

        int pixels = width * height;
        byte[] grey = ArrayPool<byte>.Shared.Rent(pixels);
        ulong[] bits = ArrayPool<ulong>.Shared.Rent((width + 63) / 64 * height);
        try
        {
            ToGrey(bgra[..(pixels * 4)], grey);
            var search = new Search(grey, bits, width, decode);
            search.Scan(width, height, scale: 1, relative: false);

            // At half the size, noise and blur of a photographed code are averaged out.
            int halfWidth = width / 2, halfHeight = height / 2;
            if (halfWidth >= SmallestSize && halfHeight >= SmallestSize)
            {
                Halve(grey, width, halfWidth, halfHeight);
                search.Scan(halfWidth, halfHeight, scale: 2, relative: true);
            }
            return search.Found();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(grey);
            ArrayPool<ulong>.Shared.Return(bits);
        }
    }

    /// <summary>Luminance with the BT.601 weights 77, 150 and 29 out of 256 for red, green and blue.</summary>
    private static void ToGrey(ReadOnlySpan<byte> bgra, Span<byte> grey)
    {
        ReadOnlySpan<uint> source = MemoryMarshal.Cast<byte, uint>(bgra);
        int i = 0;
        if (Vector256.IsHardwareAccelerated)
        {
            for (; i + 32 <= source.Length; i += 32)
            {
                var low = Vector256.Narrow(Weigh(Vector256.Create(source.Slice(i, 8))), Weigh(Vector256.Create(source.Slice(i + 8, 8))));
                var high = Vector256.Narrow(Weigh(Vector256.Create(source.Slice(i + 16, 8))), Weigh(Vector256.Create(source.Slice(i + 24, 8))));
                Vector256.Narrow(low, high).CopyTo(grey[i..]);
            }
        }
        for (; i < source.Length; i++)
        {
            uint p = source[i];
            grey[i] = (byte)(((p & 0xFF) * 29 + (p >> 8 & 0xFF) * 150 + (p >> 16 & 0xFF) * 77) >> 8);
        }

        // One multiplication weighs both blue and red: their sum ends up in the upper half.
        static Vector256<uint> Weigh(Vector256<uint> p) =>
            (((p & Vector256.Create(0x00FF00FFu)) * 0x001D004Du >>> 16) + (p >>> 8 & Vector256.Create(0xFFu)) * 150u) >>> 8;
    }

    /// <summary>Averages 2 x 2 pixels, in place: the output never overtakes the input.</summary>
    private static void Halve(Span<byte> grey, int width, int halfWidth, int halfHeight)
    {
        for (int y = 0; y < halfHeight; y++)
        {
            ReadOnlySpan<byte> upper = grey.Slice(y * 2 * width, halfWidth * 2), lower = grey.Slice((y * 2 + 1) * width, halfWidth * 2);
            Span<byte> target = grey.Slice(y * halfWidth, halfWidth);
            for (int x = 0; x < target.Length; x++)
                target[x] = (byte)((upper[x * 2] + upper[x * 2 + 1] + lower[x * 2] + lower[x * 2 + 1] + 2) >> 2);
        }
    }

    /// <summary>A point or a direction in picture pixels; pixel n covers n to n + 1.</summary>
    private readonly record struct Vec(double X, double Y)
    {
        public static Vec operator +(Vec a, Vec b) => new(a.X + b.X, a.Y + b.Y);
        public static Vec operator -(Vec a, Vec b) => new(a.X - b.X, a.Y - b.Y);
        public static Vec operator *(Vec a, double k) => new(a.X * k, a.Y * k);
        public double Length => Math.Sqrt(X * X + Y * Y);
        public static double Cross(Vec a, Vec b) => a.X * b.Y - a.Y * b.X;
        public static double Dot(Vec a, Vec b) => a.X * b.X + a.Y * b.Y;
    }

    /// <summary>What looks like a finder pattern: its centre and the size of a module along the rows and columns.</summary>
    private readonly record struct Finder(Vec Centre, double Module);

    /// <summary>Three finder patterns that may belong together; the right angle is at <paramref name="A"/>.</summary>
    private readonly record struct Triple(int A, int B, int C, double Error);

    /// <summary>
    /// The projective map from modules to pixels, written so that the centres of the three finder
    /// patterns stay where they are and only <c>G</c> and <c>H</c> bend it.
    /// </summary>
    private readonly struct Grid
    {
        public readonly int Size;
        public readonly bool Valid;
        private readonly Vec _origin, _right, _down;
        private readonly double _g, _h, _unit;

        /// <param name="a">Centre of the top left finder pattern.</param>
        /// <param name="b">Centre of the top right one.</param>
        /// <param name="c">Centre of the bottom left one.</param>
        /// <param name="p">Where a fourth point is.</param>
        /// <param name="at">Which point that is: the middle of the module at (at, at).</param>
        public Grid(int size, Vec a, Vec b, Vec c, Vec p, double at)
        {
            Size = size;
            _unit = 1.0 / (size - 7);
            _origin = a;

            // With r the place of p between a (0) and the fourth corner (1), the map
            //   (a + s (b (1 + g) - a) + t (c (1 + h) - a)) / (1 + g s + h t)
            // has to give p for s = t = r, which is linear in g and h.
            double r = (at - 3) * _unit;
            Vec pb = (p - b) * r, pc = (p - c) * r, rest = a + (b - a) * r + (c - a) * r - p;
            double determinant = Vec.Cross(pb, pc);
            if (Math.Abs(determinant) < 1e-6) return;
            _g = Vec.Cross(rest, pc) / determinant;
            _h = Vec.Cross(pb, rest) / determinant;
            _right = b * (1 + _g) - a;
            _down = c * (1 + _h) - a;

            // Nothing of the symbol may be near the horizon: that is no photograph of a flat code.
            double first = -3.5 * _unit, last = 1 - first;
            double least = 1 + Math.Min(_g * first, _g * last) + Math.Min(_h * first, _h * last);
            double most = 1 + Math.Max(_g * first, _g * last) + Math.Max(_h * first, _h * last);
            Valid = least > 0.3 && most < 3;
        }

        /// <summary>One module to the right and one down, as they are in the middle of the symbol.</summary>
        public (Vec Right, Vec Down) Steps()
        {
            double middle = Size * 0.5;
            Vec from = Map(middle, middle);
            return (Map(middle + 1, middle) - from, Map(middle, middle + 1) - from);
        }

        /// <summary>Where a point of the symbol is in the picture; module n covers n to n + 1.</summary>
        public Vec Map(double x, double y)
        {
            double s = (x - 3.5) * _unit, t = (y - 3.5) * _unit, w = 1 / (1 + _g * s + _h * t);
            return new((_origin.X + _right.X * s + _down.X * t) * w, (_origin.Y + _right.Y * s + _down.Y * t) * w);
        }
    }

    /// <summary>Looks for symbols in one picture, which it is given at one size after another.</summary>
    private sealed class Search(byte[] grey, ulong[] bits, int widest, Func<int, byte[], string?>? decode)
    {
        // Limits that ordinary pictures do not come near; they bound the time an adversarial one takes.
        private const int MaxFinders = 512, MaxPartners = 128, MaxTriples = 2048, MaxSymbols = 256;
        private const long MaxSamples = 5_000_000;

        // Less than this many grey levels between dark and light is taken for noise.
        private const int MinContrast = 24;

        private readonly List<QrCode> _found = [];
        private readonly List<Vec[]> _outlines = [];
        private readonly Symbol _symbol = new(decode);
        private readonly int[] _edges = new int[widest + 66];
        private readonly byte[] _rowThresholds = new byte[widest + 8];
        private readonly byte[] _columnLow = new byte[widest], _columnHigh = new byte[widest];
        private readonly byte[] _modules = new byte[LargestSize * LargestSize];
        private readonly List<Finder> _darkFinders = [], _lightFinders = [];
        private readonly List<Triple> _triples = [];

        private int _width, _height, _stride, _scale;
        // One for each block of 8 x 8 pixels.
        private byte[] _thresholds = [];
        private long _samples;
        // All ones while looking for light symbols on dark.
        private ulong _flip;

        public IReadOnlyList<QrCode> Found()
        {
            _found.Sort((a, b) => a.Bounds.Y != b.Bounds.Y ? a.Bounds.Y.CompareTo(b.Bounds.Y) : a.Bounds.X.CompareTo(b.Bounds.X));
            return _found;
        }

        public void Scan(int width, int height, int scale, bool relative)
        {
            (_width, _height, _stride, _scale) = (width, height, (width + 63) / 64, scale);
            if (!Threshold(relative)) return;
            FindFinders();
            _samples = 0;
            _flip = 0;
            ReadSymbols(_darkFinders);
            _samples = 0;
            _flip = ulong.MaxValue;
            ReadSymbols(_lightFinders);
        }

        // ---- Dark and light ----

        /// <summary>
        /// Fills the bit map: 1 is dark. The threshold is halfway between the darkest and the
        /// lightest pixel nearby, which puts the edge of an anti-aliased module where it belongs.
        /// "Nearby" starts at 24 pixels and doubles until there is some contrast, up to the whole
        /// picture, so that the inside of a large dark area is not split by its noise.
        /// </summary>
        /// <param name="relative">
        /// Also ask for a good part of the contrast further around. That keeps noise out, but
        /// loses a pale symbol next to something black and white.
        /// </param>
        private bool Threshold(bool relative)
        {
            var levels = new List<(int Columns, int Rows, byte[] Low, byte[] High)>();
            int columns = (_width + 7) / 8, rows = (_height + 7) / 8;
            byte[] low = new byte[columns * rows], high = new byte[columns * rows];
            for (int row = 0; row < rows; row++) MeasureBlocks(row, low.AsSpan(row * columns, columns), high.AsSpan(row * columns, columns));
            levels.Add((columns, rows, low, high));
            // Down to 2 x 2: there every block has the whole picture for its surroundings, which is
            // what giving up on a picture without contrast, below, relies on.
            while (columns > 2 || rows > 2)
            {
                int fine = columns, fineRows = rows;
                byte[] fineLow = low, fineHigh = high;
                columns = (columns + 1) / 2;
                rows = (rows + 1) / 2;
                low = new byte[columns * rows];
                high = new byte[columns * rows];
                low.AsSpan().Fill(255);
                for (int y = 0; y < fineRows; y++)
                    for (int x = 0; x < fine; x++)
                    {
                        int from = y * fine + x, to = y / 2 * columns + x / 2;
                        low[to] = Math.Min(low[to], fineLow[from]);
                        high[to] = Math.Max(high[to], fineHigh[from]);
                    }
                levels.Add((columns, rows, low, high));
            }

            // From the whole picture down to the finest level, each block keeps the threshold of the
            // level above unless its own surroundings have enough contrast.
            byte[] above = [], aboveContrast = [];
            int aboveColumns = 0;
            for (int level = levels.Count - 1; level >= 0; level--)
            {
                (columns, rows, low, high) = levels[level];
                byte[] thresholds = new byte[columns * rows], contrasts = new byte[columns * rows];
                for (int y = 0; y < rows; y++)
                    for (int x = 0; x < columns; x++)
                    {
                        int lowest = 255, highest = 0;
                        int right = Math.Min(x + 1, columns - 1);
                        for (int ny = Math.Max(0, y - 1); ny <= Math.Min(y + 1, rows - 1); ny++)
                            for (int at = ny * columns + Math.Max(0, x - 1); at <= ny * columns + right; at++)
                            {
                                lowest = Math.Min(lowest, low[at]);
                                highest = Math.Max(highest, high[at]);
                            }

                        int contrast = highest - lowest, needed = MinContrast;
                        int parent = y / 2 * aboveColumns + x / 2;
                        bool top = above.Length == 0;
                        if (top && contrast < MinContrast) return false;
                        if (!top && relative) needed = Math.Max(needed, aboveContrast[parent] * 2 / 5);
                        bool own = top || contrast >= needed;
                        thresholds[y * columns + x] = own ? (byte)((lowest + highest + 1) / 2) : above[parent];
                        contrasts[y * columns + x] = own ? (byte)contrast : aboveContrast[parent];
                    }
                (above, aboveContrast, aboveColumns) = (thresholds, contrasts, columns);
            }

            _thresholds = above;
            for (int row = 0; row < rows; row++)
            {
                for (int x = 0; x < columns; x++) _rowThresholds.AsSpan(x * 8, Math.Min(8, _rowThresholds.Length - x * 8)).Fill(above[row * columns + x]);
                for (int y = row * 8; y < Math.Min(_height, row * 8 + 8); y++)
                    PackRow(grey.AsSpan(y * _width, _width), _rowThresholds.AsSpan(0, _width), bits.AsSpan(y * _stride, _stride));
            }
            return true;
        }

        /// <summary>The darkest and lightest pixel of each 8 x 8 block in a row of blocks.</summary>
        private void MeasureBlocks(int row, Span<byte> low, Span<byte> high)
        {
            Span<byte> columnLow = _columnLow.AsSpan(0, _width), columnHigh = _columnHigh.AsSpan(0, _width);
            int top = row * 8, bottom = Math.Min(_height, top + 8);
            grey.AsSpan(top * _width, _width).CopyTo(columnLow);
            columnLow.CopyTo(columnHigh);
            for (int y = top + 1; y < bottom; y++)
            {
                ReadOnlySpan<byte> line = grey.AsSpan(y * _width, _width);
                int x = 0;
                if (Vector256.IsHardwareAccelerated)
                {
                    for (; x + 32 <= line.Length; x += 32)
                    {
                        var pixels = Vector256.Create(line.Slice(x, 32));
                        Vector256.Min(pixels, Vector256.Create(columnLow.Slice(x, 32))).CopyTo(columnLow[x..]);
                        Vector256.Max(pixels, Vector256.Create(columnHigh.Slice(x, 32))).CopyTo(columnHigh[x..]);
                    }
                }
                for (; x < line.Length; x++)
                {
                    columnLow[x] = Math.Min(columnLow[x], line[x]);
                    columnHigh[x] = Math.Max(columnHigh[x], line[x]);
                }
            }
            for (int block = 0; block < low.Length; block++)
            {
                byte lowest = 255, highest = 0;
                for (int x = block * 8; x < Math.Min(_width, block * 8 + 8); x++)
                {
                    lowest = Math.Min(lowest, columnLow[x]);
                    highest = Math.Max(highest, columnHigh[x]);
                }
                low[block] = lowest;
                high[block] = highest;
            }
        }

        private static void PackRow(ReadOnlySpan<byte> grey, ReadOnlySpan<byte> thresholds, Span<ulong> packed)
        {
            packed.Clear();
            int x = 0;
            if (Vector256.IsHardwareAccelerated)
            {
                for (; x + 32 <= grey.Length; x += 32)
                {
                    uint dark = Vector256.LessThan(Vector256.Create(grey.Slice(x, 32)), Vector256.Create(thresholds.Slice(x, 32))).ExtractMostSignificantBits();
                    packed[x >> 6] |= (ulong)dark << (x & 63);
                }
            }
            for (; x < grey.Length; x++)
                if (grey[x] < thresholds[x]) packed[x >> 6] |= 1UL << (x & 63);
        }

        /// <summary>Whether a pixel has the colour of dark modules. Everything outside the picture is background.</summary>
        private bool Dark(int x, int y) =>
            (uint)x < (uint)_width && (uint)y < (uint)_height && ((bits[y * _stride + (x >> 6)] ^ _flip) >> (x & 63) & 1) != 0;

        private bool Dark(Vec p) => p.X >= 0 && p.Y >= 0 && Dark((int)p.X, (int)p.Y);

        /// <summary>By how many grey levels a pixel is on the dark side of its threshold.</summary>
        private int Darkness(Vec p)
        {
            int x = (int)p.X, y = (int)p.Y;
            if (p.X < 0 || p.Y < 0 || x >= _width || y >= _height) return -MinContrast;
            int difference = _thresholds[(y >> 3) * ((_width + 7) >> 3) + (x >> 3)] - grey[y * _width + x];
            return _flip == 0 ? difference : -difference;
        }

        // ---- Finder patterns ----

        /// <summary>
        /// Goes through the rows for five runs of 1:1:3:1:1. Any straight line through the centre
        /// of a finder pattern gives them, so this finds turned symbols too, and both colours at once.
        /// </summary>
        private void FindFinders()
        {
            _darkFinders.Clear();
            _lightFinders.Clear();
            int[] edges = _edges;
            for (int y = 0; y < _height; y++)
            {
                ReadOnlySpan<ulong> row = bits.AsSpan(y * _stride, _stride);
                int runs = 1;
                edges[0] = 0;
                ulong previous = row[0] & 1;
                for (int i = 0; i < row.Length; i++)
                {
                    ulong word = row[i], changes = word ^ (word << 1 | previous);
                    previous = word >> 63;
                    for (; changes != 0; changes &= changes - 1) edges[runs++] = i * 64 + BitOperations.TrailingZeroCount(changes);
                }
                // The unused bits of the last word are light, which may look like a change at the very end.
                if (edges[runs - 1] >= _width) runs--;
                edges[runs] = _width;

                for (int i = 0; i + 5 <= runs; i++)
                {
                    int inner = edges[i + 4] - edges[i + 1];
                    if (edges[i + 3] - edges[i + 2] < 4 || !IsFinder(edges[i + 1] - edges[i], edges[i + 2] - edges[i + 1],
                        edges[i + 3] - edges[i + 2], edges[i + 4] - edges[i + 3], edges[i + 5] - edges[i + 4], diagonal: false)) continue;
                    bool dark = (row[0] & 1) != 0 ^ (i & 1) != 0;
                    _flip = dark ? 0 : ulong.MaxValue;
                    CheckFinder(dark ? _darkFinders : _lightFinders, (edges[i + 2] + edges[i + 3]) * 0.5, y + 0.5, inner);
                }
            }
        }

        /// <summary>
        /// Whether five runs are 1:1:3:1:1. The middle may be off by 1.25 modules, the light runs by
        /// 60 % of one plus a third of a pixel, because runs are whole pixels. An outer run may be
        /// longer: without a quiet zone it goes on into a dark background. But along a row or a
        /// column (not <paramref name="diagonal"/>) one of the two ends at the symbol's own light
        /// separator; asking for that keeps out most letters.
        /// </summary>
        private static bool IsFinder(int before, int light, int middle, int otherLight, int after, bool diagonal)
        {
            int inner = light + middle + otherLight, slack = inner * 6 + 16;
            return Math.Abs(middle * 5 - inner * 3) * 4 <= inner * 5
                && Math.Abs(light * 5 - inner) * 10 <= slack && Math.Abs(otherLight * 5 - inner) * 10 <= slack
                && (inner - before * 5) * 10 <= slack && (inner - after * 5) * 10 <= slack
                && (diagonal || (Math.Min(before, after) * 5 - inner) * 10 <= slack);
        }

        private void CheckFinder(List<Finder> finders, double x, double y, int inner)
        {
            if (finders.Count == MaxFinders) return;
            int tall = CrossSection(ref x, ref y, 0, 1, inner);
            if (tall == 0 || IsKnown(finders, x, y)) return;
            int wide = CrossSection(ref x, ref y, 1, 0, inner);
            if (wide == 0 || Math.Abs(tall - wide) > Math.Max(tall, wide) * 0.25 + 1.5) return;
            double x1 = x, y1 = y, x2 = x, y2 = y;
            int falling = CrossSection(ref x1, ref y1, 1, 1, inner), rising = CrossSection(ref x2, ref y2, 1, -1, inner);
            if (falling == 0 || rising == 0) return;

            // A square turned by t is 1 / cos t wide along the rows and 1 / cos(45 - t) along the
            // diagonals, so the two together give the angle and with it the length of a module.
            double straight = (tall + wide) * 0.5, oblique = (falling + rising) * 0.5 * Math.Sqrt(2);
            double tangent = Math.Clamp(Math.Sqrt(2) * straight / oblique - 1, 0, 1);
            double module = straight / 5 / Math.Sqrt(1 + tangent * tangent);
            if (HasRings(x, y, module) && !IsKnown(finders, x, y)) finders.Add(new Finder(new Vec(x, y), module));
        }

        /// <summary>
        /// Two circles around the centre of a finder pattern have one colour all around, however it
        /// is turned: one just inside the dark square and one that keeps within the light ring.
        /// Data modules pass the tests in four directions now and then, but seldom this one as well.
        /// </summary>
        private bool HasRings(double x, double y, double module)
        {
            const int Places = 16;
            int wrong = 0;
            for (int i = 0; i < Places; i++)
            {
                var (sin, cos) = Math.SinCos(i * Math.Tau / Places);
                Vec centre = new(x, y), direction = new(cos * module, sin * module);
                if (!Dark(centre + direction * 1.2)) wrong++;
                if (Dark(centre + direction * 2.3)) wrong++;
            }
            return wrong <= 5;
        }

        private static bool IsKnown(List<Finder> finders, double x, double y)
        {
            foreach (var known in finders)
                if (Math.Abs(known.Centre.X - x) < known.Module * 1.6 && Math.Abs(known.Centre.Y - y) < known.Module * 1.6) return true;
            return false;
        }

        /// <summary>
        /// Looks for 1:1:3:1:1 runs through a point in one of the eight directions of the pixel grid.
        /// Moves the point to the middle of the pattern and returns the length of the inner three
        /// runs in steps, or 0 when there is no pattern.
        /// </summary>
        private int CrossSection(ref double x, ref double y, int dx, int dy, int limit)
        {
            int x0 = (int)x, y0 = (int)y;
            if (!Dark(x0, y0)) return 0;
            Span<int> ahead = stackalloc int[3], behind = stackalloc int[3];
            ahead.Clear();
            behind.Clear();
            Runs(x0, y0, dx, dy, limit, ahead);
            Runs(x0, y0, -dx, -dy, limit, behind);

            int middle = ahead[0] + behind[0] + 1;
            if (!IsFinder(behind[2], behind[1], middle, ahead[1], ahead[2], diagonal: dx != 0 && dy != 0)) return 0;

            // The mean of the middle of the dark square and the middle of the light ring around it.
            double shift = (ahead[0] - behind[0]) * 0.5 + (ahead[1] - behind[1]) * 0.25;
            x = x0 + 0.5 + dx * shift;
            y = y0 + 0.5 + dy * shift;
            return behind[1] + middle + ahead[1];
        }

        /// <summary>Lengths of the dark, light and dark run that follow a dark pixel.</summary>
        private void Runs(int x, int y, int dx, int dy, int limit, Span<int> lengths)
        {
            for (int run = 0; run < lengths.Length; run++)
            {
                while (lengths[run] < limit)
                {
                    if ((uint)(x + dx) >= (uint)_width || (uint)(y + dy) >= (uint)_height) return;
                    if (Dark(x + dx, y + dy) != (run != 1)) break;
                    x += dx;
                    y += dy;
                    lengths[run]++;
                }
            }
        }

        // ---- From finder patterns to a symbol ----

        /// <summary>Finds the sets of three that lie like the corners of a square, the most regular first.</summary>
        private void GroupFinders(List<Finder> finders)
        {
            _triples.Clear();
            double worst = double.MaxValue;
            Span<int> near = stackalloc int[MaxFinders];
            Span<double> distances = stackalloc double[MaxFinders];
            for (int a = 0; a < finders.Count; a++)
            {
                int count = 0;
                double module = finders[a].Module;
                for (int b = 0; b < finders.Count; b++)
                {
                    if (b == a || finders[b].Module > module * 1.6 || module > finders[b].Module * 1.6) continue;
                    // They are 14 to 170 modules apart.
                    double distance = (finders[b].Centre - finders[a].Centre).Length / module;
                    if (distance < 10 || distance > 220) continue;
                    distances[count] = distance;
                    near[count++] = b;
                }
                if (count > MaxPartners)
                {
                    distances[..count].Sort(near[..count]);
                    count = MaxPartners;
                }

                for (int i = 0; i < count; i++)
                {
                    Vec along = finders[near[i]].Centre - finders[a].Centre;
                    double length = along.Length;
                    for (int j = i + 1; j < count; j++)
                    {
                        Vec down = finders[near[j]].Centre - finders[a].Centre;
                        double other = down.Length;
                        if (other > length * 1.4 || length > other * 1.4) continue;
                        double cosine = Math.Abs(Vec.Dot(along, down)) / (length * other);
                        if (cosine > 0.35) continue;

                        double b = finders[near[i]].Module, c = finders[near[j]].Module;
                        double error = cosine + Math.Abs(Math.Log(length / other))
                            + (Math.Max(module, Math.Max(b, c)) / Math.Min(module, Math.Min(b, c)) - 1) * 0.5
                            // Of the squares in a sheet of codes, the smallest are the codes.
                            + Math.Log(length / module) * 0.05;
                        if (error >= worst) continue;
                        bool clockwise = Vec.Cross(along, down) > 0;
                        _triples.Add(new Triple(a, clockwise ? near[i] : near[j], clockwise ? near[j] : near[i], error));
                        if (_triples.Count < MaxTriples * 2) continue;
                        KeepBestTriples();
                        worst = _triples[^1].Error;
                    }
                }
            }
            KeepBestTriples();
        }

        private void KeepBestTriples()
        {
            _triples.Sort((a, b) => a.Error.CompareTo(b.Error));
            if (_triples.Count > MaxTriples) _triples.RemoveRange(MaxTriples, _triples.Count - MaxTriples);
        }

        private void ReadSymbols(List<Finder> finders)
        {
            GroupFinders(finders);
            foreach (var triple in _triples)
            {
                if (_samples > MaxSamples || _found.Count == MaxSymbols) return;
                Vec a = finders[triple.A].Centre, b = finders[triple.B].Centre, c = finders[triple.C].Centre;
                if (IsRead(a) || IsRead(b) || IsRead(c)) continue;
                ReadSymbol(a, b, c, finders[triple.A].Module);
            }
        }

        /// <summary>Whether a point belongs to a symbol that has been read already.</summary>
        private bool IsRead(Vec p)
        {
            p *= _scale;
            foreach (var outline in _outlines)
            {
                bool inside = true;
                for (int i = 0; i < 4 && inside; i++) inside = Vec.Cross(outline[(i + 1) % 4] - outline[i], p - outline[i]) > 0;
                if (inside) return true;
            }
            return false;
        }

        private void ReadSymbol(Vec a, Vec b, Vec c, double module)
        {
            Vec across = (b - a) * (1 / (b - a).Length), down = (c - a) * (1 / (c - a).Length);
            double aAcross = Measure(ref a, across, module, 8), aDown = Measure(ref a, down, module, 8);
            double bAcross = Measure(ref b, across, module, 8), bDown = Measure(ref b, down, module, 8);
            double cAcross = Measure(ref c, across, module, 8), cDown = Measure(ref c, down, module, 8);
            if (aAcross == 0 || aDown == 0 || bAcross == 0 || bDown == 0 || cAcross == 0 || cDown == 0) return;

            // In perspective a module is (1 + g) squared times as long at one end as at the other, with
            // the g of the grid, and its geometric mean is the mean over the whole length.
            double width = (b - a).Length / Math.Sqrt(aAcross * bAcross) + 7, height = (c - a).Length / Math.Sqrt(aDown * cDown) + 7;
            if (width > height * 1.3 || height > width * 1.3) return;
            double estimate = (width + height) * 0.5;
            int first = Math.Max(1, (int)Math.Round((estimate * 0.85 - 17) / 4) - 1);
            int last = Math.Min(LargestVersion, (int)Math.Round((estimate * 1.15 - 17) / 4) + 1);
            if (first > last) return;

            // Three independent witnesses for the size: the number of modules in the timing patterns,
            // the version information, and whether the timing patterns alternate in step with a size.
            Vec inner = a + (across * aAcross + down * aDown) * 3;
            int countedAcross = CountModules(inner, b + (down * bDown - across * bAcross) * 3);
            int countedDown = CountModules(inner, c + (across * cAcross - down * cDown) * 3);
            int versionAtB = 0, versionAtC = 0;
            if (last >= 7)
            {
                versionAtB = VersionNear(b, across * bAcross, down * bDown);
                versionAtC = VersionNear(c, down * cDown, across * cAcross);
            }

            // Where the centre of a fourth finder pattern would be: in a picture that is not in
            // perspective, and in the perspective that the sizes of the three tell of. The second
            // is a poor guess when modules are few pixels long, the first when the picture is a photograph.
            double g = Math.Sqrt(aAcross / bAcross), h = Math.Sqrt(aDown / cDown);
            Vec flat = b + c - a, bent = (b * g + c * h - a) * (1 / Math.Max(0.1, g + h - 1));

            Span<double> scores = stackalloc double[LargestVersion + 1];
            scores.Clear();
            for (int version = first; version <= last; version++)
            {
                int size = version * 4 + 17;
                scores[version] = Math.Max(TimingInStep(new Grid(size, a, b, c, flat, size - 4)), TimingInStep(new Grid(size, a, b, c, bent, size - 4)))
                    + (countedAcross == size ? 0.5 : 0) + (countedDown == size ? 0.5 : 0)
                    + (versionAtB == version ? 0.7 : 0) + (versionAtC == version ? 0.7 : 0);
            }
            for (int attempt = 0; attempt < 3; attempt++)
            {
                int version = first;
                for (int other = first + 1; other <= last; other++)
                    if (scores[other] > scores[version]) version = other;
                if (scores[version] < 0.75) return;
                scores[version] = 0;
                if (ReadVersion(version, a, b, c, flat, bent)) return;
            }
        }

        /// <summary>
        /// Moves a point to the middle of the concentric squares around it along one direction, and
        /// returns the length of a module that way, or 0 when there are no such squares.
        /// </summary>
        /// <param name="modules">
        /// The distances to the first two changes of colour, on both sides, added up in modules.
        /// Dark spreading into light moves the first outwards and the second inwards, so the sum is
        /// right even with a poor threshold.
        /// </param>
        private double Measure(ref Vec centre, Vec direction, double module, int modules)
        {
            Span<double> ahead = stackalloc double[2], behind = stackalloc double[2];
            double reach = module * (modules / 4 + 0.5) * 1.6 + 1;
            if (!Changes(centre, direction, reach, ahead) || !Changes(centre, direction * -1, reach, behind)) return 0;
            double length = (ahead[0] + ahead[1] + behind[0] + behind[1]) / modules;
            if (length < module * 0.5 || length > module * 1.5) return 0;
            centre += direction * ((ahead[0] + ahead[1] - behind[0] - behind[1]) * 0.25);
            return length;
        }

        /// <summary>Distances from a dark point at which the colour changes, walking half a pixel at a time.</summary>
        private bool Changes(Vec from, Vec direction, double reach, Span<double> at)
        {
            bool dark = true;
            int found = 0;
            _samples += (int)(reach * 2);
            if (!Dark(from)) return false;
            // Starting a quarter in: a point on the line between two pixels counts for the one ahead, on either side.
            for (double distance = 0.25; distance <= reach; distance += 0.5)
            {
                if (Dark(from + direction * distance) == dark) continue;
                dark = !dark;
                at[found++] = distance - 0.25;
                if (found == at.Length) return true;
            }
            return false;
        }

        /// <summary>The size of the symbol whose timing pattern runs between two dark modules inside the finder patterns.</summary>
        private int CountModules(Vec from, Vec to)
        {
            Vec way = to - from;
            int steps = (int)(way.Length * 2) + 1, changes = 0;
            Vec step = way * (1.0 / steps);
            _samples += steps;
            bool dark = true;
            for (int i = 0; i <= steps; i++)
            {
                if (Dark(from + step * i) == dark) continue;
                dark = !dark;
                changes++;
            }
            return changes + 13;
        }

        /// <summary>How well the timing patterns fit a size, from 0 to 1; about a half is chance.</summary>
        private double TimingInStep(in Grid grid)
        {
            if (!grid.Valid) return 0;
            int matches = 0;
            for (int i = 8; i < grid.Size - 8; i++)
            {
                bool dark = i % 2 == 0;
                if (Dark(grid.Map(i + 0.5, 6.5)) == dark) matches++;
                if (Dark(grid.Map(6.5, i + 0.5)) == dark) matches++;
            }
            _samples += (grid.Size - 16) * 2;
            return matches * 0.5 / (grid.Size - 16);
        }

        /// <summary>
        /// Reads the version information next to a finder pattern, or 0. <paramref name="along"/> is
        /// one module in the direction away from the top left corner.
        /// </summary>
        private int VersionNear(Vec finder, Vec along, Vec across)
        {
            int read = 0;
            for (int i = 0; i < 18; i++)
                if (Dark(finder + along * (i % 3 - 7) + across * (i / 3 - 3))) read |= 1 << i;
            for (int version = 7; version <= LargestVersion; version++)
                if (BitOperations.PopCount((uint)(read ^ Symbol.VersionBits(version))) <= 3) return version;
            return 0;
        }

        private bool ReadVersion(int version, Vec a, Vec b, Vec c, Vec flat, Vec bent)
        {
            int size = version * 4 + 17;
            double best = 0.6;
            Grid bestGrid = default;
            // The finder patterns alone first: in a clean screenshot they are more exact than a
            // point taken from an alignment pattern, whose error grows towards the corner.
            for (int guess = 0; guess < 3; guess++)
            {
                var grid = new Grid(size, a, b, c, guess < 2 ? flat : bent, size - 4);
                if (!grid.Valid) continue;
                if (guess > 0 && version > 1)
                {
                    Vec expected = grid.Map(size - 6.5, size - 6.5);
                    if (FindAlignment(expected, grid.Map(size - 5.5, size - 6.5) - expected, grid.Map(size - 6.5, size - 5.5) - expected, 4 + size * 0.06) is { } alignment)
                    {
                        var aligned = new Grid(size, a, b, c, alignment, size - 7);
                        if (aligned.Valid) grid = aligned;
                    }
                }

                double fit = Fit(grid, version, out double inside);
                if (inside > 0.7 && Decode(grid, version)) return true;
                if (fit > best) (best, bestGrid) = (fit, grid);
            }
            if (!bestGrid.Valid) return false;
            bestGrid = Improve(bestGrid, version, best, [a, b, c, bestGrid.Map(size - 3.5, size - 3.5)]);
            Fit(bestGrid, version, out double improved);
            return improved > 0.75 && Decode(bestGrid, version);
        }

        /// <summary>Looks for an alignment pattern around the place where a flat symbol would have it.</summary>
        private Vec? FindAlignment(Vec expected, Vec right, Vec down, double radius)
        {
            double module = (right.Length + down.Length) * 0.5;
            double step = Math.Max(1 / module, 1.0 / 3);
            int reach = (int)(radius / step);
            double best = 21;
            Vec found = default;
            for (int j = -reach; j <= reach; j++)
                for (int i = -reach; i <= reach; i++)
                {
                    Vec p = expected + right * (i * step) + down * (j * step);
                    if (!Dark(p)) continue;
                    double score = AlignmentMatches(p, right, down) - Math.Sqrt(i * i + j * j) * step * 0.25;
                    if (score <= best) continue;
                    best = score;
                    found = p;
                }
            _samples += (reach * 2 + 1) * (reach * 2 + 1) * 2;
            if (best == 21) return null;
            Measure(ref found, right * (1 / right.Length), module, 4);
            Measure(ref found, down * (1 / down.Length), module, 4);
            return found;
        }

        /// <summary>How many of the 25 modules of an alignment pattern are as they should be.</summary>
        private int AlignmentMatches(Vec centre, Vec right, Vec down)
        {
            int matches = 1;
            for (int j = -1; j <= 1; j++)
                for (int i = -1; i <= 1; i++)
                    if ((i != 0 || j != 0) && !Dark(centre + right * i + down * j)) matches++;
            if (matches < 8) return 0;
            for (int i = -2; i < 2; i++)
            {
                if (Dark(centre + right * i + down * -2)) matches++;
                if (Dark(centre + right * 2 + down * i)) matches++;
                if (Dark(centre + right * -i + down * 2)) matches++;
                if (Dark(centre + right * -2 + down * -i)) matches++;
            }
            return matches;
        }

        /// <summary>
        /// How much of the fixed patterns is where a grid puts it, from 0 to 1. Each module is
        /// looked at in five places, so that being off by part of a module shows.
        /// </summary>
        /// <param name="inside">
        /// The same for the middles of the modules of the timing and alignment patterns only. This
        /// tells a symbol from chance: any three finder patterns match by themselves, and in a
        /// symbol drawn with dots only the middles do.
        /// </param>
        private double Fit(in Grid grid, int version, out double inside)
        {
            int size = grid.Size, matches = 0, middles = 0, count = 3 * 64;
            var (right, down) = grid.Steps();
            right *= 0.3;
            down *= 0.3;
            for (int y = 0; y < 8; y++)
                for (int x = 0; x < 8; x++)
                {
                    bool dark = Math.Max(Math.Abs(x - 3), Math.Abs(y - 3)) is 0 or 1 or 3;
                    matches += ModuleMatches(grid, right, down, x, y, dark, ref middles)
                        + ModuleMatches(grid, right, down, size - 1 - x, y, dark, ref middles)
                        + ModuleMatches(grid, right, down, x, size - 1 - y, dark, ref middles);
                }

            middles = 0;
            for (int i = 8; i < size - 8; i++)
            {
                matches += ModuleMatches(grid, right, down, i, 6, i % 2 == 0, ref middles) + ModuleMatches(grid, right, down, 6, i, i % 2 == 0, ref middles);
                count += 2;
            }
            int centres = Symbol.AlignmentCount(version);
            for (int row = 0; row < centres; row++)
                for (int column = 0; column < centres; column++)
                {
                    if (!Symbol.HasAlignment(row, column, centres)) continue;
                    int cx = Symbol.AlignmentCentre(version, column), cy = Symbol.AlignmentCentre(version, row);
                    for (int j = -2; j <= 2; j++)
                        for (int i = -2; i <= 2; i++)
                            matches += ModuleMatches(grid, right, down, cx + i, cy + j, Math.Max(Math.Abs(i), Math.Abs(j)) != 1, ref middles);
                    count += 25;
                }
            _samples += count * 5;
            inside = middles / (double)(count - 3 * 64);
            return matches / (count * 5.0);
        }

        /// <summary>In how many of its five places a module has the colour it should have.</summary>
        private int ModuleMatches(in Grid grid, Vec right, Vec down, int x, int y, bool dark, ref int middles)
        {
            Vec middle = grid.Map(x + 0.5, y + 0.5);
            int matches = 0;
            if (Dark(middle) == dark)
            {
                matches++;
                middles++;
            }
            if (Dark(middle - right) == dark) matches++;
            if (Dark(middle + right) == dark) matches++;
            if (Dark(middle - down) == dark) matches++;
            if (Dark(middle + down) == dark) matches++;
            return matches;
        }

        /// <summary>
        /// Moves the four points that define a grid a little at a time for as long as the fixed
        /// patterns fit better. This is what reads symbols in perspective, above all version 1,
        /// which has no alignment pattern.
        /// </summary>
        private Grid Improve(Grid grid, int version, double fit, Span<Vec> points)
        {
            double unit = 1.0 / (grid.Size - 7);
            Vec right = (points[1] - points[0]) * unit, down = (points[2] - points[0]) * unit;
            for (double step = 1; step > 0.1; step *= 0.5)
            {
                bool better = true;
                for (int round = 0; round < 4 && better; round++)
                {
                    better = false;
                    for (int i = 0; i < 16; i++)
                    {
                        // The fourth corner is the least certain one; the others are not off by a whole module.
                        int point = 3 - i / 4;
                        if (step == 1 && point < 3) break;
                        Vec kept = points[point];
                        points[point] = kept + ((i & 1) == 0 ? right : down) * ((i & 2) == 0 ? step : -step);
                        var moved = new Grid(grid.Size, points[0], points[1], points[2], points[3], grid.Size - 4);
                        double movedFit = moved.Valid ? Fit(moved, version, out _) : 0;
                        if (movedFit > fit)
                        {
                            fit = movedFit;
                            grid = moved;
                            better = true;
                        }
                        else points[point] = kept;
                    }
                }
            }
            return grid;
        }

        private bool Decode(in Grid grid, int version)
        {
            int size = grid.Size;
            Span<byte> modules = _modules.AsSpan(0, size * size);
            var (stepRight, stepDown) = grid.Steps();
            stepRight *= 0.2;
            stepDown *= 0.2;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    // How dark, not only whether: in modules of two pixels, a pixel on the edge
                    // is close to the threshold and should not outweigh one that is inside.
                    Vec middle = grid.Map(x + 0.5, y + 0.5);
                    int darkness = Darkness(middle) + Darkness(middle - stepRight) + Darkness(middle + stepRight)
                        + Darkness(middle - stepDown) + Darkness(middle + stepDown);
                    modules[y * size + x] = darkness > 0 ? (byte)1 : (byte)0;
                }
            _samples += size * size * 5;

            string? text = _symbol.Read(modules, version);
            if (text is null)
            {
                // A mirrored picture swaps the two arms of the right angle, that is rows and columns.
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < y; x++) (modules[y * size + x], modules[x * size + y]) = (modules[x * size + y], modules[y * size + x]);
                text = _symbol.Read(modules, version);
            }
            if (text is null) return false;

            Vec[] outline = [grid.Map(0, 0) * _scale, grid.Map(size, 0) * _scale, grid.Map(size, size) * _scale, grid.Map(0, size) * _scale];
            _outlines.Add(outline);
            if (text.Length == 0) return true;
            double left = double.MaxValue, top = double.MaxValue, right = 0, bottom = 0;
            foreach (var corner in outline)
            {
                (left, top) = (Math.Min(left, corner.X), Math.Min(top, corner.Y));
                (right, bottom) = (Math.Max(right, corner.X), Math.Max(bottom, corner.Y));
            }
            _found.Add(new QrCode(text, RectI.FromEdges(
                (int)Math.Round(Math.Max(0, left)), (int)Math.Round(Math.Max(0, top)),
                (int)Math.Round(Math.Min(_width * _scale, right)), (int)Math.Round(Math.Min(_height * _scale, bottom)))));
            return true;
        }
    }

    /// <summary>Reads the modules of one symbol: format, codewords, error correction, segments.</summary>
    private sealed class Symbol(Func<int, byte[], string?>? decode)
    {
        private const int MostCodewords = 3706;

        // Tables 7 and 9 of the standard, for levels L, M, Q and H, versions 1 to 40.
        private static ReadOnlySpan<byte> CheckCodewordsPerBlock =>
        [
            7, 10, 15, 20, 26, 18, 20, 24, 30, 18, 20, 24, 26, 30, 22, 24, 28, 30, 28, 28, 28, 28, 30, 30, 26, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30,
            10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26, 26, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28, 28,
            13, 22, 18, 26, 18, 24, 18, 22, 20, 24, 28, 26, 24, 20, 30, 24, 28, 28, 26, 30, 28, 30, 30, 30, 30, 28, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30,
            17, 28, 22, 16, 22, 28, 26, 26, 24, 28, 24, 28, 22, 24, 24, 30, 28, 28, 26, 28, 30, 24, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30, 30,
        ];
        private static ReadOnlySpan<byte> BlockCounts =>
        [
            1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6, 6, 6, 6, 7, 8, 8, 9, 9, 10, 12, 12, 12, 13, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 24, 25,
            1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49,
            1, 1, 2, 2, 4, 4, 6, 6, 8, 8, 8, 10, 12, 16, 12, 17, 16, 18, 21, 20, 23, 23, 25, 27, 29, 34, 34, 35, 38, 40, 43, 45, 48, 51, 53, 56, 59, 62, 65, 68,
            1, 1, 2, 4, 4, 4, 5, 6, 8, 8, 11, 11, 16, 16, 18, 16, 19, 21, 25, 25, 25, 34, 30, 32, 35, 37, 40, 42, 45, 48, 51, 54, 57, 60, 63, 66, 70, 74, 77, 81,
        ];

        // Annex E: from the second alignment pattern on, the centres are this far apart; the last is 7 from the edge.
        private static ReadOnlySpan<byte> AlignmentSteps =>
        [
            0, 12, 16, 20, 24, 28, 16, 18, 20, 22, 24, 26, 28, 20, 22, 24, 24, 26, 28, 28,
            22, 24, 24, 26, 26, 28, 28, 24, 24, 26, 26, 26, 28, 28, 24, 26, 26, 26, 28, 28,
        ];

        private static ReadOnlySpan<byte> AlphanumericSet => "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:"u8;

        // Powers of 2 in GF(256) modulo x^8 + x^4 + x^3 + x^2 + 1, twice over so that a sum of two logarithms can be looked up.
        private static readonly byte[] Powers = new byte[510], Logarithms = new byte[256];
        private static readonly int[] Formats = new int[32], Versions = new int[LargestVersion + 1];

        private readonly byte[] _codewords = new byte[MostCodewords], _data = new byte[MostCodewords];
        private readonly byte[] _reserved = new byte[LargestSize * LargestSize];
        private int _reservedVersion, _codewordCount;

        static Symbol()
        {
            for (int i = 0, power = 1; i < 255; i++)
            {
                Powers[i] = Powers[i + 255] = (byte)power;
                Logarithms[power] = (byte)i;
                power <<= 1;
                if (power > 0xFF) power ^= 0x11D;
            }
            for (int data = 0; data < 32; data++) Formats[data] = WithCheckBits(data, 10, 0x537) ^ 0x5412;
            for (int version = 7; version <= LargestVersion; version++) Versions[version] = WithCheckBits(version, 12, 0x1F25);
        }

        /// <summary>Appends the check bits of a BCH code: the remainder of dividing by its generator.</summary>
        private static int WithCheckBits(int data, int checkBits, int generator)
        {
            int remainder = data << checkBits;
            for (int bit = BitOperations.Log2((uint)remainder | 1); bit >= checkBits; bit--)
                if ((remainder >> bit & 1) != 0) remainder ^= generator << (bit - checkBits);
            return data << checkBits | remainder;
        }

        /// <summary>The 18 bits of version information, for versions 7 and up.</summary>
        public static int VersionBits(int version) => Versions[version];

        public static int AlignmentCount(int version) => version == 1 ? 0 : version / 7 + 2;

        public static int AlignmentCentre(int version, int index) =>
            index == 0 ? 6 : version * 4 + 10 - (AlignmentCount(version) - 1 - index) * AlignmentSteps[version - 1];

        /// <summary>Three of the places in the square of alignment patterns are taken by finder patterns.</summary>
        public static bool HasAlignment(int row, int column, int count) =>
            !(row == 0 && column == 0 || row == 0 && column == count - 1 || row == count - 1 && column == 0);

        /// <summary>The text of a symbol, or null when anything about it is not in order.</summary>
        /// <param name="modules">Row by row, 1 for dark.</param>
        public string? Read(ReadOnlySpan<byte> modules, int version)
        {
            int size = version * 4 + 17, first = 0, second = 0;
            // The format information is there twice, next to different finder patterns.
            for (int i = 0; i < 15; i++)
            {
                int x = i < 8 ? 8 : i == 8 ? 7 : 14 - i, y = i < 6 ? i : i < 8 ? i + 1 : 8;
                first |= modules[y * size + x] << i;
                second |= modules[i < 8 ? 8 * size + size - 1 - i : (size - 15 + i) * size + 8] << i;
            }
            int format = CorrectFormat(first), other = CorrectFormat(second);
            string? text = format >= 0 ? Read(modules, version, format) : null;
            return text is null && other >= 0 && other != format ? Read(modules, version, other) : text;
        }

        /// <summary>The five data bits of the valid format information at most 3 bits away, or -1. Two valid ones differ in at least 7.</summary>
        private static int CorrectFormat(int read)
        {
            for (int data = 0; data < Formats.Length; data++)
                if (BitOperations.PopCount((uint)(read ^ Formats[data])) <= 3) return data;
            return -1;
        }

        private string? Read(ReadOnlySpan<byte> modules, int version, int format)
        {
            CollectCodewords(modules, version, format & 7);
            // The two level bits are 01, 00, 11 and 10 for L, M, Q and H.
            int length = CorrectCodewords(version, (format >> 3) ^ 1);
            return length < 0 ? null : ReadSegments(_data.AsSpan(0, length), version);
        }

        /// <summary>Marks the modules that hold no data.</summary>
        private void Reserve(int version)
        {
            if (_reservedVersion == version) return;
            _reservedVersion = version;
            int size = version * 4 + 17;
            Span<byte> reserved = _reserved.AsSpan(0, size * size);
            reserved.Clear();
            Mark(reserved, size, 0, 0, 9, 9);
            Mark(reserved, size, size - 8, 0, 8, 9);
            Mark(reserved, size, 0, size - 8, 9, 8);
            Mark(reserved, size, 0, 6, size, 1);
            Mark(reserved, size, 6, 0, 1, size);
            if (version >= 7)
            {
                Mark(reserved, size, size - 11, 0, 3, 6);
                Mark(reserved, size, 0, size - 11, 6, 3);
            }
            int centres = AlignmentCount(version);
            for (int row = 0; row < centres; row++)
                for (int column = 0; column < centres; column++)
                    if (HasAlignment(row, column, centres))
                        Mark(reserved, size, AlignmentCentre(version, column) - 2, AlignmentCentre(version, row) - 2, 5, 5);
            _codewordCount = reserved.Count((byte)0) / 8;
        }

        private static void Mark(Span<byte> reserved, int size, int x, int y, int width, int height)
        {
            for (int row = y; row < y + height; row++) reserved.Slice(row * size + x, width).Fill(1);
        }

        /// <summary>Takes the mask off and gathers the codewords: pairs of columns from the right, up and down in turn.</summary>
        private void CollectCodewords(ReadOnlySpan<byte> modules, int version, int mask)
        {
            Reserve(version);
            int size = version * 4 + 17, bits = 0, value = 0, count = 0;
            bool up = true;
            for (int right = size - 1; right > 0; right -= 2, up = !up)
            {
                // The vertical timing pattern takes a whole column.
                if (right == 6) right--;
                for (int step = 0; step < size; step++)
                {
                    int y = up ? size - 1 - step : step;
                    for (int x = right; x > right - 2; x--)
                    {
                        int at = y * size + x;
                        if (_reserved[at] != 0) continue;
                        value = value << 1 | (modules[at] ^ (IsMasked(mask, y, x) ? 1 : 0));
                        if (++bits < 8) continue;
                        // Up to 7 modules at the end belong to no codeword.
                        if (count < _codewordCount) _codewords[count++] = (byte)value;
                        bits = value = 0;
                    }
                }
            }
        }

        private static bool IsMasked(int mask, int row, int column) => mask switch
        {
            0 => (row + column) % 2 == 0,
            1 => row % 2 == 0,
            2 => column % 3 == 0,
            3 => (row + column) % 3 == 0,
            4 => (row / 2 + column / 3) % 2 == 0,
            5 => row * column % 6 == 0,
            6 => row * column % 6 < 3,
            _ => (row + column + row * column % 3) % 2 == 0,
        };

        /// <summary>
        /// Takes the interleaved blocks apart, corrects each, and puts the data codewords in order.
        /// Returns their number, or -1 when a block cannot be corrected.
        /// </summary>
        private int CorrectCodewords(int version, int level)
        {
            int at = level * LargestVersion + version - 1;
            int blocks = BlockCounts[at], checks = CheckCodewordsPerBlock[at], dataLength = _codewordCount - blocks * checks;
            int shortLength = dataLength / blocks, shortBlocks = blocks - dataLength % blocks;

            // The three smallest symbols keep some of their check codewords back to notice a wrong
            // correction, because they have so few (table 9, note b).
            int correctable = (version, level) is (1, 0) or (1, 1) or (2, 0) ? checks / 2 - 1 : checks / 2;

            Span<byte> block = stackalloc byte[256];
            int length = 0;
            for (int b = 0; b < blocks; b++)
            {
                int own = b < shortBlocks ? shortLength : shortLength + 1;
                for (int i = 0; i < shortLength; i++) block[i] = _codewords[i * blocks + b];
                // Only the longer blocks, which are the last ones, have a codeword in the last round.
                if (own > shortLength) block[shortLength] = _codewords[shortLength * blocks + b - shortBlocks];
                for (int i = 0; i < checks; i++) block[own + i] = _codewords[dataLength + i * blocks + b];
                if (!CorrectBlock(block[..(own + checks)], checks, correctable)) return -1;
                block[..own].CopyTo(_data.AsSpan(length));
                length += own;
            }
            return length;
        }

        private static int Multiply(int a, int b) => a == 0 || b == 0 ? 0 : Powers[Logarithms[a] + Logarithms[b]];

        private static int Divide(int a, int b) => a == 0 ? 0 : Powers[Logarithms[a] + 255 - Logarithms[b]];

        /// <summary>
        /// Reed-Solomon correction in place: Berlekamp-Massey for the error locator, a search for its
        /// roots, Forney's formula for the values. False when there are more errors than can be corrected.
        /// </summary>
        private static bool CorrectBlock(Span<byte> block, int checks, int correctable)
        {
            Span<byte> syndromes = stackalloc byte[checks];
            if (Syndromes(block, syndromes)) return true;

            Span<int> locator = stackalloc int[checks + 1], older = stackalloc int[checks + 1], kept = stackalloc int[checks + 1];
            locator.Clear();
            older.Clear();
            locator[0] = older[0] = 1;
            int errors = 0, gap = 1, olderDiscrepancy = 1;
            for (int n = 0; n < checks; n++, gap++)
            {
                int discrepancy = syndromes[n];
                for (int i = 1; i <= errors; i++) discrepancy ^= Multiply(locator[i], syndromes[n - i]);
                if (discrepancy == 0) continue;
                locator.CopyTo(kept);
                int factor = Divide(discrepancy, olderDiscrepancy);
                for (int i = 0; i + gap <= checks; i++) locator[i + gap] ^= Multiply(factor, older[i]);
                if (errors * 2 > n) continue;
                errors = n + 1 - errors;
                kept.CopyTo(older);
                olderDiscrepancy = discrepancy;
                gap = 0;
            }
            if (errors > correctable) return false;

            // The evaluator is the product of syndromes and locator, up to the number of errors.
            Span<int> evaluator = stackalloc int[errors];
            for (int i = 0; i < errors; i++)
            {
                evaluator[i] = 0;
                for (int j = 0; j <= i; j++) evaluator[i] ^= Multiply(syndromes[i - j], locator[j]);
            }

            int found = 0;
            for (int position = 0; position < block.Length; position++)
            {
                // Position 0 holds the highest power.
                int power = block.Length - 1 - position, inverse = Powers[255 - power];
                int sum = 0, derivative = 0;
                for (int i = errors; i >= 0; i--) sum = Multiply(sum, inverse) ^ locator[i];
                if (sum != 0) continue;
                // In a field of characteristic 2 only the odd powers are left in the derivative.
                for (int i = errors - (errors + 1) % 2; i > 0; i -= 2) derivative = Multiply(derivative, Multiply(inverse, inverse)) ^ locator[i];
                if (derivative == 0) return false;
                int value = 0;
                for (int i = errors - 1; i >= 0; i--) value = Multiply(value, inverse) ^ evaluator[i];
                block[position] ^= (byte)Multiply(Divide(value, derivative), Powers[power]);
                found++;
            }
            return found == errors && Syndromes(block, syndromes);
        }

        /// <summary>Evaluates a block at the roots of the generator. True when all are 0, that is without errors.</summary>
        private static bool Syndromes(ReadOnlySpan<byte> block, Span<byte> syndromes)
        {
            bool clean = true;
            for (int i = 0; i < syndromes.Length; i++)
            {
                int sum = 0;
                foreach (byte codeword in block) sum = (sum == 0 ? 0 : Powers[Logarithms[sum] + i]) ^ codeword;
                syndromes[i] = (byte)sum;
                clean &= sum == 0;
            }
            return clean;
        }

        // ---- Segments ----

        /// <summary>Reads bits, most significant first. Past the end it gives zeros and remembers it.</summary>
        private ref struct BitReader(ReadOnlySpan<byte> data)
        {
            private readonly ReadOnlySpan<byte> _data = data;
            private int _at;

            public readonly int Left => _data.Length * 8 - _at;

            public int Take(int count)
            {
                int value = 0;
                for (; count > 0; count--, _at++)
                    value = value << 1 | (_at < _data.Length * 8 ? _data[_at >> 3] >> (7 - (_at & 7)) & 1 : 0);
                return value;
            }
        }

        private string? ReadSegments(ReadOnlySpan<byte> data, int version)
        {
            var bits = new BitReader(data);
            var text = new StringBuilder();
            // How wide the character counts are depends on the version.
            int range = version < 10 ? 0 : version < 27 ? 1 : 2;
            int encoding = -1;
            bool gs1 = false;
            // The end mark may be cut short or left out when the data fills the symbol.
            while (bits.Left >= 4)
            {
                bool good;
                switch (bits.Take(4))
                {
                    case 0: return Clean(text);
                    case 1: good = Numeric(ref bits, 10 + range * 2, text); break;
                    case 2: good = Alphanumeric(ref bits, 9 + range * 2, gs1, text); break;
                    case 3:
                        // Structured append: position, number of symbols, parity. Each part is given as it is.
                        good = bits.Left >= 16;
                        bits.Take(16);
                        break;
                    case 4: good = Bytes(ref bits, range == 0 ? 8 : 16, encoding, text); break;
                    case 5: good = gs1 = true; break;
                    case 7: good = Assignment(ref bits, out encoding); break;
                    case 8: good = Kanji(ref bits, 8 + range * 2, text); break;
                    case 9:
                        // The second kind of FNC1 has an application identifier.
                        good = gs1 = bits.Left >= 8;
                        bits.Take(8);
                        break;
                    default: good = false; break;
                }
                if (!good) return null;
            }
            return Clean(text);
        }

        // A zero would end the text where it is pasted, and a byte order mark spoil an address.
        private static string Clean(StringBuilder text) => text.Replace("\0", "").ToString().TrimStart('\uFEFF');

        private static bool Numeric(ref BitReader bits, int countBits, StringBuilder text)
        {
            int count = bits.Take(countBits);
            if (bits.Left < count / 3 * 10 + (count % 3) switch { 0 => 0, 1 => 4, _ => 7 }) return false;
            for (; count > 0; count -= 3)
            {
                int digits = Math.Min(3, count), value = bits.Take(digits * 3 + 1);
                if (value >= (digits == 3 ? 1000 : digits == 2 ? 100 : 10)) return false;
                if (digits == 3) text.Append((char)('0' + value / 100));
                if (digits >= 2) text.Append((char)('0' + value / 10 % 10));
                text.Append((char)('0' + value % 10));
            }
            return true;
        }

        private static bool Alphanumeric(ref BitReader bits, int countBits, bool gs1, StringBuilder text)
        {
            int count = bits.Take(countBits), start = text.Length;
            if (bits.Left < count / 2 * 11 + count % 2 * 6) return false;
            for (; count > 1; count -= 2)
            {
                int pair = bits.Take(11);
                if (pair >= 45 * 45) return false;
                text.Append((char)AlphanumericSet[pair / 45]).Append((char)AlphanumericSet[pair % 45]);
            }
            if (count == 1)
            {
                int single = bits.Take(6);
                if (single >= 45) return false;
                text.Append((char)AlphanumericSet[single]);
            }
            // After an FNC1 mark, % stands for the group separator and %% for itself.
            if (gs1) text.Replace("%%", "\0", start, text.Length - start).Replace('%', '\x1D', start, text.Length - start).Replace('\0', '%', start, text.Length - start);
            return true;
        }

        private bool Bytes(ref BitReader bits, int countBits, int encoding, StringBuilder text)
        {
            int count = bits.Take(countBits);
            if (bits.Left < count * 8) return false;
            var bytes = new byte[count];
            for (int i = 0; i < count; i++) bytes[i] = (byte)bits.Take(8);
            // The numbers are ECI assignments. One that is not known here gives no text rather than a wrong one.
            string? decoded = encoding switch
            {
                // UTF-8 and ASCII are named by some programs that write something else.
                -1 or 26 or 27 or 170 or 899 => Guess(bytes),
                1 or 3 => Encoding.Latin1.GetString(bytes),
                25 => Whole(Encoding.BigEndianUnicode.GetString(bytes)),
                33 => Whole(Encoding.Unicode.GetString(bytes)),
                _ => CodePage(encoding) is var page and not 0 ? Decode(page, bytes) : null,
            };
            text.Append(decoded);
            return decoded is not null;
        }

        // Broken text in a named encoding is no text.
        private static string? Whole(string text) => text.Contains('\uFFFD') ? null : text;

        private static int CodePage(int encoding) => encoding switch
        {
            0 or 2 => 437,
            >= 4 and <= 11 => 28588 + encoding, // ISO 8859-2 to -9
            13 => 874,
            15 => 28603,
            17 => 28605,
            20 => ShiftJis,
            21 => 1250,
            22 => 1251,
            23 => 1252,
            24 => 1256,
            28 => 950,
            29 or 32 => 54936, // GB 18030, which contains GB 2312
            30 => 949,
            31 => 936,
            _ => 0,
        };

        /// <summary>
        /// Text whose encoding the code does not say. The standard means Latin-1 then, but most
        /// codes hold UTF-8, and older ones often what was usual where they were made.
        /// </summary>
        private string Guess(byte[] bytes)
        {
            if (Utf8.IsValid(bytes)) return Encoding.UTF8.GetString(bytes);
            string? text = null;
            // Latin-1 has no letters there.
            if (bytes.AsSpan().ContainsAnyInRange((byte)0x80, (byte)0x9F)) text = Extended(bytes);
            // Chinese and Korean letters are pairs of bytes from A1 on; accented ones mostly stand alone.
            else if (OnlyPairs(bytes)) text = Decode(SystemPage, bytes);
            return text ?? Encoding.Latin1.GetString(bytes);
        }

        /// <summary>Text with bytes from 80 to 9F: Japanese, Chinese beyond GB 2312, or Western with curly quotes and dashes.</summary>
        private string? Extended(byte[] bytes)
        {
            string? japanese = Decode(ShiftJis, bytes);
            // Hardly any Japanese text is without these.
            if (japanese is not null && japanese.AsSpan().ContainsAnyInRange('\u3041', '\u30FF')) return japanese;
            // A quote or a dash stands alone.
            if (LongestRun(bytes) == 1 && Decode(1252, bytes) is { } western && !western.AsSpan().ContainsAnyInRange('\u0080', '\u009F')) return western;
            string? local = Decode(SystemPage, bytes);
            // Where every byte is a letter of its own, any bytes are text, so that says nothing.
            return local is null || local.Length == bytes.Length ? japanese ?? local : local;
        }

        private static int LongestRun(byte[] bytes)
        {
            int run = 0, longest = 0;
            foreach (byte b in bytes) longest = Math.Max(longest, run = b >= 0x80 ? run + 1 : 0);
            return longest;
        }

        private static bool OnlyPairs(byte[] bytes)
        {
            bool found = false;
            for (int i = 0; i < bytes.Length; i++)
            {
                if (bytes[i] < 0x80) continue;
                int start = i;
                while (i < bytes.Length && bytes[i] >= 0xA1) i++;
                if (i < bytes.Length && bytes[i] >= 0x80 || (i - start) % 2 != 0) return false;
                // Two accented letters in the middle of a word ("Größe") look like one Chinese one.
                if (i - start > 2 || start == 0 || i == bytes.Length || !char.IsAsciiLetter((char)bytes[start - 1]) || !char.IsAsciiLetter((char)bytes[i])) found = true;
            }
            return found;
        }

        /// <summary>The number of an extended channel interpretation: 7, 14 or 21 bits after a prefix that says which.</summary>
        private static bool Assignment(ref BitReader bits, out int encoding)
        {
            encoding = 0;
            if (bits.Left < 8) return false;
            int first = bits.Take(8), more = first < 0x80 ? 0 : first < 0xC0 ? 1 : 2;
            if (first >= 0xE0 || bits.Left < more * 8) return false;
            encoding = more == 0 ? first : (first & (more == 1 ? 0x3F : 0x1F)) << (more * 8) | bits.Take(more * 8);
            return true;
        }

        private bool Kanji(ref BitReader bits, int countBits, StringBuilder text)
        {
            int count = bits.Take(countBits);
            if (bits.Left < count * 13) return false;
            var bytes = new byte[count * 2];
            for (int i = 0; i < count; i++)
            {
                // 13 bits hold the distance from 0x8140 or 0xC140, with the second byte counted in steps of 0xC0.
                int packed = bits.Take(13), code = packed / 0xC0 << 8 | packed % 0xC0;
                code += code < 0x1F00 ? 0x8140 : 0xC140;
                bytes[i * 2] = (byte)(code >> 8);
                bytes[i * 2 + 1] = (byte)code;
            }
            string? decoded = Decode(ShiftJis, bytes);
            text.Append(decoded);
            return decoded is not null;
        }

        // The second is whatever this system uses for programs that know no Unicode.
        private const int ShiftJis = 932, SystemPage = 0;

        private string? Decode(int codePage, byte[] bytes)
        {
            try
            {
                return decode?.Invoke(codePage, bytes);
            }
            catch (ArgumentException)
            {
                // A strict decoder (DecoderFallbackException) says so for bytes that are no character.
                return null;
            }
        }
    }
}
