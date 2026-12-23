using System.Globalization;
using System.Text;

namespace ScreenShotX.Core;

/// <summary>How a run of rich text looks. The default value is "as the surrounding page".</summary>
/// <param name="FontSize">In logical units (CSS px); 0 means the page's size.</param>
/// <param name="FontFamily">Null means the page's font.</param>
public readonly record struct RichStyle(
    bool Bold = false,
    bool Italic = false,
    bool Underline = false,
    bool Strike = false,
    uint? Color = null,
    uint? Background = null,
    double FontSize = 0,
    string? FontFamily = null);

/// <summary>A run of characters of <see cref="RichText.Text"/> with one look. Positions are UTF-16 units.</summary>
public readonly record struct RichSpan(int Start, int Length, RichStyle Style);

/// <summary>Text with formatting, ready to be laid out (spec 03 §3.2, HTML pins).</summary>
public sealed class RichText
{
    public string Text { get; init; } = "";

    /// <summary>In order, not overlapping, covering only the text that differs from the page's look.</summary>
    public IReadOnlyList<RichSpan> Spans { get; init; } = [];

    /// <summary>Background of the whole picture, when one element with a background wraps everything.</summary>
    public uint? PageBackground { get; init; }
}

/// <summary>The clipboard's "HTML Format" (CF_HTML): a short header with byte offsets, then UTF-8 HTML.</summary>
public static class CfHtml
{
    private const string StartMarker = "<!--StartFragment-->", EndMarker = "<!--EndFragment-->";

    /// <summary>
    /// The copied fragment. The header's StartFragment / EndFragment byte offsets are used when
    /// they are sound; otherwise the fragment comments, otherwise everything after the header.
    /// Returns null when there is nothing.
    /// </summary>
    public static string? Fragment(ReadOnlySpan<byte> data)
    {
        int length = data.Length;
        while (length > 0 && data[length - 1] == 0) length--;
        data = data[..length];
        if (length == 0) return null;

        // The header: "Key:Value" lines up to the first line that is not one.
        int startHtml = -1, endHtml = -1, startFragment = -1, endFragment = -1, position = 0;
        while (position < length && position < 4096)
        {
            int lineEnd = position;
            while (lineEnd < length && data[lineEnd] != '\r' && data[lineEnd] != '\n') lineEnd++;
            var line = data[position..lineEnd];
            int colon = line.IndexOf((byte)':');
            if (colon <= 0 || line[0] == '<' || !IsKeyword(line[..colon])) break;

            string key = Encoding.ASCII.GetString(line[..colon]);
            if (int.TryParse(Encoding.ASCII.GetString(line[(colon + 1)..]).Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value))
            {
                switch (key.ToLowerInvariant())
                {
                    case "starthtml": startHtml = value; break;
                    case "endhtml": endHtml = value; break;
                    case "startfragment": startFragment = value; break;
                    case "endfragment": endFragment = value; break;
                }
            }
            position = lineEnd;
            while (position < length && (data[position] == '\r' || data[position] == '\n')) position++;
        }

        if (startFragment >= position && startFragment <= endFragment && endFragment <= length)
            return StripMarkers(Encoding.UTF8.GetString(data[startFragment..endFragment]));

        int from = startHtml >= position && startHtml <= length ? startHtml : position;
        int to = endHtml >= from && endHtml <= length ? endHtml : length;
        string all = Encoding.UTF8.GetString(data[from..to]);
        int a = all.IndexOf(StartMarker, StringComparison.OrdinalIgnoreCase), b = all.LastIndexOf(EndMarker, StringComparison.OrdinalIgnoreCase);
        if (a >= 0 && b >= a + StartMarker.Length) return all[(a + StartMarker.Length)..b];
        return all.Length > 0 ? all : null;
    }

    /// <summary>Wraps a fragment into a complete "HTML Format" payload with correct byte offsets.</summary>
    public static byte[] Wrap(string fragment)
    {
        const string header = "Version:0.9\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\nStartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\n";
        const string before = "<html>\r\n<body>\r\n" + StartMarker, after = EndMarker + "\r\n</body>\r\n</html>";
        int headerLength = string.Format(CultureInfo.InvariantCulture, header, 0, 0, 0, 0).Length;
        int startFragment = headerLength + Encoding.UTF8.GetByteCount(before);
        int endFragment = startFragment + Encoding.UTF8.GetByteCount(fragment);
        int endHtml = endFragment + Encoding.UTF8.GetByteCount(after);
        string text = string.Format(CultureInfo.InvariantCulture, header, headerLength, endHtml, startFragment, endFragment) + before + fragment + after;
        return Encoding.UTF8.GetBytes(text);
    }

    private static bool IsKeyword(ReadOnlySpan<byte> key)
    {
        foreach (byte c in key)
            if (!char.IsAsciiLetter((char)c)) return false;
        return true;
    }

    private static string StripMarkers(string fragment)
    {
        // Some programs count the comments into the fragment.
        if (fragment.StartsWith(StartMarker, StringComparison.OrdinalIgnoreCase)) fragment = fragment[StartMarker.Length..];
        if (fragment.EndsWith(EndMarker, StringComparison.OrdinalIgnoreCase)) fragment = fragment[..^EndMarker.Length];
        return fragment;
    }
}

/// <summary>
/// A small HTML reader for pinning copied rich text (spec 03 §3.2, §3.9). It is not a browser:
/// it understands text, line and paragraph structure, lists, headings, bold / italic /
/// underline / strike-through, and the inline styles <c>color</c>, <c>background-color</c>,
/// <c>font-size</c>, <c>font-family</c>, <c>font-weight</c>, <c>font-style</c>,
/// <c>text-decoration</c> and <c>white-space</c>. Everything else degrades to its text.
/// </summary>
public static class HtmlSubset
{
    public const string MonospaceFamily = "Consolas";
    private const double MinFontSize = 4, MaxFontSize = 400;
    private const int MaxIndentLevels = 16, MaxDepth = 512;

    private static readonly HashSet<string> VoidElements = new(StringComparer.Ordinal)
        { "br", "hr", "img", "input", "meta", "link", "wbr", "col", "area", "base", "source", "embed", "param", "track" };

    private static readonly HashSet<string> SkippedElements = new(StringComparer.Ordinal)
        { "script", "style", "head", "title", "noscript", "template", "svg", "math", "iframe", "object", "select", "textarea" };

    // Blocks that start on a new line.
    private static readonly HashSet<string> LineBlocks = new(StringComparer.Ordinal)
    {
        "div", "li", "tr", "dt", "dd", "section", "article", "aside", "header", "footer", "main", "nav", "address",
        "figure", "figcaption", "form", "fieldset", "details", "summary", "caption", "tbody", "thead", "tfoot", "center", "hr",
    };

    // Blocks with a blank line before and after.
    private static readonly HashSet<string> ParagraphBlocks = new(StringComparer.Ordinal)
        { "p", "h1", "h2", "h3", "h4", "h5", "h6", "ul", "ol", "dl", "blockquote", "pre", "table" };

    private static readonly Dictionary<string, string> Entities = new(StringComparer.Ordinal)
    {
        ["amp"] = "&", ["lt"] = "<", ["gt"] = ">", ["quot"] = "\"", ["apos"] = "'", ["nbsp"] = "\u00A0",
        ["copy"] = "©", ["reg"] = "®", ["trade"] = "™", ["hellip"] = "…", ["mdash"] = "—", ["ndash"] = "–",
        ["lsquo"] = "‘", ["rsquo"] = "’", ["ldquo"] = "“", ["rdquo"] = "”", ["bull"] = "•", ["middot"] = "·",
        ["laquo"] = "«", ["raquo"] = "»", ["times"] = "×", ["divide"] = "÷", ["deg"] = "°", ["euro"] = "€",
        ["yen"] = "¥", ["pound"] = "£", ["cent"] = "¢", ["sect"] = "§", ["para"] = "¶", ["larr"] = "←",
        ["rarr"] = "→", ["uarr"] = "↑", ["darr"] = "↓", ["ensp"] = "\u2002", ["emsp"] = "\u2003", ["thinsp"] = "\u2009",
        ["plusmn"] = "±", ["le"] = "≤", ["ge"] = "≥", ["ne"] = "≠", ["infin"] = "∞", ["shy"] = "",
    };

    private static readonly Dictionary<string, uint> NamedColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["black"] = 0x000000, ["white"] = 0xFFFFFF, ["red"] = 0xFF0000, ["green"] = 0x008000, ["blue"] = 0x0000FF,
        ["yellow"] = 0xFFFF00, ["gray"] = 0x808080, ["grey"] = 0x808080, ["silver"] = 0xC0C0C0, ["maroon"] = 0x800000,
        ["olive"] = 0x808000, ["lime"] = 0x00FF00, ["aqua"] = 0x00FFFF, ["cyan"] = 0x00FFFF, ["teal"] = 0x008080,
        ["navy"] = 0x000080, ["fuchsia"] = 0xFF00FF, ["magenta"] = 0xFF00FF, ["purple"] = 0x800080, ["orange"] = 0xFFA500,
        ["pink"] = 0xFFC0CB, ["brown"] = 0xA52A2A, ["gold"] = 0xFFD700, ["darkgray"] = 0xA9A9A9, ["darkgrey"] = 0xA9A9A9,
        ["lightgray"] = 0xD3D3D3, ["lightgrey"] = 0xD3D3D3, ["darkred"] = 0x8B0000, ["darkgreen"] = 0x006400,
        ["darkblue"] = 0x00008B, ["lightblue"] = 0xADD8E6, ["lightgreen"] = 0x90EE90, ["lightyellow"] = 0xFFFFE0,
        ["crimson"] = 0xDC143C, ["indigo"] = 0x4B0082, ["violet"] = 0xEE82EE, ["tomato"] = 0xFF6347, ["coral"] = 0xFF7F50,
        ["salmon"] = 0xFA8072, ["khaki"] = 0xF0E68C, ["beige"] = 0xF5F5DC, ["ivory"] = 0xFFFFF0, ["whitesmoke"] = 0xF5F5F5,
        ["dimgray"] = 0x696969, ["dimgrey"] = 0x696969, ["slategray"] = 0x708090, ["steelblue"] = 0x4682B4,
        ["royalblue"] = 0x4169E1, ["skyblue"] = 0x87CEEB, ["turquoise"] = 0x40E0D0, ["orchid"] = 0xDA70D6,
    };

    private sealed class Element
    {
        public string Name = "";
        public RichStyle Style;
        public bool Pre, Hidden, Skipped;
        public int Breaks;          // line breaks this block wants around itself
        public bool IsList, Ordered;
        public int Counter;         // next number of an ordered list
        public int Cells;           // cells seen in a table row
        // O(1) ancestor tracking so deeply nested lists/tables stay linear.
        public int ListDepth;
        public Element? ActiveList;
        public Element? ActiveRow;
    }

    /// <summary>Reads an HTML fragment.</summary>
    /// <param name="baseFontSize">The page's font size in logical units, which relative sizes build on.</param>
    public static RichText Parse(string html, double baseFontSize = 13)
    {
        if (!double.IsFinite(baseFontSize) || baseFontSize <= 0) baseFontSize = 13;
        var text = new StringBuilder();
        var spans = new List<RichSpan>();
        var stack = new List<Element> { new() { Name = "#root" } };
        int pendingBreaks = 0;
        bool trimmableSpace = false;
        // The first element with a background that opened before any text: if it also closes
        // after all the text, its background is the page's.
        Element? pageCandidate = null;
        uint pageBackground = 0;
        int candidateClosedAt = -1;

        Element Top() => stack[^1];
        bool AtLineStart() => text.Length == 0 || text[^1] == '\n';

        void Append(string value, RichStyle style)
        {
            if (value.Length == 0) return;
            int start = text.Length;
            text.Append(value);
            if (style == default) return;
            if (spans.Count > 0 && spans[^1] is var last && last.Start + last.Length == start && last.Style == style)
                spans[^1] = last with { Length = last.Length + value.Length };
            else
                spans.Add(new RichSpan(start, value.Length, style));
        }

        void RequestBreak(int lines)
        {
            if (text.Length > 0) pendingBreaks = Math.Max(pendingBreaks, lines);
        }

        void DropTrailingSpace()
        {
            if (!trimmableSpace || text.Length == 0 || text[^1] != ' ') return;
            text.Length--;
            if (spans.Count > 0 && spans[^1] is var last && last.Start + last.Length > text.Length)
            {
                if (last.Length <= 1) spans.RemoveAt(spans.Count - 1);
                else spans[^1] = last with { Length = last.Length - 1 };
            }
            trimmableSpace = false;
        }

        void FlushBreaks()
        {
            if (pendingBreaks == 0) return;
            DropTrailingSpace();
            int have = 0;
            while (have < text.Length && text[text.Length - 1 - have] == '\n') have++;
            for (int i = have; i < pendingBreaks; i++) text.Append('\n');
            pendingBreaks = 0;
            trimmableSpace = false;
        }

        void AppendText(string raw)
        {
            var top = Top();
            if (top.Hidden || top.Skipped) return;
            if (top.Pre)
            {
                // Line ends as they are; a line break right after <pre> is not part of the text.
                string value = raw.Replace("\r\n", "\n").Replace('\r', '\n');
                if (value.Length == 0) return;
                FlushBreaks();
                Append(value, top.Style);
                trimmableSpace = false;
                return;
            }

            var collapsed = new StringBuilder(raw.Length);
            foreach (char c in raw)
            {
                bool space = c is ' ' or '\t' or '\n' or '\r' or '\f';
                if (!space)
                {
                    collapsed.Append(c);
                    continue;
                }
                bool afterSpace = collapsed.Length > 0
                    ? collapsed[^1] == ' '
                    : pendingBreaks > 0 || AtLineStart() || text[^1] == '\t' || (trimmableSpace && text[^1] == ' ');
                if (!afterSpace) collapsed.Append(' ');
            }
            if (collapsed.Length == 0) return;
            FlushBreaks();
            Append(collapsed.ToString(), top.Style);
            trimmableSpace = collapsed[^1] == ' ';
        }

        void LineBreak()
        {
            if (Top().Hidden || Top().Skipped) return;
            FlushBreaks();
            DropTrailingSpace();
            text.Append('\n');
            trimmableSpace = false;
        }

        void Close(int index)
        {
            for (int i = stack.Count - 1; i >= index; i--)
            {
                var element = stack[i];
                if (ReferenceEquals(element, pageCandidate) && candidateClosedAt < 0)
                {
                    DropTrailingSpace();
                    candidateClosedAt = text.Length;
                }
                if (element.Breaks > 0 && !element.Hidden && !element.Skipped) RequestBreak(element.Breaks);
                stack.RemoveAt(i);
            }
        }

        void CloseOpen(params string[] names)
        {
            // Implied end tags: a new <li> ends the previous one, and so on. Never reaches out of the enclosing list or table.
            for (int i = stack.Count - 1; i > 0; i--)
            {
                string name = stack[i].Name;
                if (Array.IndexOf(names, name) >= 0) { Close(i); return; }
                if (name is "ul" or "ol" or "table" or "dl") return;
            }
        }

        int at = 0;
        while (at < html.Length)
        {
            int open = html.IndexOf('<', at);
            if (open < 0)
            {
                AppendText(DecodeEntities(html[at..]));
                break;
            }
            if (open > at) AppendText(DecodeEntities(html[at..open]));
            at = open;

            if (string.CompareOrdinal(html, at, "<!--", 0, 4) == 0)
            {
                int end = html.IndexOf("-->", at + 4, StringComparison.Ordinal);
                at = end < 0 ? html.Length : end + 3;
                continue;
            }
            if (at + 1 < html.Length && html[at + 1] is '!' or '?')
            {
                int end = html.IndexOf('>', at);
                at = end < 0 ? html.Length : end + 1;
                continue;
            }

            bool closing = at + 1 < html.Length && html[at + 1] == '/';
            int nameStart = at + (closing ? 2 : 1), nameEnd = nameStart;
            while (nameEnd < html.Length && (char.IsAsciiLetterOrDigit(html[nameEnd]) || html[nameEnd] is ':' or '-')) nameEnd++;
            if (nameEnd == nameStart || !char.IsAsciiLetter(html[nameStart]))
            {
                // A lone "<" is text.
                AppendText("<");
                at++;
                continue;
            }
            string tag = html[nameStart..nameEnd].ToLowerInvariant();
            int tagEnd = FindTagEnd(html, nameEnd);
            string attributes = html[nameEnd..Math.Min(tagEnd, html.Length)];
            at = Math.Min(tagEnd + 1, html.Length);

            if (closing)
            {
                for (int i = stack.Count - 1; i > 0; i--)
                {
                    if (stack[i].Name != tag) continue;
                    Close(i);
                    break;
                }
                continue;
            }

            var parent = Top();
            if (parent.Skipped) continue;

            // Implied end tags.
            switch (tag)
            {
                case "p": CloseOpen("p"); break;
                case "li": CloseOpen("li"); break;
                case "tr": CloseOpen("tr", "td", "th"); break;
                case "td" or "th": CloseOpen("td", "th"); break;
                case "dt" or "dd": CloseOpen("dt", "dd"); break;
            }
            parent = Top();

            if (tag == "br")
            {
                LineBreak();
                continue;
            }

            var element = new Element
            {
                Name = tag,
                Style = parent.Style,
                Pre = parent.Pre,
                Hidden = parent.Hidden,
                ListDepth = parent.ListDepth,
                ActiveList = parent.ActiveList,
                ActiveRow = tag == "tr" ? null : parent.ActiveRow,
            };
            if (tag == "tr") element.ActiveRow = element;
            if (SkippedElements.Contains(tag)) element.Skipped = true;
            double parentSize = parent.Style.FontSize > 0 ? parent.Style.FontSize : baseFontSize;
            var style = element.Style;

            switch (tag)
            {
                case "b" or "strong" or "th": style = style with { Bold = true }; break;
                case "i" or "em" or "cite" or "var" or "dfn": style = style with { Italic = true }; break;
                case "u" or "ins": style = style with { Underline = true }; break;
                case "s" or "strike" or "del": style = style with { Strike = true }; break;
                case "code" or "tt" or "kbd" or "samp": style = style with { FontFamily = MonospaceFamily }; break;
                case "pre": style = style with { FontFamily = MonospaceFamily }; element.Pre = true; break;
                case "h1": style = style with { Bold = true, FontSize = ClampFontSize(parentSize * 2) }; break;
                case "h2": style = style with { Bold = true, FontSize = ClampFontSize(parentSize * 1.5) }; break;
                case "h3": style = style with { Bold = true, FontSize = ClampFontSize(parentSize * 1.17) }; break;
                case "h4": style = style with { Bold = true }; break;
                case "h5": style = style with { Bold = true, FontSize = ClampFontSize(parentSize * 0.83) }; break;
                case "h6": style = style with { Bold = true, FontSize = ClampFontSize(parentSize * 0.67) }; break;
                case "small": style = style with { FontSize = ClampFontSize(parentSize * 0.83) }; break;
                case "big": style = style with { FontSize = ClampFontSize(parentSize * 1.17) }; break;
                case "ul":
                    element.IsList = true;
                    element.ListDepth = parent.ListDepth + 1;
                    element.ActiveList = element;
                    break;
                case "ol":
                    element.IsList = true;
                    element.Ordered = true;
                    element.ListDepth = parent.ListDepth + 1;
                    element.ActiveList = element;
                    element.Counter = int.TryParse(Attribute(attributes, "start"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int first) ? first : 1;
                    break;
                case "font":
                    if (Attribute(attributes, "color") is { } fontColor && CssColor(fontColor) is { } parsedFontColor) style = style with { Color = parsedFontColor };
                    if (Attribute(attributes, "face") is { Length: > 0 } face) style = style with { FontFamily = Family(face) ?? style.FontFamily };
                    if (int.TryParse(Attribute(attributes, "size"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int fontSize))
                        style = style with { FontSize = Math.Clamp(fontSize, 1, 7) switch { 1 => 10, 2 => 13, 3 => 16, 4 => 18, 5 => 24, 6 => 32, _ => 48 } };
                    break;
            }

            uint? ownBackground = null;
            if (Attribute(attributes, "bgcolor") is { } bgcolor && CssColor(bgcolor) is { } parsedBgcolor)
            {
                style = style with { Background = parsedBgcolor };
                ownBackground = parsedBgcolor;
            }
            if (Attribute(attributes, "style") is { } css)
                ApplyCss(css, ref style, element, parentSize, ref ownBackground);
            if (Attribute(attributes, "hidden") is not null) element.Hidden = true;
            element.Style = style;

            bool nestedList = element.IsList && parent.ListDepth > 0;
            element.Breaks = ParagraphBlocks.Contains(tag) && !nestedList ? 2 : LineBlocks.Contains(tag) || ParagraphBlocks.Contains(tag) ? 1 : 0;
            if (element.Breaks > 0 && !element.Hidden && !element.Skipped) RequestBreak(element.Breaks);

            if (pageCandidate is null && ownBackground is { } candidate && text.Length == 0 && !element.Hidden && !element.Skipped)
            {
                pageCandidate = element;
                pageBackground = candidate;
            }

            if (!element.Hidden && !element.Skipped)
            {
                if (tag == "li")
                {
                    int depth = parent.ListDepth;
                    var list = parent.ActiveList;
                    string bullet = list is { Ordered: true } ? list.Counter++.ToString(CultureInfo.InvariantCulture) + ". " : "• ";
                    FlushBreaks();
                    int indent = Math.Clamp(depth - 1, 0, MaxIndentLevels) * 4;
                    // The marker is in the page's look, not the item's.
                    Append(indent > 0 ? new string(' ', indent) + bullet : bullet, default);
                    // Blank space after the marker collapses away.
                    trimmableSpace = true;
                }
                else if (tag is "td" or "th")
                {
                    var row = parent.ActiveRow;
                    if (row is not null && row.Cells++ > 0)
                    {
                        FlushBreaks();
                        DropTrailingSpace();
                        Append("\t", default);
                        trimmableSpace = false;
                    }
                }
            }

            bool selfClosed = attributes.TrimEnd().EndsWith('/');
            if (VoidElements.Contains(tag) || selfClosed)
            {
                if (element.Breaks > 0) RequestBreak(element.Breaks);
                continue;
            }
            // What is nested deeper counts as part of the element it is in: every end tag looks through all that are open.
            if (stack.Count < MaxDepth) stack.Add(element);

            // Raw-text elements: nothing inside is markup.
            if (tag is "script" or "style")
            {
                int end = html.IndexOf("</" + tag, at, StringComparison.OrdinalIgnoreCase);
                at = end < 0 ? html.Length : end;
            }
            // A line break straight after <pre> is not shown.
            else if (tag == "pre")
            {
                if (at < html.Length && html[at] == '\r') at++;
                if (at < html.Length && html[at] == '\n') at++;
            }
        }

        // What is still open closes at the end of the text.
        string result = text.ToString();
        int length = result.Length;
        while (length > 0 && (char.IsWhiteSpace(result[length - 1]) && result[length - 1] != '\u00A0')) length--;
        result = result[..length];

        uint? page = pageCandidate is not null && (candidateClosedAt < 0 || candidateClosedAt >= length) ? pageBackground : null;
        var merged = new List<RichSpan>(spans.Count);
        foreach (var raw in spans)
        {
            if (raw.Start >= length) break;
            var span = raw.Start + raw.Length > length ? raw with { Length = length - raw.Start } : raw;
            if (page is { } pageColor && span.Style.Background == pageColor)
            {
                var plain = span.Style with { Background = null };
                if (plain == default) continue;
                span = span with { Style = plain };
            }
            if (merged.Count > 0 && merged[^1] is var last && last.Start + last.Length == span.Start && last.Style == span.Style)
                merged[^1] = last with { Length = last.Length + span.Length };
            else
                merged.Add(span);
        }
        return new RichText { Text = result, Spans = merged, PageBackground = page };
    }

    private static double ClampFontSize(double size) => Math.Clamp(size, MinFontSize, MaxFontSize);

    // The ">" that ends a tag, not one inside a quoted attribute value. A quote opens a value only straight after the "=".
    private static int FindTagEnd(string html, int from)
    {
        for (int i = from; i < html.Length; i++)
        {
            if (html[i] == '>') return i;
            if (html[i] != '=') continue;
            do i++; while (i < html.Length && char.IsWhiteSpace(html[i]));
            if (i < html.Length && html[i] is '"' or '\'')
            {
                i = html.IndexOf(html[i], i + 1);
                if (i < 0) break;
            }
            else
            {
                while (i < html.Length && html[i] != '>' && !char.IsWhiteSpace(html[i])) i++;
                i--;
            }
        }
        return html.Length;
    }

    /// <summary>The value of an attribute in a tag's attribute text; "" for one without a value; null when absent.</summary>
    private static string? Attribute(string attributes, string name)
    {
        int i = 0;
        while (i < attributes.Length)
        {
            while (i < attributes.Length && (char.IsWhiteSpace(attributes[i]) || attributes[i] == '/')) i++;
            int keyStart = i;
            while (i < attributes.Length && !char.IsWhiteSpace(attributes[i]) && attributes[i] is not ('=' or '/')) i++;
            if (i == keyStart) { i++; continue; }
            string key = attributes[keyStart..i];
            while (i < attributes.Length && char.IsWhiteSpace(attributes[i])) i++;
            string value = "";
            if (i < attributes.Length && attributes[i] == '=')
            {
                i++;
                while (i < attributes.Length && char.IsWhiteSpace(attributes[i])) i++;
                if (i < attributes.Length && attributes[i] is '"' or '\'')
                {
                    char quote = attributes[i++];
                    int end = attributes.IndexOf(quote, i);
                    if (end < 0) end = attributes.Length;
                    value = attributes[i..end];
                    i = Math.Min(end + 1, attributes.Length);
                }
                else
                {
                    int start = i;
                    while (i < attributes.Length && !char.IsWhiteSpace(attributes[i])) i++;
                    value = attributes[start..i];
                }
            }
            if (key.Equals(name, StringComparison.OrdinalIgnoreCase)) return DecodeEntities(value);
        }
        return null;
    }

    private static void ApplyCss(string css, ref RichStyle style, Element element, double parentSize, ref uint? ownBackground)
    {
        foreach (string raw in SplitDeclarations(css))
        {
            string declaration = raw.Trim();
            int colon = declaration.IndexOf(':');
            if (colon <= 0) continue;
            string property = declaration[..colon].Trim().ToLowerInvariant();
            string value = declaration[(colon + 1)..].Trim();
            int important = value.IndexOf("!important", StringComparison.OrdinalIgnoreCase);
            if (important >= 0) value = value[..important].Trim();
            if (value.Length == 0) continue;
            string lower = value.ToLowerInvariant();

            switch (property)
            {
                case "color":
                    if (CssColor(value) is { } color) style = style with { Color = color };
                    break;
                case "background-color":
                case "background":
                    // The shorthand may carry more than a colour; the colour is one of its words.
                    uint? background = CssColor(value);
                    if (background is null && property == "background")
                        foreach (string word in SplitOutsideParentheses(value))
                            if ((background = CssColor(word)) is not null) break;
                    if (background is { } b)
                    {
                        style = style with { Background = b };
                        ownBackground = b;
                    }
                    else if (lower is "transparent" or "none")
                    {
                        style = style with { Background = null };
                    }
                    break;
                case "font-size":
                    if (FontSize(lower, parentSize) is { } size) style = style with { FontSize = size };
                    break;
                case "font-family":
                    if (Family(value) is { } family) style = style with { FontFamily = family };
                    break;
                case "font-weight":
                    bool? bold = lower switch
                    {
                        "bold" or "bolder" => true,
                        "normal" or "lighter" => false,
                        _ => double.TryParse(lower, NumberStyles.Float, CultureInfo.InvariantCulture, out double weight) && double.IsFinite(weight) ? weight >= 600 : null,
                    };
                    if (bold is { } isBold) style = style with { Bold = isBold };
                    break;
                case "font-style":
                    style = style with { Italic = lower.StartsWith("italic", StringComparison.Ordinal) || lower.StartsWith("oblique", StringComparison.Ordinal) };
                    break;
                case "text-decoration":
                case "text-decoration-line":
                    if (lower.Contains("underline")) style = style with { Underline = true };
                    if (lower.Contains("line-through")) style = style with { Strike = true };
                    if (lower.StartsWith("none", StringComparison.Ordinal)) style = style with { Underline = false, Strike = false };
                    break;
                case "white-space":
                    element.Pre = lower is "pre" or "pre-wrap" or "break-spaces";
                    break;
                case "display":
                    if (lower == "none") element.Hidden = true;
                    break;
                case "visibility":
                    if (lower is "hidden" or "collapse") element.Hidden = true;
                    break;
            }
        }
    }

    // Splits CSS declarations on ';' outside quotes and parentheses (e.g. data: URLs).
    private static IEnumerable<string> SplitDeclarations(string css)
    {
        char quote = '\0';
        int depth = 0, start = 0;
        for (int i = 0; i <= css.Length; i++)
        {
            if (i < css.Length)
            {
                char c = css[i];
                if (quote != '\0')
                {
                    if (c == quote) quote = '\0';
                    continue;
                }
                if (c is '"' or '\'') { quote = c; continue; }
                if (c == '(') { depth++; continue; }
                if (c == ')') { depth = Math.Max(0, depth - 1); continue; }
                if (c != ';' || depth > 0) continue;
            }
            if (i > start) yield return css[start..i];
            start = i + 1;
        }
    }

    private static IEnumerable<string> SplitOutsideParentheses(string value)
    {
        int depth = 0, start = 0;
        for (int i = 0; i <= value.Length; i++)
        {
            if (i < value.Length && value[i] == '(') depth++;
            else if (i < value.Length && value[i] == ')') depth = Math.Max(0, depth - 1);
            else if (i == value.Length || (depth == 0 && char.IsWhiteSpace(value[i])))
            {
                if (i > start) yield return value[start..i];
                start = i + 1;
            }
        }
    }

    /// <summary>A CSS colour as 0xRRGGBB; null for one that is not understood or is fully transparent.</summary>
    public static uint? CssColor(string value)
    {
        value = value.Trim();
        if (value.Length == 0) return null;
        if (value[0] == '#')
        {
            string hex = value[1..];
            if (hex.Length is 3 or 4) hex = string.Concat(hex.Select(c => new string(c, 2)));
            if (hex.Length == 8)
            {
                if (!uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint rgba)) return null;
                return (rgba & 0xFF) == 0 ? null : rgba >> 8;
            }
            return hex.Length == 6 && uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint rgb) ? rgb : null;
        }

        int open = value.IndexOf('(');
        if (open > 0 && value.EndsWith(')') && value[..open].Trim().ToLowerInvariant() is "rgb" or "rgba")
        {
            string[] parts = value[(open + 1)..^1].Split([',', ' ', '/'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length is not (3 or 4)) return null;
            Span<int> channels = stackalloc int[3];
            for (int i = 0; i < 3; i++)
            {
                bool percent = parts[i].EndsWith('%');
                if (!double.TryParse(percent ? parts[i][..^1] : parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out double channel)
                    || !double.IsFinite(channel))
                    return null;
                channels[i] = (int)Math.Clamp(Math.Round(percent ? channel * 255 / 100 : channel), 0, 255);
            }
            if (parts.Length == 4)
            {
                bool percent = parts[3].EndsWith('%');
                if (!double.TryParse(percent ? parts[3][..^1] : parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double alpha)
                    || !double.IsFinite(alpha) || alpha <= 0)
                    return null;
            }
            return (uint)((channels[0] << 16) | (channels[1] << 8) | channels[2]);
        }
        return NamedColors.TryGetValue(value, out uint named) ? named : null;
    }

    private static double? FontSize(string value, double parentSize)
    {
        double? size = value switch
        {
            "xx-small" => 9,
            "x-small" => 10,
            "small" => 13,
            "medium" => 16,
            "large" => 18,
            "x-large" => 24,
            "xx-large" => 32,
            "smaller" => parentSize * 0.83,
            "larger" => parentSize * 1.2,
            _ => null,
        };
        if (size is { } kw) return ClampFontSize(kw);

        int unit = value.Length;
        while (unit > 0 && !(char.IsAsciiDigit(value[unit - 1]) || value[unit - 1] == '.')) unit--;
        if (!double.TryParse(value[..unit], NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
            || !double.IsFinite(number) || number <= 0)
            return null;
        size = value[unit..].Trim() switch
        {
            "px" or "" => number,
            "pt" => number * 96 / 72,
            "em" or "rem" => number * parentSize,
            "%" => number * parentSize / 100,
            _ => null,
        };
        return size is { } s ? ClampFontSize(s) : null;
    }

    // The first family of the list that names a real font; generic names give the page's font or the monospaced one.
    private static string? Family(string value)
    {
        foreach (string part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string name = part.Trim('"', '\'', ' ');
            if (name.Length == 0) continue;
            switch (name.ToLowerInvariant())
            {
                case "monospace" or "ui-monospace": return MonospaceFamily;
                case "serif" or "sans-serif" or "system-ui" or "ui-sans-serif" or "ui-serif" or "cursive" or "fantasy" or "inherit" or "initial"
                    or "-apple-system" or "blinkmacsystemfont":
                    continue;
                default: return name;
            }
        }
        return null;
    }

    /// <summary>Replaces character references (&amp;amp; &amp;#169; &amp;#xA9;) with their characters; unknown ones stay as written.</summary>
    public static string DecodeEntities(string text)
    {
        int amp = text.IndexOf('&');
        if (amp < 0) return text;
        var result = new StringBuilder(text.Length);
        int at = 0;
        while (amp >= 0)
        {
            result.Append(text, at, amp - at);
            int searchLen = Math.Min(12, text.Length - amp - 1);
            int end = searchLen > 0 ? text.IndexOf(';', amp + 1, searchLen) : -1;
            string? replacement = null;
            if (end > amp + 1)
            {
                string name = text[(amp + 1)..end];
                if (name[0] == '#')
                {
                    bool hex = name.Length > 1 && name[1] is 'x' or 'X';
                    if (int.TryParse(hex ? name[2..] : name[1..], hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out int code)
                        && code is > 0 and <= 0x10FFFF and not (>= 0xD800 and <= 0xDFFF))
                        replacement = char.ConvertFromUtf32(code);
                }
                else if (Entities.TryGetValue(name, out string? named))
                {
                    replacement = named;
                }
            }
            if (replacement is not null)
            {
                result.Append(replacement);
                at = end + 1;
            }
            else
            {
                result.Append('&');
                at = amp + 1;
            }
            amp = text.IndexOf('&', at);
        }
        result.Append(text, at, text.Length - at);
        return result.ToString();
    }
}
