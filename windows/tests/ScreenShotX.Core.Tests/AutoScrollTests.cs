using ScreenShotX.Core;
using Xunit;

namespace ScreenShotX.Core.Tests;

/// <summary>Scrolling by itself (spec 01 §1.15), against programs that move in different ways.</summary>
public class AutoScrollTests
{
    /// <summary>A program that scrolls: how far a notch goes, how it glides, where its content ends.</summary>
    private sealed class Program(int content, int view, double perNotch, int glide = 1, bool wholeNotches = false, double overlap = 0.1)
    {
        private double _target;
        private int _pending, _turned;
        // What the picture knows: the end of it, and where the last look that could be joined was.
        private readonly int _view = view;
        private int _known = view, _last;

        public int Position { get; private set; }
        public int Covered => _known;
        public int Steps { get; private set; }
        public int LongestJump { get; private set; }
        public int Upwards { get; private set; }

        public void Turn(int wheel)
        {
            if (wheel == 0) return;
            Steps++;
            if (wheel > 0) Upwards++;
            _turned += wheel;
            int used = wholeNotches ? _turned / 120 * 120 : _turned;
            _turned -= used;
            _target = Math.Clamp(_target - used / 120.0 * perNotch, 0, content - _view);
            _pending = glide;
        }

        public (StitchResult Result, int Move) Look()
        {
            if (_pending > 0)
            {
                Position += (int)Math.Round((_target - Position) / _pending);
                _pending--;
            }
            // Joined as long as enough of the picture is still in view.
            if (Position + _view * overlap > _known) return (StitchResult.Lost, 0);
            int move = Position - _last;
            LongestJump = Math.Max(LongestJump, Math.Abs(move));
            _last = Position;
            bool added = Position + _view > _known;
            _known = Math.Max(_known, Position + _view);
            return (added ? StitchResult.Added : move == 0 ? StitchResult.Still : StitchResult.Moved, move);
        }
    }

    private static (AutoScrollEnd End, int Looks) Run(Program program, int view, int most = 20_000)
    {
        var auto = new AutoScroll(view);
        int looks = 0;
        for (; looks < most && auto.Ended == AutoScrollEnd.None; looks++)
        {
            var (result, move) = program.Look();
            program.Turn(auto.Next(result, move));
        }
        return (auto.Ended, looks);
    }

    [Theory]
    [InlineData(100, 1)] // jumps
    [InlineData(100, 4)] // glides
    [InlineData(57, 3)]
    [InlineData(180, 6)]
    public void A_page_is_scrolled_to_its_end(double perNotch, int glide)
    {
        var program = new Program(12_000, 800, perNotch, glide);
        var (end, looks) = Run(program, 800);
        Assert.Equal(AutoScrollEnd.Content, end);
        Assert.Equal(12_000, program.Covered);
        Assert.Equal(0, program.Upwards);
        // Steps are as long as the region allows, so a page does not take for ever.
        Assert.InRange(looks, 1, 400);
    }

    [Fact]
    public void A_page_that_does_not_scroll_ends_at_once()
    {
        var program = new Program(600, 600, 100);
        var (end, looks) = Run(program, 600);
        // Not "the end reached": a program may just not take the wheel.
        Assert.Equal(AutoScrollEnd.Unmoved, end);
        Assert.InRange(looks, 1, 25);
    }

    [Fact]
    public void A_step_waits_until_the_last_one_has_come_to_rest()
    {
        var auto = new AutoScroll(800);
        Assert.Equal(-120, auto.Next(StitchResult.Still, 0));
        // Gliding, with a look in between that caught no movement.
        foreach (int move in new[] { 30, 40, 0, 20, 10 })
            Assert.Equal(0, auto.Next(move == 0 ? StitchResult.Still : StitchResult.Added, move));
        Assert.Equal(0, auto.Next(StitchResult.Still, 0));
        Assert.True(auto.Next(StitchResult.Still, 0) < 0);
    }

    [Fact]
    public void Too_long_a_notch_is_taken_back_and_made_smaller()
    {
        // A notch moves more than the region is tall; the program takes parts of a notch.
        var program = new Program(5_000, 200, perNotch: 300);
        var (end, _) = Run(program, 200);
        Assert.Equal(AutoScrollEnd.Content, end);
        Assert.Equal(5_000, program.Covered);
        Assert.True(program.Upwards > 0);
    }

    [Fact]
    public void Notches_that_cannot_be_made_smaller_end_it_with_the_picture_still_in_view()
    {
        var program = new Program(5_000, 200, perNotch: 300, wholeNotches: true);
        var (end, _) = Run(program, 200);
        Assert.Equal(AutoScrollEnd.Lost, end);
        Assert.Equal(200, program.Covered);
    }

    [Fact]
    public void Started_too_far_down_it_first_looks_for_the_end_of_the_picture()
    {
        var program = new Program(8_000, 600, 100);
        program.Look();
        program.Turn(-9 * 120);
        Assert.Equal(StitchResult.Lost, program.Look().Result);
        var (end, _) = Run(program, 600);
        Assert.Equal(AutoScrollEnd.Content, end);
        Assert.Equal(8_000, program.Covered);
    }

    [Fact]
    public void Content_that_never_comes_back_ends_it()
    {
        var auto = new AutoScroll(500);
        int turned = 0, looks = 0;
        for (; auto.Ended == AutoScrollEnd.None && looks < 1000; looks++) turned += auto.Next(StitchResult.Lost, 0);
        Assert.Equal(AutoScrollEnd.Lost, auto.Ended);
        Assert.InRange(turned, 120, 20 * 120);
        Assert.InRange(looks, 1, 60);
        Assert.Equal(0, auto.Next(StitchResult.Still, 0));
    }

    [Fact]
    public void A_full_picture_ends_it()
    {
        var auto = new AutoScroll(500);
        auto.Next(StitchResult.Still, 0);
        Assert.Equal(0, auto.Next(StitchResult.Full, 0));
        Assert.Equal(AutoScrollEnd.Full, auto.Ended);
    }

    [Fact]
    public void Property_whatever_the_program_every_step_that_counts_can_be_joined_and_it_comes_to_an_end() =>
        Property.ForAll("auto-scroll comes to an end",
            r => (View: r.Next(80, 1400), Content: r.Next(1, 20_000), PerNotch: r.Next(5, 700), Glide: r.Next(1, 8), Whole: r.Next(2) == 0),
            c =>
            {
                int content = Math.Max(c.View, c.Content);
                var program = new Program(content, c.View, c.PerNotch, c.Glide, c.Whole);
                var (end, _) = Run(program, c.View);
                Assert.NotEqual(AutoScrollEnd.None, end);
                Assert.Equal(end == AutoScrollEnd.Unmoved, content == c.View);
                if (end is AutoScrollEnd.Content or AutoScrollEnd.Unmoved) Assert.Equal(content, program.Covered);
                // Giving up is for programs whose notch is longer than the region can follow.
                else Assert.True(c.Whole && c.PerNotch > c.View * 0.85 || c.PerNotch / 4.0 > c.View * 0.85, $"gave up at {c}");
            },
            c => c.Content > 100 ? [c with { Content = c.Content / 2 }, c with { Glide = 1 }] : []);

    // ---- Where things go ----

    private static readonly RectI Screen = new(0, 0, 1920, 1080);

    [Theory]
    [InlineData(100, 100, 800, 600, 908, 100)]    // right
    [InlineData(1000, 200, 900, 600, 792, 200)]   // left, no room at the right
    [InlineData(0, 0, 1920, 1080, 1712, 0)]       // inside, at the right
    [InlineData(100, 900, 800, 180, 908, 680)]    // raised to stay on the screen
    public void The_panel_goes_right_of_the_region_else_left_else_inside(int x, int y, int w, int h, int left, int top)
    {
        var panel = ScrollPanelPlacement.Place(new RectI(x, y, w, h), 200, 400, 8, Screen);
        Assert.Equal(new RectI(left, top, 200, 400), panel);
    }

    [Fact]
    public void The_panel_stays_on_a_screen_with_a_negative_origin()
    {
        var screen = new RectI(-1280, -200, 1280, 1024);
        var panel = ScrollPanelPlacement.Place(new RectI(-1200, -300, 1100, 900), 200, 400, 8, screen);
        Assert.Equal(panel, panel.Intersect(screen));
    }

    [Fact]
    public void The_wheel_is_turned_in_the_middle_of_the_region_but_never_over_the_panel()
    {
        var region = new RectI(100, 100, 800, 600);
        Assert.Equal(new PointI(500, 400), ScrollPanelPlacement.Aim(region, new RectI(908, 100, 200, 400)));
        // A narrow region with the panel inside it.
        var narrow = new RectI(0, 0, 300, 1000);
        var panel = new RectI(92, 0, 200, 700);
        var aim = ScrollPanelPlacement.Aim(narrow, panel);
        Assert.True(narrow.Contains(aim) && !panel.Contains(aim), $"{aim}");
    }
}
