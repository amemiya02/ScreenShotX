using System.IO.Compression;

namespace ScreenShotX.Core;

/// <summary>One file of a release, as the release page lists it (spec 06 §6.7).</summary>
/// <param name="Size">In bytes, or -1 when the release does not say.</param>
public sealed record ReleaseAsset(string Name, string? DownloadUrl = null, string? Digest = null, long Size = -1)
{
    /// <summary>
    /// The file's SHA-256 in lower-case hex, when the release lists one as <c>sha256:&lt;64 hex digits&gt;</c>.
    /// Null for anything else: without it the file cannot be checked and is not installed.
    /// </summary>
    public string? Sha256
    {
        get
        {
            const string prefix = "sha256:";
            if (Digest is not { } digest || !digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
            string hex = digest[prefix.Length..];
            return hex.Length == 64 && hex.All(char.IsAsciiHexDigit) ? hex.ToLowerInvariant() : null;
        }
    }
}

/// <summary>Why an update cannot be, or was not, installed in place (spec 06 §6.7).</summary>
public enum UpdateProblem
{
    None,

    // This copy cannot replace itself with this release; the download page is offered instead.
    /// <summary>The release has no package for this platform.</summary>
    NoPackage,
    /// <summary>The release lists no SHA-256 for the package, or lists the package twice.</summary>
    Unverifiable,
    /// <summary>The package's address is not the one on the project's release page.</summary>
    ForeignAddress,
    /// <summary>The release's version is not plain numbers, so it cannot be compared with the program file's.</summary>
    OddVersion,
    /// <summary>The package is larger than anything this program could be.</summary>
    TooLarge,
    /// <summary>This copy runs as administrator.</summary>
    Elevated,
    /// <summary>This copy carries a code signature, and this build cannot check that the new one has the same signer.</summary>
    Signed,
    /// <summary>The program's folder cannot be written to.</summary>
    FolderNotWritable,

    // The installation was started and stopped; the running copy is as it was.
    CaptureOpen,
    Cancelled,
    NoConnection,
    ServerError,
    /// <summary>The server sent the download somewhere that is not one of the release page's own hosts.</summary>
    ForeignRedirect,
    DigestMismatch,
    /// <summary>The download is not a zip archive this program reads.</summary>
    NotAPackage,
    /// <summary>The archive does not hold exactly one <c>ScreenShotX.exe</c>.</summary>
    NoProgram,
    /// <summary>The archive names a file that is not a plain path below the program's folder.</summary>
    UnsafeName,
    /// <summary>The program inside the archive is damaged.</summary>
    Damaged,
    /// <summary>The file inside the archive is not this program.</summary>
    WrongProgram,
    WrongVersion,
    /// <summary>The new file could not be put in place; the old one is back.</summary>
    NotReplaced,
    /// <summary>The new version did not start; the old one is back.</summary>
    NotStarted,
    /// <summary>The update failed and not every previous file could be put back: they are in ScreenShotX.previous beside the program.</summary>
    NotRestored,
}

/// <summary>What to download and what it must turn out to be.</summary>
public sealed record PackagePlan(string Version, string Url, string Sha256);

/// <summary>
/// The rules for installing a release in place (spec 06 §6.7). Everything the release page says
/// is untrusted input here: the answer names a file, an address and a digest, and each is held
/// against what this program already knows before anything is requested.
/// </summary>
public static class UpdatePackage
{
    /// <summary>The program's own file, at the top of the package.</summary>
    public const string ProgramName = "ScreenShotX.exe";

    /// <summary>What the program file must say it is, in its version resource.</summary>
    public const string ProductName = "ScreenShotX";

    /// <summary>Every package of the project is served from below this address.</summary>
    public const string DownloadPrefix = UpdateCheck.ReleasesPage + "/download/";

    /// <summary>The package is a few dozen megabytes; a download beyond this is given up.</summary>
    public const int MaxPackageBytes = 160 * 1024 * 1024;

    /// <summary>The largest file that is unpacked.</summary>
    public const int MaxProgramBytes = 128 * 1024 * 1024;

    /// <summary>The most files a package may hold, and the most bytes they may unpack to together.</summary>
    public const int MaxFiles = 400;
    public const long MaxUnpackedBytes = 512L * 1024 * 1024;

    /// <summary>How deep below the program's folder a file of the package may lie, and how long its name may be.</summary>
    private const int MaxDepth = 4, MaxNameLength = 160;

    // Names Windows gives to devices, in any folder and with any extension.
    private static readonly HashSet<string> DeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>True when the base name (before the first dot) is a Windows reserved device name.</summary>
    internal static bool IsReservedDeviceName(ReadOnlySpan<char> fileName)
    {
        int dot = fileName.IndexOf('.');
        var stem = (dot >= 0 ? fileName[..dot] : fileName).TrimEnd(' ');
        return stem.Length is >= 3 and <= 4 && DeviceNames.Contains(stem.ToString());
    }

    /// <summary>How many times the download may be sent on to another address.</summary>
    public const int MaxRedirects = 5;

    // GitHub hands a release download on to its file store; the address there is signed and changes.
    private static readonly string[] AssetHosts = ["release-assets.githubusercontent.com", "objects.githubusercontent.com"];

    /// <summary>
    /// What to download for a release, or why it cannot be installed in place. The address is
    /// not taken from the answer: it is worked out from the tag and the package name, and the
    /// answer must name exactly that.
    /// </summary>
    public static UpdateProblem Plan(ReleaseInfo release, string platform, out PackagePlan? plan)
    {
        plan = null;
        string version = release.Version;
        string name = ReleaseInfo.PackageName(version, platform);
        var packages = release.Assets.Where(a => a.Name == name).ToList();
        if (packages.Count == 0) return UpdateProblem.NoPackage;

        // The tag is the version, with or without a "v": nothing that would need escaping in an address.
        if (VersionNumber.Plain(version) is null || (release.TagName != version && release.TagName != "v" + version && release.TagName != "V" + version))
            return UpdateProblem.OddVersion;
        if (packages.Count != 1 || packages[0].Sha256 is not { } sha256) return UpdateProblem.Unverifiable;
        var package = packages[0];
        if (package.DownloadUrl != DownloadPrefix + release.TagName + "/" + name) return UpdateProblem.ForeignAddress;
        if (package.Size > MaxPackageBytes) return UpdateProblem.TooLarge;
        if (package.Size == 0) return UpdateProblem.Unverifiable;

        plan = new PackagePlan(version, package.DownloadUrl, sha256);
        return UpdateProblem.None;
    }

    /// <summary>
    /// Splits an HTTPS address into host and path (with the query). False for anything that is
    /// not a plain <c>https://host/path</c>: another scheme, a port, a user name, a fragment,
    /// white space, a backslash, characters outside ASCII.
    /// </summary>
    public static bool SplitUrl(string? url, out string host, out string path)
    {
        host = path = "";
        const string scheme = "https://";
        if (url is null || url.Length > 4096 || !url.StartsWith(scheme, StringComparison.Ordinal)) return false;
        int slash = url.IndexOf('/', scheme.Length);
        if (slash <= scheme.Length) return false;
        string name = url[scheme.Length..slash];
        if (name.Length > 253 || name[0] is '.' or '-' || name[^1] is '.' or '-' || name.Contains("..", StringComparison.Ordinal)) return false;
        foreach (char c in name)
            if (!(char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-')) return false;
        string rest = url[slash..];
        foreach (char c in rest)
            if (c is <= ' ' or >= (char)127 or '\\' or '#' or '"' or '<' or '>') return false;
        host = name;
        path = rest;
        return true;
    }

    /// <summary>Whether a package's address is on the project's release page: the only place a download starts.</summary>
    public static bool IsReleaseDownload(string? url) =>
        SplitUrl(url, out _, out string path) && url!.StartsWith(DownloadPrefix, StringComparison.Ordinal)
        && url.Length > DownloadPrefix.Length && IsPlainPath(path);

    /// <summary>
    /// Whether the download may be sent on to this address: the release page itself or one of
    /// GitHub's own file stores, over HTTPS. Anything else ends the download.
    /// </summary>
    public static bool IsAllowedRedirect(string? url) =>
        IsReleaseDownload(url) || (SplitUrl(url, out string host, out _) && AssetHosts.Contains(host, StringComparer.Ordinal));

    // No query, no escapes and no step out of the folder.
    private static bool IsPlainPath(string path) =>
        !path.Contains("..", StringComparison.Ordinal) && !path.Contains("//", StringComparison.Ordinal) && path.IndexOfAny(['?', '%']) < 0;

    /// <summary>Whether a computed SHA-256 (32 bytes) is the one the release lists (64 hex digits).</summary>
    public static bool DigestMatches(ReadOnlySpan<byte> computed, string expectedHex)
    {
        if (computed.Length != 32 || expectedHex.Length != 64) return false;
        int difference = 0;
        for (int i = 0; i < 32; i++)
        {
            int high = HexValue(expectedHex[i * 2]), low = HexValue(expectedHex[i * 2 + 1]);
            if (high < 0 || low < 0) return false;
            difference |= computed[i] ^ (high << 4 | low);
        }
        return difference == 0;
    }

    private static int HexValue(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        >= 'A' and <= 'F' => c - 'A' + 10,
        _ => -1,
    };

    /// <summary>
    /// Whether an entry's name in the archive is a plain relative path below the program's folder:
    /// parts separated by "/", each of letters, digits, '.', '-' and '_', starting with a letter or
    /// digit and not ending with a dot, no device name, at most <see cref="MaxDepth"/> deep. Nothing
    /// that could leave the folder (no "..", no drive, no root, no backslash, no colon) passes.
    /// </summary>
    public static bool IsSafeName(string name)
    {
        if (name.Length is 0 or > MaxNameLength) return false;
        string[] parts = name.Split('/');
        if (parts.Length > MaxDepth) return false;
        foreach (string part in parts)
        {
            if (part.Length == 0 || !char.IsAsciiLetterOrDigit(part[0]) || part[^1] == '.') return false;
            foreach (char c in part)
                if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')) return false;
            if (IsReservedDeviceName(part)) return false;
        }
        return true;
    }

    /// <summary>
    /// The files of a package whose digest has been checked; nothing is unpacked yet. The whole
    /// package is refused when any name is not <see cref="IsSafeName">safe</see>, two names are
    /// the same file on Windows (case does not count), an entry is encrypted, there are more or
    /// larger files than allowed, or the program is not at its top. Folder entries (names ending
    /// in "/") are skipped.
    /// </summary>
    public static UpdateProblem Open(Stream package, out List<ZipArchiveEntry> files)
    {
        files = [];
        IReadOnlyList<ZipArchiveEntry> entries;
        try
        {
            entries = new ZipArchive(package, ZipArchiveMode.Read).Entries;
        }
        catch (InvalidDataException)
        {
            return UpdateProblem.NotAPackage;
        }
        if (entries.Count > 2 * MaxFiles) return UpdateProblem.NotAPackage;

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            string name = entry.FullName;
            bool isFolder = name.EndsWith('/');
            if (isFolder) name = name[..^1];
            if (!IsSafeName(name)) return UpdateProblem.UnsafeName;
            if (isFolder) folders.Add(name);
            // Two names for the same file: which one would count is anyone's guess.
            else if (!names.Add(name) || entry.IsEncrypted) return UpdateProblem.NotAPackage;
            else files.Add(entry);
            for (int slash = name.IndexOf('/'); slash > 0; slash = name.IndexOf('/', slash + 1)) folders.Add(name[..slash]);
        }
        // A file and a folder of the same name cannot both be put in place.
        if (files.Count > MaxFiles || names.Overlaps(folders)) return UpdateProblem.NotAPackage;
        if (!files.Exists(f => f.FullName == ProgramName)) return UpdateProblem.NoProgram;
        return files.Exists(f => f.Length is < 0 or > MaxProgramBytes) || files.Sum(f => f.Length) > MaxUnpackedBytes ? UpdateProblem.TooLarge : UpdateProblem.None;
    }

    /// <summary>Unpacks one file of the package, never more than the size it gives. What was written is judged by <see cref="Check"/>.</summary>
    public static bool Unpack(ZipArchiveEntry entry, Stream to)
    {
        byte[] buffer = new byte[BufferSize];
        try
        {
            using var from = entry.Open();
            long left = entry.Length;
            while (left > 0 && from.Read(buffer, 0, (int)Math.Min(left, buffer.Length)) is > 0 and var read)
            {
                to.Write(buffer, 0, read);
                left -= read;
            }
            return left == 0 && from.ReadByte() < 0;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>Whether an unpacked file has exactly the size and checksum the package gives, and the program looks like one.</summary>
    public static UpdateProblem Check(ZipArchiveEntry entry, Stream file)
    {
        if (file.Length != entry.Length) return UpdateProblem.Damaged;
        byte[] buffer = new byte[BufferSize];
        uint checksum = 0xFFFFFFFF;
        while (file.Read(buffer) is > 0 and var read) checksum = Crc32.Update(checksum, buffer.AsSpan(0, read));
        if (~checksum != entry.Crc32) return UpdateProblem.Damaged;
        if (entry.FullName != ProgramName) return UpdateProblem.None;
        file.Position = 0;
        return file.Length >= 512 && file.ReadByte() == 'M' && file.ReadByte() == 'Z' ? UpdateProblem.None : UpdateProblem.WrongProgram;
    }

    private const int BufferSize = 128 * 1024;

    /// <summary>
    /// Whether a program file carries a code signature (a certificate table in its header).
    /// </summary>
    /// <param name="start">The beginning of the file; the first 4096 bytes are plenty.</param>
    public static bool HasSignature(ReadOnlySpan<byte> start)
    {
        if (start.Length < 0x40 || start[0] != (byte)'M' || start[1] != (byte)'Z') return false;
        long header = BitConverter.ToUInt32(start[0x3C..]);
        if (header + 24 + 2 > start.Length || BitConverter.ToUInt32(start[(int)header..]) != 0x00004550) return false;
        int optional = (int)header + 24;
        ushort magic = BitConverter.ToUInt16(start[optional..]);
        // The table of data directories sits at a different place in 32- and 64-bit files.
        int directories = magic switch { 0x20B => optional + 112, 0x10B => optional + 96, _ => -1 };
        if (directories < 0 || directories + 5 * 8 > start.Length) return false;
        if (BitConverter.ToUInt32(start[(directories - 4)..]) < 5) return false;
        // Entry 4 is the certificate table: its place in the file and its size.
        return BitConverter.ToUInt32(start[(directories + 4 * 8)..]) != 0 && BitConverter.ToUInt32(start[(directories + 4 * 8 + 4)..]) != 0;
    }
}
