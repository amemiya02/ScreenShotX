namespace ScreenShotX.Core;

/// <summary>
/// Shares work on a picture among the processors. Small pictures are done on the calling thread:
/// handing out the work would take longer than the work.
/// </summary>
internal static class Rows
{
    private const int ParallelPixels = 65_536, PixelsPerPart = 16_384;

    /// <summary>Runs <paramref name="range"/> over 0..count, split into consecutive ranges.</summary>
    /// <param name="pixelsEach">How many pixels one of the count stands for: a row's width, 1 for single pixels.</param>
    public static void Run(int count, long pixelsEach, Action<int, int> range)
    {
        long pixels = count * pixelsEach;
        int parts = (int)Math.Min(Math.Min(count, Environment.ProcessorCount * 2L), pixels / PixelsPerPart);
        if (pixels < ParallelPixels || parts < 2)
        {
            if (count > 0) range(0, count);
            return;
        }
        Parallel.For(0, parts, i => range((int)((long)i * count / parts), (int)((i + 1L) * count / parts)));
    }
}
