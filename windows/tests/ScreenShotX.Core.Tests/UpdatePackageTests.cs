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
        Assert.True(VersionNumber.IsFileVersion("0.1.0", 0x0000_0001, 0x0000_0000));
        Assert.True(VersionNumber.IsFileVersion("1.2.3.4", 0x0001_0002, 0x0003_0004));
        Assert.True(VersionNumber.IsFileVersion("1.2", 0x0001_0002, 0));
        Assert.False(VersionNumber.IsFileVersion("1.2.3", 0x0001_0002, 0x0003_0004));
        Assert.False(VersionNumber.IsFileVersion("0.1.0", 0x0000_0002, 0));
        Assert.False(VersionNumber.IsFileVersion("0.1.0", 0x0000_0001, 1));
        Assert.False(VersionNumber.IsFileVersion("v0.1.0", 0x0000_0001, 0));
        Assert.False(VersionNumber.IsFileVersion("0.1.0-beta", 0x0000_0001, 0));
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

public class ZipReaderTests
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

    [Theory]
    [InlineData(CompressionLevel.NoCompression)]
    [InlineData(CompressionLevel.Fastest)]
    [InlineData(CompressionLevel.Optimal)]
    [InlineData(CompressionLevel.SmallestSize)]
    public void TheProgramIsTakenOutOfAnOrdinaryArchive(CompressionLevel level)
    {
        foreach (bool compressible in new[] { true, false })
        {
            byte[] program = Bytes(300_000, seed: 7, compressible), license = Encoding.UTF8.GetBytes("MIT License\n");
            byte[] zip = RealZip(level, ("LICENSE", license), (Program, program));
            byte[]? found = ZipReader.Extract(zip, Program, 1 << 20, out var problem);
            Assert.Equal(UpdateProblem.None, problem);
            Assert.Equal(program, found);
            Assert.Equal(license, ZipReader.Extract(zip, "LICENSE", 1 << 20, out _));
            Assert.Equal(program, UpdatePackage.ExtractProgram(zip, out problem));
        }
    }

    [Fact]
    public void OnlyTheEntryWithExactlyThatNameCounts()
    {
        byte[] program = Bytes(5000, 1, true), other = Bytes(4000, 2, true);
        foreach (string name in new[] { "screenshotx.exe", "ScreenShotX.EXE", "app/ScreenShotX.exe", "./ScreenShotX.exe", "..\\ScreenShotX.exe", "ScreenShotX.exe ", "ScreenShotX.exe.txt", "/ScreenShotX.exe" })
        {
            Assert.Null(ZipReader.Extract(RealZip(CompressionLevel.Optimal, (name, other)), Program, 1 << 20, out var problem));
            Assert.Equal(UpdateProblem.NoProgram, problem);
        }
        // Entries with names that would step out of a folder are simply never read.
        byte[] zip = RealZip(CompressionLevel.Optimal, ("../../evil.exe", other), ("C:\\Windows\\evil.exe", other), (Program, program), ("ScreenShotX.exe/x", other));
        Assert.Equal(program, ZipReader.Extract(zip, Program, 1 << 20, out _));
    }

    [Fact]
    public void TwoEntriesOfTheNameOrNoneAreRefused()
    {
        byte[] program = Bytes(5000, 1, true);
        Assert.Null(ZipReader.Extract(new Handmade().Add(Program, program).Add(Program, Bytes(5000, 2, true)).Build(), Program, 1 << 20, out var problem));
        Assert.Equal(UpdateProblem.NoProgram, problem);
        Assert.Null(ZipReader.Extract(new Handmade().Add("LICENSE", program).Build(), Program, 1 << 20, out problem));
        Assert.Equal(UpdateProblem.NoProgram, problem);
        Assert.Null(ZipReader.Extract(new Handmade().Add(Program, []).Build(), Program, 1 << 20, out problem));
        Assert.Equal(UpdateProblem.NoProgram, problem);
        // An archive without entries is still an archive.
        Assert.Null(ZipReader.Extract(new Handmade().Build(), Program, 1 << 20, out problem));
        Assert.Equal(UpdateProblem.NoProgram, problem);
    }

    [Fact]
    public void AHandmadeArchiveIsReadStoredAndDeflated()
    {
        byte[] program = Bytes(70_000, 3, true);
        Assert.Equal(program, ZipReader.Extract(new Handmade().Add("LICENSE", [1, 2, 3]).Add(Program, program).Build(), Program, 1 << 20, out _));
        Assert.Equal(program, ZipReader.Extract(new Handmade().Add(Program, program, method: 8).Add("LICENSE", [1, 2, 3]).Build(), Program, 1 << 20, out _));
        var commented = new Handmade { Comment = "made by hand" }.Add(Program, program, method: 8);
        Assert.Equal(program, ZipReader.Extract(commented.Build(), Program, 1 << 20, out _));
    }

    [Fact]
    public void AnEntryLargerThanTheLimitIsNotUnpacked()
    {
        byte[] program = Bytes(70_000, 3, true);
        Assert.Null(ZipReader.Extract(new Handmade().Add(Program, program, method: 8).Build(), Program, 69_999, out var problem));
        Assert.Equal(UpdateProblem.TooLarge, problem);
        // A small entry that claims to be huge: refused by the claim, nothing is allocated.
        Assert.Null(ZipReader.Extract(new Handmade().Add(Program, program, method: 8, size: 0xF0000000).Build(), Program, UpdatePackage.MaxProgramBytes, out problem));
        Assert.Equal(UpdateProblem.TooLarge, problem);
    }

    [Fact]
    public void WrongSizesChecksumsAndMethodsAreRefused()
    {
        byte[] program = Bytes(20_000, 4, true);
        void Refused(Handmade zip, UpdateProblem expected)
        {
            Assert.Null(ZipReader.Extract(zip.Build(), Program, 1 << 20, out var problem));
            Assert.Equal(expected, problem);
        }
        Refused(new Handmade().Add(Program, program, crc: 12345), UpdateProblem.Damaged);
        Refused(new Handmade().Add(Program, program, method: 8, crc: 12345), UpdateProblem.Damaged);
        // The data unpacks to more, or to less, than the entry says.
        Refused(new Handmade().Add(Program, program, method: 8, size: 19_999), UpdateProblem.Damaged);
        Refused(new Handmade().Add(Program, program, method: 8, size: 20_001), UpdateProblem.Damaged);
        Refused(new Handmade().Add(Program, program, method: 0, size: 19_999), UpdateProblem.Damaged);
        // The packed data is said to be shorter than it is: the stream does not end where it should.
        Refused(new Handmade().Add(Program, program, method: 8, packed: 100), UpdateProblem.Damaged);
        // Reaching past the directory, encrypted, an unknown method, Zip64 markers.
        Refused(new Handmade().Add(Program, program, packed: 0x7FFFFFFF), UpdateProblem.NotAPackage);
        Refused(new Handmade().Add(Program, program, flags: 1), UpdateProblem.NotAPackage);
        Refused(new Handmade().Add(Program, program, method: 12), UpdateProblem.NotAPackage);
        Refused(new Handmade().Add(Program, program, method: 9), UpdateProblem.NotAPackage);
        Refused(new Handmade().Add(Program, program, size: 0xFFFFFFFF), UpdateProblem.NotAPackage);
        Refused(new Handmade().Add(Program, program, packed: 0xFFFFFFFF), UpdateProblem.NotAPackage);
        // The directory names the program but the entry's own header names another file.
        Refused(new Handmade().Add(Program, program, localName: "ScreenShotY.exe"), UpdateProblem.NotAPackage);
        // More or fewer entries than the end record says.
        Refused(new Handmade { Count = 2 }.Add(Program, program), UpdateProblem.NotAPackage);
        Refused(new Handmade { Count = 0 }.Add(Program, program), UpdateProblem.NotAPackage);
        Refused(new Handmade { Count = 0xFFFF }.Add(Program, program), UpdateProblem.NotAPackage);
    }

    [Fact]
    public void WhatIsNotAnArchiveIsRefused()
    {
        byte[] program = Bytes(20_000, 4, true);
        byte[] zip = new Handmade().Add(Program, program, method: 8).Build();
        // Nothing, noise, a web page, a bare program, and an archive with a byte too many, one missing, or data in front.
        foreach (byte[] data in new[] { [], new byte[21], new byte[5000], Encoding.ASCII.GetBytes("<html>Not found</html>"), program, [.. zip, 0], [.. zip.AsSpan(0, zip.Length - 1)], [.. new byte[10], .. zip] })
        {
            Assert.Null(ZipReader.Extract(data, Program, 1 << 20, out var problem));
            Assert.Equal(UpdateProblem.NotAPackage, problem);
        }
        // An archive in the comment of another one: its end record is the last in the file, and its
        // directory is not where that record says. Refused rather than guessed at.
        byte[] inner = new Handmade().Add(Program, Bytes(900, 9, true)).Build();
        var outer = new Handmade { Comment = Encoding.Latin1.GetString(inner) }.Add(Program, program);
        Assert.Null(ZipReader.Extract(outer.Build(), Program, 1 << 20, out var nested));
        Assert.Equal(UpdateProblem.NotAPackage, nested);
    }

    [Fact]
    public void AProgramMustLookLikeOne()
    {
        byte[] text = Encoding.ASCII.GetBytes(new string('x', 2000));
        Assert.Null(UpdatePackage.ExtractProgram(new Handmade().Add(Program, text).Build(), out var problem));
        Assert.Equal(UpdateProblem.WrongProgram, problem);
        Assert.Null(UpdatePackage.ExtractProgram(new Handmade().Add(Program, "MZ"u8.ToArray()).Build(), out problem));
        Assert.Equal(UpdateProblem.WrongProgram, problem);
    }

    [Fact]
    public void DamageAnywhereNeverGetsThroughUnnoticed()
    {
        byte[] program = Bytes(3000, 5, true);
        foreach (byte[] zip in new[] { new Handmade().Add("LICENSE", [1, 2, 3]).Add(Program, program, method: 8).Build(), RealZip(CompressionLevel.Optimal, (Program, program)) })
        {
            // Every single byte changed, and every truncation: the result is the program as it was, or nothing. Never an exception.
            for (int i = 0; i < zip.Length; i++)
            {
                foreach (byte mask in new byte[] { 0x01, 0x80, 0xFF })
                {
                    byte[] damaged = (byte[])zip.Clone();
                    damaged[i] ^= mask;
                    byte[]? result = ZipReader.Extract(damaged, Program, 1 << 16, out var problem);
                    if (result is not null) Assert.Equal(program, result);
                    else Assert.NotEqual(UpdateProblem.None, problem);
                }
            }
            for (int length = 0; length < zip.Length; length++)
                Assert.Null(ZipReader.Extract(zip.AsSpan(0, length), Program, 1 << 16, out _));
        }
    }

    private static byte[] ProgramBytes(int seed) => Bytes(5000, seed, true);

    [Fact]
    public void EveryFileOfAPackageIsTakenWithItsFolders()
    {
        byte[] program = ProgramBytes(1), library = Bytes(3000, 2, false), text = Bytes(800, 3, true);
        byte[] zip = RealZip(CompressionLevel.Optimal, (Program, program), ("Microsoft.UI.Xaml.dll", library),
            ("zh-CN/Microsoft.ui.xaml.dll.mui", text), ("Microsoft.UI.Xaml/Assets/map.html", text), ("LICENSE", text));
        var files = UpdatePackage.ExtractFiles(zip, out var problem);
        Assert.Equal(UpdateProblem.None, problem);
        Assert.NotNull(files);
        Assert.Equal(["ScreenShotX.exe", "Microsoft.UI.Xaml.dll", "zh-CN/Microsoft.ui.xaml.dll.mui", "Microsoft.UI.Xaml/Assets/map.html", "LICENSE"], files.Select(f => f.Path));
        Assert.Equal(program, files[0].Data);
        Assert.Equal(library, files[1].Data);
        Assert.Equal(text, files[2].Data);

        // Folder entries, as some tools write them, are no files of their own.
        var withFolders = new Handmade().Add("zh-CN/", []).Add(Program, program).Add("zh-CN/a.mui", text).Build();
        Assert.Equal(["ScreenShotX.exe", "zh-CN/a.mui"], UpdatePackage.ExtractFiles(withFolders, out _)!.Select(f => f.Path));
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
        Assert.Null(UpdatePackage.ExtractFiles(zip, out var problem));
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
            Assert.Null(UpdatePackage.ExtractFiles(zip, out var problem));
            Assert.Equal(UpdateProblem.NotAPackage, problem);
        }
        // A file where another file needs a folder.
        byte[] clash = new Handmade().Add(Program, program).Add("zh-CN", other).Add("zh-CN/a.mui", other).Build();
        Assert.Null(UpdatePackage.ExtractFiles(clash, out var clashed));
        Assert.Equal(UpdateProblem.NotAPackage, clashed);
    }

    [Fact]
    public void APackageWithoutTheProgramAtItsTopOrWithADamagedFileIsRefused()
    {
        byte[] program = ProgramBytes(1), other = Bytes(100, 2, true);
        Assert.Null(UpdatePackage.ExtractFiles(new Handmade().Add("bin/ScreenShotX.exe", program).Add("LICENSE", other).Build(), out var problem));
        Assert.Equal(UpdateProblem.NoProgram, problem);
        Assert.Null(UpdatePackage.ExtractFiles(new Handmade().Add(Program, Encoding.ASCII.GetBytes(new string('x', 5000))).Build(), out problem));
        Assert.Equal(UpdateProblem.WrongProgram, problem);
        Assert.Null(UpdatePackage.ExtractFiles(new Handmade().Add(Program, program).Add("a.dll", other, crc: 1).Build(), out problem));
        Assert.Equal(UpdateProblem.Damaged, problem);
        Assert.Null(UpdatePackage.ExtractFiles([1, 2, 3], out problem));
        Assert.Equal(UpdateProblem.NotAPackage, problem);
    }
}

public class InflaterTests
{
    private static byte[] Deflate(byte[] data, CompressionLevel level)
    {
        using var packed = new MemoryStream();
        using (var deflate = new DeflateStream(packed, level, leaveOpen: true)) deflate.Write(data);
        return packed.ToArray();
    }

    private static readonly byte[][] All = MakeSamples();

    private static byte[][] MakeSamples()
    {
        var random = new Random(11);
        byte[] noise = new byte[40_000];
        random.NextBytes(noise);
        byte[] text = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 4000).Select(i => $"line {i % 37} of the text, 第 {i} 行\n")));
        byte[] zeros = new byte[100_000];
        byte[] mixed = [.. text.AsSpan(0, 20_000), .. noise.AsSpan(0, 5000), .. zeros.AsSpan(0, 70_000), .. text];
        byte[] few = [.. Enumerable.Range(0, 30_000).Select(i => (byte)(random.Next(3) == 0 ? 'a' : 'b'))];
        byte[] far = new byte[70_000];
        random.NextBytes(far.AsSpan(0, 33_000));
        far.AsSpan(0, 33_000).CopyTo(far.AsSpan(32_768)); // copies from the far end of the window
        return [[], [65], [65, 65, 65, 65, 65, 65, 65, 65, 65, 65], noise, text, zeros, mixed, few, far];
    }

    public static IEnumerable<object[]> Samples() =>
        from sample in Enumerable.Range(0, All.Length)
        from level in new[] { CompressionLevel.NoCompression, CompressionLevel.Fastest, CompressionLevel.Optimal, CompressionLevel.SmallestSize }
        select new object[] { sample, level };

    [Theory]
    [MemberData(nameof(Samples))]
    public void UnpacksWhatAnOrdinaryCompressorWrote(int sample, CompressionLevel level)
    {
        byte[] data = All[sample];
        byte[] packed = Deflate(data, level);
        byte[] output = new byte[data.Length];
        Assert.True(Inflater.Inflate(packed, output));
        Assert.Equal(data, output);

        // The buffer must be exactly as large as the data.
        Assert.False(Inflater.Inflate(packed, new byte[data.Length + 1]));
        if (data.Length > 0) Assert.False(Inflater.Inflate(packed, new byte[data.Length - 1]));
        // Nothing may follow the end of the data, and nothing may be missing.
        Assert.False(Inflater.Inflate([.. packed, 0], output));
        Assert.False(Inflater.Inflate(packed.AsSpan(0, packed.Length - 1), new byte[data.Length]));
    }

    [Fact]
    public void ABlockWithTheFixedCodeIsUnpacked()
    {
        // A short text is written with the fixed code (block type 1); so is an empty block.
        byte[] packed = Deflate("abcabcabc"u8.ToArray(), CompressionLevel.Optimal);
        Assert.Equal(1, packed[0] >> 1 & 3);
        byte[] output = new byte[9];
        Assert.True(Inflater.Inflate(packed, output));
        Assert.Equal("abcabcabc", Encoding.ASCII.GetString(output));
        Assert.True(Inflater.Inflate([0x03, 0x00], []));
    }

    [Fact]
    public void WhatIsNotDeflateDataIsRefused()
    {
        byte[] output = new byte[100];
        Assert.False(Inflater.Inflate([], output));
        // Block type 3 does not exist.
        Assert.False(Inflater.Inflate([0x07], output));
        // A stored block whose length and its complement disagree, and one longer than the data.
        Assert.False(Inflater.Inflate([0x01, 0x05, 0x00, 0x00, 0x00, 1, 2, 3, 4, 5], new byte[5]));
        Assert.False(Inflater.Inflate([0x01, 0x05, 0x00, 0xFA, 0xFF, 1, 2, 3], new byte[5]));
        Assert.True(Inflater.Inflate([0x01, 0x05, 0x00, 0xFA, 0xFF, 1, 2, 3, 4, 5], new byte[5]));
        // A copy from before the start of the output: fixed code, length 3, distance 1, as the first symbol.
        Assert.False(Inflater.Inflate([0x03, 0x02, 0x00], new byte[3]));
        // A dynamic block that says it has more codes than there can be.
        Assert.False(Inflater.Inflate([0xFD, 0xFF, 0xFF, 0xFF, 0xFF], output));
    }

    [Fact]
    public void RandomAndDamagedDataNeverReadsOrWritesOutsideTheBuffers()
    {
        var random = new Random(23);
        byte[] text = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(0, 300).Select(i => $"row {i % 13}: {i * 7919 % 1000}\n")));
        byte[] packed = Deflate(text, CompressionLevel.Optimal);
        byte[] output = new byte[text.Length + 64];
        var room = output.AsSpan(32, text.Length);

        for (int round = 0; round < 60_000; round++)
        {
            byte[] data;
            if (round % 3 == 0)
            {
                data = new byte[random.Next(1, 200)];
                random.NextBytes(data);
                // Steer the first block towards each compressed kind in turn.
                data[0] = (byte)((data[0] & 0xF8) | (round / 3 % 2 == 0 ? 0x05 : 0x03));
            }
            else
            {
                data = (byte[])packed.Clone();
                for (int n = random.Next(1, 4); n > 0; n--) data[random.Next(data.Length)] ^= (byte)(1 << random.Next(8));
                if (round % 5 == 0) data = data[..random.Next(data.Length)];
            }
            output.AsSpan().Fill(0xEE);
            Inflater.Inflate(data, room);
            // The guard bytes around the buffer are untouched whatever the data was.
            Assert.True(output.AsSpan(0, 32).IndexOfAnyExcept((byte)0xEE) < 0 && output.AsSpan(32 + text.Length).IndexOfAnyExcept((byte)0xEE) < 0);
        }
    }

    [Fact]
    public void TheChecksumIsTheOneZipUses()
    {
        Assert.Equal(0u, Crc32.Compute([]));
        Assert.Equal(0xCBF43926u, Crc32.Compute("123456789"u8));
        Assert.Equal(0x414FA339u, Crc32.Compute("The quick brown fox jumps over the lazy dog"u8));
    }
}
