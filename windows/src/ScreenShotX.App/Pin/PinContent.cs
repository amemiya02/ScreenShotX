using Windows.Win32.System.Ole;
using Windows.Win32.UI.Shell;

namespace ScreenShotX.App.Pin;

/// <summary>
/// Something that can be pinned: an image, plus the text it was made from when there is one.
/// This is where clipboard content is turned into images (spec 03 §3.2).
/// </summary>
internal sealed record PinContent(byte[] Pixels, int Width, int Height, string? SourceText, PinKind Kind = PinKind.Image)
{
    private const float CardWidthDip = 150f, CardSwatchDip = 84f;

    /// <summary>
    /// What the clipboard holds, in this order (spec 03 §3.9): a picture as it is; text that is
    /// a colour value as a colour card; copied HTML laid out as rich text; other text rendered
    /// plainly; copied files, as images where they are images and as their paths otherwise.
    /// </summary>
    public static List<PinContent> FromClipboard(HWND owner, float scale)
    {
        var result = new List<PinContent>();
        if (PinClipboard.TryGetImage(owner, out var pixels, out int width, out int height))
        {
            result.Add(new PinContent(pixels, width, height, null));
            return result;
        }

        string? text = ClipboardText.TryGet(owner);
        if (text is not null && ColorText.TryParse(text, out _) && FromText(text, scale) is { } card)
        {
            result.Add(card);
            return result;
        }
        if (!AppSettings.Current.PinIgnoreHtml && PinClipboard.TryGetHtml(owner) is { } html && FromHtml(html, text, scale) is { } fromHtml)
        {
            result.Add(fromHtml);
            return result;
        }
        if (text is not null && FromText(text, scale) is { } fromText)
        {
            result.Add(fromText);
            return result;
        }
        foreach (string file in ClipboardFiles.TryGet(owner))
            if (FromFile(file, scale) is { } fromFile) result.Add(fromFile);
        return result;
    }

    /// <summary>
    /// Copied HTML as a picture of formatted text. The text kept with the pin, for "copy text",
    /// is the plain text the program copied along with the HTML, or else the HTML's own text.
    /// </summary>
    public static PinContent? FromHtml(string html, string? plainText, float scale)
    {
        var rich = HtmlSubset.Parse(html, AppSettings.Current.TextPinFontSize);
        return HtmlImage.Render(rich, scale, out int w, out int h) is { } pixels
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

    /// <summary>An image file as an image; any other file as its path (spec 03 §3.2).</summary>
    public static PinContent? FromFile(string path, float scale)
    {
        if (ImageCodec.Load(path, out int w, out int h, keepAlpha: true) is { } pixels) return new PinContent(pixels, w, h, null);
        return TextImage.Render(path, scale, out w, out h) is { } text ? new PinContent(text, w, h, path, PinKind.Text) : null;
    }

    /// <summary>A block of the colour above its value in both notations.</summary>
    private static PinContent? ColorCard(uint rgb, string source, float scale)
    {
        string hex = AppSettings.Current.UppercaseHex ? $"#{rgb:X6}" : $"#{rgb:x6}";
        string label = $"{hex}\n{(rgb >> 16) & 0xFF}, {(rgb >> 8) & 0xFF}, {rgb & 0xFF}";
        if (TextImage.Render(label, scale, out int tw, out int th) is not { } text) return null;

        int width = Math.Max(tw, (int)MathF.Round(CardWidthDip * scale));
        int swatch = (int)MathF.Round(CardSwatchDip * scale);
        int height = swatch + th;
        var pixels = new byte[width * height * 4];
        Array.Fill(pixels, (byte)255);
        for (int y = 0; y < swatch; y++)
        for (int x = 0; x < width; x++)
        {
            int i = (y * width + x) * 4;
            pixels[i] = (byte)rgb;
            pixels[i + 1] = (byte)(rgb >> 8);
            pixels[i + 2] = (byte)(rgb >> 16);
        }
        for (int y = 0; y < th; y++)
            Buffer.BlockCopy(text, y * tw * 4, pixels, ((swatch + y) * width) * 4, tw * 4);
        return new PinContent(pixels, width, height, source.Trim(), PinKind.Color);
    }
}

/// <summary>Files copied in a file manager (the CF_HDROP clipboard format).</summary>
internal static unsafe class ClipboardFiles
{
    public static List<string> TryGet(HWND owner)
    {
        var files = new List<string>();
        if (!PInvoke.IsClipboardFormatAvailable((uint)CLIPBOARD_FORMAT.CF_HDROP)) return files;
        if (!ClipboardAccess.Open(owner)) return files;
        try
        {
            var handle = PInvoke.GetClipboardData((uint)CLIPBOARD_FORMAT.CF_HDROP);
            if (handle.IsNull) return files;
            files = PinClipboard.FileNames((HDROP)handle.Value);
        }
        finally
        {
            PInvoke.CloseClipboard();
        }
        return files;
    }
}
