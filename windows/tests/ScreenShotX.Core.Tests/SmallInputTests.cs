namespace ScreenShotX.Core.Tests;

/// <summary>The wheel, held keys, and colours that have to stay readable.</summary>
public class SmallInputTests
{
    [Theory]
    [InlineData(0.25, 4)]
    [InlineData(-0.25, 4)]
    [InlineData(1 / 3.0, 3)]
    [InlineData(1 / 120.0, 120)]
    [InlineData(-1 / 120.0, 120)]
    public void Small_turns_of_the_wheel_add_up_to_a_notch(double turn, int needed)
    {
        var wheel = new WheelSteps();
        for (int round = 0; round < 5; round++)
        {
            for (int i = 1; i < needed; i++) Assert.Equal(0, wheel.Add(turn));
            Assert.Equal(Math.Sign(turn), wheel.Add(turn));
        }
    }

    [Fact]
    public void Turning_back_starts_afresh_and_whole_notches_count_at_once()
    {
        var wheel = new WheelSteps();
        Assert.Equal(0, wheel.Add(0.9));
        Assert.Equal(-1, wheel.Add(-1));
        Assert.Equal(3, wheel.Add(3));
        Assert.Equal(0, wheel.Add(double.NaN));
        Assert.Equal(0, wheel.Add(0));
        Assert.Equal(-2, wheel.Add(-2));
    }

    [Fact]
    public void The_wheel_loses_nothing_in_one_direction() => Property.ForAll("wheel",
        r => Enumerable.Range(0, 60).Select(_ => r.Next(1, 400)).ToList(),
        turns =>
        {
            var wheel = new WheelSteps();
            Assert.Equal(turns.Sum() / 120, turns.Sum(t => wheel.Add(t / 120.0)));
        });

    [Fact]
    public void A_held_key_starts_with_single_pixels_and_gets_faster()
    {
        Assert.All(Enumerable.Range(0, 10), i => Assert.Equal(1, KeyRepeat.Step(i)));
        Assert.All(Enumerable.Range(0, 200), i => Assert.InRange(KeyRepeat.Step(i + 1), KeyRepeat.Step(i), 8));
        Assert.Equal(8, KeyRepeat.Step(200));
    }

    [Fact]
    public void Text_of_every_colour_can_be_read_on_its_background() => Property.ForAll("text background",
        r => (uint)r.Next(0x1000000),
        rgb =>
        {
            Assert.InRange(Contrast.Ratio(rgb, Contrast.Background(rgb)), 4.5, 21);
        }, trials: 5000);

    // Whatever accent colour Windows is set to, marks in it stand out from the toolbar.
    [Fact]
    public void Any_accent_colour_is_moved_until_it_stands_out_and_no_further() => Property.ForAll("accent on a surface",
        r => (Accent: (uint)r.Next(0x1000000), Surface: r.Next(2) == 0 ? 0x202020u : 0xF3F3F3u, Ratio: r.Next(2) == 0 ? 3.0 : 4.5),
        tc =>
        {
            uint shown = Contrast.Against(tc.Accent, tc.Surface, tc.Ratio);
            Assert.True(Contrast.Ratio(shown, tc.Surface) >= tc.Ratio, $"{shown:X6} on {tc.Surface:X6}: {Contrast.Ratio(shown, tc.Surface):0.00}");
            // One that already stands out keeps its exact colour.
            if (Contrast.Ratio(tc.Accent, tc.Surface) >= tc.Ratio) Assert.Equal(tc.Accent, shown);
        }, trials: 5000);

    [Theory]
    [InlineData(0x000000, 0xFFFFFF, 0, 0x000000)]
    [InlineData(0x000000, 0xFFFFFF, 1, 0xFFFFFF)]
    [InlineData(0x204060, 0x406080, 0.5, 0x305070)]
    public void Colours_are_mixed_channel_by_channel(uint a, uint b, double t, uint mixed) => Assert.Equal(mixed, Contrast.Mix(a, b, t));

    [Theory]
    [InlineData(0xFFFFFF, 0x000000)]
    [InlineData(0xFDD835, 0x000000)]
    [InlineData(0x000000, 0xFFFFFF)]
    [InlineData(0x1E3A8A, 0xFFFFFF)]
    public void Light_text_is_typed_on_black_and_dark_text_on_white(uint text, uint background) => Assert.Equal(background, Contrast.Background(text));
}
