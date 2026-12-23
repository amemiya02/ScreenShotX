using System.Diagnostics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using ScreenShotX.Core;

// Times the hot paths of ScreenShotX.Core over pictures made here, so two builds can be compared
// on one machine. Each line: the median, the 99th percentile and the memory allocated by one run.
//
//   ScreenShotX.Benchmarks [part of a name]

string? only = args.FirstOrDefault();
Console.WriteLine($"{(System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported ? "JIT" : "native")}, " +
    $"Vector256 {Vector256.IsHardwareAccelerated}, Avx2 {Avx2.IsSupported}, {Environment.ProcessorCount} processors");
Console.WriteLine($"{"",-34}{"median ms",11}{"p99 ms",11}{"KB",11}");

var full = Pictures.Screen(1920, 1080, seed: 1);
var large = Pictures.Screen(3840, 2160, seed: 2);

Run("png 1920x1080", 25, () => Png(full, 1920, 1080));
Run("png 3840x2160", 15, () => Png(large, 3840, 2160));
Console.WriteLine($"{"  its size, 1920x1080",-34}{Png(full, 1920, 1080) / 1024,11} KB");

Run("mosaic 1920x1080", 40, () => ImageOps.Pixelate(full, 1920, 1080, 12));
Run("blur 1920x1080", 40, () => ImageOps.Blur(full, 1920, 1080, 12));
Run("blur region 600x400", 60, () => ImageOps.Blur(full, 1920, 1080, new RectI(500, 300, 600, 400), 12));
Run("grayscale 1920x1080", 40, () => ImageOps.Grayscale(full));
Run("invert 1920x1080", 40, () => ImageOps.Invert(full));
Run("rotate 1920x1080", 40, () => ImageOps.RotateClockwise(full, 1920, 1080));
Run("transparency test 1920x1080", 60, () => AlphaImage.HasTransparency(full));
Run("fingerprint 1920x1080", 40, () => AlphaImage.Fingerprint(full, 1920, 1080));
Run("over white 1920x1080", 40, () => AlphaImage.Flatten(full));
var surface = new uint[2880 * 1620];
Run("transparent pin at 150 %", 25, () =>
{
    AlphaImage.Render(full, 1920, 1080, new RectI(0, 0, 1920, 1080), surface, 2880, 2880, 1620, true, PinBackground.LightCheckerboard, 8);
    return surface;
});
Run("qr, none on screen", 25, () => QrReader.Read(full, 1920, 1080));

// Scrolling: a page 12 screens tall seen through a 1200 × 1000 region.
const int viewWidth = 1200, viewHeight = 1000;
var page = Pictures.Page(viewWidth, viewHeight * 12, seed: 3);
var steps = Enumerable.Range(0, 60).Select(i => Pictures.View(page, viewWidth, i * 180, viewHeight)).ToArray();
Run("scrolling, one look", 8, () =>
{
    var stitcher = new ScrollStitcher(viewWidth, viewHeight);
    foreach (var view in steps) stitcher.Add(view);
    return stitcher.Height;
}, perRun: steps.Length);
{
    var stitcher = new ScrollStitcher(viewWidth, viewHeight);
    foreach (var view in steps.Take(30)) stitcher.Add(view);
    var elsewhere = Pictures.Page(viewWidth, viewHeight, seed: 77);
    Run("scrolling, a look that is lost", 20, () => stitcher.Add(elsewhere));
}
{
    var stitcher = new ScrollStitcher(viewWidth, viewHeight);
    foreach (var view in steps) stitcher.Add(view);
    Run("scrolling, the whole picture", 15, () => stitcher.ToImage());
}

var manifest = new PinManifest();
for (int i = 0; i < 50; i++)
    manifest.Pins.Add(new PinRecord { ImageFile = $"{i}.png", BaseWidth = 300, BaseHeight = 200, SourceText = new string('x', 2000) });
Run("pin list, 50 pins", 200, () => manifest.ToJson());

void Run(string name, int runs, Func<object> work, int perRun = 1)
{
    if (only is not null && !name.Contains(only, StringComparison.OrdinalIgnoreCase)) return;
    for (int i = 0; i < Math.Max(3, runs / 5); i++) work();
    GC.Collect();
    var times = new double[runs];
    long before = GC.GetTotalAllocatedBytes(precise: true);
    for (int i = 0; i < runs; i++)
    {
        long start = Stopwatch.GetTimestamp();
        GC.KeepAlive(work());
        times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds / perRun;
    }
    long allocated = (GC.GetTotalAllocatedBytes(precise: true) - before) / runs / perRun;
    Array.Sort(times);
    Console.WriteLine($"{name,-34}{times[runs / 2],11:0.000}{times[Math.Min(runs - 1, runs * 99 / 100)],11:0.000}{allocated / 1024,11}");
}

static long Png(byte[] bgra, int width, int height)
{
    using var file = new MemoryStream();
    PngWriter.Write(file, bgra, width, height);
    return file.Length;
}

/// <summary>Pictures that look, to the code, like what is on a screen: flat areas, lines of small text, a photograph, a gradient.</summary>
internal static class Pictures
{
    public static byte[] Screen(int width, int height, int seed)
    {
        var pixels = Page(width, height, seed);
        var random = new Random(seed);
        // A photograph in the lower right quarter, a gradient along the top.
        for (int y = height / 2; y < height - 40; y++)
            for (int x = width / 2; x < width - 40; x++)
            {
                int at = (y * width + x) * 4;
                double wave = 90 + 60 * Math.Sin(x * 0.013) + 50 * Math.Cos(y * 0.017);
                pixels[at] = (byte)(wave + random.Next(12));
                pixels[at + 1] = (byte)(wave * 0.8 + random.Next(12));
                pixels[at + 2] = (byte)(wave * 0.6 + random.Next(12));
            }
        for (int y = 0; y < 60; y++)
            for (int x = 0; x < width; x++)
                pixels[(y * width + x) * 4] = (byte)(x * 255 / width);
        return pixels;
    }

    public static byte[] Page(int width, int height, int seed)
    {
        var random = new Random(seed);
        var pixels = new byte[width * height * 4];
        Array.Fill(pixels, (byte)0xFF);
        for (int line = 12; line + 20 < height; line += 22)
        {
            int end = width / 3 + random.Next(width * 2 / 3 - 40);
            for (int x = 24; x < end; x += 9)
            {
                if (random.Next(6) == 0) continue;
                int shape = random.Next(1 << 16);
                for (int bit = 0; bit < 16; bit++)
                {
                    if ((shape >> bit & 1) == 0) continue;
                    int left = x + bit % 4 * 2, top = line + bit / 4 * 3;
                    for (int y = top; y < top + 3; y++)
                        for (int px = left; px < Math.Min(left + 2, width); px++)
                            pixels.AsSpan((y * width + px) * 4, 3).Fill(0x20);
                }
            }
        }
        return pixels;
    }

    public static byte[] View(byte[] page, int width, int top, int height) =>
        page.AsSpan(top * width * 4, height * width * 4).ToArray();
}
