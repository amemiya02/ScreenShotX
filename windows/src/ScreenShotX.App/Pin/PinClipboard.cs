using Windows.Win32.System.Com;
using Windows.Win32.System.Memory;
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
    private const uint BiRgb = 0, BiBitfields = 3;
    private const uint DvaspectContent = 1, TymedHglobal = 1;
    private static uint _png, _html;

    public static uint PngFormat => _png != 0 ? _png : _png = PInvoke.RegisterClipboardFormat("PNG");
    public static uint HtmlFormat => _html != 0 ? _html : _html = PInvoke.RegisterClipboardFormat("HTML Format");

    // ---- Reading the clipboard ----

    /// <summary>A picture from the clipboard: a PNG with its alpha channel if there is one, otherwise the bitmap, opaque.</summary>
    public static bool TryGetImage(HWND owner, out byte[] bgra, out int width, out int height)
    {
        if (Read(owner, PngFormat) is { } png && ImageCodec.LoadFromMemory(png, out width, out height, keepAlpha: true) is { } pixels)
        {
            bgra = pixels;
            return true;
        }
        return ClipboardImage.TryGet(owner, out bgra, out width, out height);
    }

    /// <summary>The copied HTML fragment, or null.</summary>
    public static string? TryGetHtml(HWND owner) => Read(owner, HtmlFormat) is { } data ? CfHtml.Fragment(data) : null;

    private static byte[]? Read(HWND owner, uint format)
    {
        if (format == 0 || !PInvoke.IsClipboardFormatAvailable(format)) return null;
        if (!ClipboardAccess.Open(owner)) return null;
        try
        {
            var handle = PInvoke.GetClipboardData(format);
            return handle.IsNull ? null : Copy((HGLOBAL)handle.Value);
        }
        finally
        {
            PInvoke.CloseClipboard();
        }
    }

    private static byte[]? Copy(HGLOBAL memory)
    {
        nuint size = PInvoke.GlobalSize(memory);
        if (size == 0 || size > int.MaxValue) return null;
        byte* p = (byte*)PInvoke.GlobalLock(memory);
        if (p is null) return null;
        try
        {
            return new ReadOnlySpan<byte>(p, (int)size).ToArray();
        }
        finally
        {
            PInvoke.GlobalUnlock(memory);
        }
    }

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
        return Set(owner, ((uint)CLIPBOARD_FORMAT.CF_DIB, Dib(AlphaImage.Flatten(bgra), width, height)), (PngFormat, png.ToArray()));
    }

    /// <summary>Puts an HTML fragment and its plain text on the clipboard, the way a program that copies rich text does.</summary>
    public static bool SetHtml(HWND owner, string fragment, string plainText)
    {
        byte[] html = [.. CfHtml.Wrap(fragment), 0];
        byte[] text = System.Text.Encoding.Unicode.GetBytes(plainText + '\0');
        return Set(owner, (HtmlFormat, html), ((uint)CLIPBOARD_FORMAT.CF_UNICODETEXT, text));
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
        return Set(owner, ((uint)CLIPBOARD_FORMAT.CF_HDROP, data));
    }

    private static bool Set(HWND owner, params (uint Format, byte[] Data)[] items)
    {
        if (!ClipboardAccess.Open(owner)) return false;
        try
        {
            PInvoke.EmptyClipboard();
            bool ok = true;
            foreach (var (format, data) in items)
            {
                var memory = PInvoke.GlobalAlloc(GLOBAL_ALLOC_FLAGS.GMEM_MOVEABLE, (nuint)data.Length);
                if (memory.IsNull) return false;
                byte* p = (byte*)PInvoke.GlobalLock(memory);
                if (p is null)
                {
                    PInvoke.GlobalFree(memory);
                    return false;
                }
                data.CopyTo(new Span<byte>(p, data.Length));
                PInvoke.GlobalUnlock(memory);
                // Once set, the system owns the memory.
                if (PInvoke.SetClipboardData(format, (HANDLE)memory.Value).IsNull)
                {
                    PInvoke.GlobalFree(memory);
                    ok = false;
                }
            }
            return ok;
        }
        finally
        {
            PInvoke.CloseClipboard();
        }
    }

    // A packed bitmap: header, then the rows bottom-up, as the clipboard expects.
    private static byte[] Dib(byte[] bgra, int width, int height)
    {
        int headerSize = sizeof(BITMAPINFOHEADER), rowBytes = width * 4;
        var data = new byte[headerSize + rowBytes * height];
        fixed (byte* p = data)
        {
            *(BITMAPINFOHEADER*)p = new BITMAPINFOHEADER
            {
                biSize = (uint)headerSize,
                biWidth = width,
                biHeight = height,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = BiRgb,
                biSizeImage = (uint)(rowBytes * height),
            };
        }
        for (int y = 0; y < height; y++)
            Buffer.BlockCopy(bgra, (height - 1 - y) * rowBytes, data, headerSize + y * rowBytes, rowBytes);
        return data;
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
        if (Get(data, (uint)CLIPBOARD_FORMAT.CF_UNICODETEXT, out var plain))
        {
            try
            {
                if (Copy(plain.u.hGlobal) is { } bytes)
                {
                    text = System.Text.Encoding.Unicode.GetString(bytes, 0, bytes.Length & ~1);
                    int end = text.IndexOf((char)0);
                    if (end >= 0) text = text[..end];
                    if (text.Length == 0) text = null;
                }
            }
            finally
            {
                PInvoke.ReleaseStgMedium(&plain);
            }
        }
        if (Get(data, HtmlFormat, out var rich))
        {
            try
            {
                if (Copy(rich.u.hGlobal) is { } bytes) html = CfHtml.Fragment(bytes);
            }
            finally
            {
                PInvoke.ReleaseStgMedium(&rich);
            }
        }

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
                // A dropped animated image plays, as a pasted one does. Files that are not images are left out.
                foreach (string path in FileNames((HDROP)(nint)files.u.hGlobal.Value))
                    if (PinContent.FromFile(path, 1f, pathAsText: false) is { } content) result.Add(content);
            }
            finally
            {
                PInvoke.ReleaseStgMedium(&files);
            }
            if (result.Count > 0) return result;
        }

        if (Get(data, PngFormat, out var png))
        {
            try
            {
                if (Copy(png.u.hGlobal) is { } bytes && ImageCodec.LoadFromMemory(bytes, out int w, out int h, keepAlpha: true) is { } pixels)
                    result.Add(new PinContent(pixels, w, h, null));
            }
            finally
            {
                PInvoke.ReleaseStgMedium(&png);
            }
            if (result.Count > 0) return result;
        }

        if (Get(data, (uint)CLIPBOARD_FORMAT.CF_DIB, out var dib))
        {
            try
            {
                if (Copy(dib.u.hGlobal) is { } bytes && ParseDib(bytes, out int w, out int h) is { } pixels)
                    result.Add(new PinContent(pixels, w, h, null));
            }
            finally
            {
                PInvoke.ReleaseStgMedium(&dib);
            }
        }
        return result;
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

    /// <summary>
    /// Reads a packed bitmap as a top-down opaque BGRA image. Handles the uncompressed 24- and
    /// 32-bit layouts, which is what programs offer in practice.
    /// </summary>
    private static byte[]? ParseDib(byte[] dib, out int width, out int height)
    {
        width = height = 0;
        if (dib.Length < sizeof(BITMAPINFOHEADER)) return null;
        fixed (byte* p = dib)
        {
            var header = (BITMAPINFOHEADER*)p;
            int w = header->biWidth, h = Math.Abs(header->biHeight);
            bool bottomUp = header->biHeight > 0;
            int bits = header->biBitCount;
            if (w <= 0 || h <= 0 || w > 32767 || h > 32767) return null;
            if (bits != 24 && bits != 32) return null;
            if (header->biCompression != BiRgb && !(header->biCompression == BiBitfields && bits == 32)) return null;

            // A plain 40-byte header with BI_BITFIELDS is followed by three colour masks.
            long offset = header->biSize;
            if (header->biCompression == BiBitfields && header->biSize == (uint)sizeof(BITMAPINFOHEADER)) offset += 12;
            int srcStride = (w * bits / 8 + 3) & ~3;
            if (offset + (long)srcStride * h > dib.Length) return null;

            var result = new byte[(long)w * h * 4];
            for (int y = 0; y < h; y++)
            {
                byte* s = p + offset + (long)(bottomUp ? h - 1 - y : y) * srcStride;
                int d = y * w * 4;
                for (int x = 0; x < w; x++, d += 4, s += bits / 8)
                {
                    result[d] = s[0];
                    result[d + 1] = s[1];
                    result[d + 2] = s[2];
                    result[d + 3] = 255;
                }
            }
            width = w;
            height = h;
            return result;
        }
    }
}
