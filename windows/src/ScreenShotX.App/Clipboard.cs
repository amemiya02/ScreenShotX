using System.Text;
using Windows.Win32.System.Com;
using Windows.Win32.System.Memory;
using Windows.Win32.System.Ole;
using Windows.Win32.UI.Shell;

namespace ScreenShotX.App;

/// <summary>One form in which something is put on the clipboard.</summary>
/// <param name="Fill">Writes the data into memory of that size.</param>
internal readonly record struct ClipboardItem(uint Format, int Size, Action<nint> Fill)
{
    public static unsafe ClipboardItem Of(uint format, byte[] data) => new(format, data.Length, at => data.CopyTo(new Span<byte>((void*)at, data.Length)));

    public static ClipboardItem Of(string text) => Of((uint)CLIPBOARD_FORMAT.CF_UNICODETEXT, Encoding.Unicode.GetBytes(text + '\0'));
}

/// <summary>Writing to the system clipboard. Each of these returns whether it worked; the caller tells the user when it did not.</summary>
internal static unsafe class Clipboard
{
    private static uint _png, _html;

    public static uint PngFormat => _png != 0 ? _png : _png = PInvoke.RegisterClipboardFormat("PNG");
    public static uint HtmlFormat => _html != 0 ? _html : _html = PInvoke.RegisterClipboardFormat("HTML Format");

    public static bool SetText(HWND owner, string text) => Set(owner, ClipboardItem.Of(text));

    /// <summary>
    /// Copies a picture as a bitmap, from which the system makes the other bitmap formats, so nearly
    /// every program can paste it. One with transparency goes out twice: as a bitmap over white,
    /// and as a PNG that keeps the alpha channel.
    /// </summary>
    public static bool SetImage(HWND owner, byte[] bgra, int width, int height, bool alpha = false)
    {
        byte[] opaque = alpha ? AlphaImage.Flatten(bgra) : bgra;
        int size = Bitmaps.Size(width, height);
        var bitmap = new ClipboardItem((uint)CLIPBOARD_FORMAT.CF_DIB, size, at => Bitmaps.Write(opaque, width, height, new Span<byte>((void*)at, size)));
        if (!alpha) return Set(owner, bitmap);
        using var png = new MemoryStream();
        PngWriter.Write(png, bgra, width, height, keepAlpha: true);
        return Set(owner, bitmap, ClipboardItem.Of(PngFormat, png.ToArray()));
    }

    /// <summary>Replaces what is on the clipboard. What was there stays when the new content cannot be made ready.</summary>
    public static bool Set(HWND owner, params ReadOnlySpan<ClipboardItem> items)
    {
        // Everything is ready before the clipboard is opened: it is held only for a moment, and
        // is emptied only when there is something to put there.
        Span<nint> ready = stackalloc nint[items.Length];
        ready.Clear();
        try
        {
            for (int i = 0; i < items.Length; i++)
                if ((ready[i] = Prepare(items[i])) == 0) return false;
            if (!Open(owner)) return false;
            try
            {
                if (!PInvoke.EmptyClipboard()) return false;
                bool all = true;
                for (int i = 0; i < items.Length; i++)
                {
                    // Once set, the system owns the memory.
                    if (PInvoke.SetClipboardData(items[i].Format, (HANDLE)ready[i]).IsNull) all = false;
                    else ready[i] = 0;
                }
                return all;
            }
            finally
            {
                PInvoke.CloseClipboard();
            }
        }
        finally
        {
            foreach (nint left in ready)
                if (left != 0) PInvoke.GlobalFree((HGLOBAL)left);
        }
    }

    private static nint Prepare(ClipboardItem item)
    {
        var memory = PInvoke.GlobalAlloc(GLOBAL_ALLOC_FLAGS.GMEM_MOVEABLE, (nuint)item.Size);
        if (memory.IsNull) return 0;
        void* p = PInvoke.GlobalLock(memory);
        if (p is null)
        {
            PInvoke.GlobalFree(memory);
            return 0;
        }
        item.Fill((nint)p);
        PInvoke.GlobalUnlock(memory);
        return (nint)memory.Value;
    }

    /// <summary>
    /// Opens the clipboard. Only one program can have it open; another one (a clipboard manager,
    /// say) may be busy with it, so this waits a moment for its turn.
    /// </summary>
    public static bool Open(HWND owner)
    {
        for (int i = 0; ; i++)
        {
            if (PInvoke.OpenClipboard(owner)) return true;
            if (i == 20) break;
            Thread.Sleep(10);
        }
        Log.Warn("The clipboard is in use by another program");
        return false;
    }
}

/// <summary>
/// What another program offers, on the clipboard or in a drag, as far as a pin can be made of it.
/// Everything is read at once, so the clipboard is opened once and what is read belongs together.
/// </summary>
internal sealed unsafe record OfferedContent(OfferedPicture? Picture, string? Text, string? Html, IReadOnlyList<string> Files)
{
    private const uint DvaspectContent = 1, TymedHglobal = 1;

    public static OfferedContent Nothing { get; } = new(null, null, null, []);

    public static OfferedContent OnClipboard(HWND owner)
    {
        if (!Clipboard.Open(owner)) return Nothing;
        try
        {
            return Read(format =>
            {
                if (!PInvoke.IsClipboardFormatAvailable(format)) return null;
                var handle = PInvoke.GetClipboardData(format);
                return handle.IsNull ? null : Copy((HGLOBAL)handle.Value);
            });
        }
        finally
        {
            PInvoke.CloseClipboard();
        }
    }

    public static OfferedContent Dragged(IDataObject* data)
    {
        nint source = (nint)data;
        return Read(format =>
        {
            var wanted = Format(format);
            STGMEDIUM medium;
            try
            {
                ((IDataObject*)source)->GetData(&wanted, &medium);
            }
            catch (Exception)
            {
                return null; // it is not offered in this form
            }
            try
            {
                return (uint)medium.tymed == TymedHglobal && !medium.u.hGlobal.IsNull ? Copy(medium.u.hGlobal) : null;
            }
            finally
            {
                PInvoke.ReleaseStgMedium(&medium);
            }
        });
    }

    /// <summary>Whether a drag holds anything a pin can show, without fetching it. Text counts only while it is turned into pictures.</summary>
    public static bool IsUsable(IDataObject* data)
    {
        return Offers((uint)CLIPBOARD_FORMAT.CF_HDROP) || Offers(Clipboard.PngFormat) || Offers((uint)CLIPBOARD_FORMAT.CF_DIB)
            || (AppSettings.Current.TextToImage && (Offers((uint)CLIPBOARD_FORMAT.CF_UNICODETEXT) || Offers(Clipboard.HtmlFormat)));

        bool Offers(uint format)
        {
            var wanted = Format(format);
            return data->QueryGetData(&wanted).Value == 0;
        }
    }

    private static OfferedContent Read(Func<uint, byte[]?> read)
    {
        // A PNG carries transparency; the bitmap beside it, if any, does not.
        OfferedPicture? picture = null;
        if (read(Clipboard.PngFormat) is { } png && ImageCodec.LoadFromMemory(png, out int width, out int height, keepAlpha: true) is { } pixels)
            picture = new OfferedPicture(pixels, width, height);
        else if (read((uint)CLIPBOARD_FORMAT.CF_DIB) is { } dib && ImageCodec.LoadDib(dib, out width, out height) is { } bitmap)
            picture = new OfferedPicture(bitmap, width, height);

        string? text = read((uint)CLIPBOARD_FORMAT.CF_UNICODETEXT) is { } bytes ? Encoding.Unicode.GetString(bytes, 0, bytes.Length & ~1) : null;
        if (text?.IndexOf('\0') is >= 0 and int end) text = text[..end];
        return new OfferedContent(picture, text is { Length: > 0 } ? text : null,
            read(Clipboard.HtmlFormat) is { } html ? CfHtml.Fragment(html) : null,
            read((uint)CLIPBOARD_FORMAT.CF_HDROP) is { } files ? Bitmaps.FileNames(files) : []);
    }

    private static byte[]? Copy(HGLOBAL memory)
    {
        nuint size = PInvoke.GlobalSize(memory);
        if (size is 0 or > int.MaxValue) return null;
        void* p = PInvoke.GlobalLock(memory);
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

    private static FORMATETC Format(uint format) => new()
    {
        cfFormat = (ushort)format,
        dwAspect = DvaspectContent,
        lindex = -1,
        tymed = TymedHglobal,
    };
}

/// <summary>A decoded picture: top-down BGRA.</summary>
internal sealed record OfferedPicture(byte[] Pixels, int Width, int Height);
