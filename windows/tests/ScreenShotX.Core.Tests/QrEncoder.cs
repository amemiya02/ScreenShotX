using System.Runtime.InteropServices;
using System.Text;

namespace ScreenShotX.Core.Tests;

/// <summary>Error correction levels in the order of the standard's tables.</summary>
internal enum QrLevel { L, M, Q, H }

/// <summary>Bits written most significant first, as every field of a QR code is.</summary>
internal sealed class QrBits
{
    private readonly List<bool> _bits = [];

    public int Length => _bits.Count;

    public void Append(int value, int count)
    {
        for (int i = count - 1; i >= 0; i--) _bits.Add((value >> i & 1) != 0);
    }

    public byte[] ToBytes()
    {
        var bytes = new byte[(_bits.Count + 7) / 8];
        for (int i = 0; i < _bits.Count; i++)
            if (_bits[i]) bytes[i / 8] |= (byte)(0x80 >> i % 8);
        return bytes;
    }
}

/// <summary>One segment of the data; <paramref name="Write"/> gets the version because the width of the character count depends on it.</summary>
internal sealed record QrSegment(Action<QrBits, int> Write)
{
    private const string AlphanumericSet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";

    // Character count widths for versions 1-9, 10-26 and 27-40 (ISO/IEC 18004, table 3).
    private static void Header(QrBits bits, int version, int mode, int count, int small, int medium, int large)
    {
        bits.Append(mode, 4);
        bits.Append(count, version < 10 ? small : version < 27 ? medium : large);
    }

    public static QrSegment Numeric(string digits) => new((bits, version) =>
    {
        Header(bits, version, 1, digits.Length, 10, 12, 14);
        for (int i = 0; i < digits.Length; i += 3)
        {
            string group = digits.Substring(i, Math.Min(3, digits.Length - i));
            bits.Append(int.Parse(group), group.Length * 3 + 1);
        }
    });

    public static QrSegment Alphanumeric(string text) => new((bits, version) =>
    {
        Header(bits, version, 2, text.Length, 9, 11, 13);
        int i = 0;
        for (; i + 1 < text.Length; i += 2)
            bits.Append(AlphanumericSet.IndexOf(text[i]) * 45 + AlphanumericSet.IndexOf(text[i + 1]), 11);
        if (i < text.Length) bits.Append(AlphanumericSet.IndexOf(text[i]), 6);
    });

    public static QrSegment Bytes(byte[] data) => new((bits, version) =>
    {
        Header(bits, version, 4, data.Length, 8, 16, 16);
        foreach (byte b in data) bits.Append(b, 8);
    });

    public static QrSegment Utf8(string text) => Bytes(Encoding.UTF8.GetBytes(text));

    /// <param name="shiftJis">Double-byte Shift JIS, two bytes for each character.</param>
    public static QrSegment Kanji(byte[] shiftJis) => new((bits, version) =>
    {
        Header(bits, version, 8, shiftJis.Length / 2, 8, 10, 12);
        for (int i = 0; i < shiftJis.Length; i += 2)
        {
            int code = shiftJis[i] << 8 | shiftJis[i + 1];
            code -= code <= 0x9FFC ? 0x8140 : 0xC140;
            bits.Append((code >> 8) * 0xC0 + (code & 0xFF), 13);
        }
    });

    public static QrSegment Eci(int assignment) => new((bits, _) =>
    {
        bits.Append(7, 4);
        if (assignment < 1 << 7) bits.Append(assignment, 8);
        else if (assignment < 1 << 14) bits.Append(0b10 << 14 | assignment, 16);
        else bits.Append(0b110 << 21 | assignment, 24);
    });

    public static QrSegment StructuredAppend(int index, int total, int parity) => new((bits, _) =>
    {
        bits.Append(3, 4);
        bits.Append(index, 4);
        bits.Append(total - 1, 4);
        bits.Append(parity, 8);
    });

    public static QrSegment Fnc1First() => new((bits, _) => bits.Append(5, 4));

    public static QrSegment Fnc1Second(int application) => new((bits, _) => bits.Append(9 << 8 | application, 12));

    /// <summary>Arbitrary bits, for data that breaks the rules.</summary>
    public static QrSegment Raw(int value, int count) => new((bits, _) => bits.Append(value, count));

    /// <summary>The densest single segment that can hold the text.</summary>
    public static QrSegment For(string text) =>
        text.Length > 0 && text.All(char.IsAsciiDigit) ? Numeric(text)
        : text.Length > 0 && text.All(c => AlphanumericSet.Contains(c)) ? Alphanumeric(text)
        : Utf8(text);
}

/// <summary>A finished symbol: <c>Dark[y * Size + x]</c>.</summary>
internal sealed record QrSymbol(int Version, int Size, bool[] Dark)
{
    public bool this[int x, int y] => Dark[y * Size + x];

    public QrSymbol Mirrored()
    {
        var dark = new bool[Dark.Length];
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++) dark[y * Size + x] = this[Size - 1 - x, y];
        return this with { Dark = dark };
    }

    /// <summary>One line of 0 and 1 for each row.</summary>
    public string[] Rows() => [.. Enumerable.Range(0, Size).Select(y => string.Concat(Enumerable.Range(0, Size).Select(x => this[x, y] ? '1' : '0')))];
}

/// <summary>
/// Makes QR codes for the reader's tests. Its tables are typed in from the standard in a different
/// form than the reader's (data codewords instead of error correction codewords for each block,
/// a full list of alignment pattern positions), so that a slip in either shows as a failed round trip.
/// </summary>
internal static class QrEncoder
{
    /// <summary>Total number of codewords for versions 1 to 40 (ISO/IEC 18004, table 1).</summary>
    public static readonly int[] TotalCodewords =
    [
        26, 44, 70, 100, 134, 172, 196, 242, 292, 346, 404, 466, 532, 581, 655, 733, 815, 901, 991, 1085,
        1156, 1258, 1364, 1474, 1588, 1706, 1828, 1921, 2051, 2185, 2323, 2465, 2611, 2761, 2876, 3034, 3196, 3362, 3532, 3706,
    ];

    /// <summary>Number of data codewords by level and version (table 7).</summary>
    public static readonly int[][] DataCodewords =
    [
        [19, 34, 55, 80, 108, 136, 156, 194, 232, 274, 324, 370, 428, 461, 523, 589, 647, 721, 795, 861,
         932, 1006, 1094, 1174, 1276, 1370, 1468, 1531, 1631, 1735, 1843, 1955, 2071, 2191, 2306, 2434, 2566, 2702, 2812, 2956],
        [16, 28, 44, 64, 86, 108, 124, 154, 182, 216, 254, 290, 334, 365, 415, 453, 507, 563, 627, 669,
         714, 782, 860, 914, 1000, 1062, 1128, 1193, 1267, 1373, 1455, 1541, 1631, 1725, 1812, 1914, 1992, 2102, 2216, 2334],
        [13, 22, 34, 48, 62, 76, 88, 110, 132, 154, 180, 206, 244, 261, 295, 325, 367, 397, 445, 485,
         512, 568, 614, 664, 718, 754, 808, 871, 911, 985, 1033, 1115, 1171, 1231, 1286, 1354, 1426, 1502, 1582, 1666],
        [9, 16, 26, 36, 46, 60, 66, 86, 100, 122, 140, 158, 180, 197, 223, 253, 283, 313, 341, 385,
         406, 442, 464, 514, 538, 596, 628, 661, 701, 745, 793, 845, 901, 961, 986, 1054, 1096, 1142, 1222, 1276],
    ];

    /// <summary>Number of error correction blocks by level and version (table 9).</summary>
    public static readonly int[][] Blocks =
    [
        [1, 1, 1, 1, 1, 2, 2, 2, 2, 4, 4, 4, 4, 4, 6, 6, 6, 6, 7, 8, 8, 9, 9, 10, 12, 12, 12, 13, 14, 15, 16, 17, 18, 19, 19, 20, 21, 22, 24, 25],
        [1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16, 17, 17, 18, 20, 21, 23, 25, 26, 28, 29, 31, 33, 35, 37, 38, 40, 43, 45, 47, 49],
        [1, 1, 2, 2, 4, 4, 6, 6, 8, 8, 8, 10, 12, 16, 12, 17, 16, 18, 21, 20, 23, 23, 25, 27, 29, 34, 34, 35, 38, 40, 43, 45, 48, 51, 53, 56, 59, 62, 65, 68],
        [1, 1, 2, 4, 4, 4, 5, 6, 8, 8, 11, 11, 16, 16, 18, 16, 19, 21, 25, 25, 25, 34, 30, 32, 35, 37, 40, 42, 45, 48, 51, 54, 57, 60, 63, 66, 70, 74, 77, 81],
    ];

    /// <summary>Centres of the alignment patterns (annex E).</summary>
    public static readonly int[][] AlignmentCentres =
    [
        [], [6, 18], [6, 22], [6, 26], [6, 30], [6, 34],
        [6, 22, 38], [6, 24, 42], [6, 26, 46], [6, 28, 50], [6, 30, 54], [6, 32, 58], [6, 34, 62],
        [6, 26, 46, 66], [6, 26, 48, 70], [6, 26, 50, 74], [6, 30, 54, 78], [6, 30, 56, 82], [6, 30, 58, 86], [6, 34, 62, 90],
        [6, 28, 50, 72, 94], [6, 26, 50, 74, 98], [6, 30, 54, 78, 102], [6, 28, 54, 80, 106], [6, 32, 58, 84, 110], [6, 30, 58, 86, 114], [6, 34, 62, 90, 118],
        [6, 26, 50, 74, 98, 122], [6, 30, 54, 78, 102, 126], [6, 26, 52, 78, 104, 130], [6, 30, 56, 82, 108, 134], [6, 34, 60, 86, 112, 138], [6, 30, 58, 86, 114, 142], [6, 34, 62, 90, 118, 146],
        [6, 30, 54, 78, 102, 126, 150], [6, 24, 50, 76, 102, 128, 154], [6, 28, 54, 80, 106, 132, 158], [6, 32, 58, 84, 110, 136, 162], [6, 26, 54, 82, 110, 138, 166], [6, 30, 58, 86, 114, 142, 170],
    ];

    /// <summary>Encodes text in one segment. Version 0 is the smallest that fits.</summary>
    public static QrSymbol Encode(string text, QrLevel level = QrLevel.M, int version = 0, int mask = 2) =>
        Encode([QrSegment.For(text)], level, version, mask);

    public static QrSymbol Encode(QrSegment[] segments, QrLevel level = QrLevel.M, int version = 0, int mask = 2)
    {
        if (version == 0)
        {
            version = 1;
            while (!Fits(segments, level, version)) version++;
        }
        return FromCodewords(Codewords(segments, level, version), version, level, mask);
    }

    private static bool Fits(QrSegment[] segments, QrLevel level, int version)
    {
        if (version > 40) throw new ArgumentException("The data does not fit any version.");
        var bits = new QrBits();
        foreach (var segment in segments) segment.Write(bits, version);
        return bits.Length <= DataCodewords[(int)level][version - 1] * 8;
    }

    /// <summary>The data codewords: segments, terminator, padding bits and padding codewords.</summary>
    public static byte[] Data(QrSegment[] segments, QrLevel level, int version)
    {
        var bits = new QrBits();
        foreach (var segment in segments) segment.Write(bits, version);
        int capacity = DataCodewords[(int)level][version - 1] * 8;
        if (bits.Length > capacity) throw new ArgumentException($"{bits.Length} bits do not fit version {version}-{level}.");
        bits.Append(0, Math.Min(4, capacity - bits.Length));
        bits.Append(0, (8 - bits.Length % 8) % 8);
        for (int pad = 0xEC; bits.Length < capacity; pad ^= 0xEC ^ 0x11) bits.Append(pad, 8);
        return bits.ToBytes();
    }

    /// <summary>All codewords in the order they are placed: the blocks' data interleaved, then their error correction.</summary>
    public static byte[] Codewords(QrSegment[] segments, QrLevel level, int version)
    {
        byte[] data = Data(segments, level, version);
        int blocks = Blocks[(int)level][version - 1];
        int perBlock = (TotalCodewords[version - 1] - data.Length) / blocks;
        int shortLength = data.Length / blocks, shortBlocks = blocks - data.Length % blocks;

        var dataBlocks = new byte[blocks][];
        var checkBlocks = new byte[blocks][];
        for (int b = 0, at = 0; b < blocks; b++)
        {
            int length = shortLength + (b < shortBlocks ? 0 : 1);
            dataBlocks[b] = data[at..(at + length)];
            checkBlocks[b] = ErrorCorrection(dataBlocks[b], perBlock);
            at += length;
        }

        var all = new List<byte>();
        for (int i = 0; i <= shortLength; i++)
            foreach (var block in dataBlocks)
                if (i < block.Length) all.Add(block[i]);
        for (int i = 0; i < perBlock; i++)
            foreach (var block in checkBlocks) all.Add(block[i]);
        return [.. all];
    }

    /// <summary>The Reed-Solomon check codewords: the remainder of the data divided by the generator polynomial.</summary>
    public static byte[] ErrorCorrection(byte[] data, int count)
    {
        // The generator is (x - 1)(x - 2)(x - 4)... in GF(256); highest power first, the leading 1 left out.
        var generator = new byte[count];
        generator[count - 1] = 1;
        int root = 1;
        for (int i = 0; i < count; i++)
        {
            for (int j = 0; j < count; j++)
                generator[j] = (byte)(Multiply(generator[j], root) ^ (j + 1 < count ? generator[j + 1] : 0));
            root = Multiply(root, 2);
        }

        var remainder = new byte[count];
        foreach (byte value in data)
        {
            int factor = value ^ remainder[0];
            Array.Copy(remainder, 1, remainder, 0, count - 1);
            remainder[count - 1] = 0;
            for (int j = 0; j < count; j++) remainder[j] ^= (byte)Multiply(generator[j], factor);
        }
        return remainder;
    }

    private static int Multiply(int a, int b)
    {
        int product = 0;
        for (; b != 0; b >>= 1)
        {
            if ((b & 1) != 0) product ^= a;
            a <<= 1;
            if (a > 0xFF) a ^= 0x11D;
        }
        return product;
    }

    /// <summary>The 15 bits of format information: level and mask, 10 check bits, and the fixed XOR pattern.</summary>
    public static int FormatBits(QrLevel level, int mask)
    {
        int data = level switch { QrLevel.L => 1, QrLevel.M => 0, QrLevel.Q => 3, _ => 2 } << 3 | mask;
        return (data << 10 | Remainder(data << 10, 0b10100110111, 10)) ^ 0b101010000010010;
    }

    /// <summary>The 18 bits of version information: the version and 12 check bits.</summary>
    public static int VersionBits(int version) => version << 12 | Remainder(version << 12, 0b1111100100101, 12);

    private static int Remainder(int value, int generator, int degree)
    {
        for (int bit = 30; bit >= degree; bit--)
            if ((value >> bit & 1) != 0) value ^= generator << bit - degree;
        return value;
    }

    /// <summary>Places codewords, which a test may have damaged first.</summary>
    public static QrSymbol FromCodewords(byte[] codewords, int version, QrLevel level, int mask)
    {
        int size = version * 4 + 17;
        var dark = new bool[size * size];
        var taken = new bool[size * size];
        void Set(int x, int y, bool value)
        {
            if (x < 0 || y < 0 || x >= size || y >= size) return;
            dark[y * size + x] = value;
            taken[y * size + x] = true;
        }

        for (int i = 0; i < size; i++)
        {
            Set(i, 6, i % 2 == 0);
            Set(6, i, i % 2 == 0);
        }

        // Finder patterns with their separators.
        foreach (var (cx, cy) in new[] { (3, 3), (size - 4, 3), (3, size - 4) })
            for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                    Set(cx + dx, cy + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) is 0 or 1 or 3);

        int[] centres = AlignmentCentres[version - 1];
        foreach (int cy in centres)
            foreach (int cx in centres)
            {
                // Not where a finder pattern is.
                if (cx == 6 && cy == 6 || cx == 6 && cy == size - 7 || cx == size - 7 && cy == 6) continue;
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++)
                        Set(cx + dx, cy + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            }

        // Format information, twice; bit 0 is at the top of column 8 and at the right end of row 8.
        int format = FormatBits(level, mask);
        for (int i = 0; i < 15; i++)
        {
            bool bit = (format >> i & 1) != 0;
            if (i < 8) Set(8, i < 6 ? i : i + 1, bit);
            else Set(i == 8 ? 7 : 14 - i, 8, bit);
            if (i < 8) Set(size - 1 - i, 8, bit);
            else Set(8, size - 15 + i, bit);
        }
        Set(8, size - 8, true);

        if (version >= 7)
        {
            int bits = VersionBits(version);
            for (int i = 0; i < 18; i++)
            {
                bool bit = (bits >> i & 1) != 0;
                Set(size - 11 + i % 3, i / 3, bit);
                Set(i / 3, size - 11 + i % 3, bit);
            }
        }

        // Two columns at a time from the right, up and down in turn, passing over the vertical timing pattern.
        int at = 0;
        bool up = true;
        for (int right = size - 1; right > 0; right -= 2, up = !up)
        {
            if (right == 6) right--;
            for (int step = 0; step < size; step++)
            {
                int y = up ? size - 1 - step : step;
                for (int x = right; x > right - 2; x--)
                {
                    if (taken[y * size + x]) continue;
                    bool bit = at < codewords.Length * 8 && (codewords[at / 8] >> 7 - at % 8 & 1) != 0;
                    dark[y * size + x] = bit ^ Masked(mask, y, x);
                    at++;
                }
            }
        }
        // What is left over are the version's 0 to 7 remainder bits.
        if (at / 8 != codewords.Length) throw new InvalidOperationException($"Version {version} has room for {at / 8} codewords, not {codewords.Length}.");
        return new QrSymbol(version, size, dark);
    }

    private static bool Masked(int mask, int i, int j) => mask switch
    {
        0 => (i + j) % 2 == 0,
        1 => i % 2 == 0,
        2 => j % 3 == 0,
        3 => (i + j) % 3 == 0,
        4 => (i / 2 + j / 3) % 2 == 0,
        5 => i * j % 2 + i * j % 3 == 0,
        6 => (i * j % 2 + i * j % 3) % 2 == 0,
        _ => ((i + j) % 2 + i * j % 3) % 2 == 0,
    };
}

/// <summary>A BGRA picture the tests draw symbols into.</summary>
internal sealed class QrPicture
{
    public readonly int Width, Height;
    public readonly byte[] Pixels;

    public QrPicture(int width, int height, byte grey = 255)
    {
        Width = width;
        Height = height;
        Pixels = new byte[width * height * 4];
        Fill(0, 0, width, height, grey);
    }

    public byte this[int x, int y] => Pixels[(y * Width + x) * 4];

    public void Set(int x, int y, int b, int g, int r)
    {
        int at = (y * Width + x) * 4;
        Pixels[at] = (byte)Math.Clamp(b, 0, 255);
        Pixels[at + 1] = (byte)Math.Clamp(g, 0, 255);
        Pixels[at + 2] = (byte)Math.Clamp(r, 0, 255);
        Pixels[at + 3] = 255;
    }

    public void Set(int x, int y, int grey) => Set(x, y, grey, grey, grey);

    public QrPicture Fill(int x, int y, int width, int height, byte grey)
    {
        int left = Math.Max(0, x), right = Math.Min(Width, x + width);
        if (left >= right) return this;
        var pixels = MemoryMarshal.Cast<byte, uint>(Pixels.AsSpan());
        for (int py = Math.Max(0, y); py < Math.Min(Height, y + height); py++)
            pixels.Slice(py * Width + left, right - left).Fill(0xFF000000u | grey * 0x010101u);
        return this;
    }

    /// <summary>A picture of the symbol alone, with whole pixels for each module.</summary>
    public static QrPicture Of(QrSymbol symbol, int scale, int quiet = 4, byte dark = 0, byte light = 255)
    {
        int side = (symbol.Size + quiet * 2) * scale;
        return new QrPicture(side, side, light).Draw(symbol, quiet * scale, quiet * scale, scale, dark, light);
    }

    public QrPicture Draw(QrSymbol symbol, int left, int top, int scale, byte dark = 0, byte light = 255)
    {
        for (int y = 0; y < symbol.Size; y++)
            for (int x = 0; x < symbol.Size; x++)
                Fill(left + x * scale, top + y * scale, scale, scale, symbol[x, y] ? dark : light);
        return this;
    }

    /// <summary>The picture at another size, bilinearly interpolated the way browsers and image viewers do.</summary>
    public QrPicture Resize(int width, int height)
    {
        var result = new QrPicture(width, height);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                result.Set(x, y, (int)Math.Round(Bilinear((x + 0.5) * Width / width - 0.5, (y + 0.5) * Height / height - 0.5)));
        return result;
    }

    private double Bilinear(double x, double y)
    {
        x = Math.Clamp(x, 0, Width - 1);
        y = Math.Clamp(y, 0, Height - 1);
        int x0 = (int)x, y0 = (int)y, x1 = Math.Min(x0 + 1, Width - 1), y1 = Math.Min(y0 + 1, Height - 1);
        double fx = x - x0, fy = y - y0;
        return (this[x0, y0] * (1 - fx) + this[x1, y0] * fx) * (1 - fy) + (this[x0, y1] * (1 - fx) + this[x1, y1] * fx) * fy;
    }

    /// <summary>
    /// Draws the symbol and a quiet zone into the quadrilateral with the given corners (top left,
    /// top right, bottom right, bottom left of the symbol itself), averaging over each pixel as a camera does.
    /// </summary>
    public QrPicture DrawInto(QrSymbol symbol, (double X, double Y)[] corners, double quiet = 4, byte dark = 0, byte light = 255)
    {
        const int Samples = 4;
        double[] toSymbol = SquareFrom(corners);
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                int inside = 0, sum = 0;
                for (int s = 0; s < Samples * Samples; s++)
                {
                    double px = x + (s % Samples + 0.5) / Samples, py = y + (s / Samples + 0.5) / Samples;
                    double w = toSymbol[6] * px + toSymbol[7] * py + toSymbol[8];
                    double u = (toSymbol[0] * px + toSymbol[1] * py + toSymbol[2]) / w * symbol.Size;
                    double v = (toSymbol[3] * px + toSymbol[4] * py + toSymbol[5]) / w * symbol.Size;
                    if (u < -quiet || v < -quiet || u >= symbol.Size + quiet || v >= symbol.Size + quiet) continue;
                    inside++;
                    bool isDark = u >= 0 && v >= 0 && u < symbol.Size && v < symbol.Size && symbol[(int)u, (int)v];
                    sum += isDark ? dark : light;
                }
                if (inside > 0) Set(x, y, (sum + this[x, y] * (Samples * Samples - inside)) / (Samples * Samples));
            }
        return this;
    }

    /// <summary>The symbol turned by an angle around the picture's centre.</summary>
    public QrPicture DrawTurned(QrSymbol symbol, double scale, double degrees, double quiet = 4)
    {
        double half = symbol.Size * scale / 2, cos = Math.Cos(degrees * Math.PI / 180), sin = Math.Sin(degrees * Math.PI / 180);
        (double, double) Turn(double x, double y) => (Width / 2.0 + x * cos - y * sin, Height / 2.0 + x * sin + y * cos);
        return DrawInto(symbol, [Turn(-half, -half), Turn(half, -half), Turn(half, half), Turn(-half, half)], quiet);
    }

    // The projective map that takes the quadrilateral to the unit square, as a row-major 3x3 matrix.
    private static double[] SquareFrom((double X, double Y)[] q)
    {
        double dx1 = q[1].X - q[2].X, dx2 = q[3].X - q[2].X, dx3 = q[0].X - q[1].X + q[2].X - q[3].X;
        double dy1 = q[1].Y - q[2].Y, dy2 = q[3].Y - q[2].Y, dy3 = q[0].Y - q[1].Y + q[2].Y - q[3].Y;
        double determinant = dx1 * dy2 - dx2 * dy1;
        double g = (dx3 * dy2 - dx2 * dy3) / determinant, h = (dx1 * dy3 - dx3 * dy1) / determinant;
        double a = q[1].X - q[0].X + g * q[1].X, b = q[3].X - q[0].X + h * q[3].X, c = q[0].X;
        double d = q[1].Y - q[0].Y + g * q[1].Y, e = q[3].Y - q[0].Y + h * q[3].Y, f = q[0].Y;
        // The adjugate is the inverse but for a factor, which cancels out.
        return [e - f * h, c * h - b, b * f - c * e, f * g - d, a - c * g, c * d - a * f, d * h - e * g, b * g - a * h, a * e - b * d];
    }

    /// <summary>Adds noise of the given strength to every pixel.</summary>
    public QrPicture Noise(Random random, int strength)
    {
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++) Set(x, y, this[x, y] + random.Next(-strength, strength + 1));
        return this;
    }

    public QrPicture Inverted()
    {
        var result = new QrPicture(Width, Height);
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++) result.Set(x, y, 255 - this[x, y]);
        return result;
    }

    /// <summary>
    /// Fills a rectangle with something like a page of text: lines of words made of strokes and bows
    /// one or two pixels wide.
    /// </summary>
    public QrPicture DrawText(Random random, int left, int top, int width, int height, int size = 14, byte ink = 20)
    {
        void Dot(int x, int y)
        {
            if (x >= left && y >= top && x < Math.Min(Width, left + width) && y < Math.Min(Height, top + height)) Set(x, y, ink);
        }
        for (int line = top; line + size <= top + height; line += size * 3 / 2)
            for (int x = left; x < left + width;)
            {
                if (random.Next(6) == 0) { x += size / 2; continue; }
                int letter = random.Next(3, Math.Max(4, size * 2 / 3)), stroke = 1 + size / 12;
                int strokes = random.Next(1, 4);
                for (int s = 0; s < strokes; s++)
                {
                    int kind = random.Next(4), offset = random.Next(size);
                    for (int i = 0; i < size; i++)
                        for (int t = 0; t < stroke; t++)
                        {
                            if (kind == 0) Dot(x + offset % letter + t, line + i);
                            else if (kind == 1) Dot(x + i % letter, line + offset + t);
                            else if (kind == 2) Dot(x + i * letter / size + t, line + i);
                            else
                            {
                                double angle = i * Math.PI * 2 / size;
                                Dot(x + letter / 2 + (int)(Math.Cos(angle) * letter / 2) + t, line + size / 2 + (int)(Math.Sin(angle) * size / 3));
                            }
                        }
                }
                x += letter + stroke + 1;
            }
        return this;
    }
}
