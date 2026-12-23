using System.Text;
using ScreenShotX.Core;

namespace ScreenShotX.Core.Tests;

public class CfHtmlTests
{
    [Fact]
    public void The_fragment_is_cut_out_by_its_byte_offsets()
    {
        // Multi-byte characters before and inside the fragment: offsets count UTF-8 bytes, not characters.
        byte[] data = CfHtml.Wrap("<b>粗体</b> and “quotes”");
        Assert.Equal("<b>粗体</b> and “quotes”", CfHtml.Fragment(data));
    }

    private static byte[] WithHeader(string body, Func<int, (int Start, int End)> fragment)
    {
        const string head = "Version:0.9\r\nStartFragment:{0:D10}\r\nEndFragment:{1:D10}\r\n";
        int headLength = string.Format(head, 0, 0).Length;
        var (start, end) = fragment(headLength);
        return Encoding.UTF8.GetBytes(string.Format(head, start, end) + body);
    }

    [Fact]
    public void Offsets_win_over_the_position_of_the_comments()
    {
        // "é" is two bytes, so the fragment starts 14 bytes into the body, not 13 characters.
        byte[] data = WithHeader("<html><body>é<i>x</i>tail<!--StartFragment-->no<!--EndFragment--></body></html>", head => (head + 14, head + 22));
        Assert.Equal("<i>x</i>", CfHtml.Fragment(data));
    }

    [Fact]
    public void A_trailing_nul_and_missing_offsets_fall_back_to_the_comments()
    {
        byte[] data = Encoding.UTF8.GetBytes("Version:1.0\r\nStartHTML:-1\r\nEndHTML:-1\r\nStartFragment:-1\r\nEndFragment:-1\r\n<html><body><!--StartFragment--><p>hi</p><!--EndFragment--></body></html>\0");
        Assert.Equal("<p>hi</p>", CfHtml.Fragment(data));
    }

    [Fact]
    public void Without_a_header_the_whole_text_is_the_fragment()
    {
        Assert.Equal("<p>plain</p>", CfHtml.Fragment(Encoding.UTF8.GetBytes("<p>plain</p>")));
        Assert.Null(CfHtml.Fragment([]));
        Assert.Null(CfHtml.Fragment([0, 0]));
    }

    [Fact]
    public void Offsets_out_of_range_are_not_trusted()
    {
        byte[] data = Encoding.UTF8.GetBytes("Version:0.9\r\nStartFragment:0000000900\r\nEndFragment:0000000950\r\n<!--StartFragment-->ok<!--EndFragment-->");
        Assert.Equal("ok", CfHtml.Fragment(data));
    }

    [Fact]
    public void Comments_counted_into_the_fragment_are_dropped()
    {
        string body = "<!--StartFragment-->x<!--EndFragment-->";
        Assert.Equal("x", CfHtml.Fragment(WithHeader(body, head => (head, head + body.Length))));
    }
}

public class HtmlSubsetTests
{
    [Fact]
    public void Elements_nested_without_end_do_not_stop_the_program()
    {
        const int Count = 100_000;
        string html = string.Concat(Enumerable.Repeat("<b>", Count)) + "deep" + string.Concat(Enumerable.Repeat("</i>", Count)) + " end";
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal("deep end", HtmlSubset.Parse(html, 14).Text);
        // About a second; without a limit to the nesting it was 164. Between them is room for a busy machine.
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 60);
    }

    private static RichText P(string html) => HtmlSubset.Parse(html, 13);

    private static RichStyle StyleAt(RichText rich, string piece)
    {
        int at = rich.Text.IndexOf(piece, StringComparison.Ordinal);
        Assert.True(at >= 0, $"'{piece}' not in '{rich.Text}'");
        foreach (var span in rich.Spans)
            if (span.Start <= at && at + piece.Length <= span.Start + span.Length) return span.Style;
        return default;
    }

    [Fact]
    public void Plain_text_collapses_blank_space()
    {
        var rich = P("  Hello \r\n   world\t! ");
        Assert.Equal("Hello world !", rich.Text);
        Assert.Empty(rich.Spans);
        Assert.Null(rich.PageBackground);
    }

    [Fact]
    public void Bold_italic_underline_and_strike()
    {
        var rich = P("a <b>bold</b> <strong>strong</strong> <i>it</i> <em>em</em> <u>un</u> <s>xx</s> <del>de</del> z");
        Assert.Equal("a bold strong it em un xx de z", rich.Text);
        Assert.True(StyleAt(rich, "bold").Bold);
        Assert.True(StyleAt(rich, "strong").Bold);
        Assert.True(StyleAt(rich, "it").Italic);
        Assert.True(StyleAt(rich, "em").Italic);
        Assert.True(StyleAt(rich, "un").Underline);
        Assert.True(StyleAt(rich, "xx").Strike);
        Assert.True(StyleAt(rich, "de").Strike);
        Assert.Equal(default, StyleAt(rich, "z"));
    }

    [Fact]
    public void Nested_styles_add_up_and_end_with_their_element()
    {
        var rich = P("<b>one <i>two</i> three</b> four");
        Assert.Equal(new RichStyle(Bold: true), StyleAt(rich, "one"));
        Assert.Equal(new RichStyle(Bold: true, Italic: true), StyleAt(rich, "two"));
        Assert.Equal(new RichStyle(Bold: true), StyleAt(rich, "three"));
        Assert.Equal(default, StyleAt(rich, "four"));
        // Spans are in order and do not overlap.
        int end = 0;
        foreach (var span in rich.Spans)
        {
            Assert.True(span.Start >= end && span.Length > 0);
            end = span.Start + span.Length;
        }
        Assert.True(end <= rich.Text.Length);
    }

    [Fact]
    public void Line_breaks_paragraphs_and_divs()
    {
        Assert.Equal("a\nb", P("a<br>b").Text);
        Assert.Equal("a\nb", P("a<br/>b").Text);
        Assert.Equal("one\n\ntwo", P("<p>one</p><p>two</p>").Text);
        Assert.Equal("one\n\ntwo", P("<p>one<p>two").Text);
        Assert.Equal("one\ntwo", P("<div>one</div><div>two</div>").Text);
        Assert.Equal("one\ntwo", P("<div>one</div>\n  <div>two</div>").Text);
        Assert.Equal("one\n\nthree", P("<div>one</div><div><br></div><div>three</div>").Text);
        Assert.Equal("text\nmore", P("<div>text<br></div><div>more</div>").Text);
        Assert.Equal("before\ninside\nafter", P("before<div>inside</div>after").Text);
    }

    [Fact]
    public void Headings_are_bold_and_sized()
    {
        var rich = P("<h1>Title</h1><h3>Sub</h3><h6>tiny</h6>text");
        Assert.Equal("Title\n\nSub\n\ntiny\n\ntext", rich.Text);
        Assert.Equal(new RichStyle(Bold: true, FontSize: 26), StyleAt(rich, "Title"));
        Assert.True(StyleAt(rich, "Sub").Bold);
        Assert.Equal(13 * 1.17, StyleAt(rich, "Sub").FontSize, 3);
        Assert.Equal(13 * 0.67, StyleAt(rich, "tiny").FontSize, 3);
        Assert.Equal(default, StyleAt(rich, "text"));
    }

    [Fact]
    public void Lists_get_markers_numbers_and_indentation()
    {
        Assert.Equal("• one\n• two", P("<ul><li>one</li><li>two</li></ul>").Text);
        Assert.Equal("• one\n• two", P("<ul>\n <li> one\n <li>two\n</ul>").Text);
        Assert.Equal("1. a\n2. b\n3. c", P("<ol><li>a</li><li>b</li><li>c</li></ol>").Text);
        Assert.Equal("5. a\n6. b", P("<ol start=5><li>a</li><li>b</li></ol>").Text);
        Assert.Equal("• a\n    • inner\n• b", P("<ul><li>a<ul><li>inner</li></ul></li><li>b</li></ul>").Text);
        Assert.Equal("intro\n\n• a\n\noutro", P("intro<ul><li>a</li></ul>outro").Text);
    }

    [Fact]
    public void A_link_is_its_text()
    {
        Assert.Equal("see the site now", P("see <a href=\"https://example.com/?a=1&amp;b=2\">the site</a> now").Text);
    }

    [Fact]
    public void Inline_styles_are_read()
    {
        var rich = P("a <span style=\"color: #ff0000; background-color: rgb(1, 2, 3); font-size: 20px; font-family: 'Fira Code', monospace; font-weight: 700\">x</span>");
        Assert.Equal(new RichStyle(Bold: true, Color: 0xFF0000, Background: 0x010203, FontSize: 20, FontFamily: "Fira Code"), StyleAt(rich, "x"));
    }

    [Theory]
    [InlineData("font-size: 12pt", 16.0)]
    [InlineData("font-size: 2em", 26.0)]
    [InlineData("font-size: 150%", 19.5)]
    [InlineData("font-size: large", 18.0)]
    [InlineData("FONT-SIZE:10PX", 10.0)]
    [InlineData("font-size: huge", 0.0)]
    [InlineData("font-size: -3px", 0.0)]
    public void Font_sizes_in_several_units(string css, double expected)
    {
        Assert.Equal(expected, StyleAt(P($"<span style=\"{css}\">x</span>"), "x").FontSize, 3);
    }

    [Theory]
    [InlineData("#abc", 0xAABBCCu)]
    [InlineData("#A1B2C3", 0xA1B2C3u)]
    [InlineData("#a1b2c380", 0xA1B2C3u)]
    [InlineData("rgb(255,0,10)", 0xFF000Au)]
    [InlineData("rgba(255, 0, 10, 0.5)", 0xFF000Au)]
    [InlineData("rgb(100% 0% 0%)", 0xFF0000u)]
    [InlineData("Red", 0xFF0000u)]
    [InlineData("  navy ", 0x000080u)]
    public void Colours_are_understood(string value, uint expected)
    {
        Assert.Equal(expected, HtmlSubset.CssColor(value));
    }

    [Theory]
    [InlineData("")]
    [InlineData("transparent")]
    [InlineData("rgba(1,2,3,0)")]
    [InlineData("#12345600")]
    [InlineData("#12")]
    [InlineData("notacolour")]
    [InlineData("rgb(1,2)")]
    [InlineData("var(--x)")]
    public void Other_colour_values_are_no_colour(string value)
    {
        Assert.Null(HtmlSubset.CssColor(value));
    }

    [Fact]
    public void Weight_style_and_decoration_can_be_switched_off_again()
    {
        var rich = P("<b>a <span style=\"font-weight: normal\">b</span></b> <i><span style=\"font-style:normal\">c</span></i> <u><span style=\"text-decoration: none\">d</span></u>");
        Assert.True(StyleAt(rich, "a").Bold);
        Assert.Equal(default, StyleAt(rich, "b"));
        Assert.Equal(default, StyleAt(rich, "c"));
        Assert.Equal(default, StyleAt(rich, "d"));
        var styled = P("<span style=\"text-decoration: underline line-through; font-style: italic; font-weight: bold\">x</span>");
        Assert.Equal(new RichStyle(Bold: true, Italic: true, Underline: true, Strike: true), StyleAt(styled, "x"));
    }

    [Fact]
    public void The_font_element_is_read()
    {
        var rich = P("<font color=\"#00ff00\" face=\"Arial\" size=\"5\">x</font>");
        Assert.Equal(new RichStyle(Color: 0x00FF00, FontSize: 24, FontFamily: "Arial"), StyleAt(rich, "x"));
    }

    [Fact]
    public void Entities_are_decoded()
    {
        Assert.Equal("a < b & c > d \"q\" ©", P("a &lt; b &amp; c &gt; d &quot;q&quot; &copy;").Text);
        Assert.Equal("A é 😀", P("&#65; &#xE9; &#x1F600;").Text);
        Assert.Equal("&unknown; & &#xZZ; &", P("&unknown; & &#xZZ; &").Text);
        // A non-breaking space is not collapsed or trimmed away inside the text.
        Assert.Equal("a  b", P("a&nbsp;&nbsp;b").Text);
    }

    [Fact]
    public void Preformatted_text_keeps_its_spaces_and_lines()
    {
        var rich = P("<pre>\n  if (x)\n    y();\n</pre>");
        Assert.Equal("  if (x)\n    y();", rich.Text);
        Assert.Equal(HtmlSubset.MonospaceFamily, StyleAt(rich, "if (x)").FontFamily);
        Assert.Equal("a   b", P("<span style=\"white-space: pre\">a   b</span>").Text);
        Assert.Equal(HtmlSubset.MonospaceFamily, StyleAt(P("use <code>f()</code>"), "f()").FontFamily);
    }

    [Fact]
    public void Code_copied_from_an_editor_keeps_colours_lines_and_the_page_background()
    {
        // The shape of what a code editor puts on the clipboard.
        var rich = P("""
            <div style="color: #d4d4d4;background-color: #1e1e1e;font-family: Consolas, 'Courier New', monospace;font-weight: normal;font-size: 14px;line-height: 19px;white-space: pre;"><div><span style="color: #569cd6;">int</span><span style="color: #d4d4d4;"> x = </span><span style="color: #b5cea8;">1</span><span style="color: #d4d4d4;">;</span></div><br><div><span style="color: #d4d4d4;">    </span><span style="color: #c586c0;">return</span><span style="color: #d4d4d4;"> x;</span></div></div>
            """);
        Assert.Equal("int x = 1;\n\n    return x;", rich.Text);
        Assert.Equal(0x1E1E1Eu, rich.PageBackground);
        Assert.Equal(new RichStyle(Color: 0x569CD6, FontSize: 14, FontFamily: "Consolas"), StyleAt(rich, "int"));
        Assert.Equal(0xC586C0u, StyleAt(rich, "return").Color);
        Assert.Equal(0xD4D4D4u, StyleAt(rich, " x;").Color);
    }

    [Fact]
    public void A_background_that_does_not_wrap_everything_stays_with_its_text()
    {
        var rich = P("<p style=\"background: yellow\">marked</p><p>plain</p>");
        Assert.Null(rich.PageBackground);
        Assert.Equal(0xFFFF00u, StyleAt(rich, "marked").Background);
        Assert.Equal(default, StyleAt(rich, "plain"));

        var later = P("first <span style=\"background-color:#00ff00\">second</span>");
        Assert.Null(later.PageBackground);
        Assert.Equal(0x00FF00u, StyleAt(later, "second").Background);
    }

    [Fact]
    public void The_background_shorthand_gives_its_colour()
    {
        Assert.Equal(0xFF0000u, P("<div style=\"background: url(a.png) no-repeat red\">x</div>").PageBackground);
        Assert.Equal(0x0A0B0Cu, P("<div style=\"background: rgb(10, 11, 12) none\">x</div>").PageBackground);
    }

    [Fact]
    public void Scripts_styles_comments_and_hidden_parts_are_left_out()
    {
        Assert.Equal("a b", P("a <script>var x = '<b>no</b>';</script><style>p { color: red }</style><!-- <i>no</i> -->b").Text);
        Assert.Equal("shown", P("<span style=\"display:none\">hidden <b>too</b></span>shown<div hidden>gone</div>").Text);
        Assert.Equal("text", P("<!DOCTYPE html><html><head><title>T</title><meta charset=utf-8></head><body>text</body></html>").Text);
    }

    [Fact]
    public void Tables_degrade_to_tabs_and_lines()
    {
        var rich = P("<table><tr><th>A</th><th>B</th></tr><tr><td>1</td><td> 2 </td></tr></table>");
        Assert.Equal("A\tB\n1\t2", rich.Text);
        Assert.True(StyleAt(rich, "A").Bold);
    }

    [Fact]
    public void Unknown_elements_degrade_to_their_text()
    {
        Assert.Equal("a b c", P("a <custom-thing x=1>b</custom-thing> <img src=x alt=\"pic\"> c").Text);
        Assert.Equal("H2O", P("H<sub>2</sub>O").Text);
    }

    [Fact]
    public void Broken_markup_does_not_break_the_reader()
    {
        Assert.Equal("a < b", P("a < b").Text);
        Assert.Equal("bold", P("<b>bold").Text);
        Assert.Equal("x y", P("x</i></b> y").Text);
        Assert.Equal("a", P("a<span style=\"color:red").Text);
        Assert.Equal("1 > 0", P("<span title=\"a > b\">1 &gt; 0</span>").Text);
        // A quote opens a value only straight after the "=".
        Assert.Equal("one two", P("<span title=it's>one</span> <b>two</b>").Text);
        Assert.Equal("one two", P("<span it's>one</span> two").Text);
        Assert.Equal("one two", P("<a href=x?y='1>one</a> two").Text);
        Assert.Equal("one", P("<span title = 'a > b' lang=en>one</span>").Text);
        Assert.Equal("", P("").Text);
        Assert.Equal("", P("<p></p><br>").Text);
    }

    [Fact]
    public void Markers_and_breaks_are_in_the_page_look()
    {
        var rich = P("<ul><li><b>one</b></li></ul>");
        Assert.Equal("• one", rich.Text);
        var span = Assert.Single(rich.Spans);
        Assert.Equal((2, 3), (span.Start, span.Length));
    }
}
