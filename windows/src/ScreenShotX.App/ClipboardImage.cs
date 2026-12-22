using System.Numerics;
using Windows.Win32.System.Memory;
using Windows.Win32.System.Ole;

namespace ScreenShotX.App;

internal static unsafe class ClipboardImage
{
    private const uint BiRgb = 0, BiBitfields = 3;
    private const long MaxPixels = 100_000_000; // 100 MP cap (400 MB BGRA)
    // A scrolling capture that was copied can be pasted back.
    private const int MaxSide = ScrollStitcher.MaxRows;

    /// <summary>
    /// Puts a top-down BGRA image on the clipboard as a bitmap.
    /// The system synthesizes the other bitmap formats from it, so nearly every program can paste it.
    /// </summary>
    public static bool Set(HWND owner, byte[] bgra, int width, int height) =>
        ClipboardAccess.SetFormats(owner, ((uint)CLIPBOARD_FORMAT.CF_DIB, EncodeDib(bgra, width, height)));

    /// <summary>Packs a top-down BGRA image into a bottom-up CF_DIB buffer (header + pixels).</summary>
    public static byte[] EncodeDib(byte[] bgra, int width, int height)
    {
        int headerSize = sizeof(BITMAPINFOHEADER), rowBytes = checked(width * 4);
        var data = new byte[checked(headerSize + rowBytes * height)];
        fixed (byte* p = data)
        {
            *(BITMAPINFOHEADER*)p = new BITMAPINFOHEADER
            {
                biSize = (uint)headerSize,
                biWidth = width,
                biHeight = height, // positive: clipboard bitmaps are bottom-up by convention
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

    /// <summary>
    /// Reads a bitmap from the clipboard as a top-down, opaque BGRA image.
    /// Handles uncompressed 24-bit and 32-bit (BI_RGB and BI_BITFIELDS) layouts.
    /// </summary>
    public static bool TryGet(HWND owner, out byte[] bgra, out int width, out int height)
    {
        bgra = [];
        width = height = 0;
        if (ClipboardAccess.ReadFormat(owner, (uint)CLIPBOARD_FORMAT.CF_DIB) is not { } dib) return false;
        if (DecodeDib(dib, out width, out height) is not { } decoded) return false;
        bgra = decoded;
        return true;
    }

    /// <summary>Decodes a packed CF_DIB buffer into top-down opaque BGRA, honoring BI_BITFIELDS masks and header offsets.</summary>
    public static byte[]? DecodeDib(ReadOnlySpan<byte> dib, out int width, out int height)
    {
        width = height = 0;
        if (dib.Length < sizeof(BITMAPINFOHEADER)) return null;
        fixed (byte* p = dib)
        {
            var header = (BITMAPINFOHEADER*)p;
            uint biSize = header->biSize;
            if (biSize < (uint)sizeof(BITMAPINFOHEADER) || biSize > (uint)dib.Length) return null;

            long rawW = header->biWidth, rawH = header->biHeight;
            if (rawW <= 0 || rawH == 0 || rawH == int.MinValue) return null;
            int w = (int)rawW, h = (int)Math.Abs(rawH);
            if (w > MaxSide || h > MaxSide || (long)w * h > MaxPixels) return null;

            bool bottomUp = rawH > 0;
            int bits = header->biBitCount;
            if (bits is not (24 or 32)) return null;
            if (header->biCompression != BiRgb && !(header->biCompression == BiBitfields && bits == 32)) return null;

            long offset = biSize;
            uint rMask = 0x00FF0000u, gMask = 0x0000FF00u, bMask = 0x000000FFu;
            bool customMasks = false;
            if (header->biCompression == BiBitfields)
            {
                if (biSize == (uint)sizeof(BITMAPINFOHEADER))
                {
                    if (offset + 12 > dib.Length) return null;
                    uint* masks = (uint*)(p + offset);
                    (rMask, gMask, bMask) = (masks[0], masks[1], masks[2]);
                    offset += 12;
                }
                else if (biSize >= (uint)sizeof(BITMAPINFOHEADER) + 12)
                {
                    // BITMAPV4HEADER / BITMAPV5HEADER embed the masks right after BITMAPINFOHEADER.
                    uint* masks = (uint*)(p + sizeof(BITMAPINFOHEADER));
                    (rMask, gMask, bMask) = (masks[0], masks[1], masks[2]);
                }
                if (rMask == 0 || gMask == 0 || bMask == 0) return null;
                customMasks = rMask != 0x00FF0000u || gMask != 0x0000FF00u || bMask != 0x000000FFu;
            }
            else if (header->biClrUsed > 0)
            {
                offset += (long)header->biClrUsed * 4;
            }

            long srcStride = ((long)w * (bits / 8) + 3) & ~3L;
            if (offset < 0 || offset + srcStride * h > dib.Length) return null;

            var result = new byte[checked(w * h * 4)];
            fixed (byte* dst = result)
            {
                if (bits == 32 && customMasks)
                {
                    int rShift = BitOperations.TrailingZeroCount(rMask), rMax = (int)(rMask >> rShift);
                    int gShift = BitOperations.TrailingZeroCount(gMask), gMax = (int)(gMask >> gShift);
                    int bShift = BitOperations.TrailingZeroCount(bMask), bMax = (int)(bMask >> bShift);
                    for (int y = 0; y < h; y++)
                    {
                        uint* s = (uint*)(p + offset + (bottomUp ? h - 1 - y : y) * srcStride);
                        byte* d = dst + (long)y * w * 4;
                        for (int x = 0; x < w; x++, d += 4)
                        {
                            uint px = s[x];
                            d[0] = ScaleChannel((px & bMask) >> bShift, bMax);
                            d[1] = ScaleChannel((px & gMask) >> gShift, gMax);
                            d[2] = ScaleChannel((px & rMask) >> rShift, rMax);
                            d[3] = 255;
                        }
                    }
                }
                else
                {
                    int step = bits / 8;
                    for (int y = 0; y < h; y++)
                    {
                        byte* s = p + offset + (bottomUp ? h - 1 - y : y) * srcStride;
                        byte* d = dst + (long)y * w * 4;
                        for (int x = 0; x < w; x++, d += 4, s += step)
                        {
                            d[0] = s[0];
                            d[1] = s[1];
                            d[2] = s[2];
                            d[3] = 255;
                        }
                    }
                }
            }
            width = w;
            height = h;
            return result;
        }
    }

    private static byte ScaleChannel(uint value, int max) =>
        max == 255 ? (byte)value : max <= 0 ? (byte)0 : (byte)Math.Clamp((value * 255 + (uint)(max / 2)) / (uint)max, 0, 255);
}

internal static unsafe class ClipboardText
{
    public static bool Set(HWND owner, string text) =>
        ClipboardAccess.SetFormats(owner, ((uint)CLIPBOARD_FORMAT.CF_UNICODETEXT, System.Text.Encoding.Unicode.GetBytes(text + '\0')));

    public static string? TryGet(HWND owner)
    {
        if (ClipboardAccess.ReadFormat(owner, (uint)CLIPBOARD_FORMAT.CF_UNICODETEXT) is not { } bytes) return null;
        string text = System.Text.Encoding.Unicode.GetString(bytes, 0, bytes.Length & ~1);
        int nul = text.IndexOf('\0');
        return nul < 0 ? text : text[..nul];
    }
}

internal static unsafe class ClipboardAccess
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

    public static byte[]? CopyGlobal(HGLOBAL memory)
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

    public static byte[]? ReadFormat(HWND owner, uint format)
    {
        if (format == 0 || !PInvoke.IsClipboardFormatAvailable(format)) return null;
        if (!Open(owner)) return null;
        try
        {
            var handle = PInvoke.GetClipboardData(format);
            return handle.IsNull ? null : CopyGlobal((HGLOBAL)handle.Value);
        }
        finally
        {
            PInvoke.CloseClipboard();
        }
    }

    public static bool SetFormats(HWND owner, params (uint Format, byte[] Data)[] items)
    {
        if (!Open(owner)) return false;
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
}
