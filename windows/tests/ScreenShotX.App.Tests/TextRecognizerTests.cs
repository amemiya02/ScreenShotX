using ScreenShotX.App.Capture;
using ScreenShotX.App.Pin;
using ScreenShotX.Core;

namespace ScreenShotX.App.Tests;

public sealed class TextRecognizerTests
{
    private static readonly string[] Sentences =
    [
        "Quarterly report: revenue rose by 12.5% to $4,310,882 in Q3.",
        "The quick brown fox jumps over the lazy dog, again and again.",
        "error CS0103: The name 'width' does not exist in line 418",
        "Meeting moved to Thursday, 14:30, room B-204 (second floor).",
        "https://example.org/docs/settings?tab=general&lang=en",
        "Please review pages 17 to 23 before Friday; see also note 9.",
    ];

    /// <summary>Share of characters that differ, by edit distance.</summary>
    private static double Errors(string expected, string actual)
    {
        var row = new int[actual.Length + 1];
        for (int j = 0; j < row.Length; j++) row[j] = j;
        for (int i = 1; i <= expected.Length; i++)
        {
            int diagonal = row[0];
            row[0] = i;
            for (int j = 1; j < row.Length; j++)
                (row[j], diagonal) = (Math.Min(Math.Min(row[j], row[j - 1]) + 1, diagonal + (expected[i - 1] == actual[j - 1] ? 0 : 1)), row[j]);
        }
        return row[^1] / (double)expected.Length;
    }

    /// <summary>Numbered lines of small text somewhere on a white page, with what they say.</summary>
    private static (byte[] Page, string Text) Page(int width, int height, int lines, float scale, int top)
    {
        string text = string.Join('\n', Enumerable.Range(0, lines).Select(i => $"{i + 100} {Sentences[i % Sentences.Length]}"));
        var picture = TextImage.Render(text, scale, out int w, out int h)!;
        var page = new byte[width * height * 4];
        Array.Fill(page, (byte)255);
        for (int y = 0; y < h; y++) picture.AsSpan(y * w * 4, w * 4).CopyTo(page.AsSpan(((top + y) * width + 40) * 4));
        return (page, text);
    }

    // A machine without any recognition language has nothing to test here.
    private static bool Read(byte[] picture, int width, int height, out OcrResult result) =>
        (result = TextRecognizer.Recognize(picture, width, height)).Outcome != OcrOutcome.NoLanguage;

    [Fact]
    public void Small_text_on_a_whole_screen_is_read_nearly_as_well_as_in_a_small_region()
    {
        // Eleven pixels high, as in many programs at 100 %. What is read wrong changes with where
        // the text is and where the picture is cut into strips, so several places are taken together.
        int[] tops = [10, 180, 300, 540, 700];
        double whole = 0, alone = 0;
        foreach (int top in tops)
        {
            var (page, text) = Page(1920, 1080, 18, 0.85f, top);
            var (small, _) = Page(700, 380, 18, 0.85f, top % 40);
            if (!Read(page, 1920, 1080, out var result) || !Read(small, 700, 380, out var region)) return;
            Assert.Equal((OcrOutcome.Text, false), (result.Outcome, result.Incomplete));
            whole += Errors(text, result.Text) / tops.Length;
            alone += Errors(text, region.Text) / tops.Length;
        }
        Assert.True(whole <= alone + 0.015 && whole < 0.05, $"whole screen {whole:P2} wrong, region {alone:P2}");
    }

    [Fact]
    public void Text_over_several_strips_is_read_in_order_and_without_loss()
    {
        const int width = 1920, height = 2200;
        var (page, text) = Page(width, height, 40, 1.3f, 400);
        if (!Read(page, width, height, out var result)) return;
        string[] expected = text.Split('\n'), lines = result.Text.Split('\n');
        Assert.Equal(expected.Length, lines.Length);
        // Which line it is, not every letter of it: some it reads wrong at any size.
        for (int i = 0; i < lines.Length; i++) Assert.InRange(Errors(expected[i], lines[i]), 0, 0.3);
    }

    [Fact]
    public void Lines_side_by_side_that_leave_no_gap_are_read_once_each()
    {
        // Two columns, the right one half a line lower: no row between two lines is empty.
        const int width = 3840, height = 1400;
        var (page, text) = Page(width, height, 40, 1.3f, 20);
        var (right, _) = Page(1920, height, 40, 1.3f, 32);
        for (int y = 0; y < height; y++) right.AsSpan(y * 1920 * 4, 1920 * 4).CopyTo(page.AsSpan((y * width + 1920) * 4));
        if (!Read(page, width, height, out var result)) return;
        string[] lines = result.Text.Split('\n'), expected = text.Split('\n');
        // Whole lines, each of them as often as it is there. A digit of its number may be read wrong.
        foreach (string sentence in Sentences)
            Assert.Equal(2 * expected.Count(e => e.EndsWith(sentence, StringComparison.Ordinal)), lines.Count(l => l.Length > 4 && Errors(sentence, l[4..]) < 0.2));
        Assert.Equal(2 * expected.Length, lines.Length);
    }

    [Fact]
    public void An_empty_picture_has_no_text()
    {
        var blank = new byte[300 * 200 * 4];
        Array.Fill(blank, (byte)255);
        if (Read(blank, 300, 200, out var result)) Assert.Equal(new OcrResult(OcrOutcome.Nothing, ""), result);
    }
}
