using System.Diagnostics;
using System.Text;

namespace ScreenShotX.Core.Tests;

public class QrReaderTests
{
    // ---- The test encoder, against published values ----

    [Fact]
    public void Encoder_GivesTheWorkedExampleOfTheStandard()
    {
        // ISO/IEC 18004, annex I: "01234567" as version 1-M.
        byte[] data = QrEncoder.Data([QrSegment.Numeric("01234567")], QrLevel.M, 1);
        Assert.Equal("10200C566180EC11EC11EC11EC11EC11", Convert.ToHexString(data));
        Assert.Equal("A524D4C1ED36C7872C55", Convert.ToHexString(QrEncoder.ErrorCorrection(data, 10)));
        Assert.Equal("10200C566180EC11EC11EC11EC11EC11A524D4C1ED36C7872C55",
            Convert.ToHexString(QrEncoder.Codewords([QrSegment.Numeric("01234567")], QrLevel.M, 1)));
    }

    [Fact]
    public void Encoder_PacksKanjiLikeTheExampleOfTheStandard()
    {
        // Section 7.4.6: 0x935F and 0xE4AA become 0110110011111 and 1101010101010.
        var bits = new QrBits();
        QrSegment.Kanji([0x93, 0x5F, 0xE4, 0xAA]).Write(bits, 1);
        Assert.Equal(4 + 8 + 13 + 13, bits.Length);
        Assert.Equal(Convert.ToInt64("10000000001001101100111111101010101010", 2) << 2, Convert.ToInt64(Convert.ToHexString(bits.ToBytes()), 16));
    }

    [Theory]
    [InlineData(QrLevel.L, "111011111000100 111001011110011 111110110101010 111100010011101 110011000101111 110001100011000 110110001000001 110100101110110")]
    [InlineData(QrLevel.M, "101010000010010 101000100100101 101111001111100 101101101001011 100010111111001 100000011001110 100111110010111 100101010100000")]
    [InlineData(QrLevel.Q, "011010101011111 011000001101000 011111100110001 011101000000110 010010010110100 010000110000011 010111011011010 010101111101101")]
    [InlineData(QrLevel.H, "001011010001001 001001110111110 001110011100111 001100111010000 000011101100010 000001001010101 000110100001100 000100000111011")]
    public void Encoder_FormatInformation_IsThePublishedOne(object level, string expected)
    {
        string[] byMask = expected.Split(' ');
        for (int mask = 0; mask < 8; mask++)
            Assert.Equal(byMask[mask], Convert.ToString(QrEncoder.FormatBits((QrLevel)level, mask), 2).PadLeft(15, '0'));
    }

    [Theory]
    [InlineData(7, 0b000111110010010100)]
    [InlineData(8, 0x085BC)]
    [InlineData(21, 0x15683)]
    [InlineData(32, 0x209D5)]
    [InlineData(40, 0x28C69)]
    public void Encoder_VersionInformation_IsThePublishedOne(int version, int expected) =>
        Assert.Equal(expected, QrEncoder.VersionBits(version));

    [Fact]
    public void Encoder_Tables_AgreeWithEachOtherAndWithTheRoomInTheSymbol()
    {
        Assert.Equal(40, QrEncoder.TotalCodewords.Length);
        for (int version = 1; version <= 40; version++)
        {
            // Everything but the finder patterns with separators and format information (3 corners),
            // the timing patterns, the alignment patterns and the version information.
            int size = version * 4 + 17, centres = QrEncoder.AlignmentCentres[version - 1].Length;
            int modules = size * size - 9 * 9 - 2 * 8 * 9 - 2 * (size - 17);
            // Those on the timing patterns share 5 modules with them.
            if (centres > 0) modules -= (centres * centres - 3) * 25 - (centres - 2) * 2 * 5;
            if (version >= 7) modules -= 2 * 18;
            Assert.Equal(QrEncoder.TotalCodewords[version - 1], modules / 8);

            for (int level = 0; level < 4; level++)
            {
                int checks = QrEncoder.TotalCodewords[version - 1] - QrEncoder.DataCodewords[level][version - 1];
                int blocks = QrEncoder.Blocks[level][version - 1];
                Assert.Equal(0, checks % blocks);
                Assert.InRange(checks / blocks, 7, 30);
            }
        }
    }

    [Theory]
    // Table 7: the most digits, letters and bytes that fit.
    [InlineData(1, QrLevel.L, 41, 25, 17)]
    [InlineData(1, QrLevel.H, 17, 10, 7)]
    [InlineData(10, QrLevel.M, 513, 311, 213)]
    [InlineData(27, QrLevel.Q, 1933, 1172, 805)]
    [InlineData(40, QrLevel.L, 7089, 4296, 2953)]
    [InlineData(40, QrLevel.M, 5596, 3391, 2331)]
    [InlineData(40, QrLevel.Q, 3993, 2420, 1663)]
    [InlineData(40, QrLevel.H, 3057, 1852, 1273)]
    public void Encoder_Capacity_IsThePublishedOne(int version, object level, int digits, int letters, int bytes)
    {
        QrSegment[][] fitting = [[QrSegment.Numeric(new string('7', digits))], [QrSegment.Alphanumeric(new string('A', letters))], [QrSegment.Bytes(new byte[bytes])]];
        QrSegment[][] tooLong = [[QrSegment.Numeric(new string('7', digits + 1))], [QrSegment.Alphanumeric(new string('A', letters + 1))], [QrSegment.Bytes(new byte[bytes + 1])]];
        foreach (var segments in fitting) QrEncoder.Data(segments, (QrLevel)level, version);
        foreach (var segments in tooLong) Assert.Throws<ArgumentException>(() => QrEncoder.Data(segments, (QrLevel)level, version));
    }

    // "HELLO WORLD" as version 1-Q with mask 3, as the python-qrcode library draws it.
    private static readonly string[] HelloWorld =
    [
        "111111100010001111111",
        "100000101101001000001",
        "101110101001001011101",
        "101110100001101011101",
        "101110100001101011101",
        "100000100101001000001",
        "111111101010101111111",
        "000000000100000000000",
        "011101100000000000110",
        "100001011110110011111",
        "101110110101101000100",
        "011100010100010010110",
        "101100100101100000100",
        "000000001001010100110",
        "111111100010111101011",
        "100000101100011100110",
        "101110100001101100011",
        "101110101010010011010",
        "101110101111010011000",
        "100000101111101101000",
        "111111100001100100110",
    ];

    [Fact]
    public void Encoder_DrawsTheSameSymbolAsAnotherEncoder() =>
        Assert.Equal(HelloWorld, QrEncoder.Encode("HELLO WORLD", QrLevel.Q, 1, 3).Rows());

    [Fact]
    public void Read_ASymbolOfAnotherEncoder()
    {
        var symbol = new QrSymbol(1, 21, [.. string.Concat(HelloWorld).Select(c => c == '1')]);
        AssertReads("HELLO WORLD", QrPicture.Of(symbol, 5));
    }

    // ---- Helpers ----

    private static IReadOnlyList<QrCode> Read(QrPicture picture, Func<int, byte[], string?>? decode = null) =>
        QrReader.Read(picture.Pixels, picture.Width, picture.Height, decode);

    private static QrCode AssertReads(string expected, QrPicture picture)
    {
        var code = Assert.Single(Read(picture));
        Assert.Equal(expected, code.Text);
        return code;
    }

    private static string? ReadOne(QrSegment[] segments, Func<int, byte[], string?>? decode = null, int version = 0) =>
        Read(QrPicture.Of(QrEncoder.Encode(segments, QrLevel.M, version), 3), decode).SingleOrDefault()?.Text;

    private const string UrlCharacters = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._~:/?#";

    /// <summary>A symbol with random text that fills at least half of it.</summary>
    private static QrSymbol RandomSymbol(Random random, int version, QrLevel level, out string text)
    {
        int room = QrEncoder.DataCodewords[(int)level][version - 1] - 3;
        var characters = new char[random.Next(room / 2, room + 1)];
        for (int i = 0; i < characters.Length; i++) characters[i] = UrlCharacters[random.Next(UrlCharacters.Length)];
        text = new string(characters);
        return QrEncoder.Encode([QrSegment.Utf8(text)], level, version, random.Next(8));
    }

    private static QrSymbol RandomSymbol(Random random, int largestVersion, out string text) =>
        RandomSymbol(random, random.Next(1, largestVersion + 1), (QrLevel)random.Next(4), out text);

    // ---- Versions, levels, masks ----

    [Theory]
    [InlineData(QrLevel.L)]
    [InlineData(QrLevel.M)]
    [InlineData(QrLevel.Q)]
    [InlineData(QrLevel.H)]
    public void Read_EveryVersion(object level)
    {
        for (int version = 1; version <= 40; version++)
        {
            var symbol = RandomSymbol(new Random(version), version, (QrLevel)level, out string text);
            int scale = 2 + version % 2;
            var code = AssertReads(text, QrPicture.Of(symbol, scale));
            Assert.Equal(new RectI(4 * scale, 4 * scale, symbol.Size * scale, symbol.Size * scale), code.Bounds);
        }
    }

    [Fact]
    public void Read_EveryMask()
    {
        for (int mask = 0; mask < 8; mask++)
            foreach (int version in new[] { 1, 6, 9 })
                AssertReads("mask " + mask, QrPicture.Of(QrEncoder.Encode("mask " + mask, QrLevel.Q, version, mask), 3));
    }

    // ---- Segments ----

    [Theory]
    [InlineData("0")]
    [InlineData("01")]
    [InlineData("007")]
    [InlineData("01234567")]
    [InlineData("A")]
    [InlineData("AC-42")]
    [InlineData("HTTPS://EXAMPLE.COM/A%20B+C")]
    [InlineData("https://example.com/path?q=1&r=%E4%B8%AD#top")]
    [InlineData("截图与贴图：中文内容")]
    [InlineData("Ünïcödé, 日本語, 한국어, 😀👍")]
    [InlineData("WIFI:T:WPA;S:guest network;P:made up;;")]
    [InlineData("line one\r\nline two\tend")]
    public void Read_TextOfEveryKind(string text) => AssertReads(text, QrPicture.Of(QrEncoder.Encode(text), 3));

    [Theory]
    [InlineData(2)]
    [InlineData(10)]
    [InlineData(27)]
    public void Read_MixedSegments_WithTheCountWidthsOfTheVersion(int version) =>
        Assert.Equal("12345AB:Cd ü6", ReadOne(
            [QrSegment.Numeric("12345"), QrSegment.Alphanumeric("AB:"), QrSegment.Utf8("Cd ü"), QrSegment.Numeric("6")], version: version));

    [Fact]
    public void Read_AnyText_RoundTrips()
    {
        Property.ForAll(
            "QR text round trip",
            r => { string text = Gen.String(r, 120); return text.Length == 0 ? "x" : text; },
            text => AssertReads(text, QrPicture.Of(QrEncoder.Encode(text, (QrLevel)(text.Length % 4), 0, text.Length % 8), 2)),
            shrink: text => Shrink.String(text).Where(s => s.Length > 0 && !char.IsLowSurrogate(s[0]) && !char.IsHighSurrogate(s[^1])),
            trials: 100);
    }

    [Fact]
    public void Read_Bytes_AreUtf8WhenTheyCanBe_AndLatin1Otherwise()
    {
        byte[] latin = [0x63, 0x61, 0x66, 0xE9], utf8 = Encoding.UTF8.GetBytes("é");
        Assert.Equal("café", ReadOne([QrSegment.Bytes(latin)]));
        Assert.Equal("é", ReadOne([QrSegment.Bytes(utf8)]));
        // An overlong form is not UTF-8.
        Assert.Equal("\u00C0\u00AF", ReadOne([QrSegment.Bytes([0xC0, 0xAF])]));
    }

    [Fact]
    public void Read_HonoursTheEncodingThatTheSymbolNames()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("é");
        Assert.Equal("Ã©", ReadOne([QrSegment.Eci(3), QrSegment.Bytes(bytes)]));
        Assert.Equal("é", ReadOne([QrSegment.Eci(26), QrSegment.Bytes(bytes)]));
        // It lasts until the next one, whose number may take two or three bytes.
        Assert.Equal("Ã©é", ReadOne([QrSegment.Eci(3), QrSegment.Bytes(bytes), QrSegment.Eci(899), QrSegment.Bytes(bytes)]));
        Assert.Equal("Ω", ReadOne([QrSegment.Eci(25), QrSegment.Bytes([0x03, 0xA9])]));
        Assert.Equal("Ω", ReadOne([QrSegment.Eci(33), QrSegment.Bytes([0xA9, 0x03])]));
        // Half a character is no text; what claims to be UTF-8 and is not is read as if nothing were said.
        Assert.Null(ReadOne([QrSegment.Eci(33), QrSegment.Bytes([0xA9, 0x03, 0x41])]));
        Assert.Equal("café", ReadOne([QrSegment.Eci(26), QrSegment.Bytes([0x63, 0x61, 0x66, 0xE9])]));

        // The system decodes the others, by code page.
        static string Name(int page, byte[] b) => $"{page}[{BitConverter.ToString(b)}]";
        foreach (var (eci, page) in new[] { (2, 437), (4, 28592), (9, 28597), (11, 28599), (17, 28605), (20, 932), (22, 1251), (28, 950), (29, 54936), (30, 949), (31, 936), (32, 54936) })
        {
            Assert.Equal($"{page}[C3-A9]", ReadOne([QrSegment.Eci(eci), QrSegment.Bytes(bytes)], Name));
            Assert.Null(ReadOne([QrSegment.Eci(eci), QrSegment.Bytes(bytes)]));
        }
        // One that nobody knows gives no text rather than a wrong one.
        Assert.Null(ReadOne([QrSegment.Eci(3), QrSegment.Bytes(bytes), QrSegment.Eci(999999), QrSegment.Bytes(bytes)], Name));
    }

    [Fact]
    public void Read_Bytes_OfOlderCodes_AreGuessedFromTheirShape()
    {
        static string? Name(int page, byte[] b) => $"{page}[{BitConverter.ToString(b)}]";
        // "中文" as GB 2312: pairs of high bytes, so what is usual on this system (code page 0).
        Assert.Equal("0[D6-D0-CE-C4]", ReadOne([QrSegment.Bytes([0xD6, 0xD0, 0xCE, 0xC4])], Name));
        // Accented letters stand alone; and what the system cannot read either stays Latin-1.
        Assert.Equal("café", ReadOne([QrSegment.Bytes([0x63, 0x61, 0x66, 0xE9])], Name));
        Assert.Equal("ÖÐ", ReadOne([QrSegment.Bytes([0xD6, 0xD0])], (_, _) => null));
    }

    [Theory]
    // On a system for Chinese, for Western languages and for Japanese.
    [InlineData(936, "Größe", 1252)]
    [InlineData(936, "créée", 1252)]
    [InlineData(936, "It’s 5 €", 1252)]
    [InlineData(936, "中文", 936)]
    [InlineData(936, "A 中 B", 936)]
    [InlineData(936, "國際貿易", 936)]
    [InlineData(936, "ありがとう", 932)]
    [InlineData(936, "カタカナ", 932)]
    [InlineData(1252, "Größe", 1252)]
    [InlineData(1252, "It’s – “so”…", 1252)]
    [InlineData(1252, "日本", 932)]
    [InlineData(1252, "カタカナ", 932)]
    [InlineData(932, "日本", 932)]
    [InlineData(932, "It’s", 1252)]
    public void Read_Bytes_OfOlderCodes_ComeOutRight(int system, string text, int written)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        string Strict(int page, byte[] b) => Encoding.GetEncoding(page == 0 ? system : page, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback).GetString(b);
        Assert.Equal(text, ReadOne([QrSegment.Bytes(Encoding.GetEncoding(written).GetBytes(text))], Strict));
    }

    [Fact]
    public void Read_LeavesOutWhatNoTextContains()
    {
        Assert.Equal("text", ReadOne([QrSegment.Bytes([0xEF, 0xBB, 0xBF, .. "text"u8])]));
        Assert.Equal("text", ReadOne([QrSegment.Bytes([.. "text"u8, 0, 0])]));
        Assert.Null(ReadOne([QrSegment.Bytes([0, 0, 0])]));
    }

    [Fact]
    public void Read_Kanji_GoesThroughTheDelegate()
    {
        // The first and last characters of both ranges, and the two of the standard's example.
        byte[] bytes = [0x81, 0x40, 0x9F, 0xFC, 0xE0, 0x40, 0xEB, 0xBF, 0x93, 0x5F, 0xE4, 0xAA];
        QrSegment[] segments = [QrSegment.Alphanumeric("A"), QrSegment.Kanji(bytes), QrSegment.Numeric("1")];
        Assert.Equal("A" + Convert.ToHexString(bytes) + "1", ReadOne(segments, (page, b) => page == 932 ? Convert.ToHexString(b) : null));

        Assert.Null(ReadOne(segments));
        Assert.Null(ReadOne(segments, (_, _) => null));
        Assert.Null(ReadOne(segments, (_, _) => throw new DecoderFallbackException()));
    }

    [Fact]
    public void Read_PassesOverMarkers()
    {
        Assert.Equal("part", ReadOne([QrSegment.StructuredAppend(1, 3, 0x5A), QrSegment.Utf8("part")]));
        Assert.Equal("0104912345123459", ReadOne([QrSegment.Fnc1First(), QrSegment.Numeric("0104912345123459")]));
        Assert.Equal("AB", ReadOne([QrSegment.Fnc1Second(37), QrSegment.Alphanumeric("AB")]));
        // In such a symbol % separates fields and %% is a percent sign; in any other it is itself.
        Assert.Equal("10A\u001D5%B", ReadOne([QrSegment.Fnc1First(), QrSegment.Alphanumeric("10A%5%%B")]));
        Assert.Equal("10A%5%%B", ReadOne([QrSegment.Alphanumeric("10A%5%%B")]));
    }

    [Fact]
    public void Read_DataThatBreaksTheRules_GivesNothing()
    {
        QrSegment good = QrSegment.Alphanumeric("GOOD");
        Assert.Equal("GOOD", ReadOne([good]));
        // Unknown modes.
        foreach (int mode in new[] { 6, 10, 11, 12, 13, 14, 15 }) Assert.Null(ReadOne([good, QrSegment.Raw(mode, 4)]));
        // Three digits that are 1000 or more, one that is 10 or more, two letters beyond the last pair, a letter beyond the last.
        Assert.Null(ReadOne([QrSegment.Raw(1, 4), QrSegment.Raw(3, 10), QrSegment.Raw(1000, 10)]));
        Assert.Null(ReadOne([QrSegment.Raw(1, 4), QrSegment.Raw(1, 10), QrSegment.Raw(10, 4)]));
        Assert.Null(ReadOne([QrSegment.Raw(2, 4), QrSegment.Raw(2, 9), QrSegment.Raw(2025, 11)]));
        Assert.Null(ReadOne([QrSegment.Raw(2, 4), QrSegment.Raw(1, 9), QrSegment.Raw(45, 6)]));
        // Counts that go on after the end of the data.
        foreach (int mode in new[] { 1, 2, 4, 8 }) Assert.Null(ReadOne([QrSegment.Raw(mode, 4), QrSegment.Raw(255, 10)], (_, _) => "x", version: 1));
        // No text at all.
        Assert.Null(ReadOne([]));
    }

    // ---- Sizes, positions, pictures ----

    private sealed record Placed(int Version, int Module, int Left, int Top, int Right, int Bottom)
    {
        public QrPicture Draw(QrSymbol symbol)
        {
            int margin = 4 * Module, side = symbol.Size * Module;
            return new QrPicture(Left + margin + side + margin + Right, Top + margin + side + margin + Bottom).Draw(symbol, Left + margin, Top + margin, Module);
        }
    }

    [Fact]
    public void Read_ACleanSymbol_AnywhereInAPictureOfAnySize()
    {
        Property.ForAll(
            "QR symbol anywhere on white",
            r => new Placed(r.Next(4) == 0 ? r.Next(2, 8) : 1, r.Next(2, 9), Gen.Int(r, 0, 450), Gen.Int(r, 0, 450), Gen.Int(r, 0, 450), Gen.Int(r, 0, 450)),
            placed =>
            {
                var symbol = QrEncoder.Encode("https://a.bc", QrLevel.L, placed.Version, placed.Module % 8);
                var code = AssertReads("https://a.bc", placed.Draw(symbol));
                Assert.Equal(new RectI(placed.Left + 4 * placed.Module, placed.Top + 4 * placed.Module, symbol.Size * placed.Module, symbol.Size * placed.Module), code.Bounds);
            },
            shrink: placed =>
                Shrink.Int(placed.Left).Select(v => placed with { Left = v })
                    .Concat(Shrink.Int(placed.Top).Select(v => placed with { Top = v }))
                    .Concat(Shrink.Int(placed.Right).Select(v => placed with { Right = v }))
                    .Concat(Shrink.Int(placed.Bottom).Select(v => placed with { Bottom = v })),
            trials: 400);
    }

    [Fact]
    public void Read_ASymbolInAPictureWithABlankCorner()
    {
        // With three blocks across at the coarsest level, a blank corner once passed for a blank picture.
        var picture = new QrPicture(640, 310).Draw(QrEncoder.Encode("https://a.bc", QrLevel.L, 1), 60, 170, 5);
        Assert.Equal(new RectI(60, 170, 105, 105), AssertReads("https://a.bc", picture).Bounds);
    }

    [Theory]
    [InlineData(12, 12)]
    [InlineData(1845, 12)]
    [InlineData(12, 1005)]
    [InlineData(1845, 1005)]
    [InlineData(930, 510)]
    public void Read_ASmallSymbolAloneOnAWhiteScreen(int left, int top)
    {
        var picture = new QrPicture(1920, 1080).Draw(QrEncoder.Encode("small", QrLevel.M, 1), left, top, 3);
        Assert.Equal(new RectI(left, top, 63, 63), AssertReads("small", picture).Bounds);
    }

    [Theory]
    [InlineData(2.0)]
    [InlineData(2.3)]
    [InlineData(2.75)]
    [InlineData(3.4)]
    [InlineData(5.1)]
    [InlineData(9.7)]
    public void Read_ScaledWithSmoothEdges(double scale)
    {
        for (int i = 0; i < 6; i++)
        {
            var symbol = RandomSymbol(new Random(i), scale < 4 ? 30 : 8, out string text);
            int side = (int)Math.Round((symbol.Size + 8) * scale);
            var bounds = AssertReads(text, QrPicture.Of(symbol, 4).Resize(side, side)).Bounds;
            double module = side / (symbol.Size + 8.0);
            Assert.InRange(bounds.Left, 4 * module - 2, 4 * module + 2);
            Assert.InRange(bounds.Bottom, (symbol.Size + 4) * module - 2, (symbol.Size + 4) * module + 2);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(30)]
    [InlineData(45)]
    [InlineData(67)]
    [InlineData(90)]
    [InlineData(133)]
    [InlineData(180)]
    [InlineData(271)]
    public void Read_Turned(double degrees)
    {
        foreach (int version in new[] { 1, 2, 7, 12 })
        {
            var symbol = RandomSymbol(new Random(version), version, QrLevel.M, out string text);
            int side = (int)((symbol.Size + 8) * 4 * 1.45);
            var bounds = AssertReads(text, new QrPicture(side, side).DrawTurned(symbol, 4, degrees)).Bounds;
            // The box around a turned square, in the middle of the picture.
            double angle = degrees * Math.PI / 180, box = symbol.Size * 4 * (Math.Abs(Math.Sin(angle)) + Math.Abs(Math.Cos(angle)));
            Assert.InRange(bounds.Width, box - 4, box + 4);
            Assert.InRange(bounds.Left + bounds.Right, side - 4, side + 4);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(10)]
    [InlineData(25)]
    public void Read_InPerspective(int version)
    {
        var symbol = RandomSymbol(new Random(version), version, QrLevel.M, out string text);
        double side = symbol.Size * 5, d = side * 0.06;
        int picture = (int)(side * 1.4) + 40;
        double at = (picture - side) / 2;
        (double, double)[] corners = [(at + d, at), (at + side - d, at + d / 2), (at + side + d, at + side - d), (at - d / 2, at + side + d)];
        AssertReads(text, new QrPicture(picture, picture, 180).DrawInto(symbol, corners));
    }

    [Fact]
    public void Read_LightOnDark_Mirrored_AndBoth()
    {
        foreach (int version in new[] { 1, 4, 8 })
        {
            var symbol = RandomSymbol(new Random(version), version, QrLevel.Q, out string text);
            AssertReads(text, QrPicture.Of(symbol, 3).Inverted());
            AssertReads(text, QrPicture.Of(symbol.Mirrored(), 3));
            AssertReads(text, QrPicture.Of(symbol.Mirrored(), 3).Inverted());
        }
    }

    [Theory]
    [InlineData(4)]
    [InlineData(2)]
    [InlineData(1)]
    [InlineData(0)]
    public void Read_WithANarrowQuietZone(int quiet)
    {
        foreach (int version in new[] { 1, 3, 9 })
        {
            var symbol = RandomSymbol(new Random(version), version, QrLevel.L, out string text);
            // Cut off there, and on a black page.
            AssertReads(text, QrPicture.Of(symbol, 4, quiet));
            int card = (symbol.Size + quiet * 2) * 4;
            var page = new QrPicture(card + 80, card + 80, 0).Fill(40, 40, card, card, 255);
            AssertReads(text, page.Draw(symbol, 40 + quiet * 4, 40 + quiet * 4, 4));
        }
    }

    [Fact]
    public void Read_WithALogoOverTheCentre()
    {
        foreach (int version in new[] { 2, 5, 10, 16 })
        {
            var symbol = RandomSymbol(new Random(version), version, QrLevel.H, out string text);
            var picture = QrPicture.Of(symbol, 4);
            int side = symbol.Size * 22 / 100 * 4, at = (picture.Width - side) / 2;
            AssertReads(text, picture.Fill(at, at, side, side, 255).Fill(at + 4, at + 4, side - 8, side - 8, 90));
        }
    }

    [Fact]
    public void Read_InUnevenLight_WithNoise()
    {
        var random = new Random(3);
        var symbol = RandomSymbol(random, 6, QrLevel.M, out string text);
        var picture = QrPicture.Of(symbol, 6);
        for (int y = 0; y < picture.Height; y++)
            for (int x = 0; x < picture.Width; x++)
                picture.Set(x, y, (int)((picture[x, y] * 0.8 + 30) * (1 - 0.75 * x / picture.Width)));
        AssertReads(text, picture.Noise(random, 8));
    }

    [Fact]
    public void Read_PaleSymbolBesideBlackText()
    {
        var symbol = RandomSymbol(new Random(4), 4, QrLevel.M, out string text);
        AssertReads(text, new QrPicture(700, 300).DrawText(new Random(4), 160, 0, 540, 300).Draw(symbol, 16, 60, 3, 200, 235));
    }

    [Fact]
    public void Read_SeveralSymbols_TopToBottomThenLeftToRight()
    {
        var picture = new QrPicture(900, 700).DrawText(new Random(1), 0, 0, 900, 700);
        var expected = new List<string>();
        for (int row = 0; row < 3; row++)
            for (int column = 0; column < 4; column++)
            {
                string text = $"row {row}, column {column}";
                var symbol = QrEncoder.Encode(text, QrLevel.M, 2, (row + column) % 8);
                // One of them light on dark, and of different sizes.
                int scale = 3 + column % 2, x = 40 + column * 210, y = 40 + row * 220;
                bool inverted = row == 1 && column == 2;
                picture.Fill(x - 4 * scale, y - 4 * scale, 33 * scale, 33 * scale, (byte)(inverted ? 0 : 255));
                picture.Draw(symbol, x, y, scale, (byte)(inverted ? 255 : 0), (byte)(inverted ? 0 : 255));
                expected.Add(text);
            }
        Assert.Equal(expected, Read(picture).Select(c => c.Text));
    }

    // ---- Damage ----

    private sealed record Damage(int Version, QrLevel Level, int Seed, int ErrorsPerBlock);

    // Table 9 keeps some check codewords of the three smallest symbols back against wrong corrections.
    private static int Correctable(int version, QrLevel level)
    {
        int checks = (QrEncoder.TotalCodewords[version - 1] - QrEncoder.DataCodewords[(int)level][version - 1]) / QrEncoder.Blocks[(int)level][version - 1];
        return (version, level) switch { (1, QrLevel.L) => 2, (1, QrLevel.M) => 4, (2, QrLevel.L) => 4, _ => checks / 2 };
    }

    private static (string Text, IReadOnlyList<QrCode> Codes) ReadDamaged(Damage damage)
    {
        var random = new Random(damage.Seed);
        int blocks = QrEncoder.Blocks[(int)damage.Level][damage.Version - 1];
        string text = "dmg " + damage.Seed % 10;
        byte[] codewords = QrEncoder.Codewords([QrSegment.Utf8(text)], damage.Level, damage.Version);
        // Interleaved, codeword n belongs to block n modulo the number of blocks (but for the odd ones of longer blocks).
        int rounds = QrEncoder.DataCodewords[(int)damage.Level][damage.Version - 1] / blocks;
        for (int block = 0; block < blocks; block++)
            foreach (int round in Enumerable.Range(0, rounds).OrderBy(_ => random.Next()).Take(damage.ErrorsPerBlock))
                codewords[round * blocks + block] ^= (byte)random.Next(1, 256);
        return (text, Read(QrPicture.Of(QrEncoder.FromCodewords(codewords, damage.Version, damage.Level, random.Next(8)), 2)));
    }

    [Fact]
    public void Read_Damage_IsCorrectedUpToTheLimit_AndNeverMisread()
    {
        Property.ForAll(
            "QR damage",
            r =>
            {
                int version = r.Next(1, 13);
                var level = (QrLevel)r.Next(4);
                int limit = Correctable(version, level), rounds = QrEncoder.DataCodewords[(int)level][version - 1] / QrEncoder.Blocks[(int)level][version - 1];
                return new Damage(version, level, r.Next(1000), Math.Min(rounds, r.Next(3) == 0 ? limit : r.Next(limit * 2 + 2)));
            },
            damage =>
            {
                var (text, codes) = ReadDamaged(damage);
                if (damage.ErrorsPerBlock <= Correctable(damage.Version, damage.Level)) Assert.Equal(text, Assert.Single(codes).Text);
                else Assert.Empty(codes);
            },
            shrink: damage => Shrink.Int(damage.ErrorsPerBlock).Select(v => damage with { ErrorsPerBlock = v }),
            trials: 200);
    }

    [Fact]
    public void Read_DamagedFormatInformation()
    {
        var symbol = QrEncoder.Encode("format", QrLevel.Q, 1, 5);
        // Three wrong bits in each copy can be corrected.
        var dark = (bool[])symbol.Dark.Clone();
        foreach (var (x, y) in new[] { (8, 0), (8, 3), (2, 8), (20, 8), (15, 8), (8, 18) }) dark[y * 21 + x] ^= true;
        AssertReads("format", QrPicture.Of(symbol with { Dark = dark }, 4));

        // One copy is enough when the other is gone.
        dark = (bool[])symbol.Dark.Clone();
        for (int i = 13; i < 21; i++) dark[8 * 21 + i] = dark[i * 21 + 8] = false;
        AssertReads("format", QrPicture.Of(symbol with { Dark = dark }, 4));

        // Without either there is no telling the level and the mask.
        for (int i = 0; i < 9; i++)
            if (i != 6) dark[8 * 21 + i] = dark[i * 21 + 8] = true;
        var codes = Read(QrPicture.Of(symbol with { Dark = dark }, 4));
        Assert.All(codes, code => Assert.Equal("format", code.Text));
    }

    // ---- Pictures without a symbol, and pictures that are none ----

    [Fact]
    public void Read_NothingInNoiseTextAndPatterns()
    {
        var random = new Random(7);
        for (int i = 0; i < 6; i++)
        {
            Assert.Empty(Read(new QrPicture(500, 400).DrawText(random, 0, 0, 500, 400, 9 + i * 4)));
            Assert.Empty(Read(new QrPicture(300, 300, 128).Noise(random, 127)));

            // Squares the size of modules, as in a symbol but without its fixed patterns.
            var cells = new QrPicture(400, 400);
            for (int y = 0; y < 400; y += i + 2)
                for (int x = 0; x < 400; x += i + 2) cells.Fill(x, y, i + 2, i + 2, (byte)(random.Next(2) * 255));
            Assert.Empty(Read(cells));

            // The three finder patterns, with noise where the data would be.
            var symbol = QrEncoder.Encode("x", QrLevel.L, i + 1);
            var dark = (bool[])symbol.Dark.Clone();
            for (int y = 9; y < symbol.Size - 8; y++)
                for (int x = 9; x < symbol.Size; x++) dark[y * symbol.Size + x] = random.Next(2) == 0;
            for (int y = symbol.Size - 8; y < symbol.Size; y++)
                for (int x = 9; x < symbol.Size; x++) dark[y * symbol.Size + x] = random.Next(2) == 0;
            Assert.Empty(Read(QrPicture.Of(symbol with { Dark = dark }, 4)));
        }
    }

    [Fact]
    public void Read_RandomPixelsOfAnySize_GivesNothingAndDoesNotThrow()
    {
        Property.ForAll(
            "QR random pictures",
            r => (Width: Gen.Int(r, 1, 90), Height: Gen.Int(r, 1, 90), Seed: r.Next()),
            size => Assert.Empty(QrReader.Read(Gen.Bgra(new Random(size.Seed), size.Width, size.Height, withAlpha: true), size.Width, size.Height)),
            shrink: size => Shrink.Int(size.Width).Where(v => v > 0).Select(v => size with { Width = v })
                .Concat(Shrink.Int(size.Height).Where(v => v > 0).Select(v => size with { Height = v })),
            trials: 200);
    }

    [Fact]
    public void Read_OddDimensions_GiveNothing()
    {
        var pixels = new byte[100 * 100 * 4];
        Assert.Empty(QrReader.Read([], 0, 0));
        Assert.Empty(QrReader.Read(pixels, 0, 100));
        Assert.Empty(QrReader.Read(pixels, 100, 0));
        Assert.Empty(QrReader.Read(pixels, -100, -100));
        Assert.Empty(QrReader.Read(pixels, 1, 10_000));
        Assert.Empty(QrReader.Read(pixels, 10_000, 1));
        Assert.Empty(QrReader.Read(pixels.AsSpan(0, pixels.Length - 1), 100, 100));
        // Products that do not fit 32 bits.
        Assert.Empty(QrReader.Read(pixels, 65536, 65536));
        Assert.Empty(QrReader.Read(pixels, int.MaxValue, int.MaxValue));
    }

    [Fact]
    public void Read_IgnoresAlpha_AndPixelsAfterThePicture()
    {
        var picture = QrPicture.Of(QrEncoder.Encode("alpha"), 3);
        for (int i = 3; i < picture.Pixels.Length; i += 4) picture.Pixels[i] = (byte)(i * 7);
        byte[] longer = [.. picture.Pixels, .. new byte[1001]];
        Assert.Equal("alpha", Assert.Single(QrReader.Read(longer, picture.Width, picture.Height)).Text);
    }

    [Fact]
    public void Read_TakesBoundedTime()
    {
        // Far above what it takes even in a debug build (Release: some 20 and 30 ms), so that only runaway work fails.
        var random = new Random(9);
        var cells = new QrPicture(1920, 1080);
        for (int y = 0; y < 1080; y += 3)
            for (int x = 0; x < 1920; x += 3) cells.Fill(x, y, 3, 3, (byte)(random.Next(2) * 255));
        foreach (var picture in new[] { new QrPicture(1920, 1080).DrawText(random, 0, 0, 1920, 1080), cells })
        {
            var clock = Stopwatch.StartNew();
            Read(picture);
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"{clock.Elapsed}");
        }
    }
}
