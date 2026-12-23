using System.Diagnostics;
using System.Runtime.InteropServices;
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
/// <param name="Incomplete">Text may be missing: part of the picture, or all but its codes, could not be read.</param>
internal readonly record struct OcrResult(OcrOutcome Outcome, string Text, bool CodesOnly = false, bool Incomplete = false);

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
    private const double Enlarge = 1.5;
    // A whole 1080p screen at a time; from about there on the recognizer takes far longer than twice as long for twice the picture.
    private const int StripPixels = 2_100_000, MinStripRows = 200;
    // How far a strip is read beyond its ends, for the lines that lie across them.
    private const int StripMargin = 64;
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
        var text = RecognizeText(picture, width, height);
        return new OcrResult(OcrOutcome.Text, OcrText.WithCodes(text.Text, codes.Select(c => c.Text)), CodesOnly: text.Text.Length == 0,
            Incomplete: text.Incomplete || text.Outcome == OcrOutcome.Failed);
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

            engine = CreateEngine(statics);
            if (engine is null)
            {
                Log.Warn("Text recognition: no recognition language is installed");
                return new OcrResult(OcrOutcome.NoLanguage, "");
            }

            uint side = 0;
            Call(statics, 6, &side); // get_MaxImageDimension
            int limit = side == 0 ? 2600 : (int)side;

            // One strip after another: reading several at a time was measured to be no faster.
            var lines = new List<string>();
            var strips = TextStrips.Cut(bgra, width, height, Math.Clamp(StripPixels / width, Math.Min(MinStripRows, limit / 2), limit / 2));
            int failed = strips.Count(strip => !ReadStrip(engine, bgra, width, height, strip.Top, strip.Height, limit, start, lines));
            string text = OcrText.Join(lines);
            Log.Info($"Text recognition: {text.Length} characters from {width}×{height} in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms, {strips.Count} strips, {failed} failed");
            return new OcrResult(text.Length > 0 ? OcrOutcome.Text : failed > 0 ? OcrOutcome.Failed : OcrOutcome.Nothing, text, Incomplete: failed > 0);
        }
        finally
        {
            Release(engine);
            Release(statics);
            if (roInit) PInvoke.RoUninitialize();
        }
    }

    /// <summary>
    /// Adds the lines of text whose middle is in some rows of a picture. False when they could
    /// not be read. With text in columns there may be no row between two lines to cut at, so
    /// more is read than asked for, and each line counts for one strip.
    /// </summary>
    private static bool ReadStrip(void* engine, byte[] bgra, int width, int height, int top, int rows, int limit, long start, List<string> lines)
    {
        if (OutOfTime(start)) return false;
        void* bitmap = null, operation = null, result = null;
        try
        {
            // Text of ordinary screen size is at the lower end of what the recognizer was made for.
            double scale = Math.Min(Enlarge, (double)limit / width);
            int from = Math.Max(0, top - StripMargin), bottom = top + rows;
            // In the enlarged picture; nothing is left out at the picture's own ends.
            double first = top == 0 ? double.MinValue : (top - from) * scale, end = bottom == height ? double.MaxValue : (bottom - from) * scale;
            rows = Math.Min(height, bottom + StripMargin) - from;
            int w = Math.Max(1, (int)(width * scale)), h = Math.Max(1, (int)(rows * scale));
            var pixels = new byte[w * h * 4];
            AlphaImage.Render(bgra.AsSpan(from * width * 4, rows * width * 4), width, rows, new RectI(0, 0, width, rows),
                MemoryMarshal.Cast<byte, uint>(pixels.AsSpan()), w, w, h, smooth: true, PinBackground.Transparent);
            bitmap = CreateBitmap(pixels, w, h);
            if (bitmap is null) return false;

            // RecognizeAsync(bitmap, out operation)
            var hr = ((delegate* unmanaged[Stdcall]<void*, void*, void**, HRESULT>)(*(void***)engine)[6])(engine, bitmap, &operation);
            if (hr.Failed || operation is null)
            {
                Log.Warn($"Text recognition did not start 0x{hr.Value:X8}");
                return false;
            }
            if (!Wait(operation, start) || Call(operation, 8, &result).Failed || result is null) return false; // GetResults
            AddLines(result, first, end, lines);
            return true;
        }
        finally
        {
            Release(result);
            Release(operation);
            Release(bitmap);
        }
    }

    /// <summary>For the languages the user reads first, else for whatever recognizer is installed; null when there is none.</summary>
    private static void* CreateEngine(void* statics)
    {
        void* engine = null;
        Call(statics, 10, &engine); // TryCreateFromUserProfileLanguages
        if (engine is null) FirstInstalledEngine(statics, &engine);
        return engine;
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

    private static bool OutOfTime(long start) => Stopwatch.GetElapsedTime(start).TotalMilliseconds > TimeLimitMilliseconds;

    /// <summary>Waits for an asynchronous operation. True when it completed; false when it failed or took too long.</summary>
    /// <param name="start">When reading the picture began: the limit is for all of it.</param>
    private static bool Wait(void* operation, long start)
    {
        void* info = null;
        Guid iid = AsyncInfo;
        if (((delegate* unmanaged[Stdcall]<void*, Guid*, void**, HRESULT>)(*(void***)operation)[0])(operation, &iid, &info).Failed || info is null) return false;
        try
        {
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
                if (OutOfTime(start))
                {
                    Log.Warn("Text recognition did not finish in time");
                    ((delegate* unmanaged[Stdcall]<void*, HRESULT>)(*(void***)info)[9])(info); // Cancel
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

    /// <summary>The text of each line of a result whose middle is between two heights, top to bottom.</summary>
    private static void AddLines(void* result, double first, double end, List<string> lines)
    {
        void* list = null;
        if (Call(result, 6, &list).Failed || list is null) return; // IOcrResult.get_Lines
        try
        {
            uint count = 0;
            Call(list, 7, &count);
            for (uint i = 0; i < count; i++)
            {
                void* line = null;
                if (((delegate* unmanaged[Stdcall]<void*, uint, void**, HRESULT>)(*(void***)list)[6])(list, i, &line).Failed || line is null) continue;
                double middle = Middle(line);
                HSTRING text = default;
                if (middle >= first && middle < end && Call(line, 7, &text).Succeeded) // IOcrLine.get_Text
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
    }

    /// <summary>The height a line of text is at.</summary>
    private static double Middle(void* line)
    {
        void* words = null;
        if (Call(line, 6, &words).Failed || words is null) return 0; // IOcrLine.get_Words
        double top = double.MaxValue, bottom = double.MinValue;
        uint count = 0;
        Call(words, 7, &count);
        for (uint i = 0; i < count; i++)
        {
            void* word = null;
            if (((delegate* unmanaged[Stdcall]<void*, uint, void**, HRESULT>)(*(void***)words)[6])(words, i, &word).Failed || word is null) continue;
            System.Drawing.RectangleF box = default;
            Call(word, 6, &box); // IOcrWord.get_BoundingRect: x, y, width, height
            Release(word);
            top = Math.Min(top, box.Top);
            bottom = Math.Max(bottom, box.Bottom);
        }
        Release(words);
        return (top + bottom) / 2;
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
