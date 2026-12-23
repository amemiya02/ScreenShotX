using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ScreenShotX.Core.Tests;

/// <summary>
/// Joining scrolled views (spec 01 §1.15). The content is a made-up page, so what the picture
/// must be is known to the pixel: the page from the first row to the last one seen, with the
/// bars that stay in place once at the start and once at the end.
/// </summary>
public class ScrollStitcherTests
{
    /// <summary>A long page of text-like lines, boxes and pictures, looked at through a window.</summary>
    private sealed class Page
    {
        public int Width { get; }
        public int Length { get; }
        public int View { get; }
        public int Header { get; init; }
        public int Footer { get; init; }
        public int SidePane { get; init; }
        public bool ScrollBar { get; set; }
        /// <summary>The page's background is fixed: a gradient that does not move with the content.</summary>
        public bool FixedBackground { get; init; }

        private readonly uint[] _pixels;
        private readonly uint[] _bars;

        public Page(Random random, int width, int length, int view, bool cards = false)
        {
            (Width, Length, View) = (width, length, view);
            _pixels = new uint[width * length];
            _bars = new uint[width * view];
            _pixels.AsSpan().Fill(0xFFFFFF);
            _bars.AsSpan().Fill(0xE8EEF4);
            if (cards) Cards(random);
            else Lines(random, _pixels, length);
            Lines(random, _bars, view);
        }

        private void Lines(Random random, uint[] pixels, int length)
        {
            for (int y = random.Next(4, 20); y < length; )
            {
                int kind = random.Next(12);
                int height = kind == 0 ? random.Next(20, 60) : 13;
                if (kind == 0) Box(pixels, length, random.Next(Width / 2), y, random.Next(20, Math.Max(21, Width / 2)), height, (uint)random.Next(0x1000000));
                else if (kind != 1) Text(random, pixels, length, 10, y, random.Next(Width / 4, Width - 10));
                y += height + random.Next(5, 16);
            }
        }

        // Boxes of the same size with the same frame and buttons, and a line of text of their own each.
        private void Cards(Random random)
        {
            const int step = 60;
            int buttons = random.Next();
            for (int y = 10; y + step < Length; y += step)
            {
                Box(_pixels, Length, 8, y, Width - 16, 1, 0xB0B0B0);
                Text(new Random(buttons), _pixels, Length, 20, y + 34, Width / 4);
                Text(random, _pixels, Length, 20, y + 10, Width - 30);
            }
        }

        private void Box(uint[] pixels, int length, int x, int y, int width, int height, uint colour)
        {
            for (int j = Math.Max(0, y); j < Math.Min(length, y + height); j++)
                pixels.AsSpan(j * Width + x, Math.Min(width, Width - x)).Fill(colour);
        }

        // Letters: eight pixels apart, each a random pattern of strokes.
        private void Text(Random random, uint[] pixels, int length, int x, int y, int to)
        {
            for (; x + 7 < to; x += 8)
            {
                if (random.Next(6) == 0) continue;
                for (int stroke = 0; stroke < 4; stroke++)
                {
                    bool upright = random.Next(2) == 0;
                    int sx = x + random.Next(5), sy = y + random.Next(9), size = random.Next(3, 7);
                    for (int k = 0; k < size; k++)
                    {
                        int px = upright ? sx : Math.Min(x + 6, sx + k), py = upright ? sy + k : sy;
                        if (py >= 0 && py < length && px < Width) pixels[py * Width + px] = 0x202020;
                    }
                }
            }
        }

        /// <summary>The page was changed: a picture that finished loading.</summary>
        public void Load(int from, int to)
        {
            var random = new Random(from);
            foreach (ref uint p in _pixels.AsSpan(from * Width, (to - from) * Width)) p = (uint)random.Next(0x1000000);
        }

        private ReadOnlySpan<uint> Content(int y) => _pixels.AsSpan(y * Width, Width);
        private ReadOnlySpan<uint> Bar(int y) => _bars.AsSpan(y * Width, Width);

        /// <summary>What the region shows when the page is scrolled to a row.</summary>
        public byte[] At(int scrolled)
        {
            var bytes = new byte[Width * View * 4];
            var view = MemoryMarshal.Cast<byte, uint>(bytes);
            int thumb = View * View / Length, top = scrolled * (View - thumb) / Math.Max(1, Length - View);
            for (int y = 0; y < View; y++)
            {
                var row = view.Slice(y * Width, Width);
                if (y < Header || y >= View - Footer) Bar(y).CopyTo(row);
                else
                {
                    if (scrolled + y < Length) Content(scrolled + y).CopyTo(row);
                    else row.Fill(0xFFFFFF);
                    Bar(y)[..SidePane].CopyTo(row);
                }
                if (FixedBackground)
                    for (int x = 0; x < Width; x++)
                        if (row[x] == 0xFFFFFF) row[x] = (uint)(0x80C0FF - (y * 60 / View << 8) - x * 40 / Width);
                if (ScrollBar) row[^10..].Fill(y >= top && y < top + thumb ? 0x909090u : 0xF0F0F0u);
            }
            return bytes;
        }

        /// <summary>The first row of the picture that is not as it must be, or null. Columns of a side pane and a scroll bar are left out.</summary>
        public string? Wrong(ScrollStitcher stitcher, int lastRow)
        {
            if (stitcher.Height != lastRow) return $"height {stitcher.Height} instead of {lastRow}";
            int to = Width - (ScrollBar ? 10 : 0);
            for (int y = 0; y < lastRow; y++)
            {
                bool footer = y >= lastRow - Footer;
                var expected = y < Header ? Bar(y) : footer ? Bar(View - (lastRow - y)) : Content(y);
                var row = MemoryMarshal.Cast<byte, uint>(stitcher.Row(y));
                for (int x = y < Header || footer ? 0 : SidePane; x < to; x++)
                    if (((row[x] ^ expected[x]) & 0xFFFFFF) != 0 && !(FixedBackground && expected[x] == 0xFFFFFF))
                        return $"pixel ({x}, {y}) is {row[x]:x8} instead of {expected[x]:x6}";
            }
            return null;
        }
    }

    private static (ScrollStitcher Stitcher, List<StitchResult> Results) Scroll(Page page, params int[] positions)
    {
        var stitcher = new ScrollStitcher(page.Width, page.View);
        return (stitcher, [.. positions.Select(p => stitcher.Add(page.At(p)))]);
    }

    [Fact]
    public void One_view_is_the_picture()
    {
        var page = new Page(new Random(1), 400, 3000, 300);
        var (stitcher, results) = Scroll(page, 0, 0, 0);
        Assert.Equal([StitchResult.Still, StitchResult.Still, StitchResult.Still], results);
        Assert.Null(page.Wrong(stitcher, 300));
    }

    [Fact]
    public void Views_scrolled_down_are_joined()
    {
        var page = new Page(new Random(2), 400, 3000, 300);
        var (stitcher, results) = Scroll(page, 0, 7, 100, 100, 260, 480);
        Assert.Equal([StitchResult.Still, StitchResult.Added, StitchResult.Added, StitchResult.Still, StitchResult.Added, StitchResult.Added], results);
        Assert.Null(page.Wrong(stitcher, 780));
        Assert.Equal(480, stitcher.Position);
        Assert.Equal(220, stitcher.LastMove);
    }

    [Fact]
    public void Scrolling_back_up_changes_nothing_and_going_on_continues()
    {
        var page = new Page(new Random(3), 400, 3000, 300);
        var (stitcher, results) = Scroll(page, 0, 150, 300, 200, 40, 180, 330, 450);
        Assert.Equal(StitchResult.Moved, results[3]);
        Assert.Equal(StitchResult.Moved, results[4]);
        Assert.Equal(StitchResult.Moved, results[5]);
        Assert.Equal(StitchResult.Added, results[6]);
        Assert.Null(page.Wrong(stitcher, 750));
    }

    [Fact]
    public void Scrolling_up_past_the_start_adds_nothing()
    {
        var page = new Page(new Random(4), 400, 3000, 300);
        var (stitcher, results) = Scroll(page, 500, 400, 250, 420, 600);
        Assert.Equal([StitchResult.Still, StitchResult.Moved, StitchResult.Moved, StitchResult.Moved, StitchResult.Added], results);
        Assert.Equal(100, stitcher.Position);
        Assert.Equal(400, stitcher.Height);
    }

    [Fact]
    public void A_jump_too_far_adds_nothing_until_the_end_is_in_view_again()
    {
        var page = new Page(new Random(5), 400, 3000, 300);
        var (stitcher, results) = Scroll(page, 0, 120, 900, 1200, 300, 500);
        Assert.Equal([StitchResult.Still, StitchResult.Added, StitchResult.Lost, StitchResult.Lost, StitchResult.Added, StitchResult.Added], results);
        Assert.Null(page.Wrong(stitcher, 800));
    }

    [Theory]
    [InlineData(40, 0)]
    [InlineData(0, 36)]
    [InlineData(48, 30)]
    public void Bars_that_stay_in_place_appear_once(int header, int footer)
    {
        var page = new Page(new Random(6), 500, 3000, 300) { Header = header, Footer = footer };
        var (stitcher, _) = Scroll(page, 0, 30, 31, 90, 240, 380, 560);
        Assert.Null(page.Wrong(stitcher, 860));
    }

    [Fact]
    public void A_side_pane_and_a_scroll_bar_do_not_get_in_the_way()
    {
        var page = new Page(new Random(7), 640, 4000, 400) { SidePane = 260, ScrollBar = true, Header = 50 };
        var (stitcher, results) = Scroll(page, 0, 60, 180, 420, 500, 1500, 560);
        Assert.Equal(StitchResult.Lost, results[5]);
        Assert.Null(page.Wrong(stitcher, 960));
    }

    [Fact]
    public void A_scroll_bar_that_fades_in_and_out_is_no_movement()
    {
        var page = new Page(new Random(7), 640, 4000, 400);
        var stitcher = new ScrollStitcher(page.Width, page.View);
        stitcher.Add(page.At(0));
        foreach (int position in new[] { 0, 0, 120, 120, 260, 260 })
        {
            page.ScrollBar = !page.ScrollBar;
            var result = stitcher.Add(page.At(position));
            Assert.Equal(position == stitcher.Position && stitcher.LastMove == 0 ? StitchResult.Still : StitchResult.Added, result);
        }
        page.ScrollBar = true;
        Assert.Null(page.Wrong(stitcher, 660));
    }

    [Fact]
    public void Rows_a_program_paints_late_are_taken_from_a_later_view()
    {
        var page = new Page(new Random(8), 400, 3000, 300);
        var stitcher = new ScrollStitcher(400, 300);
        stitcher.Add(page.At(0));
        foreach (int p in new[] { 60, 120, 180, 240 })
        {
            var view = page.At(p);
            // The lowest forty rows are still blank.
            MemoryMarshal.Cast<byte, uint>(view.AsSpan((300 - 40) * 400 * 4)).Fill(0xFFFFFF);
            Assert.Equal(StitchResult.Added, stitcher.Add(view));
        }
        Assert.Equal(StitchResult.Still, stitcher.Add(page.At(240)));
        Assert.Null(page.Wrong(stitcher, 540));
    }

    [Fact]
    public void A_floating_button_is_not_repeated_at_the_joints()
    {
        var page = new Page(new Random(9), 480, 3000, 300);
        var stitcher = new ScrollStitcher(480, 300);
        for (int p = 0; p <= 600; p += 50)
        {
            var view = page.At(p);
            for (int y = 250; y < 280; y++) MemoryMarshal.Cast<byte, uint>(view.AsSpan((y * 480 + 430) * 4, 30 * 4)).Fill(0x2266EE);
            stitcher.Add(view);
        }
        var image = MemoryMarshal.Cast<byte, uint>(stitcher.ToImage()).ToArray();
        // Once, where it was in the last view.
        var rows = Enumerable.Range(0, stitcher.Height).Where(y => image[y * 480 + 440] == 0xFF2266EE).ToArray();
        Assert.Equal(Enumerable.Range(850, 30), rows);
    }

    [Fact]
    public void Content_that_changes_in_place_is_not_taken_for_scrolling()
    {
        var page = new Page(new Random(10), 480, 3000, 300);
        var stitcher = new ScrollStitcher(480, 300);
        stitcher.Add(page.At(0));
        stitcher.Add(page.At(100));
        var view = page.At(100);
        // A picture finishes loading in the lower half.
        var noise = new Random(11);
        for (int y = 200; y < 280; y++)
        for (int x = 40; x < 440; x++) MemoryMarshal.Cast<byte, uint>(view.AsSpan())[y * 480 + x] = (uint)noise.Next(0x1000000);
        Assert.Equal(StitchResult.Still, stitcher.Add(view));
        Assert.Equal(400, stitcher.Height);
        Assert.True(stitcher.Row(350).SequenceEqual(view.AsSpan(250 * 480 * 4, 480 * 4)));
    }

    [Fact]
    public void Content_that_changed_beyond_recognition_is_picked_up_again_further_up()
    {
        var page = new Page(new Random(20), 480, 3000, 300);
        var stitcher = new ScrollStitcher(480, 300);
        foreach (int p in new[] { 0, 60, 130, 220 }) stitcher.Add(page.At(p));
        // Nearly all of what is in view now looks different; there is nothing to go by.
        page.Load(265, 700);
        Assert.Equal(StitchResult.Lost, stitcher.Add(page.At(260)));
        // Back up to what has not changed, then down again through what has.
        Assert.Equal(StitchResult.Moved, stitcher.Add(page.At(0)));
        for (int p = 30; p <= 600; p += 45) Assert.NotEqual(StitchResult.Lost, stitcher.Add(page.At(p)));
        Assert.Null(page.Wrong(stitcher, 870));
    }

    [Fact]
    public void Content_over_a_wallpaper_that_stays_is_joined_after_steps_of_any_size() => Property.ForAll("wallpaper", random => random.Next(), seed =>
    {
        var random = new Random(seed);
        // Little text on a detailed wallpaper: most of what is in view does not move at all.
        int width = random.Next(500, 900), view = random.Next(320, 640);
        var wallpaper = new uint[width * view];
        for (int y = 0; y < view; y++)
        for (int x = 0; x < width; x++)
            wallpaper[y * width + x] = (uint)(0x203040 + (int)(20 * Math.Sin(x / 90.0) + 20 * Math.Cos(y / 70.0)) * 0x010101 + (x * y / 97 % 3));
        int footer = random.Next(2) == 0 ? 0 : 50;
        var bubbles = new List<(int Y, int Height, int X, int Width, int Seed)>();
        for (int y = 12; y < 6000; )
        {
            int height = random.Next(30, 90), wide = random.Next(width / 4, width * 2 / 3);
            bubbles.Add((y, height, random.Next(2) == 0 ? 20 : width - wide - 20, wide, random.Next()));
            y += height + random.Next(8, 20);
        }
        byte[] At(int scrolled)
        {
            var bytes = new byte[width * view * 4];
            var pixels = MemoryMarshal.Cast<byte, uint>(bytes);
            wallpaper.CopyTo(pixels);
            foreach (var b in bubbles)
                for (int y = Math.Max(0, b.Y - scrolled); y < Math.Min(view - footer, b.Y + b.Height - scrolled); y++)
                {
                    int line = y + scrolled - b.Y;
                    var row = pixels.Slice(y * width + b.X, b.Width);
                    row.Fill(0x2B5278);
                    if (line % 20 is < 6 or > 16) continue;
                    var text = new Random(b.Seed + line);
                    for (int x = 10; x < b.Width - 10; x += 1 + text.Next(5)) row[x] = 0xE0E8F0;
                }
            for (int y = view - footer; y < view; y++) pixels.Slice(y * width, width).Fill((uint)(y == view - footer ? 0x30404F : 0x17212B));
            return bytes;
        }

        var stitcher = new ScrollStitcher(width, view);
        stitcher.Add(At(0));
        int position = 0;
        for (int i = 0; i < 12; i++)
        {
            position += random.Next(20, (view - footer) / 2);
            var result = stitcher.Add(At(position));
            // Giving up is allowed when little is left to go by, a wrong place never.
            if (result == StitchResult.Lost) position = stitcher.Position;
            else Assert.Equal(StitchResult.Added, result);
            Assert.Equal(position, stitcher.Position);
        }
        // Far away: nothing in common but the wallpaper.
        Assert.Equal(StitchResult.Lost, stitcher.Add(At(position + view * 3)));
    }, trials: 16);

    [Fact]
    public void The_strip_shown_past_the_end_of_the_content_is_taken_off() => Property.ForAll("overscroll", random => random.Next(), seed =>
    {
        var random = new Random(seed);
        var page = new Page(random, 480, 900, 300) { Footer = random.Next(2) * 30, ScrollBar = random.Next(2) == 0 };
        int end = 900 - 300 + page.Footer, past = random.Next(1, 60);
        var (stitcher, _) = Scroll(page, 0, 120, 240, 380, 500, end, end + past);
        Assert.Equal(300 + end + past, stitcher.Height);
        foreach (int back in new[] { past / 2, 0 }) stitcher.Add(page.At(end + back));
        stitcher.TrimOverscroll();
        Assert.Null(page.Wrong(stitcher, 300 + end));
    }, trials: 20);

    [Fact]
    public void A_pane_that_was_scrolled_before_does_not_hold_back_the_one_beside_it()
    {
        Page left = new(new Random(51), 240, 3000, 400), right = new(new Random(52), 560, 3000, 400);
        byte[] At(int a, int b)
        {
            var bytes = new byte[800 * 400 * 4];
            byte[] l = left.At(a), r = right.At(b);
            for (int y = 0; y < 400; y++)
            {
                l.AsSpan(y * 240 * 4, 240 * 4).CopyTo(bytes.AsSpan(y * 800 * 4));
                r.AsSpan(y * 560 * 4, 560 * 4).CopyTo(bytes.AsSpan((y * 800 + 240) * 4));
            }
            return bytes;
        }
        var stitcher = new ScrollStitcher(800, 400);
        stitcher.Add(At(0, 0));
        Assert.Equal(StitchResult.Added, stitcher.Add(At(90, 0)));
        foreach (int b in new[] { 100, 210, 330 })
        {
            Assert.Equal(StitchResult.Added, stitcher.Add(At(90, b)));
            Assert.Equal(90 + b, stitcher.Position);
        }
    }

    [Fact]
    public void Scrolling_up_before_the_end_costs_no_content()
    {
        var page = new Page(new Random(41), 480, 3000, 300);
        var (stitcher, _) = Scroll(page, 0, 120, 240, 380, 500, 460, 420);
        stitcher.TrimOverscroll();
        Assert.Null(page.Wrong(stitcher, 800));
    }

    [Fact]
    public void A_picture_that_loads_beside_known_content_is_taken_over()
    {
        var page = new Page(new Random(21), 480, 3000, 300) { Header = 40 };
        var stitcher = new ScrollStitcher(480, 300);
        foreach (int p in new[] { 0, 60, 130 }) stitcher.Add(page.At(p));
        page.Load(290, 380);
        Assert.Equal(StitchResult.Still, stitcher.Add(page.At(130)));
        foreach (int p in new[] { 170, 230, 300 }) Assert.Equal(StitchResult.Added, stitcher.Add(page.At(p)));
        Assert.Null(page.Wrong(stitcher, 600));
    }

    [Fact]
    public void Content_over_a_fixed_background_is_joined_by_its_brightness()
    {
        var page = new Page(new Random(12), 640, 3000, 400) { FixedBackground = true };
        var (stitcher, results) = Scroll(page, 0, 90, 200, 330, 500);
        Assert.All(results.Skip(1), r => Assert.Equal(StitchResult.Added, r));
        Assert.Null(page.Wrong(stitcher, 900));
    }

    /// <summary>A chat: bubbles with text of their own over a patterned wallpaper that does not move.</summary>
    private static byte[] Chat(int seed, int width, int view, int scrolled)
    {
        var bytes = new byte[width * view * 4];
        var pixels = MemoryMarshal.Cast<byte, uint>(bytes);
        var random = new Random(1);
        for (int i = 0; i < pixels.Length; i++) pixels[i] = random.Next(8) == 0 ? 0xD5E5D0u : 0xE5F0E0u;
        for (int top = 0, n = 0; top < scrolled + view; n++)
        {
            var message = new Random(seed + n);
            if (top + 120 < scrolled)
            {
                // Out of view: only its place in the chat matters.
                top += message.Next(1, 5) * 20 + 14 + new Random(-seed - n).Next(6, 20);
                continue;
            }
            int height = message.Next(1, 5) * 20 + 14, length = message.Next(width / 3, width * 3 / 4), left = message.Next(2) == 0 ? 12 : width - 12 - length;
            for (int y = 0; y < height; y++)
            {
                bool line = y >= 8 && y < height - 8 && (y - 8) % 20 < 12;
                for (int x = 0; x < length; x++)
                {
                    uint p = line && x is > 8 && x < length - 8 && message.Next(4) == 0 ? 0x202020u : 0xFFFFFFu;
                    int row = top + y - scrolled;
                    if (row >= 0 && row < view) pixels[row * width + left + x] = p;
                }
            }
            top += height + new Random(-seed - n).Next(6, 20);
        }
        return bytes;
    }

    [Fact]
    public void A_chat_over_a_wallpaper_that_stays_in_place_is_joined()
    {
        for (int seed = 0; seed < 300; seed += 100)
        {
            var stitcher = new ScrollStitcher(520, 400);
            stitcher.Add(Chat(seed, 520, 400, 0));
            foreach (int p in new[] { 30, 100, 220, 380, 500 }) Assert.Equal(StitchResult.Added, stitcher.Add(Chat(seed, 520, 400, p)));
            Assert.Equal(900, stitcher.Height);
            // The wallpaper is where it was, but the messages are others: this must not pass for standing still.
            Assert.Equal(StitchResult.Lost, stitcher.Add(Chat(seed, 520, 400, 1300)));
            Assert.Equal(StitchResult.Added, stitcher.Add(Chat(seed, 520, 400, 650)));
            Assert.Equal(1050, stitcher.Height);
        }
    }

    [Fact]
    public void Cards_that_look_alike_are_told_apart_by_what_is_in_them()
    {
        var page = new Page(new Random(13), 480, 3000, 300, cards: true);
        // Three hundred is five cards on: the frames and buttons fall into place, the texts do not.
        var (stitcher, results) = Scroll(page, 0, 60, 360, 120, 300);
        Assert.Equal([StitchResult.Still, StitchResult.Added, StitchResult.Lost, StitchResult.Added, StitchResult.Added], results);
        Assert.Null(page.Wrong(stitcher, 600));
    }

    [Theory]
    [InlineData(0xFFFFFF)]
    [InlineData(0x000000)]
    public void A_view_that_is_not_painted_yet_does_not_wipe_the_picture(int colour)
    {
        var page = new Page(new Random(31), 480, 3000, 300);
        var blank = new byte[480 * 300 * 4];
        MemoryMarshal.Cast<byte, uint>(blank.AsSpan()).Fill((uint)colour);
        // Right after the first view, and again in the middle.
        var stitcher = new ScrollStitcher(480, 300);
        stitcher.Add(page.At(0));
        Assert.Equal(StitchResult.Lost, stitcher.Add(blank));
        Assert.Null(page.Wrong(stitcher, 300));
        foreach (int p in new[] { 80, 190, 320 }) Assert.Equal(StitchResult.Added, stitcher.Add(page.At(p)));
        Assert.Equal(StitchResult.Lost, stitcher.Add(blank));
        Assert.Null(page.Wrong(stitcher, 620));
        Assert.Equal(StitchResult.Added, stitcher.Add(page.At(400)));
        Assert.Null(page.Wrong(stitcher, 700));
    }

    /// <summary>A page of entries that all have the same text except in a few columns of characters.</summary>
    private static uint[] Alike(int width, int length, int entry, Func<int, string[]> lines)
    {
        var pixels = new uint[width * length];
        pixels.AsSpan().Fill(0xFFFFFF);
        for (int n = 0, top = 6; top + entry < length; n++, top += entry)
        {
            var texts = lines(n);
            for (int l = 0; l < texts.Length; l++)
            for (int i = 0; i < texts[l].Length && 8 + i * 8 + 8 < width; i++)
            {
                if (texts[l][i] == ' ') continue;
                // The same character always looks the same.
                var glyph = new Random(texts[l][i] * 31 + 5);
                for (int y = 0; y < 11; y++)
                {
                    int strokes = glyph.Next(1, 128);
                    for (int x = 0; x < 7; x++)
                        if ((strokes >> x & 1) != 0) pixels[(top + l * 18 + y) * width + 8 + i * 8 + x] = 0x202020;
                }
            }
        }
        return pixels;
    }

    private static byte[] Look(uint[] page, int width, int view, int scrolled) =>
        MemoryMarshal.AsBytes(page.AsSpan(scrolled * width, view * width)).ToArray();

    [Theory]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(7)]
    [InlineData(10)]
    [InlineData(15)]
    [InlineData(30)]
    [InlineData(60)]
    public void Lines_of_a_log_are_told_apart_by_their_time_alone(int seconds)
    {
        const int width = 640, view = 420;
        var start = new DateTime(2026, 12, 22, 10, 0, 0);
        var log = Alike(width, 4000, 18, n => [$"{start.AddSeconds(n * (long)seconds):yyyy-MM-dd HH:mm:ss} INFO  request handled: GET /api/health 200 OK"]);
        foreach (int step in new[] { 18, 54, 60, 100, 150, 200 })
        {
            var stitcher = new ScrollStitcher(width, view);
            stitcher.Add(Look(log, width, view, 0));
            for (int at = step; at <= step * 5; at += step)
            {
                Assert.Equal(StitchResult.Added, stitcher.Add(Look(log, width, view, at)));
                Assert.Equal(at, stitcher.Position);
            }
        }
    }

    [Fact]
    public void A_photo_that_loads_while_the_page_is_scrolled_does_not_stop_it()
    {
        const int width = 640, view = 600;
        var random = new Random(3);
        var page = Alike(width, 3000, 18, _ => [new string([.. Enumerable.Range(0, random.Next(20, 60)).Select(_ => (char)random.Next('a', 'z' + 1))])]);
        var loading = (uint[])page.Clone();
        for (int y = 640; y < 860; y++)
        for (int x = 40; x < 600; x++)
        {
            loading[y * width + x] = 0xE4E4E4;
            page[y * width + x] = (uint)(0x406080 + (y / 4 + random.Next(8)) * 0x010101);
        }
        var stitcher = new ScrollStitcher(width, view);
        stitcher.Add(Look(loading, width, view, 0));
        Assert.Equal(StitchResult.Added, stitcher.Add(Look(loading, width, view, 200)));
        // A hundred and sixty rows of its place were in view when it came.
        foreach (int at in new[] { 330, 500, 700 }) Assert.Equal(StitchResult.Added, stitcher.Add(Look(page, width, view, at)));
        Assert.Equal(1300, stitcher.Height);
        for (int y = 0; y < 1300; y++) Assert.True(stitcher.Row(y).SequenceEqual(MemoryMarshal.AsBytes(page.AsSpan(y * width, width))), $"row {y}");
    }

    [Theory]
    [InlineData(1, 10)]
    [InlineData(2, 10)]
    [InlineData(2, 20)]
    [InlineData(3, 10)]
    [InlineData(4, 16)]
    public void The_highlight_under_the_pointer_does_not_shift_a_list(int common, int own)
    {
        const int width = 640, view = 600;
        int entry = common * 18 + 36;
        var list = Alike(width, 5000, entry, n =>
        {
            var random = new Random(n + 17);
            return [new string([.. Enumerable.Range(0, own).Select(_ => (char)random.Next('a', 'z' + 1))]), .. Enumerable.Range(0, common).Select(l => new string((char)('A' + l), 30) + " Reply Share Save")];
        });
        foreach (int step in new[] { 100, 120 })
        {
            var stitcher = new ScrollStitcher(width, view);
            stitcher.Add(Highlighted(0));
            for (int at = step; at < 2400; at += step)
            {
                Assert.Equal(StitchResult.Added, stitcher.Add(Highlighted(at)));
                Assert.Equal(at, stitcher.Position);
            }
            // The highlight comes out where it was, and every letter in its place.
            for (int y = 0; y < stitcher.Height; y++)
            {
                var row = MemoryMarshal.Cast<byte, uint>(stitcher.Row(y));
                for (int x = 0; x < width; x++) Assert.True((row[x] & 0xFF) < 0x80 == (list[y * width + x] & 0xFF) < 0x80, $"({x}, {y})");
            }
        }

        // The entry under a pointer that rests in the middle has another ground, and its letters are blended with it.
        byte[] Highlighted(int at)
        {
            var pixels = Look(list, width, view, at);
            int top = 6 + (at + view / 2 - 6) / entry * entry - at;
            for (int y = Math.Max(0, top); y < Math.Min(view, top + entry); y++)
            for (int x = 0; x < width; x++)
            {
                var pixel = pixels.AsSpan((y * width + x) * 4, 4);
                (pixel[1], pixel[2]) = ((byte)(pixel[1] * 235 / 255), (byte)(pixel[2] * 220 / 255));
            }
            return pixels;
        }
    }

    [Fact]
    public void A_highlight_that_fades_over_from_one_entry_to_the_next_does_not_move_a_list()
    {
        const int width = 640, view = 600, entry = 90;
        const uint tint = 0xDCEBFF, edge = 0xFEFEFE;
        var list = Alike(width, 6000, entry, n =>
        {
            var random = new Random(n + 3);
            return [new string([.. Enumerable.Range(0, 9).Select(_ => (char)random.Next('a', 'z' + 1))]), "In stock, free delivery to your door", "Rated by customers who bought it"];
        });
        // Smoothed letters: some of their edges are so faint that they are lost in a tinted ground.
        for (int i = 1; i < list.Length; i++) if (i % width % 11 == 0 && list[i] == 0xFFFFFF && list[i - 1] == 0x202020) list[i] = edge;
        var stitcher = new ScrollStitcher(width, view);
        stitcher.Add(Look(list, width, view, 0));
        int under = -1;
        for (int at = 0; at < 4000; at += 100)
        {
            int next = (at + view / 2 - 6) / entry;
            foreach (int part in new[] { 0, 4, 8, 12, 16 })
            {
                var pixels = Look(list, width, view, at);
                if (next != under) Tint(under, 16 - part);
                Tint(next, next != under ? part : 16);
                stitcher.Add(pixels);
                Assert.Equal(at, stitcher.Position);

                void Tint(int which, int strength)
                {
                    var colours = MemoryMarshal.Cast<byte, uint>(pixels.AsSpan());
                    uint ground = 0;
                    for (int shift = 0; shift < 24; shift += 8) ground |= (uint)(255 - (255 - (int)(tint >> shift & 0xFF)) * strength / 16) << shift;
                    for (int y = Math.Max(0, 6 + which * entry - at); y < Math.Min(view, 6 + (which + 1) * entry - at); y++)
                    {
                        var row = colours.Slice(y * width, width);
                        if (strength > 4) row.Replace(edge, ground);
                        row.Replace(0xFFFFFFu, ground);
                    }
                }
            }
            under = next;
        }
        Assert.Equal(3900 + view, stitcher.Height);
    }

    [Fact]
    public void Rows_that_differ_only_in_the_colour_of_small_marks_are_not_joined_wrongly()
    {
        const int width = 400, view = 360, entry = 30;
        uint[] colours = [0x30A030, 0xD03030, 0xE0A000, 0x3060D0];
        int right = 0;
        for (int seed = 0; seed < 6; seed++)
        {
            var random = new Random(seed);
            var page = Alike(width, 3000, entry, _ => ["              service is running"]);
            for (int top = 6; top + entry < 3000; top += entry)
            for (int mark = 0; mark < 6; mark++)
            {
                uint colour = colours[random.Next(colours.Length)];
                for (int y = 0; y < 12; y++) page.AsSpan((top + y) * width + 8 + mark * 17, 12).Fill(colour);
            }
            var stitcher = new ScrollStitcher(width, view);
            stitcher.Add(Look(page, width, view, 0));
            int at = 0;
            for (int next = 56; next < 1100; next += 56)
            {
                // It may ask to scroll back, but never put a row in a wrong place.
                if (stitcher.Add(Look(page, width, view, next)) == StitchResult.Lost) stitcher.Add(Look(page, width, view, next = at + 20));
                at = stitcher.Position;
                Assert.Equal(next, at);
                right++;
            }
        }
        Assert.True(right > 60, $"{right}");
    }

    [Theory]
    [InlineData(200, 0x0D1117, 0x161B22)]
    [InlineData(260, 0x0D1117, 0x161B22)]
    [InlineData(260, 0x1E1E1E, 0x2D2D2D)]
    [InlineData(340, 0x0D1117, 0x161B22)]
    [InlineData(500, 0x0D1117, 0x161B22)]
    [InlineData(260, 0xFFFFFF, 0xA0C8FF)]
    public void Tall_posts_that_light_up_under_the_pointer_are_joined(int post, uint ground, uint highlight)
    {
        const int width = 640, view = 400;
        uint ink = ground < 0x800000 ? 0xC0C8D0u : 0x202020u;
        var random = new Random(post);
        var page = Alike(width, 4000, 40, _ => [new string([.. Enumerable.Range(0, random.Next(8, 30)).Select(_ => (char)random.Next('a', 'z' + 1))])]);
        page.AsSpan().Replace(0x202020u, ink);
        page.AsSpan().Replace(0xFFFFFFu, ground);
        var stitcher = new ScrollStitcher(width, view);
        for (int at = 0; at <= 2400; at += 100)
        {
            var pixels = Look(page, width, view, at);
            // The post under a pointer that rests in the middle.
            int top = (at + view / 2) / post * post - at, end = Math.Min(view, top + post);
            top = Math.Max(0, top);
            MemoryMarshal.Cast<byte, uint>(pixels.AsSpan()).Slice(top * width, (end - top) * width).Replace(ground, highlight);
            stitcher.Add(pixels);
            Assert.Equal(at, stitcher.Position);
        }
        Assert.Equal(2400 + view, stitcher.Height);
    }

    [Fact]
    public void A_capture_that_starts_on_a_darkened_page_goes_on_when_it_is_bright_again()
    {
        var page = new Page(new Random(29), 640, 3000, 480);
        var dark = page.At(0);
        for (int i = 0; i < dark.Length; i++) if (i % 4 != 3) dark[i] /= 2;
        var stitcher = new ScrollStitcher(640, 480);
        stitcher.Add(dark);
        stitcher.Add(page.At(0));
        foreach (int at in new[] { 90, 210, 330 }) Assert.Equal(StitchResult.Added, stitcher.Add(page.At(at)));
        Assert.Null(page.Wrong(stitcher, 810));
    }

    // Fewer than sixteen cells across in the narrow ones.
    [Theory]
    [InlineData(80)]
    [InlineData(150)]
    [InlineData(220)]
    [InlineData(640)]
    public void A_page_that_darkens_stays_out_of_the_picture_however_narrow_the_region(int width)
    {
        var page = new Page(new Random(23), width, 3000, 480);
        var stitcher = new ScrollStitcher(width, 480);
        foreach (int at in new[] { 0, 90, 210 }) stitcher.Add(page.At(at));
        Assert.Equal(690, stitcher.Height);
        var dark = page.At(300);
        for (int i = 0; i < dark.Length; i++) if (i % 4 != 3) dark[i] /= 2;
        Assert.Equal(StitchResult.Lost, stitcher.Add(dark));
        Assert.Null(page.Wrong(stitcher, 690));
        Assert.Equal(StitchResult.Added, stitcher.Add(page.At(300)));
    }

    [Fact]
    public void A_page_that_darkens_behind_a_message_stays_out_of_the_picture()
    {
        var page = new Page(new Random(23), 640, 3000, 480);
        var stitcher = new ScrollStitcher(640, 480);
        foreach (int at in new[] { 0, 90, 210 }) stitcher.Add(page.At(at));
        var dark = page.At(210);
        for (int i = 0; i < dark.Length; i++) if (i % 4 != 3) dark[i] /= 2;
        // It stays for a while, and the message itself comes a moment later.
        for (int look = 0; look < 5; look++)
        {
            if (look == 2)
                for (int y = 160; y < 330; y++) dark.AsSpan((y * 640 + 150) * 4, 340 * 4).Fill((byte)(y % 24 < 8 ? 90 : 250));
            Assert.Equal(StitchResult.Lost, stitcher.Add(dark));
        }
        Assert.Null(page.Wrong(stitcher, 690));
        Assert.Equal(StitchResult.Still, stitcher.Add(page.At(210)));
        Assert.Equal(StitchResult.Added, stitcher.Add(page.At(300)));
        Assert.Null(page.Wrong(stitcher, 780));
    }

    [Fact]
    public void A_gallery_whose_photos_are_still_missing_is_not_taken_for_the_part_before()
    {
        const int width = 640, view = 600, entry = 220;
        var random = new Random(5);
        var page = Alike(width, 6000, entry, _ => ["Photo by the same person"]);
        var missing = (uint[])page.Clone();
        for (int y = 0; y < 6000; y++)
        {
            if ((y - 6 + entry) % entry is < 20 or >= 200) continue;
            for (int x = 20; x < 600; x++) (page[y * width + x], missing[y * width + x]) = ((uint)random.Next(0x1000000), 0xE4E4E4);
        }
        foreach (int away in new[] { 700, 1100, 1791, 3000 })
        {
            var stitcher = new ScrollStitcher(width, view);
            stitcher.Add(Look(page, width, view, 0));
            Assert.Equal(StitchResult.Added, stitcher.Add(Look(page, width, view, 130)));
            Assert.Equal(StitchResult.Lost, stitcher.Add(Look(missing, width, view, 130 + away)));
            Assert.Equal((130, 730), (stitcher.Position, stitcher.Height));
            Assert.Equal(StitchResult.Added, stitcher.Add(Look(page, width, view, 260)));
        }
    }

    [Fact]
    public void Entries_of_a_list_that_share_most_of_their_text_are_told_apart() =>
        Property.ForAll("alike entries", r => (Seed: r.Next(), Own: r.Next(10, 41), Common: r.Next(1, 5), View: r.Next(500, 800)), c =>
        {
            const int width = 640;
            int entry = (c.Common + 1) * 18 + 12;
            var list = Alike(width, 9000, entry, n =>
            {
                var random = new Random(c.Seed + n);
                var own = new string([.. Enumerable.Range(0, c.Own).Select(_ => (char)random.Next('a', 'z' + 1))]);
                return [own + new string('=', 40 - c.Own), .. Enumerable.Range(0, c.Common).Select(l => new string((char)('A' + l), 40) + " Reply Share Save")];
            });
            var random = new Random(c.Seed);
            var stitcher = new ScrollStitcher(width, c.View);
            stitcher.Add(Look(list, width, c.View, 0));
            int at = 0;
            for (int i = 0; i < 5; i++)
            {
                at += random.Next(20, c.View * 55 / 100);
                Assert.Equal(StitchResult.Added, stitcher.Add(Look(list, width, c.View, at)));
                Assert.Equal(at, stitcher.Position);
                // By whole entries out of sight: everything they share falls into place.
                int away = at + (c.View / entry + random.Next(1, 4)) * entry;
                Assert.Equal(StitchResult.Lost, stitcher.Add(Look(list, width, c.View, away)));
            }
        }, trials: 40);

    [Fact]
    public void The_first_movement_may_be_nearly_the_whole_view_above_a_footer()
    {
        for (int seed = 0; seed < 20; seed++)
        {
            var page = new Page(new Random(seed), 480, 3000, 400) { Header = 30, Footer = 50 };
            var (stitcher, results) = Scroll(page, 0, 230, 460);
            Assert.All(results.Skip(1), r => Assert.Equal(StitchResult.Added, r));
            Assert.Null(page.Wrong(stitcher, 860));
        }
    }

    [Theory]
    [InlineData("margin", true)]
    [InlineData("dark band", false)]
    [InlineData("stripes", false)]
    [InlineData("mark at the right", false)]
    public void Only_a_strip_of_the_background_is_taken_off_the_end(string end, bool taken)
    {
        const int width = 480, view = 400, length = 1600, strip = 90;
        var random = new Random(7);
        var page = Alike(width, length, 18, _ => [new string([.. Enumerable.Range(0, 50).Select(_ => (char)random.Next('a', 'z' + 1))])]);
        for (int y = length - strip; y < length; y++)
        {
            var row = page.AsSpan(y * width, width);
            row.Fill(end switch { "dark band" => 0x202830u, "stripes" => y / 10 % 2 == 0 ? 0xE0E0FFu : 0xFFFFFFu, _ => 0xFFFFFFu });
            if (end == "mark at the right" && y == length - 40) row[^6..].Fill(0x3060C0);
        }
        var stitcher = new ScrollStitcher(width, view);
        for (int at = 0; at <= length - view; at += 150) stitcher.Add(Look(page, width, view, at));
        stitcher.Add(Look(page, width, view, length - view));
        Assert.Equal(length, stitcher.Height);
        // Scrolled back by hand to where the strip is just out of sight.
        stitcher.Add(Look(page, width, view, length - view - strip));
        stitcher.TrimOverscroll();
        Assert.Equal(taken ? length - strip : length, stitcher.Height);
    }

    [Fact]
    public void The_picture_stops_at_its_largest_size()
    {
        var page = new Page(new Random(14), 400, 3000, 300);
        var stitcher = new ScrollStitcher(400, 300, maxRows: 700);
        // Scrolled on past the end: it is still the size that is in the way, not a view that does not fit.
        var results = new[] { 0, 200, 390, 500, 600, 1100, 1900 }.Select(p => stitcher.Add(page.At(p))).ToArray();
        Assert.Equal([StitchResult.Still, StitchResult.Added, StitchResult.Added, StitchResult.Full, StitchResult.Full, StitchResult.Full, StitchResult.Full], results);
        Assert.Null(page.Wrong(stitcher, 700));
        Assert.Equal(1000, new ScrollStitcher(1000, 1000, maxRows: 10).ViewHeight);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 300)]
    [InlineData(300, 1)]
    [InlineData(7, 5)]
    [InlineData(33, 47)]
    public void Tiny_regions_do_no_harm(int width, int height)
    {
        var random = new Random(15);
        var stitcher = new ScrollStitcher(width, height);
        for (int i = 0; i < 20; i++)
        {
            var view = new byte[width * height * 4];
            random.NextBytes(view);
            stitcher.Add(view);
        }
        Assert.Equal(width * stitcher.Height * 4, stitcher.ToImage().Length);
        Assert.Throws<ArgumentException>(() => stitcher.Add(new byte[width * height * 4 - 1]));
    }

    [Fact]
    public void The_alpha_of_a_view_does_not_matter_and_the_picture_is_opaque()
    {
        var page = new Page(new Random(16), 400, 3000, 300);
        var stitcher = new ScrollStitcher(400, 300);
        stitcher.Add(page.At(0));
        var random = new Random(17);
        var view = page.At(80);
        for (int i = 3; i < view.Length; i += 4) view[i] = (byte)random.Next(256);
        Assert.Equal(StitchResult.Added, stitcher.Add(view));
        Assert.Null(page.Wrong(stitcher, 380));
    }

    [Fact]
    public void The_preview_shows_the_end_of_the_picture()
    {
        var page = new Page(new Random(18), 400, 3000, 300);
        var (stitcher, _) = Scroll(page, 0, 200, 400);
        var target = new uint[100 * 120];
        Assert.Equal(120, stitcher.DrawEnd(target, 100, 120));
        Assert.All(target, p => Assert.Equal(0xFFu, p >> 24));
        // A picture shorter than the preview fills only a part of it, a narrow one is not enlarged.
        var small = new ScrollStitcher(50, 20);
        small.Add(new byte[50 * 20 * 4]);
        Array.Clear(target);
        Assert.Equal(20, small.DrawEnd(target, 100, 120));
        Assert.Equal(0u, target[60]);
        Assert.Equal(0xFF000000u, target[49]);
        Assert.Equal(0, small.DrawEnd(target, 0, 10));
        Assert.Equal(0, small.DrawEnd(new uint[5], 100, 120));
    }

    [Theory]
    [InlineData(400, 100, 120)]
    [InlineData(1500, 192, 224)]
    [InlineData(3001, 288, 336)]
    [InlineData(150, 192, 224)]
    public void Each_pixel_of_the_preview_is_the_mean_of_the_part_it_stands_for(int width, int targetWidth, int targetHeight)
    {
        var view = new byte[width * 300 * 4];
        new Random(width).NextBytes(view);
        var stitcher = new ScrollStitcher(width, 300);
        stitcher.Add(view);
        var target = new uint[targetWidth * targetHeight];
        int rows = stitcher.DrawEnd(target, targetWidth, targetHeight);

        double step = Math.Max(1, width / (double)targetWidth), first = Math.Max(0, 300 - rows * step);
        int samples = Math.Clamp((int)Math.Ceiling(step / 2), 1, 4);
        var expected = new uint[target.Length];
        for (int y = 0; y < rows; y++)
        for (int x = 0; x < Math.Min(targetWidth, width); x++)
        {
            var sum = new uint[3];
            for (int j = 0; j < samples; j++)
            for (int i = 0; i < samples; i++)
            {
                int sy = Math.Min(299, (int)(first + (y + (j + 0.5) / samples) * step)), sx = Math.Min(width - 1, (int)((x + (i + 0.5) / samples) * step));
                for (int c = 0; c < 3; c++) sum[c] += view[(sy * width + sx) * 4 + c];
            }
            uint n = (uint)(samples * samples);
            expected[y * targetWidth + x] = 0xFF000000 | sum[2] / n << 16 | sum[1] / n << 8 | sum[0] / n;
        }
        Assert.Equal(expected, target);
    }

    [Fact]
    public void A_view_that_does_not_fit_is_refused_again_and_fits_again_after_scrolling_back()
    {
        var page = new Page(new Random(21), 400, 6000, 300);
        var (stitcher, results) = Scroll(page, 0, 100, 2000, 2000, 2000, 150, 2000, 250);
        Assert.Equal([StitchResult.Still, StitchResult.Added, StitchResult.Lost, StitchResult.Lost, StitchResult.Lost, StitchResult.Added, StitchResult.Lost, StitchResult.Added], results);
        Assert.Null(page.Wrong(stitcher, 550));
    }

    /// <summary>One made-up session: a page with some of the things pages have, and where it is scrolled to, look by look.</summary>
    private sealed record Session(int Seed, int Width, int View, int Header, int Footer, bool ScrollBar, bool Cards, int[] Positions)
    {
        public override string ToString() => $"seed {Seed}, {Width}×{View}, header {Header}, footer {Footer}, bar {ScrollBar}, cards {Cards}: {string.Join(" ", Positions)}";
    }

    private static Session RandomSession(Random random, bool jumps)
    {
        int view = random.Next(160, 500), header = random.Next(3) == 0 ? random.Next(20, view / 5) : 0, footer = random.Next(3) == 0 ? random.Next(20, view / 5) : 0;
        var positions = new List<int> { 0 };
        int room = view - header - footer;
        while (positions.Count < 14)
        {
            int now = positions[^1];
            int next = random.Next(10) switch
            {
                0 => now,
                1 or 2 => Math.Max(0, now - random.Next(1, room / 2)),
                3 when jumps => now + random.Next(view, view * 4),
                // What still overlaps is at least two lines of text, or a whole card.
                _ => now + random.Next(1, Math.Max(2, room - 80)),
            };
            positions.Add(Math.Min(next, 6000 - view));
        }
        return new Session(random.Next(), random.Next(200, 700), view, header, footer, random.Next(2) == 0, random.Next(4) == 0, [.. positions]);
    }

    private static IEnumerable<Session> Shorter(Session s)
    {
        // Leaving one position out must not make the step over it longer than steps may be.
        int longest = Enumerable.Range(1, s.Positions.Length - 1).Max(i => s.Positions[i] - s.Positions[i - 1]);
        for (int i = 1; i < s.Positions.Length; i++)
            if (i == s.Positions.Length - 1 || s.Positions[i + 1] - s.Positions[i - 1] <= longest)
                yield return s with { Positions = [.. s.Positions[..i], .. s.Positions[(i + 1)..]] };
        if (s.Header > 0) yield return s with { Header = 0 };
        if (s.Footer > 0) yield return s with { Footer = 0 };
        if (s.ScrollBar) yield return s with { ScrollBar = false };
    }

    private static Page PageOf(Session s) =>
        new(new Random(s.Seed), s.Width, 6000, s.View, s.Cards) { Header = s.Header, Footer = s.Footer, ScrollBar = s.ScrollBar };

    [Fact]
    public void Property_the_picture_is_the_page_however_it_is_scrolled() =>
        Property.ForAll("scrolled pages are joined exactly", r => RandomSession(r, jumps: false), s =>
        {
            var page = PageOf(s);
            var (stitcher, results) = Scroll(page, s.Positions);
            Assert.DoesNotContain(StitchResult.Lost, results);
            Assert.Null(page.Wrong(stitcher, s.Positions.Max() + s.View));
        }, Shorter, trials: 60);

    [Fact]
    public void Property_a_wrong_joint_never_gets_in() =>
        Property.ForAll("jumps too far are refused", r => RandomSession(r, jumps: true), s =>
        {
            var page = PageOf(s);
            var stitcher = new ScrollStitcher(s.Width, s.View);
            int seen = 0;
            foreach (int p in s.Positions)
            {
                var result = stitcher.Add(page.At(p));
                if (result != StitchResult.Lost) seen = Math.Max(seen, p + s.View);
                Assert.Null(page.Wrong(stitcher, seen));
            }
        }, Shorter, trials: 60);

    [Fact]
    public void Property_unrelated_views_are_refused() =>
        Property.ForAll("another page does not fit", r => (Seed: r.Next(), Cards: r.Next(2) == 0, View: r.Next(150, 500), At: r.Next(0, 5000)), c =>
        {
            var one = new Page(new Random(c.Seed), 500, 6000, c.View, c.Cards);
            var other = new Page(new Random(c.Seed + 1), 500, 6000, c.View, c.Cards);
            var stitcher = new ScrollStitcher(500, c.View);
            stitcher.Add(one.At(0));
            Assert.Equal(StitchResult.Lost, stitcher.Add(other.At(c.At)));
            Assert.Equal(c.View, stitcher.Height);
        }, trials: 150);

    [Fact]
    public void A_view_of_a_whole_screen_is_dealt_with_quickly()
    {
        var page = new Page(new Random(19), 1920, 4000, 1080);
        var stitcher = new ScrollStitcher(1920, 1080);
        var views = Enumerable.Range(0, 12).Select(i => page.At(i * 97)).ToArray();
        stitcher.Add(views[0]);
        var watch = Stopwatch.StartNew();
        foreach (var view in views.Skip(1)) Assert.Equal(StitchResult.Added, stitcher.Add(view));
        // About fifteen views a second are looked at; this bound is generous for an unoptimized build on a busy machine.
        Assert.True(watch.Elapsed.TotalMilliseconds / 11 < 1000, $"{watch.Elapsed.TotalMilliseconds / 11:0.0} ms per view");
    }
}
