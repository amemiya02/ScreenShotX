using System.Text;

namespace ScreenShotX.Core;

/// <summary>
/// File names for saved images (spec 05 §5.5). Text between two "$" is a date pattern, "%title%"
/// is the title of the window that was active when the capture started, and the extension is
/// part of the template and chooses the format.
/// </summary>
public static class FileNameTemplate
{
    public const string Default = "ScreenShotX_$yyyy-MM-dd_HH-mm-ss$.png";
    public const int MaxTitleLength = 120;

    /// <summary>Extensions the app can write, lower case without the dot.</summary>
    public static readonly string[] KnownExtensions = ["png", "jpg", "jpeg", "bmp"];

    // Longest first, so "yyyy" is not read as two "yy".
    private static readonly string[] DateTokens = ["yyyy", "SSS", "yy", "MM", "dd", "HH", "mm", "ss", "M", "d", "H", "m", "s"];

    private static readonly char[] Forbidden = ['<', '>', ':', '"', '/', '\\', '|', '?', '*'];

    /// <summary>
    /// The file name for a capture taken at <paramref name="now"/>. Characters no file name may
    /// contain are removed; a name without a known extension gets ".png", because that is the
    /// format it is written in.
    /// </summary>
    public static string Render(string template, DateTime now, string? windowTitle = null)
    {
        if (string.IsNullOrWhiteSpace(template)) template = Default;
        var result = new StringBuilder(template.Length + 16);
        int i = 0;
        while (i < template.Length)
        {
            int open = template.IndexOf('$', i);
            int close = open < 0 ? -1 : template.IndexOf('$', open + 1);
            if (close < 0)
            {
                // A "$" without a partner is ordinary text.
                result.Append(template, i, template.Length - i);
                break;
            }
            result.Append(template, i, open - i);
            AppendDate(result, template.AsSpan(open + 1, close - open - 1), now);
            i = close + 1;
        }
        result.Replace("%title%", SanitizeTitle(windowTitle));

        string name = Clean(result.ToString());
        if (name.Length == 0 || name.StartsWith('.')) name = Clean(Render(Default, now, windowTitle));
        return ExtensionOf(name) is null ? name + ".png" : name;
    }

    /// <summary>The title as it goes into a file name: forbidden characters removed, at most 120 characters.</summary>
    public static string SanitizeTitle(string? title)
    {
        if (string.IsNullOrEmpty(title)) return "";
        string cleaned = Clean(title);
        return cleaned.Length > MaxTitleLength ? cleaned[..MaxTitleLength].TrimEnd() : cleaned;
    }

    /// <summary>The known extension of a file name, lower case without the dot, or null.</summary>
    public static string? ExtensionOf(string name)
    {
        string extension = Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
        return Array.IndexOf(KnownExtensions, extension) >= 0 ? extension : null;
    }

    /// <summary>
    /// A name that does not collide with an existing file: " (2)", " (3)" … before the extension.
    /// </summary>
    public static string Unique(string path, Func<string, bool> exists)
    {
        if (!exists(path)) return path;
        string extension = Path.GetExtension(path);
        string stem = path[..^extension.Length];
        for (int n = 2; ; n++)
        {
            string candidate = $"{stem} ({n}){extension}";
            if (!exists(candidate)) return candidate;
        }
    }

    private static void AppendDate(StringBuilder result, ReadOnlySpan<char> pattern, DateTime now)
    {
        int i = 0;
        while (i < pattern.Length)
        {
            string? token = null;
            foreach (string t in DateTokens)
                if (pattern[i..].StartsWith(t, StringComparison.Ordinal)) { token = t; break; }
            if (token is null)
            {
                // Any other character stands for itself.
                result.Append(pattern[i]);
                i++;
                continue;
            }
            result.Append(token switch
            {
                "yyyy" => now.Year.ToString("0000"),
                "yy" => (now.Year % 100).ToString("00"),
                "MM" => now.Month.ToString("00"),
                "M" => now.Month.ToString(),
                "dd" => now.Day.ToString("00"),
                "d" => now.Day.ToString(),
                "HH" => now.Hour.ToString("00"),
                "H" => now.Hour.ToString(),
                "mm" => now.Minute.ToString("00"),
                "m" => now.Minute.ToString(),
                "ss" => now.Second.ToString("00"),
                "s" => now.Second.ToString(),
                _ => now.Millisecond.ToString("000"),
            });
            i += token.Length;
        }
    }

    // Removes what no Windows file name may contain, and the spaces and dots it may not end with.
    private static string Clean(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (char c in text)
            if (c >= ' ' && Array.IndexOf(Forbidden, c) < 0) result.Append(c);
        return result.ToString().Trim().TrimEnd('.');
    }
}
