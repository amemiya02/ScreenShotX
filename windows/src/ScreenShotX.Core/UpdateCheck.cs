using System.Text.Json;

namespace ScreenShotX.Core;

/// <summary>Dotted version numbers, as used for the update check (spec 06 §6.7).</summary>
public static class VersionNumber
{
    /// <summary>
    /// The numeric parts of a version. A leading "v" and anything from the first "-" or "+" on
    /// (pre-release and build tags) are ignored; a part that is not a number counts as 0.
    /// </summary>
    public static int[] Components(string text)
    {
        string core = text.Trim();
        if (core.StartsWith('v') || core.StartsWith('V')) core = core[1..];
        int cut = core.IndexOfAny(['-', '+']);
        if (cut >= 0) core = core[..cut];
        return [.. core.Split('.', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => int.TryParse(part, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int n) ? n : 0)];
    }

    public static bool IsNewer(string candidate, string current)
    {
        int[] a = Components(candidate), b = Components(current);
        if (a.Length == 0) return false;
        for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            int x = i < a.Length ? a[i] : 0, y = i < b.Length ? b[i] : 0;
            if (x != y) return x > y;
        }
        return false;
    }

    /// <summary>
    /// The parts of a version written as plain numbers and nothing else: one to four of them, each
    /// 0–65535 without leading zeros, joined by dots. Null for anything else (a pre-release tag,
    /// a "v", white space). Only such a version can be compared exactly with a program file's.
    /// </summary>
    public static int[]? Plain(string text)
    {
        string[] parts = text.Split('.');
        if (parts.Length is < 1 or > 4) return null;
        var result = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i];
            if (part.Length is < 1 or > 5 || !part.All(char.IsAsciiDigit) || (part.Length > 1 && part[0] == '0')) return null;
            result[i] = int.Parse(part, System.Globalization.CultureInfo.InvariantCulture);
            if (result[i] > 65535) return null;
        }
        return result;
    }

    /// <summary>
    /// Whether a program file's version (the two halves of its fixed version resource) is exactly
    /// the given plain version, parts that are not written counting as 0.
    /// </summary>
    public static bool IsFileVersion(string version, uint most, uint least)
    {
        if (Plain(version) is not { } parts) return false;
        uint[] file = [most >> 16, most & 0xFFFF, least >> 16, least & 0xFFFF];
        for (int i = 0; i < 4; i++)
            if (file[i] != (i < parts.Length ? (uint)parts[i] : 0)) return false;
        return true;
    }
}

/// <summary>A published release, as the project's release page describes it (spec 06 §6.7).</summary>
public sealed record ReleaseInfo(string TagName, string? HtmlUrl, IReadOnlyList<ReleaseAsset> Assets)
{
    public const string WindowsPlatform = "windows-x64";

    public IReadOnlyList<string> AssetNames => [.. Assets.Select(a => a.Name)];

    /// <summary>The version the tag names, without the leading "v".</summary>
    public string Version
    {
        get
        {
            string text = TagName.Trim();
            return text.StartsWith('v') || text.StartsWith('V') ? text[1..] : text;
        }
    }

    /// <summary><c>ScreenShotX-&lt;version&gt;-&lt;platform&gt;.zip</c>, with platform "macos" or "windows-x64".</summary>
    public static string PackageName(string version, string platform) => $"ScreenShotX-{version}-{platform}.zip";

    /// <summary>Whether the release carries a package for the platform.</summary>
    public bool HasPackage(string platform) => Assets.Any(a => a.Name == PackageName(Version, platform));

    /// <summary>
    /// The page to send the user to: the release's own page when it is on the project's site,
    /// otherwise the list of releases. Nothing else is ever opened, whatever the answer says.
    /// </summary>
    public string PageUrl =>
        HtmlUrl is { } url && url.StartsWith(UpdateCheck.ReleasesPage + "/", StringComparison.Ordinal)
        && !url.Contains("..", StringComparison.Ordinal)
        && url.All(c => c is > ' ' and < (char)127 and not '"' and not '\'' and not '<' and not '>' and not '%' and not '\\')
            ? url
            : UpdateCheck.ReleasesPage;

    /// <summary>Reads GitHub's "latest release" answer. Null when it is not one.</summary>
    public static ReleaseInfo? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String) return null;
            if (tag.GetString() is not { Length: > 0 } tagName) return null;

            string? page = root.TryGetProperty("html_url", out var html) && html.ValueKind == JsonValueKind.String ? html.GetString() : null;
            var assets = new List<ReleaseAsset>();
            if (root.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
                foreach (var asset in list.EnumerateArray())
                    if (asset.ValueKind == JsonValueKind.Object && asset.TryGetProperty("name", out var name)
                        && name.ValueKind == JsonValueKind.String && name.GetString() is { } text)
                        assets.Add(new ReleaseAsset(text, Text(asset, "browser_download_url"), Text(asset, "digest"),
                            asset.TryGetProperty("size", out var size) && size.ValueKind == JsonValueKind.Number && size.TryGetInt64(out long bytes) && bytes >= 0 ? bytes : -1));
            return new ReleaseInfo(tagName, page, assets);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Not JSON, or text that cannot be a string (a lone surrogate, for example).
            return null;
        }
    }

    private static string? Text(JsonElement o, string key) =>
        o.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}

public enum UpdateResult
{
    UpToDate,
    Newer,
    /// <summary>The server could not be reached.</summary>
    NoConnection,
    /// <summary>The server answered with an error.</summary>
    ServerError,
    /// <summary>The answer was not a release description.</summary>
    Unreadable,
}

/// <summary>What a check found. <see cref="Release"/> is set for <see cref="UpdateResult.Newer"/>.</summary>
public sealed record UpdateOutcome(UpdateResult Result, ReleaseInfo? Release = null, int Status = 0);

/// <summary>The update check (spec 06 §6.7): where to ask, when, and what the answer means.</summary>
public static class UpdateCheck
{
    public const string Host = "api.github.com";
    public const string Path = "/repos/amemiya02/ScreenShotX/releases/latest";
    public const string ReleasesPage = "https://github.com/amemiya02/ScreenShotX/releases";
    public const string HelpPage = "https://github.com/amemiya02/ScreenShotX#readme";

    /// <summary>The background check runs at most this often.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    /// <summary>The only thing the request says about its sender.</summary>
    public static string UserAgent(string version) => $"ScreenShotX/{version}";

    /// <summary>Whether the background check should run now. A time in the future (the clock was set back) counts as never.</summary>
    public static bool IsDue(DateTime? lastUtc, DateTime nowUtc) =>
        lastUtc is not { } last || last > nowUtc || nowUtc - last >= Interval;

    /// <param name="status">The HTTP status, or 0 when there was no answer at all.</param>
    /// <param name="body">The answer's text.</param>
    /// <param name="currentVersion">The running version.</param>
    public static UpdateOutcome Evaluate(int status, string? body, string currentVersion)
    {
        if (status == 0) return new UpdateOutcome(UpdateResult.NoConnection);
        // No release has been published yet.
        if (status == 404) return new UpdateOutcome(UpdateResult.UpToDate);
        if (status != 200) return new UpdateOutcome(UpdateResult.ServerError, Status: status);
        if (body is null || ReleaseInfo.Parse(body) is not { } release) return new UpdateOutcome(UpdateResult.Unreadable);
        return VersionNumber.IsNewer(release.TagName, currentVersion)
            ? new UpdateOutcome(UpdateResult.Newer, release)
            : new UpdateOutcome(UpdateResult.UpToDate);
    }

    /// <summary>The time of the last check as kept on disk: seconds since 1970-01-01 UTC.</summary>
    public static string FormatTime(DateTime utc) =>
        ((long)(utc - DateTime.UnixEpoch).TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);

    public static DateTime? ParseTime(string? text) =>
        long.TryParse(text?.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long seconds)
        && seconds < 253_000_000_000
            ? DateTime.UnixEpoch.AddSeconds(seconds)
            : null;
}
