using Windows.Win32.System.Memory;
using Windows.Win32.System.Ole;

namespace ScreenShotX.App;

internal static unsafe class ClipboardImage
{
    private const uint BiRgb = 0, BiBitfields = 3;

    /// <summary>
    /// Puts a top-down BGRA image on the clipboard as a bitmap.
    /// The system synthesizes the other bitmap formats from it, so nearly every program can paste it.
    /// </summary>
    public static bool Set(HWND owner, byte[] bgra, int width, int height)
    {
        int rowBytes = width * 4;
        nuint size = (nuint)sizeof(BITMAPINFOHEADER) + (nuint)rowBytes * (nuint)height;
        var memory = PInvoke.GlobalAlloc(GLOBAL_ALLOC_FLAGS.GMEM_MOVEABLE, size);
        if (memory.IsNull) return false;

        byte* p = (byte*)PInvoke.GlobalLock(memory);
        if (p is null)
        {
            PInvoke.GlobalFree(memory);
            return false;
        }

        *(BITMAPINFOHEADER*)p = new BITMAPINFOHEADER
        {
            biSize = (uint)sizeof(BITMAPINFOHEADER),
            biWidth = width,
            biHeight = height, // positive: clipboard bitmaps are bottom-up by convention
            biPlanes = 1,
            biBitCount = 32,
            biCompression = BiRgb,
            biSizeImage = (uint)(rowBytes * height),
        };
        byte* dst = p + sizeof(BITMAPINFOHEADER);
        fixed (byte* src = bgra)
        {
            for (int y = 0; y < height; y++)
                Buffer.MemoryCopy(src + (long)(height - 1 - y) * rowBytes, dst + (long)y * rowBytes, rowBytes, rowBytes);
        }
        PInvoke.GlobalUnlock(memory);

        if (!ClipboardAccess.Open(owner))
        {
            PInvoke.GlobalFree(memory);
            return false;
        }

        try
        {
            PInvoke.EmptyClipboard();
            if (PInvoke.SetClipboardData((uint)CLIPBOARD_FORMAT.CF_DIB, (HANDLE)memory.Value).IsNull)
            {
                PInvoke.GlobalFree(memory);
                return false;
            }
            return true; // once set successfully, the system owns the memory
        }
        finally
        {
            PInvoke.CloseClipboard();
        }
    }

    /// <summary>
    /// Reads a bitmap from the clipboard as a top-down, opaque BGRA image.
    /// Handles the uncompressed 24- and 32-bit layouts, which is what programs put there in practice.
    /// </summary>
    public static bool TryGet(HWND owner, out byte[] bgra, out int width, out int height)
    {
        bgra = [];
        width = height = 0;
        if (!PInvoke.IsClipboardFormatAvailable((uint)CLIPBOARD_FORMAT.CF_DIB)) return false;
        if (!ClipboardAccess.Open(owner)) return false;

        try
        {
            var handle = PInvoke.GetClipboardData((uint)CLIPBOARD_FORMAT.CF_DIB);
            if (handle.IsNull) return false;
            var memory = (HGLOBAL)handle.Value;
            nuint total = PInvoke.GlobalSize(memory);
            byte* p = (byte*)PInvoke.GlobalLock(memory);
            if (p is null) return false;

            try
            {
                if (total < (nuint)sizeof(BITMAPINFOHEADER)) return false;
                var header = (BITMAPINFOHEADER*)p;
                int w = header->biWidth, h = Math.Abs(header->biHeight);
                bool bottomUp = header->biHeight > 0;
                int bits = header->biBitCount;
                if (w <= 0 || h <= 0 || w > 32767 || h > 32767) return false;
                if (bits != 24 && bits != 32) return false;
                if (header->biCompression != BiRgb && !(header->biCompression == BiBitfields && bits == 32)) return false;

                // A plain 40-byte header with BI_BITFIELDS is followed by three colour masks.
                nuint offset = header->biSize;
                if (header->biCompression == BiBitfields && header->biSize == (uint)sizeof(BITMAPINFOHEADER)) offset += 12;

                int srcStride = (w * bits / 8 + 3) & ~3;
                if (offset + (nuint)srcStride * (nuint)h > total) return false;

                byte* pixels = p + offset;
                var result = new byte[(long)w * h * 4];
                fixed (byte* dst = result)
                {
                    for (int y = 0; y < h; y++)
                    {
                        byte* s = pixels + (long)(bottomUp ? h - 1 - y : y) * srcStride;
                        byte* d = dst + (long)y * w * 4;
                        for (int x = 0; x < w; x++)
                        {
                            d[x * 4] = s[0];
                            d[x * 4 + 1] = s[1];
                            d[x * 4 + 2] = s[2];
                            d[x * 4 + 3] = 255;
                            s += bits / 8;
                        }
                    }
                }

                bgra = result;
                width = w;
                height = h;
                return true;
            }
            finally
            {
                PInvoke.GlobalUnlock(memory);
            }
        }
        finally
        {
            PInvoke.CloseClipboard();
        }
    }
}

internal static unsafe class ClipboardText
{
    public static bool Set(HWND owner, string text)
    {
        nuint bytes = (nuint)(text.Length + 1) * sizeof(char);
        var memory = PInvoke.GlobalAlloc(GLOBAL_ALLOC_FLAGS.GMEM_MOVEABLE, bytes);
        if (memory.IsNull) return false;
        char* p = (char*)PInvoke.GlobalLock(memory);
        if (p is null)
        {
            PInvoke.GlobalFree(memory);
            return false;
        }
        text.AsSpan().CopyTo(new Span<char>(p, text.Length));
        p[text.Length] = '\0';
        PInvoke.GlobalUnlock(memory);

        if (!ClipboardAccess.Open(owner))
        {
            PInvoke.GlobalFree(memory);
            return false;
        }
        try
        {
            PInvoke.EmptyClipboard();
            if (PInvoke.SetClipboardData((uint)CLIPBOARD_FORMAT.CF_UNICODETEXT, (HANDLE)memory.Value).IsNull)
            {
                PInvoke.GlobalFree(memory);
                return false;
            }
            return true;
        }
        finally
        {
            PInvoke.CloseClipboard();
        }
    }

    public static string? TryGet(HWND owner)
    {
        if (!PInvoke.IsClipboardFormatAvailable((uint)CLIPBOARD_FORMAT.CF_UNICODETEXT)) return null;
        if (!ClipboardAccess.Open(owner)) return null;
        try
        {
            var handle = PInvoke.GetClipboardData((uint)CLIPBOARD_FORMAT.CF_UNICODETEXT);
            if (handle.IsNull) return null;
            var memory = (HGLOBAL)handle.Value;
            char* p = (char*)PInvoke.GlobalLock(memory);
            if (p is null) return null;
            try
            {
                int max = (int)(PInvoke.GlobalSize(memory) / sizeof(char));
                int length = new ReadOnlySpan<char>(p, max).IndexOf('\0');
                return new string(p, 0, length < 0 ? max : length);
            }
            finally
            {
                PInvoke.GlobalUnlock(memory);
            }
        }
        finally
        {
            PInvoke.CloseClipboard();
        }
    }
}

internal static class ClipboardAccess
{
    // Only one program can have the clipboard open at a time; another program (a clipboard manager, etc.)
    // may be holding it, so wait briefly and retry.
    public static bool Open(HWND owner)
    {
        for (int i = 0; i < 10; i++)
        {
            if (PInvoke.OpenClipboard(owner)) return true;
            Thread.Sleep(10);
        }
        return false;
    }
}
