using System.Diagnostics;
using Windows.Win32.System.WinRT;

namespace ScreenShotX.App.Capture;

/// <summary>How a text recognition ended.</summary>
internal enum OcrOutcome
{
    /// <summary>Text or a QR code was found.</summary>
    Text,
    /// <summary>The picture was read, and there is neither in it.</summary>
    Nothing,
    /// <summary>Windows has no recognition language installed.</summary>
    NoLanguage,
    Failed,
}

/// <param name="CodesOnly">The text comes from QR codes alone.</param>
internal readonly record struct OcrResult(OcrOutcome Outcome, string Text, bool CodesOnly = false);

/// <summary>
/// Reads the text in a picture with the recognizer that is part of Windows
/// (<c>Windows.Media.Ocr</c>), and QR codes with <see cref="QrReader"/>, on the device (spec 01 §1.10).
///
/// The recognizer is a Windows Runtime API. There is no projection for it here and COM marshalling is
/// off, so the objects are reached the plain way: an activation factory by class name, then
/// calls through the interfaces' method tables. The slot numbers are the order of the methods
/// in the interface definitions, after the six of IInspectable (three for IUnknown interfaces).
///
/// Recognition takes a moment and waits for an asynchronous operation, so it runs on a thread
/// of its own, never on the UI thread.
/// </summary>
internal static unsafe class TextRecognizer
{
    private const int BitmapPixelFormatBgra8 = 87;
    private const double TimeLimitMilliseconds = 60_000;

    private static readonly Guid OcrEngineStatics = new("5bffa85a-3384-3540-9940-699120d428a8");
    private static readonly Guid SoftwareBitmapStatics = new("df0385db-672f-4a9d-806e-c2442f343e86");
    private static readonly Guid BufferFactory = new("71af914d-c10f-484b-bc50-14bc623b3a27");
    private static readonly Guid BufferByteAccess = new("905a0fef-bc53-11df-8c49-001e4fc686da");
    private static readonly Guid AsyncInfo = new("00000036-0000-0000-c000-000000000046");

    /// <summary>Recognizes on a worker thread; <paramref name="done"/> is called there when it is over.</summary>
    public static void RecognizeInBackground(byte[] bgra, int width, int height, Action<OcrResult> done)
    {
        var thread = new Thread(() =>
        {
            OcrResult result;
            try
            {
                result = Recognize(bgra, width, height);
            }
            catch (Exception ex)
            {
                Log.Error("Text recognition failed", ex);
                result = new OcrResult(OcrOutcome.Failed, "");
            }
            done(result);
        }) { IsBackground = true, Name = "Text recognition" };
        thread.Start();
    }

    /// <summary>
    /// Recognizes the text in a top-down BGRA picture and appends what its QR codes say, a line
    /// each. Blocks until the system is done; call it from a worker thread.
    /// </summary>
    public static OcrResult Recognize(byte[] bgra, int width, int height)
    {
        if (width <= 0 || height <= 0 || bgra.Length < (long)width * height * 4) return new OcrResult(OcrOutcome.Nothing, "");
        long start = Stopwatch.GetTimestamp();
        var codes = QrReader.Read(bgra, width, height, FromCodePage);
        Log.Info($"QR codes: {codes.Count} in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms");
        if (codes.Count == 0) return RecognizeText(bgra, width, height);

        // The recognizer takes the pattern of a code for letters.
        var picture = (byte[])bgra.Clone();
        foreach (var code in codes)
        {
            var area = code.Bounds.Intersect(new RectI(0, 0, width, height));
            for (int y = area.Top; y < area.Bottom; y++) picture.AsSpan((y * width + area.Left) * 4, area.Width * 4).Fill(255);
        }
        // A code needs no language, so it counts even where Windows cannot read text.
        string text = RecognizeText(picture, width, height).Text;
        return new OcrResult(OcrOutcome.Text, OcrText.WithCodes(text, codes.Select(c => c.Text)), CodesOnly: text.Length == 0);
    }

    private static string? FromCodePage(int codePage, byte[] bytes)
    {
        fixed (byte* source = bytes)
        {
            var strict = Windows.Win32.Globalization.MULTI_BYTE_TO_WIDE_CHAR_FLAGS.MB_ERR_INVALID_CHARS;
            int length = PInvoke.MultiByteToWideChar((uint)codePage, strict, new PCSTR(source), bytes.Length, default, 0);
            if (length <= 0) return null;
            var text = new char[length];
            fixed (char* target = text)
                return PInvoke.MultiByteToWideChar((uint)codePage, strict, new PCSTR(source), bytes.Length, target, length) == length ? new string(text) : null;
        }
    }

    private static OcrResult RecognizeText(byte[] bgra, int width, int height)
    {
        long start = Stopwatch.GetTimestamp();
        // Harmless when the thread is already initialized, in whatever way.
        bool roInit = PInvoke.RoInitialize(RO_INIT_TYPE.RO_INIT_MULTITHREADED).Succeeded;

        void* statics = null, engine = null;
        try
        {
            if (Factory("Windows.Media.Ocr.OcrEngine", OcrEngineStatics, &statics).Failed || statics is null)
            {
                Log.Warn("Text recognition is not available on this system");
                return new OcrResult(OcrOutcome.Failed, "");
            }

            // The languages the user reads first; else whatever recognizer is installed.
            Call(statics, 10, &engine); // TryCreateFromUserProfileLanguages
            if (engine is null && !FirstInstalledEngine(statics, &engine))
            {
                Log.Warn("Text recognition: no recognition language is installed");
                return new OcrResult(OcrOutcome.NoLanguage, "");
            }

            uint limit = 0;
            Call(statics, 6, &limit); // get_MaxImageDimension
            if (limit == 0) limit = 2600;

            // Making a scrolling capture small enough would make its text too small to read.
            var lines = new List<string>();
            var strips = TextStrips.Cut(bgra, width, height, (int)limit);
            foreach (var (top, rows) in strips)
            {
                byte[] strip = strips.Count == 1 ? bgra : bgra.AsSpan((int)((long)top * width * 4), rows * width * 4).ToArray();
                if (!Recognize(engine, strip, width, rows, (int)limit, lines)) return new OcrResult(OcrOutcome.Failed, "");
            }
            string text = OcrText.Join(lines);
            Log.Info($"Text recognition: {text.Length} characters from {width}×{height} in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms");
            return new OcrResult(text.Length > 0 ? OcrOutcome.Text : OcrOutcome.Nothing, text);
        }
        finally
        {
            Release(engine);
            Release(statics);
            if (roInit) PInvoke.RoUninitialize();
        }
    }

    /// <summary>Reads one picture and adds its lines of text to the ones there are. False when that failed.</summary>
    private static bool Recognize(void* engine, byte[] bgra, int width, int height, int limit, List<string> lines)
    {
        void* bitmap = null, operation = null, result = null;
        try
        {
            var (pixels, w, h) = Fit(bgra, width, height, limit);
            bitmap = CreateBitmap(pixels, w, h);
            if (bitmap is null) return false;

            // RecognizeAsync(bitmap, out operation)
            var hr = ((delegate* unmanaged[Stdcall]<void*, void*, void**, HRESULT>)(*(void***)engine)[6])(engine, bitmap, &operation);
            if (hr.Failed || operation is null)
            {
                Log.Warn($"Text recognition did not start 0x{hr.Value:X8}");
                return false;
            }
            if (!Wait(operation)) return false;
            if (Call(operation, 8, &result).Failed || result is null) return false; // GetResults
            lines.AddRange(Lines(result));
            return true;
        }
        finally
        {
            Release(result);
            Release(operation);
            Release(bitmap);
        }
    }

    /// <summary>True when Windows has at least one recognition language. May be called from any thread.</summary>
    public static bool HasLanguage()
    {
        bool roInit = PInvoke.RoInitialize(RO_INIT_TYPE.RO_INIT_MULTITHREADED).Succeeded;
        void* statics = null, engine = null;
        try
        {
            if (Factory("Windows.Media.Ocr.OcrEngine", OcrEngineStatics, &statics).Failed || statics is null) return false;
            return FirstInstalledEngine(statics, &engine);
        }
        finally
        {
            Release(engine);
            Release(statics);
            if (roInit) PInvoke.RoUninitialize();
        }
    }

    private static bool FirstInstalledEngine(void* statics, void** engine)
    {
        void* languages = null, language = null;
        try
        {
            uint count = 0;
            if (Call(statics, 7, &languages).Failed || languages is null) return false; // get_AvailableRecognizerLanguages
            Call(languages, 7, &count); // IVectorView.get_Size
            for (uint i = 0; i < count && *engine is null; i++)
            {
                // IVectorView.GetAt(index, out item)
                if (((delegate* unmanaged[Stdcall]<void*, uint, void**, HRESULT>)(*(void***)languages)[6])(languages, i, &language).Failed || language is null) continue;
                // TryCreateFromLanguage(language, out engine)
                ((delegate* unmanaged[Stdcall]<void*, void*, void**, HRESULT>)(*(void***)statics)[9])(statics, language, engine);
                Release(language);
                language = null;
            }
            return *engine is not null;
        }
        finally
        {
            Release(language);
            Release(languages);
        }
    }

    /// <summary>A software bitmap holding a copy of the pixels; null when the system refuses.</summary>
    private static void* CreateBitmap(byte[] bgra, int width, int height)
    {
        void* bufferFactory = null, buffer = null, access = null, bitmapStatics = null, bitmap = null;
        try
        {
            uint size = checked((uint)(width * height * 4));
            if (Factory("Windows.Storage.Streams.Buffer", BufferFactory, &bufferFactory).Failed || bufferFactory is null) return null;
            // IBufferFactory.Create(capacity, out buffer)
            if (((delegate* unmanaged[Stdcall]<void*, uint, void**, HRESULT>)(*(void***)bufferFactory)[6])(bufferFactory, size, &buffer).Failed || buffer is null) return null;

            Guid iid = BufferByteAccess;
            if (((delegate* unmanaged[Stdcall]<void*, Guid*, void**, HRESULT>)(*(void***)buffer)[0])(buffer, &iid, &access).Failed || access is null) return null;
            byte* bytes = null;
            // IBufferByteAccess.Buffer(out bytes): an IUnknown interface, so its first own method is slot 3.
            if (((delegate* unmanaged[Stdcall]<void*, byte**, HRESULT>)(*(void***)access)[3])(access, &bytes).Failed || bytes is null) return null;
            fixed (byte* source = bgra) Buffer.MemoryCopy(source, bytes, size, size);
            // IBuffer.put_Length(length)
            ((delegate* unmanaged[Stdcall]<void*, uint, HRESULT>)(*(void***)buffer)[8])(buffer, size);

            if (Factory("Windows.Graphics.Imaging.SoftwareBitmap", SoftwareBitmapStatics, &bitmapStatics).Failed || bitmapStatics is null) return null;
            // ISoftwareBitmapStatics.CreateCopyFromBuffer(buffer, format, width, height, out bitmap)
            var hr = ((delegate* unmanaged[Stdcall]<void*, void*, int, int, int, void**, HRESULT>)(*(void***)bitmapStatics)[9])(
                bitmapStatics, buffer, BitmapPixelFormatBgra8, width, height, &bitmap);
            if (hr.Failed) Log.Warn($"Text recognition: the picture could not be handed over 0x{hr.Value:X8}");
            return hr.Succeeded ? bitmap : null;
        }
        finally
        {
            Release(bitmapStatics);
            Release(access);
            Release(buffer);
            Release(bufferFactory);
        }
    }

    /// <summary>Waits for an asynchronous operation. True when it completed; false when it failed or took too long.</summary>
    private static bool Wait(void* operation)
    {
        void* info = null;
        Guid iid = AsyncInfo;
        if (((delegate* unmanaged[Stdcall]<void*, Guid*, void**, HRESULT>)(*(void***)operation)[0])(operation, &iid, &info).Failed || info is null) return false;
        try
        {
            long start = Stopwatch.GetTimestamp();
            while (true)
            {
                int status = 0; // 0 started, 1 completed, 2 canceled, 3 error
                if (Call(info, 7, &status).Failed) return false;
                if (status == 1) return true;
                if (status != 0)
                {
                    int error = 0;
                    Call(info, 8, &error);
                    Log.Warn($"Text recognition ended with an error 0x{error:X8}");
                    return false;
                }
                if (Stopwatch.GetElapsedTime(start).TotalMilliseconds > TimeLimitMilliseconds)
                {
                    Log.Warn("Text recognition did not finish in time");
                    return false;
                }
                Thread.Sleep(10);
            }
        }
        finally
        {
            Release(info);
        }
    }

    /// <summary>The text of each line of a result, top to bottom.</summary>
    private static List<string> Lines(void* result)
    {
        var lines = new List<string>();
        void* list = null;
        if (Call(result, 6, &list).Failed || list is null) return lines; // IOcrResult.get_Lines
        try
        {
            uint count = 0;
            Call(list, 7, &count);
            for (uint i = 0; i < count; i++)
            {
                void* line = null;
                if (((delegate* unmanaged[Stdcall]<void*, uint, void**, HRESULT>)(*(void***)list)[6])(list, i, &line).Failed || line is null) continue;
                HSTRING text = default;
                if (Call(line, 7, &text).Succeeded) // IOcrLine.get_Text
                {
                    uint length = 0;
                    char* characters = PInvoke.WindowsGetStringRawBuffer(text, &length).Value;
                    if (characters is not null && length > 0) lines.Add(new string(characters, 0, (int)length));
                    PInvoke.WindowsDeleteString(text);
                }
                Release(line);
            }
        }
        finally
        {
            Release(list);
        }
        return lines;
    }

    /// <summary>
    /// The picture in a size the recognizer takes and reads well: halved until it is within the
    /// limit; doubled when it is small, because letters of ordinary screen size are below what
    /// the recognizer was made for.
    /// </summary>
    internal static (byte[] Pixels, int Width, int Height) Fit(byte[] bgra, int width, int height, int limit)
    {
        while (width > limit || height > limit)
        {
            int w = Math.Max(1, width / 2), h = Math.Max(1, height / 2);
            var half = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int from = (y * 2 * width + x * 2) * 4, to = (y * w + x) * 4;
                int right = x * 2 + 1 < width ? 4 : 0, down = y * 2 + 1 < height ? width * 4 : 0;
                for (int c = 0; c < 4; c++)
                    half[to + c] = (byte)((bgra[from + c] + bgra[from + right + c] + bgra[from + down + c] + bgra[from + down + right + c] + 2) / 4);
            }
            (bgra, width, height) = (half, w, h);
        }
        if (width * 2 <= limit && height * 2 <= limit && (long)width * height <= 2_000_000)
        {
            int w = width * 2, h = height * 2;
            var twice = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
            {
                // Bilinear: each new pixel sits a quarter of an old pixel off the old grid.
                float sy = Math.Clamp((y + 0.5f) / 2 - 0.5f, 0, height - 1);
                int y0 = (int)sy, y1 = Math.Min(height - 1, y0 + 1);
                int fy = (int)((sy - y0) * 256);
                for (int x = 0; x < w; x++)
                {
                    float sx = Math.Clamp((x + 0.5f) / 2 - 0.5f, 0, width - 1);
                    int x0 = (int)sx, x1 = Math.Min(width - 1, x0 + 1);
                    int fx = (int)((sx - x0) * 256);
                    int a = (y0 * width + x0) * 4, b = (y0 * width + x1) * 4, c = (y1 * width + x0) * 4, d = (y1 * width + x1) * 4, to = (y * w + x) * 4;
                    for (int k = 0; k < 3; k++)
                    {
                        int top = bgra[a + k] * (256 - fx) + bgra[b + k] * fx, bottom = bgra[c + k] * (256 - fx) + bgra[d + k] * fx;
                        twice[to + k] = (byte)((top * (256 - fy) + bottom * fy) >> 16);
                    }
                    twice[to + 3] = 255;
                }
            }
            (bgra, width, height) = (twice, w, h);
        }
        return (bgra, width, height);
    }

    private static HRESULT Factory(string className, Guid iid, void** factory)
    {
        HSTRING name;
        fixed (char* text = className)
        {
            var created = PInvoke.WindowsCreateString(text, (uint)className.Length, &name);
            if (created.Failed) return created;
        }
        var hr = PInvoke.RoGetActivationFactory(name, &iid, factory);
        PInvoke.WindowsDeleteString(name);
        return hr;
    }

    /// <summary>Calls a method that takes nothing and returns one value through a pointer: most property getters.</summary>
    private static HRESULT Call(void* instance, int slot, void* value) =>
        ((delegate* unmanaged[Stdcall]<void*, void*, HRESULT>)(*(void***)instance)[slot])(instance, value);

    private static void Release(void* instance)
    {
        if (instance is not null) ((delegate* unmanaged[Stdcall]<void*, uint>)(*(void***)instance)[2])(instance);
    }
}
