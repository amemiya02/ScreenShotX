using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace ScreenShotX.Core;

/// <summary>What one more look at the region did to the picture (spec 01 §1.15).</summary>
public enum StitchResult
{
    /// <summary>The content is where it was; at most details of it changed.</summary>
    Still,
    /// <summary>The content moved on and the picture grew.</summary>
    Added,
    /// <summary>The content moved, but everything in view is in the picture already.</summary>
    Moved,
    /// <summary>This view does not fit the picture: it moved too far, or it is something else. Nothing was added.</summary>
    Lost,
    /// <summary>The picture has reached its largest size; nothing more is added.</summary>
    Full,
}

/// <summary>
/// Joins successive views of a region whose content scrolls down into one tall picture (spec 01
/// §1.15). Pure logic on BGRA pixels; grabbing the views is elsewhere.
///
/// How far the content moved between two views is found from fingerprints. Each row of a view is
/// cut into up to thirty-two cells side by side, and a cell's fingerprint is a hash of its pixels.
/// Only cells that changed since the last view say anything about the movement, which leaves out
/// page headers, side panes and everything else that stays put without having to look for it.
/// Each changed cell votes for the distances at which the last view had the same cell, a cell
/// that occurs often (a table line, a blank edge) counting less. A distance is accepted when it
/// explains most of what changed. When pixels do not repeat exactly (content over a fixed
/// background, positions between two pixels), the brightness of the cells is compared as well;
/// where neither is clear enough alone, both together are when they name the same distance.
/// When there is no clear answer the view is looked for in the end of the picture itself, which
/// finds the way back after content changed where the last view was. Failing that too, the view
/// is refused: a gap must never go unnoticed.
///
/// That content is where it was, with parts redrawn, is believed only from cells that were seen
/// moving before. A wallpaper that stays in place looks unchanged after a jump of any length.
///
/// The seam between the old picture and a new view is put in the middle of the view, not at its
/// end. So every row of the picture comes from the middle of some view, except the first view's
/// upper and the last view's lower half, and whatever sticks to the top or the bottom of the
/// region appears once instead of at every joint; the same goes for rows a slow program had not
/// painted yet when they first came into view.
/// </summary>
public sealed class ScrollStitcher
{
    public const int MaxRows = 60_000;
    public const long MaxPixels = 100_000_000;

    private const int MaxCells = 32, MinCellWidth = 16, Tones = 16, ChunkRows = 256;
    // The widest scroll bar to expect, on a screen at 200 %.
    private const int ScrollBarWidth = 36;
    // A cell seen more often than this in one view says nothing about distance.
    private const int MaxRepeats = 32;
    // How much must speak for a distance: in all, and as a share of what could. A smaller share
    // will do when no other distance has nearly as much to say for it.
    private const float MinVotes = 8f, MinShare = 0.6f, MinLoneShare = 0.45f, Lone = 3f;
    // Without movement, at least this share of the cells known to be content must be as before.
    // Where none are known it may all be merely fixed in place (a page header, a chat's
    // wallpaper), so nearly everything must be, in the columns where anything changed; the more so
    // once something has moved, when a distant view can come next.
    private const float MinUnchanged = 0.3f, MinUnchangedAtFirst = 0.75f, MinUnchangedLater = 0.9f;
    // With no more of the known content gone than this, as a share of what is left, nothing moved.
    private const float MaxGoneAtRest = 0.1f;
    // Brightness alone: the error left at the right distance, as a share of the error at rest, and
    // how many times larger it must be at any other. Then the same when fingerprints agree, which
    // must give that distance twice the votes of any other.
    private const float MaxToneError = 0.2f, ToneLead = 2f, MaxAgreedError = 0.35f, AgreedLead = 1.4f, AgreedVotes = 2f;
    // Of the cells that occur only once, at least one in this many must agree with a movement: in a
    // list whose entries look alike the many cells they share fit at every entry. Judged from so many on.
    private const int OnceAgreeing = 2, MinOnce = 8;
    // A strip no wider than this many columns, and no more than one in so many, does not outweigh a
    // column that contradicts it: the seconds of a log fit again after a minute, the minutes do not.
    private const int NarrowStrip = 3, NarrowShare = 8;
    // So many rows on end that have something now where there was nothing: a picture that loaded.
    // Lines of text leave gaps.
    private const int LoadedRows = 32;
    // How many distances are compared with each other, and the votes one needs for it as a share of the most.
    private const int MaxRivals = 48;
    private const float MinRivalVotes = 0.1f, AsGood = 0.8f;
    // How many windows of the picture's end a view that does not fit the last one is looked for in.
    private const int TailWindows = 3;

    // Cells per row, and how many of them are clear of a scroll bar at the right edge.
    private readonly int _cells, _inner;
    private readonly int _limit;
    private readonly List<byte[]> _chunks = [];

    private View _last, _now;
    private bool _any;
    // Rows at the top and bottom that have never taken part in a movement; null until something moved.
    private (int Top, int Bottom)? _bars;
    // Per cell of the view, the fingerprint that stayed there while the content moved.
    private readonly ulong[] _fixed;
    // Per cell of the last view, whether it was seen moving and has not changed since: certainly content.
    private readonly bool[] _content;
    // The last view that fitted nowhere, since one that did.
    private readonly ulong[] _refused;
    private bool _anyRefused;
    // Fingerprints of the end of the picture, made when a view does not fit the last one.
    private readonly View[] _tail = new View[TailWindows];
    private bool _tailCurrent;

    // Rows at the top and bottom that are the same in the last two views.
    private int _top, _bottom;

    // Work space, kept between views.
    private readonly Dictionary<ulong, int> _index = [];
    private readonly int[] _next, _head, _countLast, _countNow;
    private readonly float[] _votes, _rowWeight, _weightAbove;
    // Per column, how much stayed as it was and how much did not, as of the last comparison; and
    // of the cells known to be content, in all columns where anything changed.
    private readonly float[] _same, _changed;
    private float _contentSame, _contentGone;
    // Of those, the ones that occur only once.
    private int _onceSame, _onceGone;
    // Cells of the present view that had a vote in the last comparison, and those of them that occur
    // at most once in either view.
    private readonly bool[] _voter, _once;
    // Per column at the distance chosen: cells that occur once and agree, and cells that agree and do not.
    private readonly (int Once, int Same, int Other)[] _speaks;
    private readonly List<int> _rivals = [];
    // The distance with the most votes in the last comparison when it was not accepted; 0 for none.
    private int _likely;

    /// <summary>One view's fingerprints: two hashes per cell, and the mean brightness of sixteen parts of each row.</summary>
    private struct View(int rows, int cells)
    {
        public readonly ulong[] Hash = new ulong[rows * cells];
        // The same for the shape alone: which pixels are lighter or darker than the one before. An
        // entry looks different while the pointer highlights it, but its letters keep their shape,
        // blended edges included. A cell of a single colour has nothing but that.
        public readonly ulong[] Form = new ulong[rows * cells];
        // What most of the plain cells of each row look like.
        public readonly ulong[] Ground = new ulong[rows];
        public readonly Vector128<byte>[] Tone = new Vector128<byte>[rows];
    }

    /// <param name="width">Width of the region in pixels.</param>
    /// <param name="viewHeight">Height of the region in pixels.</param>
    /// <param name="maxRows">Rows the picture may grow to.</param>
    /// <param name="maxPixels">Pixels the picture may grow to; whichever limit comes first.</param>
    public ScrollStitcher(int width, int viewHeight, int maxRows = MaxRows, long maxPixels = MaxPixels)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(width, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(viewHeight, 1);
        Width = width;
        ViewHeight = viewHeight;
        // The first view always fits.
        _limit = (int)Math.Max(viewHeight, Math.Min(maxRows, maxPixels / width));
        _cells = Math.Clamp(width / MinCellWidth, 1, MaxCells);
        _inner = _cells;
        while (_inner > _cells * 3 / 4 && (long)width * _inner / _cells > width - ScrollBarWidth) _inner--;
        _last = new View(viewHeight, _cells);
        _now = new View(viewHeight, _cells);
        _next = new int[viewHeight];
        _head = new int[viewHeight * 2];
        _countLast = new int[viewHeight * 2];
        _countNow = new int[viewHeight * 2];
        _votes = new float[viewHeight * 2 + 1];
        _rowWeight = new float[viewHeight];
        _weightAbove = new float[viewHeight + 1];
        _fixed = new ulong[viewHeight * _cells];
        _refused = new ulong[viewHeight * _cells];
        _content = new bool[viewHeight * _cells];
        _voter = new bool[viewHeight * _cells];
        _once = new bool[viewHeight * _cells];
        _speaks = new (int, int, int)[_cells];
        _same = new float[_cells];
        _changed = new float[_cells];
    }

    public int Width { get; }
    public int ViewHeight { get; }

    /// <summary>Rows of the picture so far.</summary>
    public int Height { get; private set; }

    /// <summary>The picture row at the top of the last view that fitted. Negative when the content was scrolled up past the start.</summary>
    public int Position { get; private set; }

    // Once the picture is full, its size is the reason that a view cannot be joined, whatever the view shows.
    private StitchResult Refused => Height >= _limit ? StitchResult.Full : StitchResult.Lost;

    /// <summary>How far the content moved between the last two views that fitted, in pixels; positive when it was scrolled down.</summary>
    public int LastMove { get; private set; }

    /// <summary>Takes one more view of the region: top-down BGRA, <see cref="Width"/> × <see cref="ViewHeight"/>, alpha ignored.</summary>
    public StitchResult Add(ReadOnlySpan<byte> view)
    {
        if (view.Length < (long)Width * ViewHeight * 4) throw new ArgumentException("The view is smaller than the region", nameof(view));
        Describe(view, ref _now);
        if (!_any)
        {
            _any = true;
            Write(view, 0, 0);
            Keep(0);
            return StitchResult.Still;
        }

        if (_now.Hash.AsSpan().SequenceEqual(_last.Hash))
        {
            LastMove = 0;
            return StitchResult.Still;
        }

        // While the user has not scrolled back yet, the same view would be searched for in vain fifteen times a second.
        if (_anyRefused && _now.Hash.AsSpan().SequenceEqual(_refused)) return Refused;

        int move, top, bottom;
        if (Movement() is { } seen)
        {
            (move, top, bottom) = (seen, _top, _bottom);
            if (move != 0)
            {
                _bars = _bars is { } known ? (Math.Min(known.Top, top), Math.Min(known.Bottom, bottom)) : (top, bottom);
                for (int i = 0; i < _fixed.Length; i++)
                    if (_now.Form[i] == _last.Form[i]) _fixed[i] = _now.Form[i];
            }
        }
        // Where it was is what has just been ruled out.
        else if (FindInPicture() is { } found && found != Position)
        {
            move = found - Position;
            (top, bottom) = _bars ?? (_top, _bottom);
        }
        else
        {
            _now.Hash.CopyTo(_refused, 0);
            _anyRefused = true;
            return Refused;
        }

        if (move == 0)
        {
            // Something was redrawn in place: a picture that finished loading, a blinking caret.
            // The newer look counts, as far as this view may write at all.
            if (Height == ViewHeight && Position == 0) Write(view, 0, 0);
            else if (Position + ViewHeight == Height) Write(view, ViewHeight / 2, Position + ViewHeight / 2);
            Keep(0);
            return StitchResult.Still;
        }

        int position = Position + move;
        // On the way down the rows that have passed the middle of the view since the last one are
        // taken again: they may have been finished only after they were first seen. Not closer to
        // the top than a quarter, to stay clear of the shadow a header may throw.
        int middle = ViewHeight / 2, passed = Math.Max(middle - Math.Max(0, move), ViewHeight / 4);
        if (position + ViewHeight <= Height)
        {
            if (move > 0)
                for (int y = Math.Max(Math.Max(top, -position), passed); y < middle; y++)
                    view.Slice(y * Width * 4, Width * 4).CopyTo(PictureRow(position + y));
            Position = position;
            Keep(move);
            return StitchResult.Moved;
        }
        // Of the picture's end, what is not a fixed footer must show below a fixed header; else
        // there are rows in between that were never seen.
        if (Height - position - bottom <= top) return Refused;
        if (Height >= _limit) return StitchResult.Full;

        int seam = Math.Clamp(Math.Min(passed, Height - position - bottom), top, ViewHeight);
        Write(view, seam, position + seam);
        Position = position;
        Keep(move);
        return Height >= _limit ? StitchResult.Full : StitchResult.Added;
    }

    /// <summary>
    /// Takes the blank strip off the end of the picture that a program shows when it is scrolled
    /// past the end of its content and springs back. To be called when no more views will come:
    /// the last view tells where the content came to rest. Only a strip in the one colour that is
    /// the background there is removed, so scrolling up by hand before the end costs no content.
    /// </summary>
    public void TrimOverscroll()
    {
        int bar = _bars?.Bottom ?? 0, excess = Height - Position - ViewHeight;
        int from = Position + ViewHeight - bar, clear = Width * _inner / _cells;
        if (excess < 1 || excess > ViewHeight / 4 || Position < 0 || from < 1) return;
        uint colour = MemoryMarshal.Cast<byte, uint>(Row(from))[0];
        bool edge = true;
        for (int y = from; y < from + excess; y++)
        {
            var row = MemoryMarshal.Cast<byte, uint>(Row(y));
            if (!Plain(row[..clear], colour)) return;
            edge &= Plain(row[clear..], colour);
        }
        if (!edge)
        {
            // Something at the right: only a scroll bar does not count, and that is there all the way.
            int marked = 0, rows = ViewHeight - bar;
            for (int y = from - rows; y < from; y++)
                if (!Plain(MemoryMarshal.Cast<byte, uint>(Row(y))[clear..], colour)) marked++;
            if (marked < rows * 9 / 10) return;
        }
        // The background is the colour there is most of in the view above; a band of another one is content.
        var seen = new Dictionary<uint, int>();
        for (int y = Math.Max(0, from - ViewHeight); y < from; y += 3)
        {
            var row = MemoryMarshal.Cast<byte, uint>(Row(y));
            for (int x = y % 5; x < clear; x += 5) CollectionsMarshal.GetValueRefOrAddDefault(seen, row[x] & 0xFFFFFF, out _)++;
        }
        int own = seen.GetValueOrDefault(colour & 0xFFFFFF);
        foreach (int count in seen.Values)
            if (count > own) return;
        if (own == 0) return;
        // A footer that stays in place moves up to where the content ends.
        for (int y = from; y < from + bar; y++) PictureRow(y + excess).CopyTo(PictureRow(y));
        Height -= excess;
        _tailCurrent = false;

        static bool Plain(ReadOnlySpan<uint> pixels, uint colour)
        {
            foreach (uint pixel in pixels)
                if (((pixel ^ colour) & 0xFFFFFF) != 0) return false;
            return true;
        }
    }

    /// <summary>The whole picture as opaque top-down BGRA.</summary>
    public unsafe byte[] ToImage()
    {
        var image = GC.AllocateUninitializedArray<byte>(checked(Width * Height * 4));
        Rows.Run(Height, Width, (from, to) =>
        {
            for (int y = from; y < to; y++)
                fixed (byte* source = PictureRow(y), target = image.AsSpan(y * Width * 4))
                    ImageOps.CopyOpaque((uint*)source, (uint*)target, Width);
        });
        return image;
    }

    /// <summary>One row of the picture, as it was seen (alpha undefined).</summary>
    public ReadOnlySpan<byte> Row(int y)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(y);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(y, Height);
        return PictureRow(y);
    }

    private Span<byte> PictureRow(int y) => _chunks[y / ChunkRows].AsSpan(y % ChunkRows * Width * 4, Width * 4);

    /// <summary>
    /// Draws the end of the picture, scaled down to the given width, for a preview. Pixels are
    /// opaque 0xAARRGGBB. Returns how many rows were filled, from the top; fewer than asked for
    /// while the picture is still short.
    /// </summary>
    public int DrawEnd(Span<uint> target, int targetWidth, int targetHeight)
    {
        if (targetWidth < 1 || targetHeight < 1 || Height == 0 || target.Length < targetWidth * targetHeight) return 0;
        // Small regions are not enlarged.
        double step = Math.Max(1, Width / (double)targetWidth);
        int columns = Math.Min(targetWidth, (int)Math.Ceiling(Width / step));
        int rows = (int)Math.Min(targetHeight, Math.Max(1, Math.Floor(Height / step)));
        double first = Math.Max(0, Height - rows * step);
        // A few samples per pixel are enough for a picture this small.
        int samples = Math.Clamp((int)Math.Ceiling(step / 2), 1, 4);
        var from = new int[columns * samples];
        for (int i = 0; i < from.Length; i++) from[i] = Math.Min(Width - 1, (int)((i / samples + (i % samples + 0.5) / samples) * step));
        // The three channels of a pixel side by side, with room to add up all its samples.
        var sums = new ulong[columns];
        uint n = (uint)(samples * samples);
        for (int y = 0; y < rows; y++)
        {
            Array.Clear(sums);
            for (int j = 0; j < samples; j++)
            {
                var row = MemoryMarshal.Cast<byte, uint>(Row(Math.Min(Height - 1, (int)(first + (y + (j + 0.5) / samples) * step))));
                for (int i = 0; i < from.Length; i++)
                {
                    ulong p = row[from[i]];
                    sums[i / samples] += (p & 0xFF) | (p & 0xFF00) << 8 | (p & 0xFF0000) << 16;
                }
            }
            var line = target.Slice(y * targetWidth, targetWidth);
            for (int x = 0; x < columns; x++)
                line[x] = 0xFF000000 | (uint)(sums[x] >> 32 & 0xFFFF) / n << 16 | (uint)(sums[x] >> 16 & 0xFFFF) / n << 8 | (uint)(sums[x] & 0xFFFF) / n;
            line[columns..].Clear();
        }
        return rows;
    }

    // ---- The picture ----

    /// <summary>Replaces everything in the picture from a row on by the rest of a view.</summary>
    private void Write(ReadOnlySpan<byte> view, int fromRow, int toRow)
    {
        int stride = Width * 4;
        int end = Math.Min(_limit, toRow + ViewHeight - fromRow);
        for (int y = toRow, source = fromRow; y < end; )
        {
            while (_chunks.Count <= y / ChunkRows) _chunks.Add(GC.AllocateUninitializedArray<byte>(ChunkRows * stride));
            int count = Math.Min(end - y, ChunkRows - y % ChunkRows);
            view.Slice(source * stride, count * stride).CopyTo(_chunks[y / ChunkRows].AsSpan(y % ChunkRows * stride));
            y += count;
            source += count;
        }
        Height = Math.Max(Height, end);
    }

    private void Keep(int move)
    {
        LastMove = move;
        _tailCurrent = _anyRefused = false;
        for (int y = 0; y < ViewHeight; y++)
        {
            int was = y + move;
            for (int c = 0; c < _cells; c++)
            {
                int cell = y * _cells + c;
                bool stays = _now.Form[cell] == _last.Form[cell];
                _content[cell] = move == 0 ? _content[cell] && stays
                    : !stays && was >= 0 && was < ViewHeight && _now.Form[cell] == _last.Form[was * _cells + c];
            }
        }
        (_last, _now) = (_now, _last);
    }

    // ---- Fingerprints ----

    private void Describe(ReadOnlySpan<byte> view, ref View into)
    {
        for (int y = 0; y < ViewHeight; y++) DescribeRow(view.Slice(y * Width * 4, Width * 4), ref into, y);
    }

    private void DescribeRow(ReadOnlySpan<byte> pixels, ref View into, int y)
    {
        var row = MemoryMarshal.Cast<byte, uint>(pixels);
        Span<ulong> light = stackalloc ulong[Tones];
        Span<int> size = stackalloc int[Tones];
        light.Clear();
        size.Clear();
        for (int c = 0; c < _cells; c++)
        {
            int from = (int)((long)Width * c / _cells), to = (int)((long)Width * (c + 1) / _cells);
            into.Hash[y * _cells + c] = Describe(row[from..to], out into.Form[y * _cells + c], out ulong sum);
            int tone = _cells <= Tones ? c : c * Tones / _cells;
            light[tone] += sum;
            size[tone] += (to - from) * 3;
        }
        ulong ground = 0;
        int lead = 0;
        for (int cell = y * _cells; cell < (y + 1) * _cells; cell++)
        {
            ulong hash = into.Hash[cell];
            if (hash != into.Form[cell]) continue;
            if (lead == 0) ground = hash;
            lead += hash == ground ? 1 : -1;
        }
        into.Ground[y] = ground;
        Span<byte> tones = stackalloc byte[Tones];
        for (int i = 0; i < Tones; i++) tones[i] = size[i] == 0 ? (byte)0 : (byte)(light[i] / (ulong)size[i]);
        into.Tone[y] = Vector128.Create<byte>(tones);
    }

    // Two pixels at a time; the alpha bytes are left out, a grabbed screen has anything there.
    private static ulong Describe(ReadOnlySpan<uint> cell, out ulong form, out ulong light)
    {
        const ulong channels = 0x00FFFFFF_00FFFFFF, lanes = 0x00FF00FF_00FF00FF;
        ulong hash = 0x9E3779B97F4A7C15, sum = 0;
        ulong total = 0;
        int pending = 0;
        ulong shape = 0x9E3779B97F4A7C15, before = cell[0] & 0xFFFFFF;
        bool plain = true;
        var pairs = MemoryMarshal.Cast<uint, ulong>(cell);
        foreach (ulong pair in pairs)
        {
            ulong v = pair & channels;
            hash = (hash ^ v) * 0xFF51AFD7ED558CCD;
            hash ^= hash >> 32;
            ulong left = v & 0xFFFFFF, right = v >> 32;
            ulong steps = Step(before, left) | Step(left, right) << 2;
            plain &= steps == 0;
            shape = (BitOperations.RotateLeft(shape, 5) ^ steps) * 0xFF51AFD7ED558CCD;
            before = right;
            // Four sums of sixteen bits side by side: blue + green and red of both pixels.
            sum += v & lanes;
            sum += (v >> 8) & lanes;
            if (++pending == 128)
            {
                total += Lanes(sum);
                sum = 0;
                pending = 0;
            }
        }
        if ((cell.Length & 1) != 0)
        {
            ulong v = cell[^1] & channels;
            hash = (hash ^ v) * 0xFF51AFD7ED558CCD;
            hash ^= hash >> 32;
            total += (v & 0xFF) + ((v >> 8) & 0xFF) + ((v >> 16) & 0xFF);
            ulong step = Step(before, v);
            plain &= step == 0;
            shape = (BitOperations.RotateLeft(shape, 5) ^ step) * 0xFF51AFD7ED558CCD;
        }
        total += Lanes(sum);
        light = total;
        form = plain ? hash : shape;
        return hash;

        // Green stands for the brightness: it is most of it.
        static ulong Step(ulong from, ulong to)
        {
            if (from == to) return 0;
            ulong a = from & 0xFF00, b = to & 0xFF00;
            return a < b ? 1u : a > b ? 2u : 3u;
        }

        static ulong Lanes(ulong s) => (s & 0xFFFF) + ((s >> 16) & 0xFFFF) + ((s >> 32) & 0xFFFF) + (s >> 48);
    }

    // Whether a row is as it was in the last view. The right edge does not count: a scroll bar there
    // moves beside headers and footers that do not.
    private bool SameRow(int y) =>
        _now.Hash.AsSpan(y * _cells, _inner).SequenceEqual(_last.Hash.AsSpan(y * _cells, _inner));

    // A cell like the ones above and below it (blank, or a vertical line) looks the same after any small movement.
    private bool Telling(ulong[] hash, int y, int c)
    {
        ulong own = hash[y * _cells + c];
        return (y > 0 && hash[(y - 1) * _cells + c] != own) || (y + 1 < ViewHeight && hash[(y + 1) * _cells + c] != own);
    }

    // ---- Movement ----

    /// <summary>How far the content moved since the last view that fitted (0: not at all), or null when that is not clear.</summary>
    private int? Movement()
    {
        _top = _bottom = 0;
        while (_top < ViewHeight && SameRow(_top)) _top++;
        // Only the scroll bar changed: one that fades in when the pointer comes near.
        if (_top == ViewHeight) return 0;
        while (_bottom < ViewHeight - _top && SameRow(ViewHeight - 1 - _bottom)) _bottom++;
        return ClearMovement() is { } move && !Relit(_last, move) ? move : null;
    }

    private int? ClearMovement()
    {
        int? exact = ExactMovement(_last, changedOnly: true, _top, _bottom);
        // Whatever else moves, a wallpaper or a film, the content does not.
        if (_contentSame >= MinVotes * 2 && _contentGone <= _contentSame * MaxGoneAtRest) return 0;
        if (exact is not null) return exact;
        if (ToneMovement(_likely) is { } close) return close;
        return InPlace() ? 0 : null;
    }

    /// <summary>
    /// Where in the end of the picture the present view belongs, or null. Needed when the last
    /// view is no use any more because what it showed has changed since.
    /// </summary>
    private int? FindInPicture()
    {
        if (!_tailCurrent)
        {
            for (int i = 0; i < TailWindows && (i == 0 || TailStart(i) != TailStart(i - 1)); i++)
            {
                if (_tail[i].Hash is null) _tail[i] = new View(ViewHeight, _cells);
                for (int y = 0; y < ViewHeight; y++) DescribeRow(PictureRow(TailStart(i) + y), ref _tail[i], y);
            }
            _tailCurrent = true;
        }
        // Before anything moved, rows that are as they were may be a header or a footer: no evidence.
        var (top, bottom) = _bars ?? (_top, _bottom);
        for (int i = 0; i < TailWindows && (i == 0 || TailStart(i) != TailStart(i - 1)); i++)
            if (ExactMovement(_tail[i], changedOnly: false, top, bottom) is { } offset && !Relit(_tail[i], offset)) return TailStart(i) + offset;
        return null;
    }

    /// <summary>
    /// Whether nearly everything became much darker or lighter: the page behind a message that just
    /// opened. Its content is the same, but that is not how it is to be in the picture. All of it
    /// changes one way then: when the highlight goes from one tall entry to the next, the one gets
    /// lighter and the other darker.
    /// </summary>
    private bool Relit(View earlier, int distance)
    {
        // There is nothing to protect yet, and the first view may have been the darkened one.
        if (Height <= ViewHeight) return false;
        int from = Math.Max(0, -distance), to = Math.Min(ViewHeight, ViewHeight - distance), lighter = 0, darker = 0;
        for (int y = from; y < to; y++)
        for (int i = 0; i < Tones; i++)
        {
            int now = _now.Tone[y][i], before = earlier.Tone[y + distance][i];
            if (Math.Abs(now - before) <= Math.Max(8, Math.Max(now, before) / 5)) continue;
            if (now > before) lighter++;
            else darker++;
        }
        // A narrow region has fewer cells than tones; the tones left over are always the same.
        return Math.Max(lighter, darker) > (to - from) * Math.Min(_cells, Tones) * 3 / 4;
    }

    // The windows overlap by a quarter.
    private int TailStart(int window) => Math.Max(0, Height - ViewHeight - ViewHeight * 3 / 4 * window);

    /// <summary>The distance from an earlier view that explains the cells of the present one; null when none does.</summary>
    /// <param name="changedOnly">Look only at cells that are not where they were, and only for a movement.</param>
    /// <param name="top">Rows at the top that are a fixed bar and do not count.</param>
    /// <param name="bottom">The same at the bottom.</param>
    private int? ExactMovement(View earlier, bool changedOnly, int top, int bottom)
    {
        int rows = ViewHeight, end = rows - bottom;
        Array.Clear(_votes);
        Array.Clear(_rowWeight);
        Array.Clear(_voter);
        Array.Clear(_once);
        _likely = 0;
        if (changedOnly) (_contentSame, _contentGone, _onceSame, _onceGone) = (0, 0, 0, 0);
        for (int c = 0; c < _cells; c++)
        {
            // Where each fingerprint was in this column of the earlier view, and how often it occurs in either.
            _index.Clear();
            for (int y = end - 1; y >= top; y--)
            {
                if (!Telling(earlier.Form, y, c)) continue;
                int slot = Slot(earlier.Form[y * _cells + c]);
                _next[y] = _head[slot];
                _head[slot] = y;
                _countLast[slot]++;
            }
            for (int y = 0; y < rows; y++)
                if (Telling(_now.Form, y, c)) _countNow[Slot(_now.Form[y * _cells + c])]++;

            float same = 0, changed = 0;
            for (int y = 0; y < rows; y++)
            {
                if (!Telling(_now.Form, y, c)) continue;
                int cell = y * _cells + c;
                ulong hash = _now.Form[cell];
                bool stays = hash == earlier.Form[cell];
                // What stayed there while the content moved says nothing about the content.
                if (_fixed[cell] == hash && (stays || !changedOnly)) continue;
                int slot = _index[hash];
                int often = Math.Max(_countLast[slot], _countNow[slot]);
                if (often > MaxRepeats) continue;
                float weight = 1f / often;
                if (stays) same += weight;
                else changed += weight;
                if ((stays && changedOnly) || y < top || y >= end) continue;
                _rowWeight[y] += weight;
                for (int was = _head[slot]; was >= 0; was = _next[was]) _votes[was - y + rows] += weight;
                _voter[cell] = true;
                _once[cell] = often <= 1;
            }
            if (!changedOnly) continue;
            _same[c] = same;
            _changed[c] = changed;
            float stayed = 0, gone = 0;
            int onceStayed = 0, onceGone = 0;
            for (int y = 0; y < rows; y++)
            {
                int cell = y * _cells + c;
                if (!_content[cell] || !Telling(earlier.Form, y, c)) continue;
                int slot = Slot(earlier.Form[cell]);
                int often = Math.Max(1, Math.Max(_countLast[slot], _countNow[slot]));
                bool stays = _now.Form[cell] == earlier.Form[cell];
                if (stays) stayed += 1f / often;
                else gone += 1f / often;
                if (often > 1) continue;
                if (stays) onceStayed++;
                else onceGone++;
            }
            // A pane that was scrolled before and rests now says nothing about the one beside it.
            if (changed + gone == 0) continue;
            _contentSame += stayed;
            _contentGone += gone;
            _onceSame += onceStayed;
            _onceGone += onceGone;
        }

        float best = 0;
        foreach (float v in _votes) best = Math.Max(best, v);
        if (best < MinVotes) return null;

        // Content that repeats fits at several distances. The shortest way down is the likely one
        // then; upwards only when nothing downwards does as well.
        int? move = null;
        for (int distance = changedOnly ? 1 : 0; distance < rows && move is null; distance++)
            if (_votes[rows + distance] >= best * 0.98f) move = distance;
        for (int distance = 1; distance < rows && move is null; distance++)
            if (_votes[rows - distance] >= best * 0.98f) move = -distance;
        if (move is not { } chosen) return null;

        // The entries of a list or the lines of a log share so much that the little which tells them
        // apart is outvoted. But what fits at a wrong distance fits at the right one as well, and
        // that little fits only there.
        for (int y = 0; y < rows; y++) _weightAbove[y + 1] = _weightAbove[y] + (y >= top && y < end ? _rowWeight[y] : 0);
        _rivals.Clear();
        for (int distance = -rows; distance <= rows; distance++)
            // Only those that would be accepted.
            if (_votes[rows + distance] >= Math.Max(Math.Max(MinVotes, best * MinRivalVotes), Possible(distance) * (changedOnly ? MinLoneShare : MinShare))
                && distance != chosen && (distance != 0 || !changedOnly)) _rivals.Add(distance);
        _rivals.Sort((a, b) => _votes[rows + b].CompareTo(_votes[rows + a]));
        if (_rivals.Count > MaxRivals) _rivals.RemoveRange(MaxRivals, _rivals.Count - MaxRivals);
        int first = chosen;
        foreach (int rival in _rivals)
        {
            var (more, less) = Compare(earlier, rival, chosen, top, end);
            // Alike in shape: the colours decide, as for a row of status lights.
            if (Math.Max(more, less) < MinOnce || Math.Max(more, less) <= Math.Min(more, less) * 2)
                (more, less) = Compare(earlier, rival, chosen, top, end, colours: true);
            if (more >= MinOnce && more > less * 2) chosen = rival;
        }
        _rivals.Add(first);

        // A few rows in common are too little to tell by.
        if (end - top - Math.Abs(chosen) < (end - top) / 10) return null;
        // Of the cells that would have been in the earlier view at this distance, most must have been.
        float second = 0;
        for (int i = 0; i < _votes.Length; i++)
            if (Math.Abs(i - rows - chosen) > 2) second = Math.Max(second, _votes[i]);
        bool agrees = Agrees(earlier, chosen, top, end, changedOnly, out int loaded);
        float votes = _votes[rows + chosen], share = votes / Math.Max(votes, Possible(chosen) - loaded);
        // A wallpaper is much of every view, so anywhere in the picture no less than that will do.
        if ((share >= MinShare || (changedOnly && share >= MinLoneShare && votes >= second * Lone)) && agrees) return chosen;
        if (votes >= second * AgreedVotes) _likely = chosen;
        return null;

        // The votes of the cells that would have been in the earlier view at a distance.
        float Possible(int distance) =>
            _weightAbove[Math.Max(top, Math.Min(end, end - distance))] - _weightAbove[Math.Min(end, Math.Max(top, top - distance))];
    }

    /// <summary>
    /// Of the cells that two distances could both explain, how many only the first explains and how
    /// many only the second. Stops counting when the second is far ahead.
    /// </summary>
    /// <param name="colours">
    /// To the letter, and also by what occurs too often to vote. Rows on another ground say nothing
    /// then: the highlight of the entry under the pointer stays there while the list moves.
    /// </param>
    private (int More, int Less) Compare(View earlier, int rival, int champion, int top, int end, bool colours = false)
    {
        ulong[] now = colours ? _now.Hash : _now.Form, before = colours ? earlier.Hash : earlier.Form;
        int more = 0, less = 0;
        int from = Math.Max(top, top - Math.Min(rival, champion)), to = Math.Min(end, end - Math.Max(rival, champion));
        for (int cell = from * _cells; cell < to * _cells; cell++)
        {
            if (colours && cell % _cells == 0)
            {
                int y = cell / _cells;
                if (_now.Ground[y] != earlier.Ground[y + rival] || _now.Ground[y] != earlier.Ground[y + champion])
                {
                    cell += _cells - 1;
                    continue;
                }
            }
            if (colours ? _now.Form[cell] == _now.Hash[cell] || _now.Form[cell] == _fixed[cell] : !_voter[cell]) continue;
            ulong hash = now[cell];
            bool fits = hash == before[cell + rival * _cells], fitted = hash == before[cell + champion * _cells];
            if (fits == fitted) continue;
            if (fits) more++;
            else if (++less >= MinOnce * 8 && less > more * 2) break;
        }
        return (more, less);
    }

    /// <summary>
    /// Whether what tells one part of the content from another speaks for this distance: enough of
    /// the cells that occur only once, and not just a narrow strip of them against another column.
    /// </summary>
    /// <param name="near">
    /// The view follows the earlier one, so where hardly anything occurs only once, what repeats may
    /// decide. Anywhere in the picture it may not.
    /// </param>
    /// <param name="loaded">Cells that occur once and belong to pictures that were not there yet; they do not count.</param>
    private bool Agrees(View earlier, int distance, int top, int end, bool near, out int loaded)
    {
        int agreeing = 0, all = 0, same = 0, vanished = 0;
        loaded = 0;
        Array.Clear(_speaks);
        for (int c = 0; c < _cells; c++)
        {
            int run = 0, onceInRun = 0;
            for (int y = Math.Max(top, top - distance); y < Math.Min(end, end - distance); y++)
            {
                int cell = y * _cells + c;
                bool agrees = _now.Form[cell] == earlier.Form[cell + distance * _cells];
                bool shows = Telling(_now.Form, y, c), showed = Telling(earlier.Form, y + distance, c);
                bool appeared = !agrees && shows && !showed;
                if (showed && !shows) vanished++;
                if (agrees && shows) same++;
                if (!appeared)
                {
                    if (run >= LoadedRows) loaded += onceInRun;
                    run = onceInRun = 0;
                }
                else run++;
                if (!_voter[cell]) continue;
                if (_once[cell])
                {
                    all++;
                    if (agrees) agreeing++;
                    if (agrees) _speaks[c].Once++;
                    if (appeared) onceInRun++;
                }
                if (agrees) _speaks[c].Same++;
                else if (!appeared) _speaks[c].Other++;
            }
            if (run >= LoadedRows) loaded += onceInRun;
        }
        all -= loaded;
        int strip = 0;
        bool against = false;
        for (int c = 0; c < _inner; c++)
        {
            if (_speaks[c].Once >= MinOnce) strip++;
            against |= _speaks[c].Other >= MinOnce * 2 && _speaks[c].Other > _speaks[c].Same * 2;
        }
        if (against && strip <= Math.Min(NarrowStrip, _cells / NarrowShare)) return false;
        // Nothing vanishes by being scrolled: then this is another part, its pictures still missing.
        if (vanished > same) return false;
        if (all >= (near ? MinOnce : MinOnce * 3)) return agreeing * OnceAgreeing >= all;
        if (!near) return false;
        // Hardly anything occurs only once. What repeats may decide between two views in a row, but
        // not when it fits elsewhere just as well.
        foreach (int rival in _rivals)
        {
            if (rival == distance || _votes[ViewHeight + rival] < _votes[ViewHeight + distance] * AsGood) continue;
            var (more, less) = Compare(earlier, rival, distance, top, end);
            if (more == 0 || more < less) continue;
            (more, less) = Compare(earlier, rival, distance, top, end, colours: true);
            if (less < MinOnce || less <= more * 2) return false;
        }
        return true;
    }

    private int Slot(ulong hash)
    {
        ref int slot = ref CollectionsMarshal.GetValueRefOrAddDefault(_index, hash, out bool known);
        if (known) return slot;
        slot = _index.Count - 1;
        _head[slot] = -1;
        _countLast[slot] = 0;
        _countNow[slot] = 0;
        return slot;
    }

    /// <summary>
    /// Whether the content is where it was, with parts of it redrawn. Judged by the cells known
    /// to be content; where there are too few, by what the last comparison with the last view
    /// counted, and only in the columns where something changed: a side pane that never moves
    /// must not vouch for content next to it that was scrolled out of sight. Cells that occur
    /// often count less here too, so a list whose entries have the same frame does not pass after
    /// a jump by whole entries.
    /// </summary>
    private bool InPlace()
    {
        float known = _contentSame + _contentGone;
        if (known >= MinVotes * 2)
        {
            // What tells the entries of a list apart must still be there, not just what they share.
            int once = _onceSame + _onceGone;
            if (once >= MinOnce && _onceSame < once * MinUnchanged) return false;
            return _contentSame >= MinVotes && _contentSame >= known * MinUnchanged;
        }
        float same = 0, all = 0;
        for (int c = 0; c < _cells; c++)
        {
            if (_changed[c] == 0) continue;
            same += _same[c];
            all += _same[c] + _changed[c];
        }
        // Everything that changed is now plain: a caret that went out, a line that was deleted. When
        // it is much, the program has only not drawn its content yet.
        if (all == 0)
        {
            int rows = 0;
            for (int y = 0; y < ViewHeight; y++)
                if (!SameRow(y)) rows++;
            return rows <= ViewHeight / 4;
        }
        return same >= MinVotes && same >= all * (_bars is null ? MinUnchangedAtFirst : MinUnchangedLater);
    }

    /// <summary>
    /// The distance at which the changes of brightness from row to row fit best, for content
    /// whose pixels do not repeat exactly. Changes rather than the brightness itself, because a
    /// background that stays in place is usually a slow gradient. Much stricter about what
    /// counts as clear, since this says less than a fingerprint, unless it names the very
    /// distance that most fingerprints spoke for.
    /// </summary>
    /// <param name="likely">That distance, or 0.</param>
    private int? ToneMovement(int likely)
    {
        int rows = ViewHeight;
        if (rows < 48) return null;
        Vector128<byte>[] now = Edges(_now.Tone), last = Edges(_last.Tone), mask = new Vector128<byte>[rows];
        // Cells that changed in the rows before this one.
        var before = new int[rows + 1];
        long atRest = 0;
        for (int y = 0; y < rows; y++)
        {
            var difference = Difference(now[y], last[y]);
            mask[y] = Vector128.GreaterThan(difference, Vector128.Create((byte)2));
            before[y + 1] = before[y] + BitOperations.PopCount(mask[y].ExtractMostSignificantBits());
            atRest += Sum(difference & mask[y]);
        }
        int changed = before[rows];
        if (changed < 64 || atRest < changed * 4L) return null;

        int reach = rows - Math.Max(24, rows / 5);
        var error = new float[reach * 2 + 1];
        int best = 0;
        for (int move = -reach; move <= reach; move++)
        {
            int from = Math.Max(0, -move), to = Math.Min(rows, rows - move);
            int count = before[to] - before[from];
            float mean = float.MaxValue;
            if (count >= changed / 5)
            {
                long sum = 0;
                for (int y = from; y < to; y++) sum += Sum(Difference(now[y], last[y + move]) & mask[y]);
                mean = sum / (float)count;
            }
            error[move + reach] = mean;
            if (mean < error[best + reach]) best = move;
        }
        float least = error[best + reach];
        bool agreed = best == likely;
        if (best == 0 || least > atRest / (float)changed * (agreed ? MaxAgreedError : MaxToneError)) return null;
        // No other distance may come close, apart from the ones right beside it.
        for (int move = -reach; move <= reach; move++)
            if (Math.Abs(move - best) > 2 && error[move + reach] < least * (agreed ? AgreedLead : ToneLead) + 1) return null;
        return best;
    }

    // Each row's tones minus those of the row above, moved to the middle of the range.
    private static Vector128<byte>[] Edges(Vector128<byte>[] tones)
    {
        var edges = new Vector128<byte>[tones.Length];
        var middle = Vector128.Create((byte)128);
        if (edges.Length > 0) edges[0] = middle;
        for (int y = 1; y < tones.Length; y++)
        {
            Vector128<byte> a = tones[y], b = tones[y - 1];
            var size = Vector128.Min(Difference(a, b), Vector128.Create((byte)127));
            edges[y] = Vector128.ConditionalSelect(Vector128.GreaterThanOrEqual(a, b), middle + size, middle - size);
        }
        return edges;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> Difference(Vector128<byte> a, Vector128<byte> b) => Vector128.Max(a, b) - Vector128.Min(a, b);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Sum(Vector128<byte> v)
    {
        var (low, high) = Vector128.Widen(v);
        return Vector128.Sum(low + high);
    }
}
