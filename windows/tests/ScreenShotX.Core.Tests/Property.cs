using System.Text;
using Xunit.Sdk;

namespace ScreenShotX.Core.Tests;

/// <summary>
/// Minimal deterministic property-based testing runner with automatic shrinking.
/// Zero external packages: seeded per property name so runs are 100% reproducible,
/// while minimizing any counterexample before reporting.
/// </summary>
internal static class Property
{
    public static void ForAll<T>(
        string name,
        Func<Random, T> generate,
        Action<T> check,
        Func<T, IEnumerable<T>>? shrink = null,
        int trials = 250,
        int seed = 0x53535801,
        Func<T, string>? format = null)
    {
        int derivedSeed = seed ^ StableHash(name);
        var rng = new Random(derivedSeed);
        for (int trial = 0; trial < trials; trial++)
        {
            T input = generate(rng);
            try
            {
                check(input);
            }
            catch (Exception original)
            {
                T minimal = input;
                Exception minimalError = original;
                int shrinkSteps = 0;
                if (shrink is not null)
                {
                    bool improved = true;
                    while (improved && shrinkSteps < 100)
                    {
                        improved = false;
                        foreach (T candidate in shrink(minimal))
                        {
                            try
                            {
                                check(candidate);
                            }
                            catch (Exception ex)
                            {
                                minimal = candidate;
                                minimalError = ex;
                                shrinkSteps++;
                                improved = true;
                                break;
                            }
                        }
                    }
                }
                string shown = format is not null ? format(minimal) : FormatValue(minimal);
                throw new XunitException(
                    $"Property '{name}' failed on trial {trial}/{trials} (seed=0x{derivedSeed:X8}, shrinks={shrinkSteps}).\n" +
                    $"Counterexample: {shown}\n" +
                    $"Failure: {minimalError.GetType().Name}: {minimalError.Message}");
            }
        }
    }

    private static int StableHash(string s)
    {
        unchecked
        {
            uint h = 2166136261u;
            foreach (char c in s) h = (h ^ c) * 16777619u;
            return (int)h;
        }
    }

    private static string FormatValue<T>(T value) => value switch
    {
        null => "<null>",
        string s => $"\"{s.Replace("\0", "\\0").Replace("\r", "\\r").Replace("\n", "\\n")}\"",
        byte[] bytes => $"byte[{bytes.Length}] {{{string.Join(", ", bytes.Take(16))}{(bytes.Length > 16 ? ", ..." : "")}}}",
        _ => value.ToString() ?? "<null>",
    };
}

internal static class Gen
{
    private static readonly Rune[] AlphabetAscii = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 _-./\\:;,+*?\"'<>|&%#$@!()[]{}".EnumerateRunes().ToArray();
    private static readonly Rune[] AlphabetUnicode = "abcXYZ019 _-./\\:&<>\"'中文日本語한국어😀👍".EnumerateRunes().ToArray();

    public static int Int(Random r, int min, int maxInclusive)
    {
        if (min == maxInclusive) return min;
        return r.Next(6) switch
        {
            0 when min < 0 && maxInclusive > 0 => 0,
            1 => min,
            2 => maxInclusive,
            _ => r.Next(min, maxInclusive == int.MaxValue ? int.MaxValue : maxInclusive + 1),
        };
    }

    public static float Float(Random r, float min = -5000f, float max = 5000f) =>
        (float)(min + r.NextDouble() * (max - min));

    public static double Double(Random r, double min = -5000, double max = 5000) =>
        min + r.NextDouble() * (max - min);

    public static string String(Random r, int maxLen = 40, string? alphabet = null)
    {
        Rune[] runes = alphabet is not null ? alphabet.EnumerateRunes().ToArray() : (r.Next(3) == 0 ? AlphabetUnicode : AlphabetAscii);
        int len = r.Next(0, maxLen + 1);
        var sb = new StringBuilder(len);
        for (int i = 0; i < len; i++) sb.Append(runes[r.Next(runes.Length)]);
        return sb.ToString();
    }

    public static string AdversarialPath(Random r)
    {
        string[] tokens =
        [
            "", ".", "..", "/", "\\", ":", "C:", "CON", "con.png", "NUL", "PRN.txt", "AUX", "COM1", "LPT9.dll",
            " ", "...", "foo.", "bar ", "\0", "\t", "\n", "a", "sub", "file.png", "中文.png", "%2e%2e", "\\\\srv\\share",
        ];
        int parts = r.Next(1, 7);
        var sb = new StringBuilder();
        for (int i = 0; i < parts; i++)
        {
            if (i > 0 && r.Next(2) == 0) sb.Append(r.Next(2) == 0 ? '/' : '\\');
            sb.Append(tokens[r.Next(tokens.Length)]);
        }
        return sb.ToString();
    }

    public static RectI Rect(Random r, int minCoord = -4000, int maxCoord = 4000, int minSize = 1, int maxSize = 2000)
    {
        int x = r.Next(minCoord, maxCoord + 1);
        int y = r.Next(minCoord, maxCoord + 1);
        int w = r.Next(minSize, maxSize + 1);
        int h = r.Next(minSize, maxSize + 1);
        return new RectI(x, y, w, h);
    }

    public static byte[] Bytes(Random r, int minLen, int maxLen)
    {
        int len = r.Next(minLen, maxLen + 1);
        var data = new byte[len];
        int mode = r.Next(4);
        if (mode == 0) r.NextBytes(data);
        else if (mode == 1 && len > 0) Array.Fill(data, (byte)r.Next(256));
        else if (mode == 2)
        {
            // Skewed / repetitive bytes (exercises Deflate LZ77 back-references & Huffman trees)
            byte[] pool = [(byte)r.Next(256), (byte)r.Next(256), (byte)r.Next(256), (byte)r.Next(256)];
            for (int i = 0; i < len; i++) data[i] = pool[r.Next(pool.Length)];
        }
        else
        {
            // Structured pattern with occasional random bursts
            for (int i = 0; i < len; i++) data[i] = (byte)(r.Next(8) == 0 ? r.Next(256) : (i * 31) & 0xFF);
        }
        return data;
    }

    public static byte[] Bgra(Random r, int width, int height, bool withAlpha = false)
    {
        var px = new byte[width * height * 4];
        r.NextBytes(px);
        if (!withAlpha)
        {
            for (int i = 3; i < px.Length; i += 4) px[i] = 255;
        }
        else
        {
            // Include fully transparent, semi-transparent, opaque, and unpremultiplied values (R=255, A=0).
            for (int i = 3; i < px.Length; i += 4)
            {
                px[i] = r.Next(4) switch { 0 => 0, 1 => 255, _ => px[i] };
            }
        }
        return px;
    }
}

internal static class Shrink
{
    public static IEnumerable<int> Int(int value)
    {
        if (value == 0) yield break;
        yield return 0;
        if (value < 0) yield return -value;
        int half = value / 2;
        if (half != value && half != 0) yield return half;
        int step = value > 0 ? value - 1 : value + 1;
        if (step != 0 && step != half) yield return step;
    }

    public static IEnumerable<string> String(string s)
    {
        if (s.Length == 0) yield break;
        yield return "";
        if (s.Length > 1)
        {
            yield return s[..(s.Length / 2)];
            yield return s[(s.Length / 2)..];
            for (int i = 0; i < Math.Min(s.Length, 12); i++)
                yield return s.Remove(i, 1);
        }
    }

    public static IEnumerable<List<T>> List<T>(List<T> items)
    {
        if (items.Count == 0) yield break;
        yield return [];
        if (items.Count > 1)
        {
            yield return items[..(items.Count / 2)];
            yield return items[(items.Count / 2)..];
            for (int i = 0; i < Math.Min(items.Count, 10); i++)
            {
                var copy = new List<T>(items);
                copy.RemoveAt(i);
                yield return copy;
            }
        }
    }
}
