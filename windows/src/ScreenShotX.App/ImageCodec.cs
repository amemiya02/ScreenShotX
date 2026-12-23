using System.Buffers;
using Windows.Win32.System.Com.StructuredStorage;
using Windows.Win32.System.Variant;
using Windows.Win32.Graphics.Imaging;
using Windows.Win32.System.Com;

namespace ScreenShotX.App;

/// <summary>
/// Reading and writing image files with the Windows Imaging Component, so every format the
/// system has a codec for can be pinned, and captures can be saved as PNG, JPEG or BMP.
/// Images are top-down BGRA buffers, 4 bytes per pixel.
/// </summary>
internal static unsafe class ImageCodec
{
    private const uint GenericWrite = 0x40000000;
    // Refuse absurd sizes instead of trying to allocate them.
    private const ulong MaxPixels = 400_000_000;

    private delegate IWICBitmapDecoder* Opener(IWICImagingFactory* factory);

    /// <summary>
    /// Loads an image file. Unless keepAlpha is set, transparent areas are blended onto white
    /// and the result is opaque; with it the pixels come back as they are, colour not
    /// multiplied by alpha. Returns null if the file is not an image the system can decode.
    /// </summary>
    public static byte[]? Load(string path, out int width, out int height, bool keepAlpha = false) => Decode(factory =>
    {
        fixed (char* name = path)
            return factory->CreateDecoderFromFilename(name, null, GENERIC_ACCESS_RIGHTS.GENERIC_READ, WICDecodeOptions.WICDecodeMetadataCacheOnDemand);
    }, keepAlpha, out width, out height);

    /// <summary>The same for an image file held in memory (a PNG from the clipboard, say).</summary>
    public static byte[]? LoadFromMemory(ReadOnlySpan<byte> file, out int width, out int height, bool keepAlpha = false)
    {
        width = height = 0;
        if (file.IsEmpty) return null;
        fixed (byte* data = file)
        {
            var (at, length) = ((nint)data, (uint)file.Length);
            return Decode(factory => Open(factory, (byte*)at, length), keepAlpha, out width, out height);
        }
    }

    /// <summary>A decoder for an image file in memory, which has to stay in its place while the decoder is in use.</summary>
    public static IWICBitmapDecoder* Open(IWICImagingFactory* factory, byte* file, uint length)
    {
        IWICStream* stream;
        factory->CreateStream(&stream);
        try
        {
            stream->InitializeFromMemory(file, length);
            return factory->CreateDecoderFromStream((IStream*)stream, null, WICDecodeOptions.WICDecodeMetadataCacheOnDemand);
        }
        finally
        {
            stream->Release(); // the decoder holds on to it
        }
    }

    /// <summary>A frame of an image as BGRA, colour not multiplied by alpha. Null when it is empty or has more pixels than allowed.</summary>
    public static byte[]? ReadFrame(IWICImagingFactory* factory, IWICBitmapFrameDecode* frame, ulong maxPixels, out int width, out int height)
    {
        width = height = 0;
        IWICFormatConverter* converter = null;
        try
        {
            factory->CreateFormatConverter(&converter);
            Guid format = PInvoke.GUID_WICPixelFormat32bppBGRA;
            converter->Initialize((IWICBitmapSource*)frame, &format, WICBitmapDitherType.WICBitmapDitherTypeNone, null, 0, WICBitmapPaletteType.WICBitmapPaletteTypeCustom);
            uint w, h;
            converter->GetSize(&w, &h);
            if (w == 0 || h == 0 || (ulong)w * h > maxPixels) return null;
            var pixels = GC.AllocateUninitializedArray<byte>((int)(w * h * 4));
            fixed (byte* p = pixels) converter->CopyPixels(null, w * 4, (uint)pixels.Length, p);
            (width, height) = ((int)w, (int)h);
            return pixels;
        }
        finally
        {
            if (converter is not null) converter->Release();
        }
    }

    /// <summary>
    /// The picture in a clipboard bitmap (CF_DIB): a BMP file without its first 14 bytes. Always
    /// opaque; the fourth byte of such a bitmap holds anything.
    /// </summary>
    public static byte[]? LoadDib(ReadOnlySpan<byte> dib, out int width, out int height)
    {
        width = height = 0;
        if (Bitmaps.AsFile(dib) is not { } file || LoadFromMemory(file, out width, out height, keepAlpha: true) is not { } pixels) return null;
        fixed (byte* p = pixels) ImageOps.CopyOpaque((uint*)p, (uint*)p, pixels.Length / 4);
        return pixels;
    }

    private static byte[]? Decode(Opener open, bool keepAlpha, out int width, out int height)
    {
        width = height = 0;
        IWICImagingFactory* factory = null;
        IWICBitmapDecoder* decoder = null;
        IWICBitmapFrameDecode* frame = null;
        using var com = new ComScope();
        try
        {
            factory = CreateFactory();
            decoder = open(factory);
            decoder->GetFrame(0, &frame);
            if (ReadFrame(factory, frame, MaxPixels, out width, out height) is not { } pixels) return null;
            return !keepAlpha && AlphaImage.HasTransparency(pixels) ? AlphaImage.Flatten(pixels) : pixels;
        }
        // Too little memory just now says nothing about the file.
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log.Warn($"Image could not be decoded: {ex.GetType().Name} 0x{ex.HResult:X8}");
            return null;
        }
        finally
        {
            if (frame is not null) frame->Release();
            if (decoder is not null) decoder->Release();
            if (factory is not null) factory->Release();
        }
    }

    /// <summary>
    /// Writes an image; the format follows the file extension (PNG when it is not one we write).
    /// A file that is replaced stays as it was until the new one is complete. Throws on failure.
    /// </summary>
    /// <param name="keepAlpha">Write a PNG with its transparency. JPEG and BMP have none: the picture goes over white.</param>
    /// <param name="quality">For JPEG: 0 (smallest file) to 100 (best picture); -1 leaves it to the encoder. The other formats lose nothing and ignore it.</param>
    /// <param name="unique">Take another name rather than replace a file.</param>
    /// <returns>The file written.</returns>
    public static string Save(string path, byte[] bgra, int width, int height, bool keepAlpha = false, int quality = -1, bool unique = false)
    {
        Guid? container = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => PInvoke.GUID_ContainerFormatJpeg,
            ".bmp" => PInvoke.GUID_ContainerFormatBmp,
            _ => null,
        };
        Action<string> write = file =>
        {
            if (container is not { } format)
            {
                using var stream = File.OpenWrite(file);
                PngWriter.Write(stream, bgra, width, height, keepAlpha);
            }
            else Encode(file, format, keepAlpha ? AlphaImage.Flatten(bgra) : bgra, width, height, format == PInvoke.GUID_ContainerFormatJpeg ? quality : -1);
        };
        if (unique) return SafeFile.WriteNew(path, write);
        SafeFile.Write(path, write);
        return path;
    }

    // Three bytes per pixel, a band of rows at a time: the encoders take no fourth one.
    private static void Encode(string path, Guid container, byte[] bgra, int width, int height, int quality)
    {
        const int bandRows = 64;
        int stride = (width * 3 + 3) & ~3;
        byte[] band = ArrayPool<byte>.Shared.Rent(checked(stride * bandRows));
        IWICImagingFactory* factory = null;
        IWICStream* stream = null;
        IWICBitmapEncoder* encoder = null;
        IWICBitmapFrameEncode* frame = null;
        IPropertyBag2* options = null;
        using var com = new ComScope();
        try
        {
            factory = CreateFactory();
            factory->CreateStream(&stream);
            fixed (char* name = path) stream->InitializeFromFilename(name, GenericWrite);
            encoder = factory->CreateEncoder(&container, null);
            encoder->Initialize((IStream*)stream, WICBitmapEncoderCacheOption.WICBitmapEncoderNoCache);
            encoder->CreateNewFrame(&frame, &options);
            if (quality >= 0 && options is not null)
            {
                fixed (char* name = "ImageQuality")
                {
                    var option = new PROPBAG2 { pstrName = name };
                    var value = default(VARIANT);
                    value.Anonymous.Anonymous.vt = VARENUM.VT_R4;
                    value.Anonymous.Anonymous.Anonymous.fltVal = Math.Clamp(quality, 0, 100) / 100f;
                    options->Write(1, &option, &value);
                }
            }
            frame->Initialize(options);
            frame->SetSize((uint)width, (uint)height);
            Guid wanted = PInvoke.GUID_WICPixelFormat24bppBGR;
            Guid format = wanted;
            frame->SetPixelFormat(&format);
            if (format != wanted) throw new NotSupportedException($"WIC encoder rejected 24bppBGR ({format})");
            fixed (byte* source = bgra)
            fixed (byte* target = band)
            {
                for (int top = 0; top < height; top += bandRows)
                {
                    int rows = Math.Min(bandRows, height - top);
                    for (int y = 0; y < rows; y++)
                    {
                        byte* s = source + (long)(top + y) * width * 4, d = target + (long)y * stride;
                        for (int x = 0; x < width; x++, s += 4, d += 3)
                        {
                            d[0] = s[0];
                            d[1] = s[1];
                            d[2] = s[2];
                        }
                    }
                    frame->WritePixels((uint)rows, (uint)stride, (uint)(stride * rows), target);
                }
            }
            frame->Commit();
            encoder->Commit();
        }
        finally
        {
            if (options is not null) options->Release();
            if (frame is not null) frame->Release();
            if (encoder is not null) encoder->Release();
            if (stream is not null) stream->Release();
            if (factory is not null) factory->Release();
            ArrayPool<byte>.Shared.Return(band);
        }
    }

    /// <summary>COM for the calling thread while this is in scope: worker threads do not have it.</summary>
    public readonly ref struct ComScope
    {
        private readonly bool _entered;

        // Fails when the thread has it already in its other form, which will do as well.
        public ComScope() => _entered = PInvoke.CoInitializeEx(null, COINIT.COINIT_MULTITHREADED).Succeeded;

        public void Dispose()
        {
            if (_entered) PInvoke.CoUninitialize();
        }
    }

    public static IWICImagingFactory* CreateFactory()
    {
        Guid clsid = PInvoke.CLSID_WICImagingFactory, iid = IWICImagingFactory.IID_Guid;
        IWICImagingFactory* factory;
        PInvoke.CoCreateInstance(&clsid, null, CLSCTX.CLSCTX_INPROC_SERVER, &iid, (void**)&factory).ThrowOnFailure();
        return factory;
    }
}
