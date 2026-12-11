using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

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
    /// <summary>The update failed and the previous program file could not be given its name back: it is beside the program as NAME.old.exe.</summary>
    NotRestored,
}

/// <summary>What to download and what it must turn out to be.</summary>
public sealed record PackagePlan(string Version, string Url, string Sha256);

/// <summary>
/// The rules for installing a release in place (spec 06 §6.7). Everything the release page says
/// is untrusted input here: the answer names a file, an address and a digest, and each is held
/// against what this program already knows before anything is requested.
/// </summary>
public static unsafe class UpdatePackage
{
    /// <summary>The one file taken out of the package.</summary>
    public const string ProgramName = "ScreenShotX.exe";

    /// <summary>What the program file must say it is, in its version resource.</summary>
    public const string ProductName = "ScreenShotX";

    /// <summary>Every package of the project is served from below this address.</summary>
    public const string DownloadPrefix = UpdateCheck.ReleasesPage + "/download/";

    /// <summary>The package is a few dozen megabytes; a download beyond this is given up.</summary>
    public const int MaxPackageBytes = 160 * 1024 * 1024;

    /// <summary>The largest program file that is unpacked.</summary>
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
    /// Takes the program out of a package whose digest has been checked: the one entry named
    /// exactly <see cref="ProgramName"/>. No other entry is read and no name from the archive is
    /// ever used as a path.
    /// </summary>
    public static byte[]? ExtractProgram(ReadOnlySpan<byte> package, out UpdateProblem problem)
    {
        byte[]? program = ZipReader.Extract(package, ProgramName, MaxProgramBytes, out problem);
        if (program is not null && !LooksLikeProgram(program))
        {
            problem = UpdateProblem.WrongProgram;
            return null;
        }
        return program;
    }

    private static bool LooksLikeProgram(byte[] data) => data.Length >= 512 && data[0] == (byte)'M' && data[1] == (byte)'Z';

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
    /// Every file of a package whose digest has been checked, with its relative path ("/" between
    /// folders). The whole set is refused when any name is not <see cref="IsSafeName">safe</see>,
    /// two names are the same file on Windows (case does not count), an entry is damaged, the
    /// set is larger than <see cref="MaxFiles"/> files or <see cref="MaxUnpackedBytes"/>, or the
    /// program is not at its top. Folder entries (names ending in "/") are skipped.
    /// </summary>
    public static List<(string Path, byte[] Data)>? ExtractFiles(ReadOnlySpan<byte> package, out UpdateProblem problem)
    {
        problem = UpdateProblem.NotAPackage;
        if (!ZipReader.TryReadDirectory(package, out long directoryOffset, out var entries)) return null;

        // First the names, all of them: nothing is unpacked from an archive that is refused.
        var selected = new List<ZipReader.Entry>(entries.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool hasProgram = false;
        int folderCount = 0;

        foreach (var entry in entries)
        {
            bool folder = entry.Name.EndsWith('/');
            string name = folder ? entry.Name[..^1] : entry.Name;
            if (!IsSafeName(name))
            {
                problem = UpdateProblem.UnsafeName;
                return null;
            }
            if (folder)
            {
                if (++folderCount > MaxFiles) return null;
                folders.Add(name);
            }
            // Two names for the same file: which one would count is anyone's guess.
            else if (!seen.Add(name) || selected.Count >= MaxFiles) return null;
            else
            {
                if (name == ProgramName) hasProgram = true;
                selected.Add(entry);
            }
        }
        // A file and a folder of the same name cannot both be put in place.
        foreach (var entry in selected)
        {
            if (folders.Contains(entry.Name)) return null;
            for (int slash = entry.Name.IndexOf('/'); slash > 0; slash = entry.Name.IndexOf('/', slash + 1))
                if (seen.Contains(entry.Name[..slash])) return null;
        }
        if (!hasProgram)
        {
            problem = UpdateProblem.NoProgram;
            return null;
        }

        // Validate every header and total declared size before allocating or unpacking.
        long total = 0;
        foreach (var entry in selected)
        {
            if (!ZipReader.ValidateEntry(package, directoryOffset, entry, MaxProgramBytes, out problem)) return null;
            total += entry.Size;
            if (total > MaxUnpackedBytes)
            {
                problem = UpdateProblem.TooLarge;
                return null;
            }
        }

        var unpacked = new byte[selected.Count][];
        var problems = new UpdateProblem[selected.Count];

        if (selected.Count > 1 && total >= 65_536)
        {
            fixed (byte* pkgPtr = package)
            {
                nint pp = (nint)pkgPtr;
                int pkgLen = package.Length;
                Parallel.For(0, selected.Count, i =>
                {
                    var span = new ReadOnlySpan<byte>((byte*)pp, pkgLen);
                    var e = selected[i];
                    byte[]? data = ZipReader.UnpackValidated(span, e, out var p);
                    if (data is not null && e.Name == ProgramName && !LooksLikeProgram(data))
                    {
                        data = null;
                        p = UpdateProblem.WrongProgram;
                    }
                    unpacked[i] = data!;
                    problems[i] = p;
                });
            }
        }
        else
        {
            for (int i = 0; i < selected.Count; i++)
            {
                var e = selected[i];
                byte[]? data = ZipReader.UnpackValidated(package, e, out var p);
                if (data is not null && e.Name == ProgramName && !LooksLikeProgram(data))
                {
                    data = null;
                    p = UpdateProblem.WrongProgram;
                }
                if (data is null)
                {
                    problem = p;
                    return null;
                }
                unpacked[i] = data;
                problems[i] = p;
            }
        }

        for (int i = 0; i < selected.Count; i++)
        {
            if (unpacked[i] is null)
            {
                problem = problems[i];
                return null;
            }
        }

        var files = new List<(string, byte[])>(selected.Count);
        for (int i = 0; i < selected.Count; i++) files.Add((selected[i].Name, unpacked[i]));
        problem = UpdateProblem.None;
        return files;
    }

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

/// <summary>
/// Reads entries out of a zip archive held in memory. Deliberately narrow: one disk, no
/// Zip64, no encryption, stored or deflated entries. The archive is untrusted input; every
/// offset and size is checked against the data before it is used, and the entry's checksum must
/// match.
/// </summary>
public static class ZipReader
{
    private const uint EndSignature = 0x06054B50, DirectorySignature = 0x02014B50, LocalSignature = 0x04034B50;
    private const int EndSize = 22, DirectorySize = 46, LocalSize = 30;

    internal readonly record struct Entry(string Name, int Flags, int Method, uint Checksum, long Packed, long Size, long LocalOffset, int DiskStart);

    /// <param name="name">The entry's full name in the archive: no folder, exact case.</param>
    /// <param name="maxSize">The entry is refused when it would unpack to more than this.</param>
    /// <param name="problem">Why there is no result: not an archive, no (single) such entry, too large, or damaged.</param>
    public static byte[]? Extract(ReadOnlySpan<byte> zip, string name, int maxSize, out UpdateProblem problem)
    {
        problem = UpdateProblem.NotAPackage;
        if (!FindDirectory(zip, out long end, out long directory, out int count)) return null;

        Entry? found = null;
        long at = directory;
        for (int i = 0; i < count; i++)
        {
            if (at + DirectorySize > end || U32(zip, at) != DirectorySignature) return null;
            int nameLength = U16(zip, at + 28);
            long next = at + DirectorySize + nameLength + U16(zip, at + 30) + U16(zip, at + 32);
            if (next > end) return null;
            if (IsName(zip.Slice((int)at + DirectorySize, nameLength), name))
            {
                // Two entries of the same name: which one would count is anyone's guess.
                if (found is not null)
                {
                    problem = UpdateProblem.NoProgram;
                    return null;
                }
                found = ReadEntry(zip, at, name);
            }
            at = next;
        }
        if (at != end) return null;
        if (found is not { } entry)
        {
            problem = UpdateProblem.NoProgram;
            return null;
        }
        if (!ValidateEntry(zip, directory, entry, maxSize, out problem)) return null;
        return UnpackValidated(zip, entry, out problem);
    }

    /// <summary>
    /// The names of all entries, in the archive's order, as ASCII text. Null when the archive is not
    /// one this reader takes, or a name holds anything but printable ASCII.
    /// </summary>
    public static List<string>? Names(ReadOnlySpan<byte> zip) =>
        TryReadDirectory(zip, out _, out var entries) ? entries.ConvertAll(e => e.Name) : null;

    internal static bool TryReadDirectory(ReadOnlySpan<byte> zip, out long directory, out List<Entry> entries)
    {
        entries = [];
        if (!FindDirectory(zip, out long end, out directory, out int count)) return false;
        entries = new List<Entry>(count);
        long at = directory;
        for (int i = 0; i < count; i++)
        {
            if (at + DirectorySize > end || U32(zip, at) != DirectorySignature) return false;
            int nameLength = U16(zip, at + 28);
            long next = at + DirectorySize + nameLength + U16(zip, at + 30) + U16(zip, at + 32);
            if (next > end) return false;
            var bytes = zip.Slice((int)at + DirectorySize, nameLength);
            var chars = new char[nameLength];
            for (int c = 0; c < nameLength; c++)
            {
                if (bytes[c] is < 0x20 or >= 0x7F) return false;
                chars[c] = (char)bytes[c];
            }
            entries.Add(ReadEntry(zip, at, new string(chars)));
            at = next;
        }
        return at == end;
    }

    internal static bool ValidateEntry(ReadOnlySpan<byte> zip, long directory, Entry entry, int maxSize, out UpdateProblem problem)
    {
        problem = UpdateProblem.NotAPackage;
        // Encrypted, or kept in a way this reader does not know.
        if ((entry.Flags & 0x2041) != 0 || entry.Method is not (0 or 8)) return false;
        if (entry.Packed == 0xFFFFFFFF || entry.Size == 0xFFFFFFFF || entry.LocalOffset == 0xFFFFFFFF || entry.DiskStart != 0) return false;
        if (entry.Size == 0)
        {
            problem = UpdateProblem.NoProgram;
            return false;
        }
        if (entry.Size > maxSize)
        {
            problem = UpdateProblem.TooLarge;
            return false;
        }
        // The entry's own header must name the same file, and its data must lie before the directory.
        if (entry.LocalOffset + LocalSize > directory || U32(zip, entry.LocalOffset) != LocalSignature) return false;
        int localName = U16(zip, entry.LocalOffset + 26);
        long data = entry.LocalOffset + LocalSize + localName + U16(zip, entry.LocalOffset + 28);
        if (data + entry.Packed > directory) return false;
        if (!IsName(zip.Slice((int)entry.LocalOffset + LocalSize, localName), entry.Name)) return false;
        problem = UpdateProblem.None;
        return true;
    }

    internal static byte[]? UnpackValidated(ReadOnlySpan<byte> zip, Entry entry, out UpdateProblem problem)
    {
        problem = UpdateProblem.Damaged;
        int localName = U16(zip, entry.LocalOffset + 26);
        long data = entry.LocalOffset + LocalSize + localName + U16(zip, entry.LocalOffset + 28);
        var source = zip.Slice((int)data, (int)entry.Packed);
        byte[] result = new byte[entry.Size];
        if (entry.Method == 0)
        {
            if (entry.Packed != entry.Size) return null;
            source.CopyTo(result);
        }
        else if (!Inflater.Inflate(source, result)) return null;
        if (Crc32.Compute(result) != entry.Checksum) return null;
        problem = UpdateProblem.None;
        return result;
    }

    private static Entry ReadEntry(ReadOnlySpan<byte> zip, long at, string name) => new(
        name,
        U16(zip, at + 8),
        U16(zip, at + 10),
        U32(zip, at + 16),
        U32(zip, at + 20),
        U32(zip, at + 24),
        U32(zip, at + 42),
        U16(zip, at + 34));

    /// <summary>Finds the end record and the central directory it points to; every number is checked against the data.</summary>
    private static bool FindDirectory(ReadOnlySpan<byte> zip, out long end, out long directory, out int entries)
    {
        directory = -1;
        entries = 0;
        // The end record is the last thing in the file; only its comment can follow it.
        end = -1;
        for (long i = zip.Length - EndSize; i >= Math.Max(0, zip.Length - EndSize - 0xFFFF); i--)
        {
            if (U32(zip, i) == EndSignature && U16(zip, i + 20) == zip.Length - EndSize - i)
            {
                end = i;
                break;
            }
        }
        if (end < 0) return false;
        if (U16(zip, end + 4) != 0 || U16(zip, end + 6) != 0) return false;
        entries = U16(zip, end + 10);
        if (U16(zip, end + 8) != entries || entries == 0xFFFF) return false;
        long directorySize = U32(zip, end + 12);
        directory = U32(zip, end + 16);
        // The directory ends where the end record begins: nothing is hidden between them.
        return directorySize != 0xFFFFFFFF && directory != 0xFFFFFFFF && directory + directorySize == end;
    }

    private static bool IsName(ReadOnlySpan<byte> bytes, string name)
    {
        if (bytes.Length != name.Length) return false;
        for (int i = 0; i < name.Length; i++)
            if (bytes[i] != name[i]) return false;
        return true;
    }

    private static int U16(ReadOnlySpan<byte> data, long at) => data[(int)at] | data[(int)at + 1] << 8;

    private static uint U32(ReadOnlySpan<byte> data, long at) => BitConverter.ToUInt32(data.Slice((int)at, 4));
}

/// <summary>
/// ISO 3309 / IEEE 802.3 CRC-32 (polynomial 0xEDB88320), used by ZIP archives and PNG chunks.
/// Uses Intel carryless-multiply (PCLMULQDQ) folding when available (~27 GB/s) and slice-by-8 otherwise.
/// </summary>
public static unsafe class Crc32
{
    private static readonly uint[] Slice8 = MakeSlice8Table();

    public static uint Compute(ReadOnlySpan<byte> data) => ~Update(0xFFFFFFFFu, data);

    /// <summary>Updates a running (pre-inverted, initially 0xFFFFFFFF) CRC-32 state with more bytes.</summary>
    public static uint Update(uint crc, ReadOnlySpan<byte> data)
    {
        if (data.Length == 0) return crc;
        fixed (byte* p = data)
        {
            if (Pclmulqdq.IsSupported && Sse41.IsSupported && data.Length >= 64)
                return UpdatePclmul(crc, p, data.Length);
            return UpdateSlice8(crc, p, data.Length);
        }
    }

    private static uint UpdatePclmul(uint crc, byte* p, int len)
    {
        var k1k2 = Vector128.Create(0x00000001_54442BD4UL, 0x00000001_C6E41596UL);
        var k3k4 = Vector128.Create(0x00000001_751997D0UL, 0x00000000_CCAA009EUL);
        var k5k6 = Vector128.Create(0x00000001_63CD6124UL, 0x00000000_00000000UL);
        var ru = Vector128.Create(0x00000001_F7011641UL, 0x00000001_DB710641UL);

        var x0 = Sse2.Xor(Sse2.LoadVector128(p).AsUInt64(), Vector128.Create((ulong)crc, 0UL));
        var x1 = Sse2.LoadVector128(p + 16).AsUInt64();
        var x2 = Sse2.LoadVector128(p + 32).AsUInt64();
        var x3 = Sse2.LoadVector128(p + 48).AsUInt64();
        p += 64;
        len -= 64;

        while (len >= 64)
        {
            x0 = Fold4(x0, Sse2.LoadVector128(p).AsUInt64(), k1k2);
            x1 = Fold4(x1, Sse2.LoadVector128(p + 16).AsUInt64(), k1k2);
            x2 = Fold4(x2, Sse2.LoadVector128(p + 32).AsUInt64(), k1k2);
            x3 = Fold4(x3, Sse2.LoadVector128(p + 48).AsUInt64(), k1k2);
            p += 64;
            len -= 64;
        }

        x1 = Fold4(x0, x1, k3k4);
        x2 = Fold4(x1, x2, k3k4);
        x3 = Fold4(x2, x3, k3k4);

        while (len >= 16)
        {
            x3 = Fold4(x3, Sse2.LoadVector128(p).AsUInt64(), k3k4);
            p += 16;
            len -= 16;
        }

        // Fold 128 bits -> 64 bits -> 32 bits (Barrett reduction).
        var lo = Pclmulqdq.CarrylessMultiply(x3, k3k4, 0x10);
        var hi = Sse2.ShiftRightLogical128BitLane(x3.AsByte(), 8).AsUInt64();
        var x64 = Sse2.Xor(lo, hi);

        var mask32 = Vector128.Create(0x00000000_FFFFFFFFUL, 0UL);
        var t1 = Pclmulqdq.CarrylessMultiply(Sse2.And(x64, mask32), k5k6, 0x00);
        var t2 = Sse2.ShiftRightLogical128BitLane(x64.AsByte(), 4).AsUInt64();
        x64 = Sse2.Xor(t1, t2);

        var b1 = Pclmulqdq.CarrylessMultiply(Sse2.And(x64, mask32), ru, 0x00);
        var b2 = Pclmulqdq.CarrylessMultiply(Sse2.And(b1, mask32), ru, 0x10);
        crc = Sse2.Xor(x64, b2).AsUInt32().GetElement(1);

        return len > 0 ? UpdateSlice8(crc, p, len) : crc;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<ulong> Fold4(Vector128<ulong> acc, Vector128<ulong> next, Vector128<ulong> k) =>
        Sse2.Xor(Sse2.Xor(Pclmulqdq.CarrylessMultiply(acc, k, 0x00), Pclmulqdq.CarrylessMultiply(acc, k, 0x11)), next);

    private static uint UpdateSlice8(uint crc, byte* p, int len)
    {
        fixed (uint* t = Slice8)
        {
            while (len >= 8)
            {
                crc ^= *(uint*)p;
                uint hi = *(uint*)(p + 4);
                crc = t[7 * 256 + (crc & 0xFF)] ^ t[6 * 256 + ((crc >> 8) & 0xFF)]
                    ^ t[5 * 256 + ((crc >> 16) & 0xFF)] ^ t[4 * 256 + (crc >> 24)]
                    ^ t[3 * 256 + (hi & 0xFF)] ^ t[2 * 256 + ((hi >> 8) & 0xFF)]
                    ^ t[1 * 256 + ((hi >> 16) & 0xFF)] ^ t[0 * 256 + (hi >> 24)];
                p += 8;
                len -= 8;
            }
            while (len-- > 0)
                crc = t[(crc ^ *p++) & 0xFF] ^ (crc >> 8);
        }
        return crc;
    }

    private static uint[] MakeSlice8Table()
    {
        var table = new uint[8 * 256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        for (int n = 0; n < 256; n++)
        {
            uint c = table[n];
            for (int slice = 1; slice < 8; slice++)
            {
                c = table[c & 0xFF] ^ (c >> 8);
                table[slice * 256 + n] = c;
            }
        }
        return table;
    }
}

/// <summary>
/// Unpacks "deflate" data (RFC 1951), the compression zip archives use. The input is untrusted:
/// damaged data, trailing bytes, or truncated output ends in <c>false</c>, never in a read or
/// write outside the two buffers. Uses a 9-bit Huffman lookup table and 64-bit bit buffer.
/// </summary>
public static class Inflater
{
    private static readonly short[] LengthBase = [3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258];
    private static readonly byte[] LengthExtra = [0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2, 3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0];
    private static readonly short[] DistanceBase = [1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193, 257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577];
    private static readonly byte[] DistanceExtra = [0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13];
    private static readonly byte[] CodeLengthOrder = [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];

    private const int MaxBits = 15, FastBits = 9, FastMask = (1 << FastBits) - 1;
    private const int MaxLiteralCodes = 286, MaxDistanceCodes = 30, FixedLiteralCodes = 288;

    private static readonly ushort[] BitReverse = MakeBitReverse();

    private static ushort[] MakeBitReverse()
    {
        var rev = new ushort[1 << FastBits];
        for (int i = 0; i < rev.Length; i++)
        {
            int x = i, r = 0;
            for (int b = 0; b < FastBits; b++) { r = (r << 1) | (x & 1); x >>= 1; }
            rev[i] = (ushort)r;
        }
        return rev;
    }

    /// <summary>A canonical Huffman code with a 9-bit direct lookup table for fast decoding.</summary>
    private sealed class Code(int symbols)
    {
        public readonly short[] Count = new short[MaxBits + 1];
        public readonly short[] Symbol = new short[symbols];
        // Packed: (bitLength << 16) | symbol, or 0 for codes longer than FastBits / invalid.
        public readonly int[] Fast = new int[1 << FastBits];

        /// <returns>0 for a complete code, negative for lengths that cannot be a code, positive for an incomplete one.</returns>
        public int Build(ReadOnlySpan<byte> lengths)
        {
            Array.Clear(Count);
            Array.Clear(Fast);
            foreach (byte length in lengths) Count[length]++;
            if (Count[0] == lengths.Length) return 0;

            int left = 1;
            for (int length = 1; length <= MaxBits; length++)
            {
                left <<= 1;
                left -= Count[length];
                if (left < 0) return left;
            }

            Span<short> offsets = stackalloc short[MaxBits + 2];
            for (int length = 1; length <= MaxBits; length++) offsets[length + 1] = (short)(offsets[length] + Count[length]);
            for (int symbol = 0; symbol < lengths.Length; symbol++)
                if (lengths[symbol] != 0) Symbol[offsets[lengths[symbol]]++] = (short)symbol;

            // Populate 9-bit LSB-first fast table for all codes of length 1..FastBits.
            int code = 0, idx = 0;
            for (int len = 1; len <= FastBits; len++)
            {
                int count = Count[len];
                int step = 1 << len;
                for (int k = 0; k < count; k++, code++, idx++)
                {
                    int rev = BitReverse[code << (FastBits - len)];
                    int packed = (len << 16) | (ushort)Symbol[idx];
                    for (int fill = rev; fill < Fast.Length; fill += step)
                        Fast[fill] = packed;
                }
                code <<= 1;
            }
            return left;
        }
    }

    private static readonly Code FixedLiterals = MakeFixed(literals: true), FixedDistances = MakeFixed(literals: false);

    private static Code MakeFixed(bool literals)
    {
        Span<byte> lengths = stackalloc byte[literals ? FixedLiteralCodes : MaxDistanceCodes];
        if (literals)
        {
            lengths[..144].Fill(8);
            lengths[144..256].Fill(9);
            lengths[256..280].Fill(7);
            lengths[280..].Fill(8);
        }
        else lengths.Fill(5);
        var code = new Code(lengths.Length);
        code.Build(lengths);
        return code;
    }

    private ref struct State(ReadOnlySpan<byte> input, Span<byte> output)
    {
        public readonly ReadOnlySpan<byte> In = input;
        public readonly Span<byte> Out = output;
        public int InAt, OutAt;
        private ulong _bits;
        private int _bitCount;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void Refill()
        {
            if (_bitCount <= 56 && InAt + 8 <= In.Length)
            {
                _bits |= Unsafe.ReadUnaligned<ulong>(ref Unsafe.AsRef(in In[InAt])) << _bitCount;
                int taken = (63 - _bitCount) >> 3;
                InAt += taken;
                _bitCount += taken << 3;
            }
            else
            {
                while (_bitCount <= 56 && InAt < In.Length)
                {
                    _bits |= (ulong)In[InAt++] << _bitCount;
                    _bitCount += 8;
                }
            }
        }

        /// <summary>Rewinds any whole bytes prefetched into the bit buffer that were never consumed.</summary>
        public void RewindUnusedBytes()
        {
            int whole = _bitCount >> 3;
            InAt -= whole;
            _bitCount &= 7;
            _bits &= (1UL << _bitCount) - 1;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Bits(int need)
        {
            if (need == 0) return 0;
            if (_bitCount < need) Refill();
            if (_bitCount < need) return -1;
            int value = (int)(_bits & ((1UL << need) - 1));
            _bits >>= need;
            _bitCount -= need;
            return value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Decode(Code code)
        {
            if (_bitCount < MaxBits) Refill();
            int entry = code.Fast[(int)_bits & FastMask];
            if (entry != 0)
            {
                int len = entry >> 16;
                if (len <= _bitCount)
                {
                    _bits >>= len;
                    _bitCount -= len;
                    return entry & 0xFFFF;
                }
            }
            return DecodeSlow(code);
        }

        private int DecodeSlow(Code code)
        {
            int value = 0, first = 0, index = 0;
            for (int length = 1; length <= MaxBits; length++)
            {
                if (_bitCount == 0)
                {
                    if (InAt == In.Length) return -1;
                    _bits = In[InAt++];
                    _bitCount = 8;
                }
                value |= (int)(_bits & 1);
                _bits >>= 1;
                _bitCount--;
                int count = code.Count[length];
                if (value - count < first) return code.Symbol[index + (value - first)];
                index += count;
                first += count;
                first <<= 1;
                value <<= 1;
            }
            return -1;
        }

        /// <summary>A block kept as it is: a length, its complement, and the bytes.</summary>
        public bool Stored()
        {
            RewindUnusedBytes();
            _bits = 0;
            _bitCount = 0;
            if (InAt + 4 > In.Length) return false;
            int length = In[InAt] | (In[InAt + 1] << 8), check = In[InAt + 2] | (In[InAt + 3] << 8);
            InAt += 4;
            if ((length ^ 0xFFFF) != check || length > In.Length - InAt || length > Out.Length - OutAt) return false;
            In.Slice(InAt, length).CopyTo(Out[OutAt..]);
            InAt += length;
            OutAt += length;
            return true;
        }

        /// <summary>A compressed block: literal bytes and copies of earlier output, until the end symbol.</summary>
        public bool Compressed(Code literals, Code distances)
        {
            var litFast = literals.Fast;
            var distFast = distances.Fast;
            while (true)
            {
                if (_bitCount < 30) Refill();
                int entry = litFast[(int)_bits & FastMask];
                int symbol;
                if (entry != 0 && (entry >> 16) <= _bitCount)
                {
                    _bits >>= entry >> 16;
                    _bitCount -= entry >> 16;
                    symbol = entry & 0xFFFF;
                }
                else
                {
                    symbol = DecodeSlow(literals);
                    if (symbol < 0) return false;
                }

                if (symbol < 256)
                {
                    if (OutAt == Out.Length) return false;
                    Out[OutAt++] = (byte)symbol;
                    continue;
                }
                if (symbol == 256) return true;

                symbol -= 257;
                if (symbol >= LengthBase.Length) return false;
                int extraBits = LengthExtra[symbol];
                int extra = Bits(extraBits);
                if (extra < 0) return false;
                int length = LengthBase[symbol] + extra;

                if (_bitCount < 28) Refill();
                int dEntry = distFast[(int)_bits & FastMask];
                int dSym;
                if (dEntry != 0 && (dEntry >> 16) <= _bitCount)
                {
                    _bits >>= dEntry >> 16;
                    _bitCount -= dEntry >> 16;
                    dSym = dEntry & 0xFFFF;
                }
                else
                {
                    dSym = DecodeSlow(distances);
                    if (dSym < 0) return false;
                }
                if (dSym >= DistanceBase.Length) return false;
                extra = Bits(DistanceExtra[dSym]);
                if (extra < 0) return false;
                int distance = DistanceBase[dSym] + extra;

                // A copy reaches back only into what has been written, and forward only as far as there is room.
                if (distance > OutAt || length > Out.Length - OutAt) return false;
                if (distance == 1)
                {
                    Out.Slice(OutAt, length).Fill(Out[OutAt - 1]);
                    OutAt += length;
                }
                else if (distance >= length)
                {
                    Out.Slice(OutAt - distance, length).CopyTo(Out.Slice(OutAt, length));
                    OutAt += length;
                }
                else
                {
                    int srcPos = OutAt - distance;
                    int copied = distance;
                    Out.Slice(srcPos, copied).CopyTo(Out.Slice(OutAt, copied));
                    int rem = length - copied;
                    int dstPos = OutAt + copied;
                    while (rem > 0)
                    {
                        int chunk = Math.Min(copied, rem);
                        Out.Slice(OutAt, chunk).CopyTo(Out.Slice(dstPos, chunk));
                        dstPos += chunk;
                        copied += chunk;
                        rem -= chunk;
                    }
                    OutAt += length;
                }
            }
        }

        /// <summary>A compressed block that brings its own codes.</summary>
        public bool Dynamic(Code lengthCode, Code literals, Code distances)
        {
            int literalCount = Bits(5), distanceCount = Bits(5), lengthCount = Bits(4);
            if (literalCount < 0 || distanceCount < 0 || lengthCount < 0) return false;
            literalCount += 257;
            distanceCount += 1;
            lengthCount += 4;
            if (literalCount > MaxLiteralCodes || distanceCount > MaxDistanceCodes) return false;

            // The code lengths are themselves written with a small code, whose lengths come first.
            Span<byte> lengths = stackalloc byte[MaxLiteralCodes + MaxDistanceCodes];
            lengths.Clear();
            for (int i = 0; i < lengthCount; i++)
            {
                int length = Bits(3);
                if (length < 0) return false;
                lengths[CodeLengthOrder[i]] = (byte)length;
            }
            if (lengthCode.Build(lengths[..19]) != 0) return false;

            lengths.Clear();
            int total = literalCount + distanceCount;
            for (int index = 0; index < total;)
            {
                int symbol = Decode(lengthCode);
                if (symbol < 0) return false;
                if (symbol < 16)
                {
                    lengths[index++] = (byte)symbol;
                    continue;
                }

                byte repeated = 0;
                int times;
                if (symbol == 16)
                {
                    if (index == 0) return false;
                    repeated = lengths[index - 1];
                    times = Bits(2);
                    if (times < 0) return false;
                    times += 3;
                }
                else
                {
                    times = Bits(symbol == 17 ? 3 : 7);
                    if (times < 0) return false;
                    times += symbol == 17 ? 3 : 11;
                }
                if (times > total - index) return false;
                lengths.Slice(index, times).Fill(repeated);
                index += times;
            }
            // Without an end symbol the block could never finish.
            if (lengths[256] == 0) return false;

            // An incomplete code is only allowed when it has a single symbol.
            int built = literals.Build(lengths[..literalCount]);
            if (built < 0 || (built > 0 && literalCount != literals.Count[0] + literals.Count[1])) return false;
            built = distances.Build(lengths.Slice(literalCount, distanceCount));
            if (built < 0 || (built > 0 && distanceCount != distances.Count[0] + distances.Count[1])) return false;

            return Compressed(literals, distances);
        }
    }

    /// <summary>
    /// Unpacks into a buffer of exactly the size the data is said to have. False when the data
    /// is damaged, ends early, goes on after its end, or does not fill the buffer exactly.
    /// </summary>
    public static bool Inflate(ReadOnlySpan<byte> source, Span<byte> output)
    {
        var state = new State(source, output);
        Code? lengthCode = null, literals = null, distances = null;
        while (true)
        {
            int last = state.Bits(1), type = state.Bits(2);
            if (last < 0 || type < 0) return false;
            bool ok;
            switch (type)
            {
                case 0: ok = state.Stored(); break;
                case 1: ok = state.Compressed(FixedLiterals, FixedDistances); break;
                case 2:
                    lengthCode ??= new Code(19);
                    literals ??= new Code(MaxLiteralCodes);
                    distances ??= new Code(MaxDistanceCodes);
                    ok = state.Dynamic(lengthCode, literals, distances);
                    break;
                default: return false;
            }
            if (!ok) return false;
            if (last == 1) break;
        }
        state.RewindUnusedBytes();
        return state.OutAt == output.Length && state.InAt == source.Length;
    }
}
