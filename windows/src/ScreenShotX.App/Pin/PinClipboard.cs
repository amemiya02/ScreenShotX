using Windows.Win32.System.Com;
using Windows.Win32.System.Ole;
using Windows.Win32.UI.Shell;

namespace ScreenShotX.App.Pin;

/// <summary>
/// What pins need from the clipboard and from dragged data beyond a plain bitmap and plain
/// text: copied HTML, and pictures as PNG, the one common format that carries transparency
/// reliably (spec 03 §3.2, §3.3).
/// </summary>
internal static unsafe class PinClipboard
{
    private const uint DvaspectContent = 1, TymedHglobal = 1;
    private static uint _png, _html;

    public static uint PngFormat => _png != 0 ? _png : _png = PInvoke.RegisterClipboardFormat("PNG");
    public static uint HtmlFormat => _html != 0 ? _html : _html = PInvoke.RegisterClipboardFormat("HTML Format");

    // ---- Reading the clipboard ----

    /// <summary>A picture from the clipboard: a PNG with its alpha channel if there is one, otherwise the bitmap, opaque.</summary>
    public static bool TryGetImage(HWND owner, out byte[] bgra, out int width, out int height)
    {
        if (ClipboardAccess.ReadFormat(owner, PngFormat) is { } png
            && ImageCodec.LoadFromMemory(png, out width, out height, keepAlpha: true) is { } pixels)
        {
            bgra = pixels;
            return true;
        }
        return ClipboardImage.TryGet(owner, out bgra, out width, out height);
    }

    /// <summary>The copied HTML fragment, or null.</summary>
    public static string? TryGetHtml(HWND owner) =>
        ClipboardAccess.ReadFormat(owner, HtmlFormat) is { } data ? CfHtml.Fragment(data) : null;

    // ---- Writing the clipboard ----

    /// <summary>
    /// Copies a pin's picture. One with transparency goes out twice: as a bitmap over white,
    /// which every program can paste, and as a PNG that keeps the alpha channel.
    /// </summary>
    public static bool SetImage(HWND owner, byte[] bgra, int width, int height, bool alpha)
    {
        if (!alpha) return ClipboardImage.Set(owner, bgra, width, height);
        using var png = new MemoryStream();
        PngWriter.Write(png, bgra, width, height, keepAlpha: true);
        return ClipboardAccess.SetFormats(owner,
            ((uint)CLIPBOARD_FORMAT.CF_DIB, ClipboardImage.EncodeDib(AlphaImage.Flatten(bgra), width, height)),
            (PngFormat, png.ToArray()));
    }

    /// <summary>Puts an HTML fragment and its plain text on the clipboard, the way a program that copies rich text does.</summary>
    public static bool SetHtml(HWND owner, string fragment, string plainText)
    {
        byte[] html = [.. CfHtml.Wrap(fragment), 0];
        byte[] text = System.Text.Encoding.Unicode.GetBytes(plainText + '\0');
        return ClipboardAccess.SetFormats(owner, (HtmlFormat, html), ((uint)CLIPBOARD_FORMAT.CF_UNICODETEXT, text));
    }

    /// <summary>Puts copied files on the clipboard, as a file manager does.</summary>
    public static bool SetFiles(HWND owner, IReadOnlyList<string> paths)
    {
        // DROPFILES: a 20-byte header, then the names in UTF-16, each ended by NUL, and one more NUL.
        byte[] names = System.Text.Encoding.Unicode.GetBytes(string.Concat(paths.Select(p => p + '\0')) + '\0');
        var data = new byte[20 + names.Length];
        BitConverter.TryWriteBytes(data.AsSpan(0), 20u);   // offset of the names
        BitConverter.TryWriteBytes(data.AsSpan(16), 1);    // wide characters
        names.CopyTo(data, 20);
        return ClipboardAccess.SetFormats(owner, ((uint)CLIPBOARD_FORMAT.CF_HDROP, data));
    }

    // ---- Dragged data ----

    /// <summary>
    /// True if the dragged data holds something a pin can show: files, a PNG or a bitmap, and,
    /// while text is turned into pictures, text with or without formatting.
    /// </summary>
    public static bool HasImage(IDataObject* data) =>
        Offers(data, (uint)CLIPBOARD_FORMAT.CF_HDROP) || Offers(data, PngFormat) || Offers(data, (uint)CLIPBOARD_FORMAT.CF_DIB)
        || (AppSettings.Current.TextToImage && (Offers(data, (uint)CLIPBOARD_FORMAT.CF_UNICODETEXT) || Offers(data, HtmlFormat)));

    /// <summary>
    /// What dragged data becomes on a pin (spec 03 §3.3): its pictures; without any, its text,
    /// treated as copied text is (spec 03 §3.2) and only while text is turned into pictures.
    /// </summary>
    public static List<PinContent> Contents(IDataObject* data, float scale)
    {
        var result = Images(data);
        if (result.Count > 0 || !AppSettings.Current.TextToImage) return result;

        string? text = null, html = null;
        if (ReadDragged(data, (uint)CLIPBOARD_FORMAT.CF_UNICODETEXT) is { } plainBytes)
        {
            text = System.Text.Encoding.Unicode.GetString(plainBytes, 0, plainBytes.Length & ~1);
            int end = text.IndexOf('\0');
            if (end >= 0) text = text[..end];
            if (text.Length == 0) text = null;
        }
        if (ReadDragged(data, HtmlFormat) is { } htmlBytes)
            html = CfHtml.Fragment(htmlBytes);

        var order = ClipboardRules.Order(false, text is not null && ColorText.TryParse(text, out _), html is not null, text is not null, false, AppSettings.Current);
        foreach (var pick in order)
        {
            var content = pick switch
            {
                ClipboardPick.Color => PinContent.FromText(text!, scale),
                ClipboardPick.Html => PinContent.FromHtml(html!, text, scale),
                ClipboardPick.Text => PinContent.FromText(text!, scale, detectColor: false),
                _ => null,
            };
            if (content is null) continue;
            result.Add(content);
            break;
        }
        return result;
    }

    /// <summary>
    /// The pictures in dragged data: the image files among dropped files, otherwise the picture
    /// itself. Files that are not images are left out.
    /// </summary>
    public static List<PinContent> Images(IDataObject* data)
    {
        var result = new List<PinContent>();
        if (Get(data, (uint)CLIPBOARD_FORMAT.CF_HDROP, out var files))
        {
            try
            {
                foreach (string path in FileNames((HDROP)(nint)files.u.hGlobal.Value))
                    if (PinContent.FromFile(path, 1f, pathAsText: false) is { } content) result.Add(content);
            }
            finally
            {
                PInvoke.ReleaseStgMedium(&files);
            }
            if (result.Count > 0) return result;
        }

        if (ReadDragged(data, PngFormat) is { } pngBytes
            && ImageCodec.LoadFromMemory(pngBytes, out int pw, out int ph, keepAlpha: true) is { } pngPixels)
        {
            result.Add(new PinContent(pngPixels, pw, ph, null));
            return result;
        }

        if (ReadDragged(data, (uint)CLIPBOARD_FORMAT.CF_DIB) is { } dibBytes
            && ClipboardImage.DecodeDib(dibBytes, out int dw, out int dh) is { } dibPixels)
        {
            result.Add(new PinContent(dibPixels, dw, dh, null));
        }
        return result;
    }

    private static byte[]? ReadDragged(IDataObject* data, uint format)
    {
        if (!Get(data, format, out var medium)) return null;
        try { return ClipboardAccess.CopyGlobal(medium.u.hGlobal); }
        finally { PInvoke.ReleaseStgMedium(&medium); }
    }

    private static FORMATETC Format(uint format) => new()
    {
        cfFormat = (ushort)format,
        dwAspect = DvaspectContent,
        lindex = -1,
        tymed = TymedHglobal,
    };

    private static bool Offers(IDataObject* data, uint format)
    {
        if (format == 0) return false;
        var wanted = Format(format);
        return data->QueryGetData(&wanted).Value == 0;
    }

    private static bool Get(IDataObject* data, uint format, out STGMEDIUM medium)
    {
        medium = default;
        if (format == 0) return false;
        var wanted = Format(format);
        try
        {
            fixed (STGMEDIUM* m = &medium) data->GetData(&wanted, m);
        }
        catch (Exception)
        {
            // The source does not have the data in this form after all.
            medium = default;
            return false;
        }
        if ((uint)medium.tymed == TymedHglobal && !medium.u.hGlobal.IsNull) return true;
        fixed (STGMEDIUM* m = &medium) PInvoke.ReleaseStgMedium(m);
        medium = default;
        return false;
    }

    /// <summary>The file names in a dropped or copied list of files.</summary>
    public static List<string> FileNames(HDROP drop)
    {
        var files = new List<string>();
        uint count = PInvoke.DragQueryFile(drop, 0xFFFFFFFF, null, 0);
        for (uint i = 0; i < count; i++)
        {
            uint length = PInvoke.DragQueryFile(drop, i, null, 0);
            if (length == 0) continue;
            var name = new char[length + 1];
            fixed (char* buffer = name)
                if (PInvoke.DragQueryFile(drop, i, buffer, length + 1) > 0) files.Add(new string(buffer));
        }
        return files;
    }
}
