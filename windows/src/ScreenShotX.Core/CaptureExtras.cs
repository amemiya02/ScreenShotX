using System.Globalization;
using System.Text;

namespace ScreenShotX.Core;

/// <summary>
/// The colour value under the pointer as text (spec 01 §1.6). The magnifier shows it, C copies
/// it, and Shift goes through the formats the settings list (<c>colorFormats</c>).
/// </summary>
public static class ColorFormats
{
    public static readonly string[] Known = ["rgb", "hex", "hsv", "hsl", "hsi"];

    /// <summary>The formats of the setting that this build knows, each once, in order; RGB when none is left.</summary>
    public static IReadOnlyList<string> Usable(IEnumerable<string> configured)
    {
        var result = new List<string>();
        foreach (string name in configured)
        {
            string format = name.Trim().ToLowerInvariant();
            if (Array.IndexOf(Known, format) >= 0 && !result.Contains(format)) result.Add(format);
        }
        if (result.Count == 0) result.Add("rgb");
        return result;
    }

    /// <param name="rgb">The colour as 0xRRGGBB.</param>
    /// <param name="format">One of <see cref="Known"/>; anything else is shown as RGB.</param>
    public static string Format(uint rgb, string format, bool uppercaseHex = false, bool omitHash = false)
    {
        int r = (int)((rgb >> 16) & 0xFF), g = (int)((rgb >> 8) & 0xFF), b = (int)(rgb & 0xFF);
        switch (format)
        {
            case "hex":
                return (omitHash ? "" : "#") + (rgb & 0xFFFFFF).ToString(uppercaseHex ? "X6" : "x6", CultureInfo.InvariantCulture);
            case "hsv":
            {
                var (h, max, min) = Hue(r, g, b);
                double s = max == 0 ? 0 : (max - min) / (double)max;
                return Triple("hsv", h, s, max / 255.0);
            }
            case "hsl":
            {
                var (h, max, min) = Hue(r, g, b);
                double l = (max + min) / 510.0;
                double s = max == min ? 0 : (max - min) / 255.0 / (1 - Math.Abs(2 * l - 1));
                return Triple("hsl", h, s, l);
            }
            case "hsi":
            {
                var (h, _, min) = Hue(r, g, b);
                double i = (r + g + b) / 765.0;
                double s = i == 0 ? 0 : 1 - min / 255.0 / i;
                return Triple("hsi", h, s, i);
            }
            default:
                return $"{r}, {g}, {b}";
        }
    }

    // Saturation and the third value go from 0 to 100 (spec 01 §1.6).
    private static string Triple(string name, int hue, double saturation, double third) =>
        string.Create(CultureInfo.InvariantCulture, $"{name}({hue}, {Percent(saturation)}, {Percent(third)})");

    private static int Percent(double value) => (int)Math.Round(Math.Clamp(value, 0, 1) * 100, MidpointRounding.AwayFromZero);

    /// <summary>The hue in whole degrees, 0 to 359; the hue of a gray is 0.</summary>
    private static (int Hue, int Max, int Min) Hue(int r, int g, int b)
    {
        int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        if (max == min) return (0, max, min);
        double d = max - min, h;
        if (max == r) h = (g - b) / d % 6;
        else if (max == g) h = (b - r) / d + 2;
        else h = (r - g) / d + 4;
        int degrees = (int)Math.Round(h * 60, MidpointRounding.AwayFromZero);
        return (((degrees % 360) + 360) % 360, max, min);
    }
}

/// <summary>Where a picture goes on a printed page (spec 04 §4.7, output target <c>print</c>).</summary>
public static class PrintLayout
{
    /// <summary>
    /// The picture at its natural size, made smaller if the page cannot hold it, in the middle of
    /// the page. It is never made larger, and it keeps its proportions.
    /// </summary>
    /// <param name="imageWidth">Width of the picture in pixels.</param>
    /// <param name="imageHeight">Height of the picture in pixels.</param>
    /// <param name="imageDpi">Pixels of the picture per inch: 96 times the scale factor of the screen it came from.</param>
    /// <param name="pageWidth">Width of the printable area in the printer's dots.</param>
    /// <param name="pageHeight">Height of the printable area in the printer's dots.</param>
    /// <param name="printerDpiX">The printer's dots per inch across.</param>
    /// <param name="printerDpiY">The printer's dots per inch down.</param>
    /// <returns>The picture's place inside the printable area, in the printer's dots; empty when there is nothing to print on.</returns>
    public static RectI Fit(int imageWidth, int imageHeight, double imageDpi, int pageWidth, int pageHeight, int printerDpiX, int printerDpiY)
    {
        if (imageWidth <= 0 || imageHeight <= 0 || pageWidth <= 0 || pageHeight <= 0 || printerDpiX <= 0 || printerDpiY <= 0) return default;
        if (!(imageDpi > 0)) imageDpi = 96;
        double width = imageWidth / imageDpi * printerDpiX, height = imageHeight / imageDpi * printerDpiY;
        double shrink = Math.Min(1, Math.Min(pageWidth / width, pageHeight / height));
        int w = Math.Clamp((int)Math.Round(width * shrink), 1, pageWidth), h = Math.Clamp((int)Math.Round(height * shrink), 1, pageHeight);
        return new RectI((pageWidth - w) / 2, (pageHeight - h) / 2, w, h);
    }
}

/// <summary>Turns what the system's text recognition returns into the text that is copied (spec 01 §1.10).</summary>
public static class OcrText
{
    /// <summary>
    /// The lines joined, top to bottom. The recognizer puts a space between any two words, and
    /// in Chinese, Japanese and Korean every character is a word: those spaces are taken out
    /// again. Empty lines are dropped. Empty when nothing was recognized.
    /// </summary>
    public static string Join(IEnumerable<string> lines)
    {
        var result = new StringBuilder();
        foreach (string line in lines)
        {
            string cleaned = Clean(line);
            if (cleaned.Length == 0) continue;
            if (result.Length > 0) result.Append('\n');
            result.Append(cleaned);
        }
        return result.ToString();
    }

    /// <summary>One line without the spaces that only separate two characters of a script written without spaces.</summary>
    public static string Clean(string line)
    {
        line = line.Trim();
        var result = new StringBuilder(line.Length);
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == ' ' && result.Length > 0 && i + 1 < line.Length && (Unspaced(result[^1]) && Unspaced(line[i + 1]))) continue;
            // Never two spaces in a row.
            if (c == ' ' && result.Length > 0 && result[^1] == ' ') continue;
            result.Append(c);
        }
        return result.ToString();
    }

    /// <summary>Characters of scripts that do not put spaces between words, and their punctuation.</summary>
    private static bool Unspaced(char c) =>
        c is >= '⺀' and <= '鿿'      // CJK radicals, kana, CJK punctuation, ideographs
            or >= '가' and <= '힯'    // Hangul syllables
            or >= '豈' and <= '﫿'    // compatibility ideographs
            or >= '＀' and <= '￯';   // full-width forms
}

/// <summary>A size typed for the selection (spec 01 §1.4, "Size and shape").</summary>
public static class RegionSize
{
    /// <summary>
    /// Reads "W × H": two whole numbers with ×, x, *, a comma or just a space between them; a
    /// "px" after either is ignored. False for anything else, or a side outside 1 to 100000.
    /// </summary>
    public static bool TryParse(string? text, out int width, out int height)
    {
        width = height = 0;
        if (text is null) return false;
        var parts = text.ToLowerInvariant().Replace("px", " ")
            .Split(['×', 'x', '*', ',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return parts.Length == 2 &&
               int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out width) &&
               int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out height) &&
               width is >= 1 and <= RegionPreset.MaxSide && height is >= 1 and <= RegionPreset.MaxSide;
    }
}

/// <summary>Draws a freehand stroke as a smooth curve instead of a chain of straight pieces (spec 02 §2.2).</summary>
public static class StrokeSmoothing
{
    /// <summary>
    /// The stroke without the points that lie closer than <paramref name="minDistance"/> to the
    /// one kept before them: the jitter of a slow hand. The first and the last point stay.
    /// </summary>
    public static IReadOnlyList<PointF2> Thin(IReadOnlyList<PointF2> points, float minDistance)
    {
        if (points.Count <= 2 || minDistance <= 0) return points;
        var kept = new List<PointF2>(points.Count) { points[0] };
        float min = minDistance * minDistance;
        for (int i = 1; i < points.Count - 1; i++)
        {
            float dx = points[i].X - kept[^1].X, dy = points[i].Y - kept[^1].Y;
            if (dx * dx + dy * dy >= min) kept.Add(points[i]);
        }
        kept.Add(points[^1]);
        return kept;
    }

    /// <summary>
    /// The curve through a stroke as quadratic Bézier pieces, starting at the first point: each
    /// inner point is a control point and the pieces meet halfway between two points, so the
    /// curve has no corners; the last piece ends at the last point. A stroke of two points is
    /// one straight piece. Empty for fewer than two points.
    /// </summary>
    public static IReadOnlyList<(PointF2 Control, PointF2 End)> Curve(IReadOnlyList<PointF2> points)
    {
        var pieces = new List<(PointF2, PointF2)>();
        if (points.Count < 2) return pieces;
        for (int i = 1; i < points.Count - 1; i++)
        {
            var end = i == points.Count - 2 ? points[i + 1] : new PointF2((points[i].X + points[i + 1].X) / 2, (points[i].Y + points[i + 1].Y) / 2);
            pieces.Add((points[i], end));
        }
        if (points.Count == 2) pieces.Add((points[1], points[1]));
        return pieces;
    }
}

/// <summary>Stepping between an interface element, its parents and its children with the wheel (spec 01 §1.5).</summary>
public static class ElementSteps
{
    /// <summary>
    /// The elements under the pointer from the window down to the smallest one, without
    /// repetitions: a child that covers exactly what its parent covers would make a step look
    /// like nothing happened. Rectangles that do not contain the point or leave the limit are cut
    /// to it or dropped.
    /// </summary>
    public static List<RectI> Chain(RectI? window, IEnumerable<RectI> elements, PointI pointer, RectI limit)
    {
        var chain = new List<RectI>();
        void Add(RectI rect)
        {
            var clipped = rect.Intersect(limit);
            if (clipped.IsEmpty || !clipped.Contains(pointer)) return;
            if (chain.Count > 0 && chain[^1] == clipped) return;
            chain.Add(clipped);
        }
        if (window is { } w) Add(w);
        foreach (var element in elements) Add(element);
        return chain;
    }

    /// <summary>
    /// The element to offer after the wheel was turned: up (positive) goes to the parent, down
    /// to the child. <paramref name="current"/> is what is offered now; when it is not in the
    /// chain the smallest element counts as current. Null for an empty chain.
    /// </summary>
    public static RectI? Step(IReadOnlyList<RectI> chain, RectI? current, int notches)
    {
        if (chain.Count == 0) return null;
        int index = chain.Count - 1;
        if (current is { } now)
            for (int i = 0; i < chain.Count; i++)
                if (chain[i] == now) index = i;
        return chain[Math.Clamp(index - notches, 0, chain.Count - 1)];
    }
}

/// <summary>
/// Windows: keeps a press of the Windows key on its own from opening the Start menu while a
/// capture is open, without touching combinations with that key (spec 05 §5.1). The Start menu
/// opens when the key goes down and up with nothing in between, so something is put in between.
/// </summary>
public sealed class WinKeyGuard
{
    private bool _down;

    /// <summary>
    /// Tells the guard about a key event. Returns true when a harmless key press has to be sent
    /// now: at the moment a Windows key goes down, once per press (not for auto-repeat).
    /// </summary>
    public bool OnKey(bool isWindowsKey, bool down)
    {
        if (!isWindowsKey) return false;
        bool first = down && !_down;
        _down = down;
        return first;
    }
}

/// <summary>Where the label with a toolbar button's name goes (spec 02 §2.7).</summary>
public static class TooltipPlacement
{
    /// <summary>
    /// Centred under the toolbar below the button; above the toolbar when there is no room
    /// below; never outside the screen.
    /// </summary>
    public static RectI Place(RectI button, RectI bar, int width, int height, int gap, RectI screen)
    {
        int x = button.Left + (button.Width - width) / 2;
        int y = bar.Bottom + gap;
        if (y + height > screen.Bottom) y = bar.Top - gap - height;
        x = Math.Clamp(x, screen.Left, Math.Max(screen.Left, screen.Right - width));
        y = Math.Clamp(y, screen.Top, Math.Max(screen.Top, screen.Bottom - height));
        return new RectI(x, y, width, height);
    }
}

/// <summary>Windows: the lists of programs in the settings (<c>detectExcludeProcesses</c>, <c>detectConservativeProcesses</c>).</summary>
public static class ProcessList
{
    /// <summary>
    /// Whether a program is on a list. Names are file names, compared without regard to case;
    /// the ".exe" may be left out on either side, and a whole path counts by its file name.
    /// </summary>
    public static bool Contains(IEnumerable<string> list, string? program)
    {
        string name = Name(program);
        if (name.Length == 0) return false;
        foreach (string entry in list)
            if (string.Equals(Name(entry), name, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static string Name(string? program)
    {
        if (string.IsNullOrWhiteSpace(program)) return "";
        string name = program.Trim().Trim('"');
        int slash = name.LastIndexOfAny(['\\', '/']);
        if (slash >= 0) name = name[(slash + 1)..];
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }
}
