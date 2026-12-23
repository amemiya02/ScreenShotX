using ScreenShotX.App.Capture;

namespace ScreenShotX.App.Pin;

/// <summary>
/// Something that can be pinned: an image, plus the text it was made from when there is one.
/// This is where clipboard content is turned into images (spec 03 §3.2).
/// </summary>
internal sealed record PinContent(byte[] Pixels, int Width, int Height, string? SourceText, PinKind Kind = PinKind.Image)
{
    private const float CardWidthDip = 150f, CardSwatchDip = 84f;

    /// <summary>The animation the picture is the first frame of, when it came from an animated image file.</summary>
    public PinAnimation? Animation { get; init; }

    /// <summary>The image file the picture was read from, when it was a copied or dropped file.</summary>
    public string? FilePath { get; init; }

    /// <summary>
    /// What the clipboard or a drag holds, in the order of <see cref="ClipboardRules.Order"/>
    /// (spec 03 §3.9): a picture as it is; text that is a colour value as a colour card; and,
    /// while text is turned into pictures, copied HTML laid out as rich text and other text
    /// rendered plainly; files, as images where they are images and as their paths otherwise.
    /// </summary>
    /// <param name="dropped">The content was dropped on a pin (spec 03 §3.3): image files among it come first, and other files are left out.</param>
    public static IEnumerable<PinContent> From(OfferedContent offered, float scale, bool dropped = false)
    {
        var settings = AppSettings.Current;
        if (dropped)
        {
            bool any = false;
            foreach (var image in FromFiles(offered.Files, scale, pathAsText: false))
            {
                any = true;
                yield return image;
            }
            if (any) yield break;
        }
        foreach (var pick in ClipboardRules.Order(offered.Picture is not null, offered.Text is { } t && ColorText.TryParse(t, out _),
                     offered.Html is not null, offered.Text is not null, !dropped && offered.Files.Count > 0, settings))
        {
            if (pick == ClipboardPick.Files)
            {
                foreach (var file in FromFiles(offered.Files, scale, ClipboardRules.PinsFilePaths(settings))) yield return file;
                yield break;
            }
            var content = pick switch
            {
                ClipboardPick.Image => new PinContent(offered.Picture!.Pixels, offered.Picture.Width, offered.Picture.Height, null),
                ClipboardPick.Color => FromText(offered.Text!, scale),
                ClipboardPick.Html => FromHtml(offered.Html!, offered.Text, scale),
                _ => FromText(offered.Text!, scale, detectColor: false),
            };
            if (content is not null)
            {
                yield return content;
                yield break;
            }
        }
    }

    /// <summary>Files as <see cref="FromFile"/> reads them, each only when its turn comes.</summary>
    public static IEnumerable<PinContent> FromFiles(IReadOnlyList<string> files, float scale, bool pathAsText) =>
        files.Select(file => FromFile(file, scale, pathAsText)).OfType<PinContent>();

    /// <summary>
    /// Copied HTML as a picture of formatted text. The text kept with the pin, for "copy text",
    /// is the plain text the program copied along with the HTML, or else the HTML's own text.
    /// </summary>
    public static PinContent? FromHtml(string html, string? plainText, float scale)
    {
        var rich = HtmlSubset.Parse(html, AppSettings.Current.TextPinFontSize);
        return TextImage.Render(rich, scale, out int w, out int h) is { } pixels
            ? new PinContent(pixels, w, h, plainText ?? rich.Text, PinKind.Text)
            : null;
    }

    /// <param name="detectColor">
    /// Make a colour card when the text is a colour value. Only clipboard content is checked;
    /// text given on the command line is always pinned as text (spec 04 §4.7).
    /// </param>
    public static PinContent? FromText(string text, float scale, bool detectColor = true)
    {
        if (detectColor && ColorText.TryParse(text, out uint rgb)) return ColorCard(rgb, text, scale);
        return TextImage.Render(text, scale, out int w, out int h) is { } pixels ? new PinContent(pixels, w, h, text, PinKind.Text) : null;
    }

    /// <summary>An image file as an image, animated if the file is; any other file as its path (spec 03 §3.2).</summary>
    /// <param name="pathAsText">Whether a file that is not an image is pinned as its path, or not at all.</param>
    public static PinContent? FromFile(string path, float scale, bool pathAsText = true)
    {
        if (PinAnimation.Load(path) is { } animation)
            return new PinContent(animation.Frames[0], animation.Width, animation.Height, null) { Animation = animation, FilePath = path };
        if (ImageCodec.Load(path, out int w, out int h, keepAlpha: true) is { } pixels) return new PinContent(pixels, w, h, null) { FilePath = path };
        return pathAsText ? FromPath(path, scale) : null;
    }

    /// <summary>
    /// What a saved pin shows, turned and mirrored as its record says (spec 03 §3.10). Null when
    /// its image is missing or damaged. Used on worker threads.
    /// </summary>
    public static PinContent? Stored(string folder, PinRecord record)
    {
        var orientation = PinOrientation.From(record.QuarterTurns, record.FlippedHorizontally, record.FlippedVertically);
        // Without its animation the pin is the still picture. One that cannot be opened just now is no reason to lose it: that throws.
        if (record.AnimationFile is { } file && Path.Combine(folder, file) is var path && File.Exists(path)
            && PinAnimation.Load(File.ReadAllBytes(path)) is { } stored)
        {
            var animation = stored.Oriented(orientation);
            return new PinContent(animation.Frames[0], animation.Width, animation.Height, record.SourceText, record.Kind) { Animation = animation };
        }
        if (ImageCodec.Load(Path.Combine(folder, record.ImageFile), out int width, out int height, keepAlpha: true) is not { } pixels) return null;
        pixels = orientation.Apply(pixels, ref width, ref height);
        return new PinContent(pixels, width, height, record.SourceText, record.Kind);
    }

    /// <summary>A file's path as a text pin.</summary>
    public static PinContent? FromPath(string path, float scale) =>
        TextImage.Render(path, scale, out int w, out int h) is { } text ? new PinContent(text, w, h, path, PinKind.Text) : null;

    /// <summary>
    /// A block of the colour above its value in both notations: the HEX form as the title, the
    /// RGB form below it in grey, on white with even margins.
    /// </summary>
    private static unsafe PinContent? ColorCard(uint rgb, string source, float scale)
    {
        string hex = AppSettings.Current.UppercaseHex ? $"#{rgb:X6}" : $"#{rgb:x6}";
        string values = $"{(rgb >> 16) & 0xFF}, {(rgb >> 8) & 0xFF}, {rgb & 0xFF}";
        int pad = (int)MathF.Round(CardPadDip * scale), lineGap = (int)MathF.Round(2f * scale);
        var title = CardFont(CardTitleDip * scale, 600);
        var detail = CardFont(CardDetailDip * scale, 400);
        try
        {
            var (titleW, titleH) = Measure(hex, title);
            var (detailW, detailH) = Measure(values, detail);
            int width = Math.Max((int)MathF.Round(CardWidthDip * scale), Math.Max(titleW, detailW) + pad * 2);
            int swatch = (int)MathF.Round(CardSwatchDip * scale);
            int height = swatch + pad + titleH + lineGap + detailH + pad;

            using var frame = Frame.Create(new RectI(0, 0, width, height));
            var all = new RECT { right = width, bottom = height };
            var paper = PInvoke.CreateSolidBrush(new COLORREF(0x00FFFFFF));
            PInvoke.FillRect(frame.DC, &all, paper);
            PInvoke.DeleteObject(paper);
            var block = new RECT { right = width, bottom = swatch };
            var colour = PInvoke.CreateSolidBrush(new COLORREF(Graphics.Swap(rgb)));
            PInvoke.FillRect(frame.DC, &block, colour);
            PInvoke.DeleteObject(colour);

            PInvoke.SetBkMode(frame.DC, BACKGROUND_MODE.TRANSPARENT);
            Write(frame.DC, hex, title, 0x1A1A1A, pad, swatch + pad);
            Write(frame.DC, values, detail, 0x616161, pad, swatch + pad + titleH + lineGap);
            PInvoke.GdiFlush();
            return new PinContent(frame.CopyOpaque(frame.Bounds), width, height, source.Trim(), PinKind.Color);
        }
        finally
        {
            PInvoke.DeleteObject(title);
            PInvoke.DeleteObject(detail);
        }
    }

    private const float CardPadDip = 12f, CardTitleDip = 16f, CardDetailDip = 13f;

    private static HFONT CardFont(float px, int weight) =>
        PInvoke.CreateFont(-(int)MathF.Round(px), 0, 0, 0, weight, 0, 0, 0,
            FONT_CHARSET.DEFAULT_CHARSET, FONT_OUTPUT_PRECISION.OUT_DEFAULT_PRECIS, FONT_CLIP_PRECISION.CLIP_DEFAULT_PRECIS,
            FONT_QUALITY.CLEARTYPE_QUALITY, 0, "Segoe UI");

    private static unsafe (int Width, int Height) Measure(string text, HFONT font)
    {
        var dc = PInvoke.CreateCompatibleDC(default);
        var old = PInvoke.SelectObject(dc, font);
        var size = new RECT();
        fixed (char* p = text)
            PInvoke.DrawText(dc, p, text.Length, &size, DRAW_TEXT_FORMAT.DT_NOPREFIX | DRAW_TEXT_FORMAT.DT_SINGLELINE | DRAW_TEXT_FORMAT.DT_CALCRECT);
        PInvoke.SelectObject(dc, old);
        PInvoke.DeleteDC(dc);
        return (size.right - size.left, size.bottom - size.top);
    }

    private static unsafe void Write(HDC dc, string text, HFONT font, uint rgb, int x, int y)
    {
        var old = PInvoke.SelectObject(dc, font);
        PInvoke.SetTextColor(dc, new COLORREF(Graphics.Swap(rgb)));
        var area = new RECT { left = x, top = y, right = x + 4096, bottom = y + 4096 };
        fixed (char* p = text)
            PInvoke.DrawText(dc, p, text.Length, &area, DRAW_TEXT_FORMAT.DT_NOPREFIX | DRAW_TEXT_FORMAT.DT_SINGLELINE);
        PInvoke.SelectObject(dc, old);
    }
}
