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
    private const int RpcEChangedMode = unchecked((int)0x80010106);

    /// <summary>Extensions the save dialog offers, lower case with the dot. The first is the default.</summary>
    public static readonly string[] SaveExtensions = [".png", ".jpg", ".bmp"];

    /// <summary>
    /// Loads an image file. Unless keepAlpha is set, transparent areas are blended onto white
    /// and the result is opaque; with it the pixels come back as they are, colour not
    /// multiplied by alpha. Returns null if the file is not an image the system can decode.
    /// </summary>
    public static byte[]? Load(string path, out int width, out int height, bool keepAlpha = false)
    {
        width = height = 0;
        bool comInit = EnsureCom();
        IWICImagingFactory* factory = null;
        IWICBitmapDecoder* decoder = null;
        try
        {
            factory = CreateFactory();
            fixed (char* name = path)
                decoder = factory->CreateDecoderFromFilename(name, null, GENERIC_ACCESS_RIGHTS.GENERIC_READ, WICDecodeOptions.WICDecodeMetadataCacheOnDemand);
            return Decode(factory, decoder, out width, out height, keepAlpha);
        }
        catch (Exception ex)
        {
            Log.Warn($"Image could not be decoded: {ex.GetType().Name} 0x{ex.HResult:X8}");
            return null;
        }
        finally
        {
            if (decoder is not null) decoder->Release();
            if (factory is not null) factory->Release();
            if (comInit) PInvoke.CoUninitialize();
        }
    }

    /// <summary>The same for an image file held in memory (a PNG from the clipboard, say).</summary>
    public static byte[]? LoadFromMemory(ReadOnlySpan<byte> file, out int width, out int height, bool keepAlpha = false)
    {
        width = height = 0;
        if (file.IsEmpty) return null;
        bool comInit = EnsureCom();
        IWICImagingFactory* factory = null;
        IWICStream* stream = null;
        IWICBitmapDecoder* decoder = null;
        try
        {
            factory = CreateFactory();
            factory->CreateStream(&stream);
            fixed (byte* data = file)
            {
                stream->InitializeFromMemory(data, (uint)file.Length);
                decoder = factory->CreateDecoderFromStream((IStream*)stream, null, WICDecodeOptions.WICDecodeMetadataCacheOnDemand);
                return Decode(factory, decoder, out width, out height, keepAlpha);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Image data could not be decoded: {ex.GetType().Name} 0x{ex.HResult:X8}");
            return null;
        }
        finally
        {
            if (decoder is not null) decoder->Release();
            if (stream is not null) stream->Release();
            if (factory is not null) factory->Release();
            if (comInit) PInvoke.CoUninitialize();
        }
    }

    private static byte[]? Decode(IWICImagingFactory* factory, IWICBitmapDecoder* decoder, out int width, out int height, bool keepAlpha)
    {
        width = height = 0;
        IWICBitmapFrameDecode* frame = null;
        IWICFormatConverter* converter = null;
        try
        {
            decoder->GetFrame(0, &frame);
            factory->CreateFormatConverter(&converter);
            Guid format = PInvoke.GUID_WICPixelFormat32bppBGRA;
            converter->Initialize((IWICBitmapSource*)frame, &format, WICBitmapDitherType.WICBitmapDitherTypeNone, null, 0, WICBitmapPaletteType.WICBitmapPaletteTypeCustom);

            uint w, h;
            converter->GetSize(&w, &h);
            // Refuse absurd sizes instead of trying to allocate them.
            if (w == 0 || h == 0 || (ulong)w * h > 400_000_000) return null;

            var pixels = new byte[checked((int)(w * h * 4))];
            fixed (byte* p = pixels)
                converter->CopyPixels(null, w * 4, (uint)pixels.Length, p);

            if (!keepAlpha && AlphaImage.HasTransparency(pixels))
                pixels = AlphaImage.Flatten(pixels);
            width = (int)w;
            height = (int)h;
            return pixels;
        }
        finally
        {
            if (converter is not null) converter->Release();
            if (frame is not null) frame->Release();
        }
    }

    /// <summary>
    /// Writes an opaque image; the format follows the file extension (PNG when it is not one we
    /// write). Throws on failure.
    /// </summary>
    /// <param name="quality">For JPEG: 0 (smallest file) to 100 (best picture); -1 leaves it to the encoder. The other formats lose nothing and ignore it.</param>
    public static void Save(string path, byte[] bgra, int width, int height, int quality = -1)
    {
        string extension = Path.GetExtension(path).ToLowerInvariant();
        if (extension is not (".jpg" or ".jpeg" or ".bmp"))
        {
            PngWriter.Write(path, bgra, width, height);
            return;
        }

        // Neither format keeps transparency: write three bytes per pixel.
        int stride = (width * 3 + 3) & ~3;
        int totalBytes = checked(stride * height);
        byte[] bgr = ArrayPool<byte>.Shared.Rent(totalBytes);
        bool comInit = EnsureCom();
        IWICImagingFactory* factory = null;
        IWICStream* stream = null;
        IWICBitmapEncoder* encoder = null;
        IWICBitmapFrameEncode* frame = null;
        IPropertyBag2* options = null;
        try
        {
            fixed (byte* sBase = bgra)
            fixed (byte* dBase = bgr)
            {
                for (int y = 0; y < height; y++)
                {
                    byte* s = sBase + (long)y * width * 4;
                    byte* d = dBase + (long)y * stride;
                    for (int x = 0; x < width; x++, s += 4, d += 3)
                    {
                        d[0] = s[0];
                        d[1] = s[1];
                        d[2] = s[2];
                    }
                }
            }

            factory = CreateFactory();
            factory->CreateStream(&stream);
            fixed (char* name = path) stream->InitializeFromFilename(name, GenericWrite);

            Guid container = extension == ".bmp" ? PInvoke.GUID_ContainerFormatBmp : PInvoke.GUID_ContainerFormatJpeg;
            encoder = factory->CreateEncoder(&container, null);
            encoder->Initialize((IStream*)stream, WICBitmapEncoderCacheOption.WICBitmapEncoderNoCache);
            encoder->CreateNewFrame(&frame, &options);
            if (quality >= 0 && extension != ".bmp" && options is not null)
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
            fixed (byte* p = bgr) frame->WritePixels((uint)height, (uint)stride, (uint)totalBytes, p);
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
            if (comInit) PInvoke.CoUninitialize();
            ArrayPool<byte>.Shared.Return(bgr);
        }
    }

    // Worker threads (e.g. ImageOutput.SaveInBackground) do not initialize COM by default.
    private static bool EnsureCom()
    {
        var hr = PInvoke.CoInitializeEx(null, COINIT.COINIT_MULTITHREADED);
        return hr.Succeeded && hr.Value != RpcEChangedMode;
    }

    private static IWICImagingFactory* CreateFactory()
    {
        Guid clsid = PInvoke.CLSID_WICImagingFactory, iid = IWICImagingFactory.IID_Guid;
        IWICImagingFactory* factory;
        PInvoke.CoCreateInstance(&clsid, null, CLSCTX.CLSCTX_INPROC_SERVER, &iid, (void**)&factory).ThrowOnFailure();
        return factory;
    }
}
