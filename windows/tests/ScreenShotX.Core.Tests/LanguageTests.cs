using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ScreenShotX.Core.Tests;

// The same cases as macos/Tests/ScreenShotXCoreTests/LanguageTests.swift (spec 05 §5.7).
public class LanguageTests
{
    [Fact]
    public void ExplicitSettingWins()
    {
        Assert.Equal(InterfaceLanguage.SimplifiedChinese, InterfaceLanguages.Resolve("zh-Hans", ["en-US"]));
        Assert.Equal(InterfaceLanguage.English, InterfaceLanguages.Resolve("en", ["zh-Hans-CN"]));
    }

    [Fact]
    public void SystemFollowsFirstSupportedPreference()
    {
        Assert.Equal(InterfaceLanguage.SimplifiedChinese, InterfaceLanguages.Resolve("system", ["zh-Hans-CN", "en"]));
        Assert.Equal(InterfaceLanguage.SimplifiedChinese, InterfaceLanguages.Resolve("system", ["ja-JP", "zh-CN"]));
        Assert.Equal(InterfaceLanguage.English, InterfaceLanguages.Resolve("system", ["fr", "en-GB", "zh-Hans"]));
        Assert.Equal(InterfaceLanguage.English, InterfaceLanguages.Resolve("system", ["de"]));
        Assert.Equal(InterfaceLanguage.English, InterfaceLanguages.Resolve("system", []));
    }

    [Theory]
    [InlineData("zh")]
    [InlineData("zh-Hans")]
    [InlineData("zh-CN")]
    [InlineData("zh-SG")]
    [InlineData("zh_CN")]
    [InlineData("zh-Hans-HK")]
    public void SimplifiedChineseVariants(string tag) => Assert.Equal(InterfaceLanguage.SimplifiedChinese, InterfaceLanguages.Matching(tag));

    [Theory]
    [InlineData("zh-Hant")]
    [InlineData("zh-TW")]
    [InlineData("zh-HK")]
    [InlineData("zh-MO")]
    [InlineData("zh-Hant-CN")]
    public void TraditionalChineseIsNotSimplified(string tag) => Assert.Null(InterfaceLanguages.Matching(tag));

    [Fact]
    public void TraditionalChineseFallsThrough() =>
        Assert.Equal(InterfaceLanguage.English, InterfaceLanguages.Resolve("system", ["zh-TW", "en"]));

    [Fact]
    public void UnknownValueBehavesAsSystemAndIsKept()
    {
        Assert.Equal(InterfaceLanguage.SimplifiedChinese, InterfaceLanguages.Resolve("ko", ["zh-CN"]));
        var settings = Settings.FromJson("""{"version":1,"language":"ko"}""");
        Assert.Equal("ko", settings.Language);
        Assert.Equal("ko", JsonNode.Parse(settings.ToJson())!["language"]!.GetValue<string>());
    }

    [Fact]
    public void DefaultAndWrongType()
    {
        Assert.Equal("system", new Settings().Language);
        Assert.Equal("system", Settings.FromJson("""{"language":3}""").Language);
        Assert.Null(JsonNode.Parse(new Settings().ToJson())!["language"]);
    }

    /// <summary>
    /// Every text of the app's Strings*.cs files: both wordings present, the same placeholders,
    /// and no Chinese in the English one. Read from the source, so no text can be missed.
    /// </summary>
    [Fact]
    public void EveryTextHasBothWordings()
    {
        string folder = AppSourceFolder();
        var pair = new Regex(@"Lang\.T\(\s*""((?:[^""\\]|\\.)*)""\s*,\s*""((?:[^""\\]|\\.)*)""\s*\)");
        int count = 0;
        foreach (string file in Directory.GetFiles(folder, "Strings*.cs"))
        {
            string source = File.ReadAllText(file);
            Assert.DoesNotContain("const string", source.Replace("public const string AppName", ""));
            foreach (Match m in pair.Matches(source))
            {
                string english = m.Groups[1].Value, chinese = m.Groups[2].Value;
                count++;
                Assert.True(english.Length > 0 && chinese.Length > 0, m.Value);
                Assert.Equal(Placeholders(english), Placeholders(chinese));
                Assert.DoesNotMatch(@"[　-〿一-鿿＀-￯]", english);
            }
        }
        Assert.True(count > 300, $"only {count} texts found");
    }

    /// <summary>
    /// Historical Bug #29: no hardcoded CJK UI strings outside Strings*.cs (excluding SelfTest*.cs and comments),
    /// and every Lang.T(en, zh) format string must format cleanly without FormatException.
    /// </summary>
    [Fact]
    public void NoHardcodedCjkInNonStringAppCode_AndAllFormatStringsWork()
    {
        string folder = AppSourceFolder();
        var cjk = new Regex(@"[\u3000-\u303F\u4E00-\u9FFF\uFF00-\uFFEF]");
        var stringLiteral = new Regex(@"@""(?:""""|[^""])*""|""(?:\\.|[^""\\])*""");
        var offenders = new List<string>();

        foreach (string file in Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories))
        {
            string name = Path.GetFileName(file);
            if (name.StartsWith("Strings", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("SelfTest", StringComparison.OrdinalIgnoreCase)) continue;
            string source = File.ReadAllText(file);
            // Strip /* ... */ and // ... comments before scanning string literals.
            source = Regex.Replace(source, @"/\*[\s\S]*?\*/", "");
            int lineNo = 0;
            foreach (string rawLine in source.Split('\n'))
            {
                lineNo++;
                string line = Regex.Replace(rawLine, @"//.*$", "");
                foreach (Match m in stringLiteral.Matches(line))
                {
                    if (cjk.IsMatch(m.Value))
                        offenders.Add($"{Path.GetRelativePath(folder, file)}:{lineNo}: {m.Value}");
                }
            }
        }
        Assert.Empty(offenders);

        // Verify every Lang.T format string formats cleanly with dummy arguments.
        var pair = new Regex(@"Lang\.T\(\s*""((?:[^""\\]|\\.)*)""\s*,\s*""((?:[^""\\]|\\.)*)""\s*\)");
        var placeholderIndex = new Regex(@"\{(\d+)(?::[^}]*)?\}");
        foreach (string file in Directory.GetFiles(folder, "Strings*.cs"))
        {
            foreach (Match m in pair.Matches(File.ReadAllText(file)))
            {
                foreach (string raw in new[] { m.Groups[1].Value, m.Groups[2].Value })
                {
                    string unescaped = Regex.Unescape(raw);
                    var indices = placeholderIndex.Matches(unescaped).Select(x => int.Parse(x.Groups[1].Value)).ToArray();
                    if (indices.Length == 0) continue;
                    object[] args = Enumerable.Range(0, indices.Max() + 1).Select(i => (object)$"arg{i}").ToArray();
                    string formatted = string.Format(System.Globalization.CultureInfo.InvariantCulture, unescaped, args);
                    Assert.True(formatted.Length > 0);
                }
            }
        }
    }

    private static string Placeholders(string text) =>
        string.Join(",", Regex.Matches(text, @"\{\d+(:[^}]*)?\}").Select(m => m.Value).Order(StringComparer.Ordinal));

    private static string AppSourceFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "src", "ScreenShotX.App");
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException("windows/src/ScreenShotX.App");
    }
}
