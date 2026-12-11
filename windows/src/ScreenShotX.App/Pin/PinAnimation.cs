using Windows.Win32.Graphics.Imaging;
using Windows.Win32.System.Com;
using Windows.Win32.System.Com.StructuredStorage;

namespace ScreenShotX.App.Pin;

/// <summary>A change to a picture that every frame of an animation can take: a turn, a flip, new colours.</summary>
internal delegate (byte[] Pixels, int Width, int Height) ImageChange(byte[] pixels, int width, int height);

/// <summary>
/// An animated image a pin plays (spec 03 §3.2): every frame as a whole picture, how long each
/// is shown, and the file it came from, which is kept beside the pin's PNG so the animation
/// survives a restart (spec 03 §3.10). GIF is read, through the system's decoder; the frames
/// are put together by <see cref="Animation.Compose"/>.
/// </summary>
internal sealed unsafe class PinAnimation
{
    public const string Extension = ".gif";

    // Frames are kept decoded. Beyond these sizes an image is pinned as a still picture.
    private const long MaxDecodedBytes = 256L * 1024 * 1024, MaxFileBytes = 64L * 1024 * 1024;
    private const int MaxFrames = 2000;
    private const ushort VtUi1 = 17, VtUi2 = 18, VtUi4 = 19, VtBool = 11;

    private PinAnimation(byte[][] frames, int[] delays, int width, int height, byte[] first, int baseWidth, int baseHeight, byte[] file)
    {
        Frames = frames;
        Delays = delays;
        Width = width;
        Height = height;
        FirstFrame = first;
        BaseWidth = baseWidth;
        BaseHeight = baseHeight;
        File = file;
        HasAlpha = frames.Any(f => AlphaImage.HasTransparency(f));
    }

    /// <summary>The frames as they are shown: top-down BGRA, all of the same size.</summary>
    public byte[][] Frames { get; }

    /// <summary>Milliseconds each frame stays on screen.</summary>
    public int[] Delays { get; }
    public int Width { get; }
    public int Height { get; }

    /// <summary>The first frame and the size as the file has them, before any turn or flip.</summary>
    public byte[] FirstFrame { get; }
    public int BaseWidth { get; }
    public int BaseHeight { get; }

    /// <summary>The image file itself.</summary>
    public byte[] File { get; }
    public bool HasAlpha { get; }

    /// <summary>Every frame changed the same way.</summary>
    public PinAnimation Changed(ImageChange change)
    {
        var frames = new byte[Frames.Length][];
        int width = Width, height = Height;
        for (int i = 0; i < frames.Length; i++) (frames[i], width, height) = change(Frames[i], Width, Height);
        return new PinAnimation(frames, Delays, width, height, FirstFrame, BaseWidth, BaseHeight, File);
    }

    /// <summary>The animation turned and mirrored as a pin's record says.</summary>
    public PinAnimation Oriented(PinOrientation orientation) => orientation.IsIdentity
        ? this
        : Changed((pixels, width, height) => (orientation.Apply(pixels, ref width, ref height), width, height));

    /// <summary>Reads an animated GIF file. Null for anything else: a still image, another format, a file too large to play.</summary>
    public static PinAnimation? Load(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > MaxFileBytes || info.Length < 6) return null;
            // Only the first bytes are needed to tell; most image files are not animations.
            using (var stream = System.IO.File.OpenRead(path))
            {
                Span<byte> magic = stackalloc byte[3];
                if (stream.Read(magic) < 3 || !IsGif(magic)) return null;
            }
            return Load(System.IO.File.ReadAllBytes(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool IsGif(ReadOnlySpan<byte> file) => file.Length >= 3 && file[0] == (byte)'G' && file[1] == (byte)'I' && file[2] == (byte)'F';

    public static PinAnimation? Load(byte[] file)
    {
        if (!IsGif(file)) return null;
        IWICImagingFactory* factory = null;
        IWICStream* stream = null;
        IWICBitmapDecoder* decoder = null;
        IWICMetadataQueryReader* global = null;
        try
        {
            Guid clsid = PInvoke.CLSID_WICImagingFactory, iid = IWICImagingFactory.IID_Guid;
            PInvoke.CoCreateInstance(&clsid, null, CLSCTX.CLSCTX_INPROC_SERVER, &iid, (void**)&factory).ThrowOnFailure();
            factory->CreateStream(&stream);
            fixed (byte* data = file)
            {
                stream->InitializeFromMemory(data, (uint)file.Length);
                decoder = factory->CreateDecoderFromStream((IStream*)stream, null, WICDecodeOptions.WICDecodeMetadataCacheOnDemand);

                uint count;
                decoder->GetFrameCount(&count);
                if (count < 2 || count > MaxFrames) return null;

                decoder->GetMetadataQueryReader(&global);
                int canvasWidth = Read(global, "/logscrdesc/Width"), canvasHeight = Read(global, "/logscrdesc/Height");

                var pieces = new List<AnimationPiece>((int)count);
                var delays = new int[count];
                for (uint i = 0; i < count; i++)
                {
                    var piece = ReadPiece(factory, decoder, i, out delays[i]);
                    if (piece is null) return null;
                    pieces.Add(piece);
                    // A file without a usable screen size is as large as its first frame.
                    if (i == 0 && (canvasWidth < 1 || canvasHeight < 1)) (canvasWidth, canvasHeight) = (piece.Left + piece.Width, piece.Top + piece.Height);
                    if ((long)canvasWidth * canvasHeight * 4 * count > MaxDecodedBytes)
                    {
                        Log.Info("An animated image is too large to play and is pinned as a still picture");
                        return null;
                    }
                }
                var frames = Animation.Compose(canvasWidth, canvasHeight, pieces).ToArray();
                Log.Info($"Animated image read: {frames.Length} frames, {canvasWidth}×{canvasHeight}");
                return new PinAnimation(frames, delays, canvasWidth, canvasHeight, frames[0], canvasWidth, canvasHeight, file);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"An animated image could not be read: {ex.GetType().Name} 0x{ex.HResult:X8}");
            return null;
        }
        finally
        {
            if (global is not null) global->Release();
            if (decoder is not null) decoder->Release();
            if (stream is not null) stream->Release();
            if (factory is not null) factory->Release();
        }
    }

    private static AnimationPiece? ReadPiece(IWICImagingFactory* factory, IWICBitmapDecoder* decoder, uint index, out int delay)
    {
        delay = 100;
        IWICBitmapFrameDecode* frame = null;
        IWICFormatConverter* converter = null;
        IWICMetadataQueryReader* reader = null;
        try
        {
            decoder->GetFrame(index, &frame);
            frame->GetMetadataQueryReader(&reader);
            int left = Read(reader, "/imgdesc/Left"), top = Read(reader, "/imgdesc/Top");
            int disposal = Read(reader, "/grctlext/Disposal");
            delay = Animation.DelayMilliseconds(Read(reader, "/grctlext/Delay"));

            factory->CreateFormatConverter(&converter);
            Guid format = PInvoke.GUID_WICPixelFormat32bppBGRA;
            converter->Initialize((IWICBitmapSource*)frame, &format, WICBitmapDitherType.WICBitmapDitherTypeNone, null, 0, WICBitmapPaletteType.WICBitmapPaletteTypeCustom);
            uint w, h;
            converter->GetSize(&w, &h);
            if (w == 0 || h == 0 || w > 32767 || h > 32767) return null;
            var pixels = new byte[w * h * 4];
            fixed (byte* p = pixels) converter->CopyPixels(null, w * 4, (uint)pixels.Length, p);
            return new AnimationPiece(left, top, (int)w, (int)h, pixels, disposal);
        }
        finally
        {
            if (reader is not null) reader->Release();
            if (converter is not null) converter->Release();
            if (frame is not null) frame->Release();
        }
    }

    // One small number from the image's metadata; 0 when it is not there.
    private static int Read(IWICMetadataQueryReader* reader, string name)
    {
        PROPVARIANT value = default;
        try
        {
            fixed (char* text = name) reader->GetMetadataByName(text, &value);
            // The variant's type is its first two bytes and a number sits at offset 8.
            byte* raw = (byte*)&value;
            return *(ushort*)raw switch
            {
                VtUi1 => raw[8],
                VtUi2 => *(ushort*)(raw + 8),
                VtUi4 => (int)Math.Min(*(uint*)(raw + 8), int.MaxValue),
                VtBool => *(short*)(raw + 8) != 0 ? 1 : 0,
                _ => 0,
            };
        }
        catch (Exception)
        {
            return 0;
        }
        finally
        {
            PInvoke.PropVariantClear(&value);
        }
    }
}
