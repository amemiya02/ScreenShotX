using System.IO.Compression;
using System.Text;
using ScreenShotX.Core;

namespace ScreenShotX.Core.Tests;

public class UpdatePlanTests
{
    private const string Sha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string Url = "https://github.com/amemiya02/ScreenShotX/releases/download/v1.2.3/ScreenShotX-1.2.3-windows-x64.zip";

    private static ReleaseInfo Release(string tag = "v1.2.3", string name = "ScreenShotX-1.2.3-windows-x64.zip", string? url = Url,
        string? digest = "sha256:" + Sha, long size = 2_000_000, bool twice = false)
    {
        var assets = new List<ReleaseAsset> { new("ScreenShotX-1.2.3-macos.zip", "https://example.com/x", null, 5), new(name, url, digest, size) };
        if (twice) assets.Add(new ReleaseAsset(name, url, digest, size));
        return new ReleaseInfo(tag, null, assets);
    }

    [Fact]
    public void AReleaseWithAPackageADigestAndTheRightAddressCanBeInstalled()
    {
        Assert.Equal(UpdateProblem.None, UpdatePackage.Plan(Release(), ReleaseInfo.WindowsPlatform, out var plan));
        Assert.Equal(new PackagePlan("1.2.3", Url, Sha), plan);
        // The tag may come without the "v"; the address then has none either.
        Assert.Equal(UpdateProblem.None, UpdatePackage.Plan(Release(tag: "1.2.3", url: Url.Replace("/v1.2.3/", "/1.2.3/")), ReleaseInfo.WindowsPlatform, out _));
        // The digest is read whatever its case, and a release that gives no size is still fine.
        Assert.Equal(UpdateProblem.None, UpdatePackage.Plan(Release(digest: "SHA256:" + Sha.ToUpperInvariant(), size: -1), ReleaseInfo.WindowsPlatform, out plan));
        Assert.Equal(Sha, plan!.Sha256);
    }

    [Fact]
    public void TheAnswerIsReadWithAddressDigestAndSize()
    {
        var release = ReleaseInfo.Parse($$"""
            { "tag_name": "v1.2.3", "assets": [
              { "name": "ScreenShotX-1.2.3-windows-x64.zip", "browser_download_url": "{{Url}}", "digest": "sha256:{{Sha}}", "size": 2000000 },
              { "name": "other.txt", "browser_download_url": 5, "digest": null, "size": "big" } ] }
            """)!;
        Assert.Equal(new ReleaseAsset("ScreenShotX-1.2.3-windows-x64.zip", Url, "sha256:" + Sha, 2000000), release.Assets[0]);
        Assert.Equal(new ReleaseAsset("other.txt"), release.Assets[1]);
        Assert.Equal(UpdateProblem.None, UpdatePackage.Plan(release, ReleaseInfo.WindowsPlatform, out _));
    }

    [Fact]
    public void WithoutAPackageForThePlatformThereIsNothingToInstall()
    {
        Assert.Equal(UpdateProblem.NoPackage, UpdatePackage.Plan(Release(name: "ScreenShotX-1.2.3-windows-arm64.zip"), ReleaseInfo.WindowsPlatform, out var plan));
        Assert.Null(plan);
        Assert.Equal(UpdateProblem.NoPackage, UpdatePackage.Plan(Release(name: "screenshotx-1.2.3-windows-x64.zip"), ReleaseInfo.WindowsPlatform, out _));
        Assert.Equal(UpdateProblem.NoPackage, UpdatePackage.Plan(new ReleaseInfo("v1.2.3", null, []), ReleaseInfo.WindowsPlatform, out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("sha256:")]
    [InlineData("sha256:0123")]
    [InlineData("sha512:" + Sha)]
    [InlineData("md5:" + Sha)]
    [InlineData(Sha)]
    [InlineData("sha256:" + Sha + "00")]
    [InlineData("sha256:g123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    [InlineData("sha256: 123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    public void WithoutAUsableDigestNothingIsInstalled(string? digest) =>
        Assert.Equal(UpdateProblem.Unverifiable, UpdatePackage.Plan(Release(digest: digest), ReleaseInfo.WindowsPlatform, out _));

    [Fact]
    public void APackageListedTwiceOrEmptyIsNotInstalled()
    {
        Assert.Equal(UpdateProblem.Unverifiable, UpdatePackage.Plan(Release(twice: true), ReleaseInfo.WindowsPlatform, out _));
        Assert.Equal(UpdateProblem.Unverifiable, UpdatePackage.Plan(Release(size: 0), ReleaseInfo.WindowsPlatform, out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("http://github.com/amemiya02/ScreenShotX/releases/download/v1.2.3/ScreenShotX-1.2.3-windows-x64.zip")]
    [InlineData("https://github.com/someone/ScreenShotX/releases/download/v1.2.3/ScreenShotX-1.2.3-windows-x64.zip")]
    [InlineData("https://github.com.evil.example/amemiya02/ScreenShotX/releases/download/v1.2.3/ScreenShotX-1.2.3-windows-x64.zip")]
    [InlineData("https://evil.example/amemiya02/ScreenShotX/releases/download/v1.2.3/ScreenShotX-1.2.3-windows-x64.zip")]
    [InlineData("https://github.com@evil.example/amemiya02/ScreenShotX/releases/download/v1.2.3/ScreenShotX-1.2.3-windows-x64.zip")]
    [InlineData("https://github.com/amemiya02/ScreenShotX/releases/download/v1.2.2/ScreenShotX-1.2.3-windows-x64.zip")]
    [InlineData("https://github.com/amemiya02/ScreenShotX/releases/download/v1.2.3/../../../../evil/x/releases/download/v1.2.3/ScreenShotX-1.2.3-windows-x64.zip")]
    [InlineData("https://github.com/amemiya02/ScreenShotX/releases/download/v1.2.3/ScreenShotX-1.2.3-windows-x64.zip?x=1")]
    [InlineData("https://github.com/amemiya02/ScreenShotX/releases/download/v1.2.3/ScreenShotX-1.2.3-windows-x64.zip#x")]
    [InlineData("https://github.com/amemiya02/ScreenShotX/releases/download/v1.2.3/ScreenShotX-1.2.3-windows-x64.zip ")]
    [InlineData("https://GITHUB.com/amemiya02/ScreenShotX/releases/download/v1.2.3/ScreenShotX-1.2.3-windows-x64.zip")]
    [InlineData("https://api.github.com/repos/amemiya02/ScreenShotX/releases/assets/1")]
    public void AnAddressThatIsNotTheReleasePagesOwnIsRefused(string? url) =>
        Assert.Equal(UpdateProblem.ForeignAddress, UpdatePackage.Plan(Release(url: url), ReleaseInfo.WindowsPlatform, out _));

    [Theory]
    [InlineData("v1.2.3-beta", "1.2.3-beta")]
    [InlineData("v1.2.3+7", "1.2.3+7")]
    [InlineData("release-1.2.3", "release-1.2.3")]
    [InlineData("v1.2.3/../x", "1.2.3/../x")]
    [InlineData("v01.2.3", "01.2.3")]
    [InlineData("v1.2.3.4.5", "1.2.3.4.5")]
    [InlineData("v1..3", "1..3")]
    [InlineData("v70000.1", "70000.1")]
    [InlineData(" v1.2.3", "1.2.3")]
    [InlineData("vv1.2.3", "v1.2.3")]
    public void OnlyAVersionOfPlainNumbersIsInstalled(string tag, string version)
    {
        string name = $"ScreenShotX-{version}-windows-x64.zip";
        var release = Release(tag: tag, name: name, url: $"https://github.com/amemiya02/ScreenShotX/releases/download/{tag}/{name}");
        Assert.Equal(UpdateProblem.OddVersion, UpdatePackage.Plan(release, ReleaseInfo.WindowsPlatform, out _));
    }

    [Fact]
    public void APackageBeyondTheLimitIsRefusedBeforeAnyDownload() =>
        Assert.Equal(UpdateProblem.TooLarge, UpdatePackage.Plan(Release(size: UpdatePackage.MaxPackageBytes + 1L), ReleaseInfo.WindowsPlatform, out _));

    [Theory]
    [InlineData("https://release-assets.githubusercontent.com/github-production-release-asset/1/2?sp=r&sig=abc%2Fdef&X=1", true)]
    [InlineData("https://objects.githubusercontent.com/github-production-release-asset-2e65be/1/2?X-Amz-Signature=ab", true)]
    [InlineData(Url, true)]
    [InlineData("http://release-assets.githubusercontent.com/x", false)]
    [InlineData("https://release-assets.githubusercontent.com", false)]
    [InlineData("https://release-assets.githubusercontent.com.evil.example/x", false)]
    [InlineData("https://evil.example/release-assets.githubusercontent.com/x", false)]
    [InlineData("https://evil.example\\@release-assets.githubusercontent.com/x", false)]
    [InlineData("https://user@release-assets.githubusercontent.com/x", false)]
    [InlineData("https://release-assets.githubusercontent.com:8443/x", false)]
    [InlineData("https://raw.githubusercontent.com/someone/repo/main/x.zip", false)]
    [InlineData("https://github.com/someone/else/releases/download/v1/x.zip", false)]
    [InlineData("https://github.com/amemiya02/ScreenShotX/releases/download/../../../../someone/else/x.zip", false)]
    [InlineData("https://github.com/amemiya02/ScreenShotX/releases/download/v1/%2e%2e/x.zip", false)]
    [InlineData("https://github.com/login?return_to=x", false)]
    [InlineData("/amemiya02/ScreenShotX/releases/download/v1/x.zip", false)]
    [InlineData("//release-assets.githubusercontent.com/x", false)]
    [InlineData("https://release-assets.githubusercontent.com/x\r\nHost: evil", false)]
    [InlineData("https://release-assets.githubusercontent.com/x y", false)]
    [InlineData("https://releäse-assets.githubusercontent.com/x", false)]
    [InlineData("file:///C:/Windows/x.zip", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TheDownloadIsOnlySentOnToGitHubsOwnHosts(string? url, bool allowed) =>
        Assert.Equal(allowed, UpdatePackage.IsAllowedRedirect(url));

    [Fact]
    public void AnAddressIsSplitIntoHostAndPath()
    {
        Assert.True(UpdatePackage.SplitUrl("https://a-b.example.com/p/q?x=1&y=2", out string host, out string path));
        Assert.Equal(("a-b.example.com", "/p/q?x=1&y=2"), (host, path));
        Assert.False(UpdatePackage.SplitUrl("https:///p", out _, out _));
        Assert.False(UpdatePackage.SplitUrl("https://-a.example/p", out _, out _));
        Assert.False(UpdatePackage.SplitUrl("https://a..example/p", out _, out _));
        Assert.False(UpdatePackage.SplitUrl("https://[::1]/p", out _, out _));
        Assert.False(UpdatePackage.SplitUrl("https://a.example/" + new string('a', 5000), out _, out _));
    }

    [Fact]
    public void TheDigestMustMatchInEveryByte()
    {
        byte[] hash = Convert.FromHexString(Sha);
        Assert.True(UpdatePackage.DigestMatches(hash, Sha));
        Assert.True(UpdatePackage.DigestMatches(hash, Sha.ToUpperInvariant()));
        for (int i = 0; i < 32; i++)
        {
            byte[] other = (byte[])hash.Clone();
            other[i] ^= 1;
            Assert.False(UpdatePackage.DigestMatches(other, Sha));
        }
        Assert.False(UpdatePackage.DigestMatches(hash.AsSpan(0, 31), Sha));
        Assert.False(UpdatePackage.DigestMatches(hash, Sha[..62]));
        Assert.False(UpdatePackage.DigestMatches(hash, "zz" + Sha[2..]));
        Assert.False(UpdatePackage.DigestMatches(new byte[32], new string('g', 64)));
    }

    [Theory]
    [InlineData("0.1.0", new[] { 0, 1, 0 })]
    [InlineData("12.0.65535.7", new[] { 12, 0, 65535, 7 })]
    [InlineData("3", new[] { 3 })]
    [InlineData("v1.2.3", null)]
    [InlineData("1.2.3-rc1", null)]
    [InlineData("1.2.3 ", null)]
    [InlineData("1.02.3", null)]
    [InlineData("1.-2.3", null)]
    [InlineData("1.+2.3", null)]
    [InlineData("1.65536", null)]
    [InlineData("1.2.3.4.5", null)]
    [InlineData("1.", null)]
    [InlineData("", null)]
    [InlineData("１.２", null)]
    public void OnlyPlainNumbersMakeAPlainVersion(string text, int[]? parts) => Assert.Equal(parts, VersionNumber.Plain(text));

    [Fact]
    public void AProgramFilesVersionMustBeExactlyTheReleases()
    {
        Assert.True(VersionNumber.IsFileVersion("0.1.0", 0, 1, 0, 0));
        Assert.True(VersionNumber.IsFileVersion("1.2.3.4", 1, 2, 3, 4));
        Assert.True(VersionNumber.IsFileVersion("1.2", 1, 2, 0, 0));
        Assert.False(VersionNumber.IsFileVersion("1.2.3", 1, 2, 3, 4));
        Assert.False(VersionNumber.IsFileVersion("0.1.0", 0, 2, 0, 0));
        Assert.False(VersionNumber.IsFileVersion("0.1.0", 0, 1, 0, 1));
        Assert.False(VersionNumber.IsFileVersion("v0.1.0", 0, 1, 0, 0));
        Assert.False(VersionNumber.IsFileVersion("0.1.0-beta", 0, 1, 0, 0));
    }

    [Fact]
    public void ACertificateTableInTheHeaderMeansTheFileIsSigned()
    {
        byte[] Image(bool is64, uint certificateAt, uint certificateSize, uint directoryCount = 16)
        {
            var file = new byte[1024];
            file[0] = (byte)'M';
            file[1] = (byte)'Z';
            BitConverter.TryWriteBytes(file.AsSpan(0x3C), 0x80u);
            BitConverter.TryWriteBytes(file.AsSpan(0x80), 0x00004550u);
            int optional = 0x80 + 24;
            BitConverter.TryWriteBytes(file.AsSpan(optional), (ushort)(is64 ? 0x20B : 0x10B));
            int directories = optional + (is64 ? 112 : 96);
            BitConverter.TryWriteBytes(file.AsSpan(directories - 4), directoryCount);
            BitConverter.TryWriteBytes(file.AsSpan(directories + 32), certificateAt);
            BitConverter.TryWriteBytes(file.AsSpan(directories + 36), certificateSize);
            return file;
        }

        Assert.False(UpdatePackage.HasSignature(Image(true, 0, 0)));
        Assert.True(UpdatePackage.HasSignature(Image(true, 0x4000, 0x1200)));
        Assert.True(UpdatePackage.HasSignature(Image(false, 0x4000, 0x1200)));
        Assert.False(UpdatePackage.HasSignature(Image(true, 0x4000, 0x1200, directoryCount: 4)));
        Assert.False(UpdatePackage.HasSignature(Image(true, 0x4000, 0x1200).AsSpan(0, 0x100)));
        Assert.False(UpdatePackage.HasSignature(new byte[4096]));
        Assert.False(UpdatePackage.HasSignature("MZ"u8));
        byte[] wild = Image(true, 1, 1);
        BitConverter.TryWriteBytes(wild.AsSpan(0x3C), 0xFFFFFFF0u);
        Assert.False(UpdatePackage.HasSignature(wild));
    }
}

public class PackageTests
{
    private const string Program = UpdatePackage.ProgramName;

    private static byte[] Bytes(int length, int seed, bool compressible)
    {
        var data = new byte[length];
        var random = new Random(seed);
        if (!compressible) random.NextBytes(data);
        else
            for (int i = 0; i < length; i++) data[i] = (byte)(i % 97 < 60 ? "ScreenShotX "[i % 12] : random.Next(8));
        if (length >= 2) (data[0], data[1]) = ((byte)'M', (byte)'Z');
        return data;
    }

    /// <summary>An archive as an ordinary zip tool writes it.</summary>
    private static byte[] RealZip(CompressionLevel level, params (string Name, byte[] Data)[] files)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, data) in files)
            {
                using var entry = archive.CreateEntry(name, level).Open();
                entry.Write(data);
            }
        }
        return stream.ToArray();
    }

    /// <summary>An archive written field by field, so that every field can be given a wrong value.</summary>
    private sealed class Handmade
    {
        public readonly List<(string Name, byte[] Data, ushort Method, ushort Flags, string? LocalName, uint? Size, uint? Packed, uint? Crc)> Entries = new();
        public string Comment = "";
        public ushort? Count;

        public Handmade Add(string name, byte[] data, ushort method = 0, ushort flags = 0, string? localName = null, uint? size = null, uint? packed = null, uint? crc = null)
        {
            Entries.Add((name, data, method, flags, localName, size, packed, crc));
            return this;
        }

        public byte[] Build()
        {
            var file = new MemoryStream();
            var writer = new BinaryWriter(file);
            var directory = new MemoryStream();
            var index = new BinaryWriter(directory);
            foreach (var e in Entries)
            {
                byte[] packed = e.Method == 8 ? Deflate(e.Data) : e.Data;
                uint crc = e.Crc ?? Crc32.Compute(e.Data), size = e.Size ?? (uint)e.Data.Length, packedSize = e.Packed ?? (uint)packed.Length;
                byte[] name = Encoding.ASCII.GetBytes(e.Name), localName = Encoding.ASCII.GetBytes(e.LocalName ?? e.Name);
                uint offset = (uint)file.Position;
                writer.Write(0x04034B50u); writer.Write((ushort)20); writer.Write(e.Flags); writer.Write(e.Method);
                writer.Write(0u); writer.Write(crc); writer.Write(packedSize); writer.Write(size);
                writer.Write((ushort)localName.Length); writer.Write((ushort)0); writer.Write(localName); writer.Write(packed);

                index.Write(0x02014B50u); index.Write((ushort)20); index.Write((ushort)20); index.Write(e.Flags); index.Write(e.Method);
                index.Write(0u); index.Write(crc); index.Write(packedSize); index.Write(size);
                index.Write((ushort)name.Length); index.Write((ushort)0); index.Write((ushort)0); index.Write((ushort)0);
                index.Write((ushort)0); index.Write(0u); index.Write(offset); index.Write(name);
            }
            uint directoryAt = (uint)file.Position;
            writer.Write(directory.ToArray());
            ushort count = Count ?? (ushort)Entries.Count;
            writer.Write(0x06054B50u); writer.Write((ushort)0); writer.Write((ushort)0); writer.Write(count); writer.Write(count);
            writer.Write((uint)directory.Length); writer.Write(directoryAt);
            byte[] comment = Encoding.Latin1.GetBytes(Comment);
            writer.Write((ushort)comment.Length); writer.Write(comment);
            return file.ToArray();
        }
    }

    private static byte[] Deflate(byte[] data, CompressionLevel level = CompressionLevel.Optimal)
    {
        using var packed = new MemoryStream();
        using (var deflate = new DeflateStream(packed, level, leaveOpen: true)) deflate.Write(data);
        return packed.ToArray();
    }

    /// <summary>Takes a package apart as the installer does: names first, then file by file.</summary>
    private static Dictionary<string, byte[]>? Extract(byte[] zip, out UpdateProblem problem)
    {
        problem = UpdatePackage.Open(new MemoryStream(zip), out var entries);
        if (problem != UpdateProblem.None) return null;
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var file = new MemoryStream();
            problem = UpdatePackage.Unpack(entry, file) ? UpdateProblem.None : UpdateProblem.Damaged;
            Assert.True(file.Length <= entry.Length);
            file.Position = 0;
            if (problem == UpdateProblem.None) problem = UpdatePackage.Check(entry, file);
            if (problem != UpdateProblem.None) return null;
            files[entry.FullName] = file.ToArray();
        }
        return files;
    }

    private static void Refused(byte[] zip, params UpdateProblem[] expected)
    {
        Assert.Null(Extract(zip, out var problem));
        Assert.Contains(problem, expected);
    }

    [Theory]
    [InlineData(CompressionLevel.NoCompression)]
    [InlineData(CompressionLevel.Fastest)]
    [InlineData(CompressionLevel.Optimal)]
    [InlineData(CompressionLevel.SmallestSize)]
    public void AnOrdinaryArchiveIsUnpacked(CompressionLevel level)
    {
        foreach (bool compressible in new[] { true, false })
        {
            byte[] program = Bytes(300_000, seed: 7, compressible), license = Encoding.UTF8.GetBytes("MIT License\n");
            var files = Extract(RealZip(level, ("LICENSE", license), (Program, program), ("empty.txt", [])), out var problem);
            Assert.Equal(UpdateProblem.None, problem);
            Assert.Equal(program, files![Program]);
            Assert.Equal(license, files["LICENSE"]);
            Assert.Empty(files["empty.txt"]);
        }
    }

    [Fact]
    public void AHandmadeArchiveIsReadStoredAndDeflated()
    {
        byte[] program = Bytes(70_000, 3, true);
        Assert.Equal(program, Extract(new Handmade().Add("LICENSE", [1, 2, 3]).Add(Program, program).Build(), out _)![Program]);
        Assert.Equal(program, Extract(new Handmade { Comment = "made by hand" }.Add(Program, program, method: 8).Add("LICENSE", [1, 2, 3]).Build(), out _)![Program]);
    }

    [Fact]
    public void WhatIsTooLargeIsRefusedByWhatItSays()
    {
        byte[] program = Bytes(5000, 3, true);
        // Nothing is unpacked or made room for.
        Refused(new Handmade().Add(Program, program, method: 8, size: UpdatePackage.MaxProgramBytes + 1).Build(), UpdateProblem.TooLarge);
        Refused(new Handmade().Add(Program, program, method: 8, size: 0xF0000000).Build(), UpdateProblem.TooLarge);
        var many = new Handmade().Add(Program, program);
        for (int i = 0; i < 5; i++) many.Add($"a{i}.dll", program, method: 8, size: UpdatePackage.MaxProgramBytes);
        Refused(many.Build(), UpdateProblem.TooLarge);
        var files = new Handmade().Add(Program, program);
        for (int i = 1; i < UpdatePackage.MaxFiles; i++) files.Add($"a{i}.dll", [1]);
        Assert.Equal(UpdatePackage.MaxFiles, Extract(files.Build(), out _)!.Count);
        Refused(files.Add("one-more.dll", [1]).Build(), UpdateProblem.NotAPackage);
        var folders = new Handmade().Add(Program, program);
        for (int i = 0; i < 2 * UpdatePackage.MaxFiles; i++) folders.Add($"f{i}/", []);
        Refused(folders.Build(), UpdateProblem.NotAPackage);
    }

    [Fact]
    public void WrongSizesChecksumsAndMethodsAreRefused()
    {
        byte[] program = Bytes(20_000, 4, true);
        void Bad(Handmade zip, params UpdateProblem[] expected) => Refused(zip.Build(), expected);
        Bad(new Handmade().Add(Program, program, crc: 12345), UpdateProblem.Damaged);
        Bad(new Handmade().Add(Program, program, method: 8, crc: 12345), UpdateProblem.Damaged);
        // The data unpacks to more, or to less, than the entry says.
        Bad(new Handmade().Add(Program, program, method: 8, size: 19_999), UpdateProblem.Damaged);
        Bad(new Handmade().Add(Program, program, method: 8, size: 20_001), UpdateProblem.Damaged);
        Bad(new Handmade().Add(Program, program, size: 19_999), UpdateProblem.Damaged);
        Bad(new Handmade().Add(Program, program, size: 20_001), UpdateProblem.Damaged);
        // The packed data is said to be shorter than it is, or to reach past the end.
        Bad(new Handmade().Add(Program, program, method: 8, packed: 100), UpdateProblem.Damaged);
        Bad(new Handmade().Add(Program, program, packed: 0x7FFFFFFF), UpdateProblem.Damaged, UpdateProblem.NotAPackage);
        // Encrypted, an unknown method, numbers that point to a Zip64 field that is not there.
        Bad(new Handmade().Add(Program, program, flags: 1), UpdateProblem.NotAPackage);
        Bad(new Handmade().Add(Program, program).Add("a.dll", program, flags: 1), UpdateProblem.NotAPackage);
        Bad(new Handmade().Add(Program, program, method: 12), UpdateProblem.Damaged);
        Bad(new Handmade().Add(Program, program, size: 0xFFFFFFFF), UpdateProblem.TooLarge, UpdateProblem.NotAPackage);
        Bad(new Handmade().Add(Program, program, packed: 0xFFFFFFFF), UpdateProblem.Damaged, UpdateProblem.NotAPackage);
        // More or fewer entries than the end record says.
        Bad(new Handmade { Count = 2 }.Add(Program, program), UpdateProblem.NotAPackage);
        Bad(new Handmade { Count = 0 }.Add(Program, program), UpdateProblem.NotAPackage, UpdateProblem.NoProgram);
    }

    [Fact]
    public void WhatIsNotAnArchiveIsRefused()
    {
        byte[] program = Bytes(20_000, 4, true);
        byte[] zip = new Handmade().Add(Program, program, method: 8).Build();
        // Nothing, noise, a web page, a bare program, and an archive with its end missing.
        foreach (byte[] data in new[] { [], new byte[21], new byte[5000], Encoding.ASCII.GetBytes("<html>Not found</html>"), program, [.. zip.AsSpan(0, zip.Length - 1)] })
            Refused(data, UpdateProblem.NotAPackage);
        // An archive without entries is one, without the program.
        Refused(new Handmade().Build(), UpdateProblem.NoProgram);
    }

    [Fact]
    public void AProgramMustLookLikeOne()
    {
        foreach (byte[] odd in new[] { Encoding.ASCII.GetBytes(new string('x', 2000)), "MZ"u8.ToArray(), [] })
            Refused(new Handmade().Add(Program, odd).Build(), UpdateProblem.WrongProgram);
    }

    [Fact]
    public void DamageAnywhereNeverGetsThroughUnnoticed()
    {
        byte[] program = Bytes(3000, 5, true);
        foreach (byte[] zip in new[] { new Handmade().Add("LICENSE", [1, 2, 3]).Add(Program, program, method: 8).Build(), RealZip(CompressionLevel.Optimal, (Program, program)) })
        {
            // Every single byte changed, and every truncation: the program is as it was, or refused. Never an exception.
            for (int i = 0; i < zip.Length; i++)
            {
                foreach (byte mask in new byte[] { 0x01, 0x80, 0xFF })
                {
                    byte[] damaged = (byte[])zip.Clone();
                    damaged[i] ^= mask;
                    if (Extract(damaged, out var problem) is { } files) Assert.Equal(program, files[Program]);
                    else Assert.NotEqual(UpdateProblem.None, problem);
                }
            }
            for (int length = 0; length < zip.Length; length++) Assert.Null(Extract(zip[..length], out _));
        }
    }

    private static byte[] ProgramBytes(int seed) => Bytes(5000, seed, true);

    [Fact]
    public void EveryFileOfAPackageIsTakenWithItsFolders()
    {
        byte[] program = ProgramBytes(1), library = Bytes(3000, 2, false), text = Bytes(800, 3, true);
        byte[] zip = RealZip(CompressionLevel.Optimal, (Program, program), ("Microsoft.UI.Xaml.dll", library),
            ("zh-CN/Microsoft.ui.xaml.dll.mui", text), ("Microsoft.UI.Xaml/Assets/map.html", text), ("LICENSE", text));
        var files = Extract(zip, out var problem);
        Assert.Equal(UpdateProblem.None, problem);
        Assert.Equal(["ScreenShotX.exe", "Microsoft.UI.Xaml.dll", "zh-CN/Microsoft.ui.xaml.dll.mui", "Microsoft.UI.Xaml/Assets/map.html", "LICENSE"], files!.Keys);
        Assert.Equal(program, files[Program]);
        Assert.Equal(library, files["Microsoft.UI.Xaml.dll"]);
        Assert.Equal(text, files["zh-CN/Microsoft.ui.xaml.dll.mui"]);

        // Folder entries, as some tools write them, are no files of their own.
        var withFolders = new Handmade().Add("zh-CN/", []).Add(Program, program).Add("zh-CN/a.mui", text).Build();
        Assert.Equal(["ScreenShotX.exe", "zh-CN/a.mui"], Extract(withFolders, out _)!.Keys);
    }

    [Theory]
    [InlineData("../evil.dll")]
    [InlineData("..")]
    [InlineData("a/../../evil.dll")]
    [InlineData("a/./b.dll")]
    [InlineData("/evil.dll")]
    [InlineData(@"\\server\share\evil.dll")]
    [InlineData(@"..\evil.dll")]
    [InlineData("C:/Windows/evil.dll")]
    [InlineData("C:evil.dll")]
    [InlineData("evil.dll:stream")]
    [InlineData("a//b.dll")]
    [InlineData("evil.dll.")]
    [InlineData(".hidden")]
    [InlineData("NUL")]
    [InlineData("con.txt")]
    [InlineData("sub/COM1.dll")]
    [InlineData("a b.dll")]
    [InlineData("a/b/c/d/e.dll")]
    [InlineData("evil*.dll")]
    public void APackageWithAnUnsafeNameIsRefusedWhole(string name)
    {
        Assert.False(UpdatePackage.IsSafeName(name));
        byte[] zip = new Handmade().Add(Program, ProgramBytes(1)).Add(name, Bytes(100, 2, true)).Build();
        Assert.Null(Extract(zip, out var problem));
        Assert.Equal(UpdateProblem.UnsafeName, problem);
    }

    [Fact]
    public void PlainNamesAreSafe()
    {
        foreach (string name in new[] { "ScreenShotX.exe", "LICENSE", "zh-CN/Microsoft.ui.xaml.dll.mui", "Microsoft.UI.Xaml/Assets/NoiseAsset_256x256_PNG.png", "a/b/c/d.dll", "console.dll", "CONFIG" })
            Assert.True(UpdatePackage.IsSafeName(name), name);
    }

    [Fact]
    public void NamesThatAreTheSameFileOnWindowsAreRefused()
    {
        byte[] program = ProgramBytes(1), other = Bytes(100, 2, true);
        foreach (var second in new[] { "screenshotx.exe", "LICENSE" })
        {
            byte[] zip = new Handmade().Add(Program, program).Add("LICENSE", other).Add(second, other).Build();
            Assert.Null(Extract(zip, out var problem));
            Assert.Equal(UpdateProblem.NotAPackage, problem);
        }
        // A file where another file needs a folder, and one where an entry makes a folder.
        Refused(new Handmade().Add(Program, program).Add("zh-CN", other).Add("zh-CN/a.mui", other).Build(), UpdateProblem.NotAPackage);
        Refused(new Handmade().Add(Program, program).Add("zh-CN/x/a.mui", other).Add("ZH-cn", other).Build(), UpdateProblem.NotAPackage);
        Refused(new Handmade().Add("screenshotx.EXE/", []).Add(Program, program).Build(), UpdateProblem.NotAPackage);
    }

    [Theory]
    [InlineData("screenshotx.exe")]
    [InlineData("ScreenShotX.EXE")]
    [InlineData("app/ScreenShotX.exe")]
    [InlineData("ScreenShotX.exe.txt")]
    public void OnlyTheEntryWithExactlyThatNameIsTheProgram(string name) =>
        Refused(new Handmade().Add(name, ProgramBytes(1)).Build(), UpdateProblem.NoProgram);

    [Fact]
    public void APackageWithoutTheProgramAtItsTopOrWithADamagedFileIsRefused()
    {
        byte[] program = ProgramBytes(1), other = Bytes(100, 2, true);
        Assert.Null(Extract(new Handmade().Add("bin/ScreenShotX.exe", program).Add("LICENSE", other).Build(), out var problem));
        Assert.Equal(UpdateProblem.NoProgram, problem);
        Assert.Null(Extract(new Handmade().Add(Program, Encoding.ASCII.GetBytes(new string('x', 5000))).Build(), out problem));
        Assert.Equal(UpdateProblem.WrongProgram, problem);
        Assert.Null(Extract(new Handmade().Add(Program, program).Add("a.dll", other, crc: 1).Build(), out problem));
        Assert.Equal(UpdateProblem.Damaged, problem);
        Assert.Null(Extract([1, 2, 3], out problem));
        Assert.Equal(UpdateProblem.NotAPackage, problem);
    }

    [Fact]
    public void TheChecksumIsTheOneZipUses()
    {
        Assert.Equal(0u, Crc32.Compute([]));
        Assert.Equal(0xCBF43926u, Crc32.Compute("123456789"u8));
        Assert.Equal(0x414FA339u, Crc32.Compute("The quick brown fox jumps over the lazy dog"u8));
    }
}
