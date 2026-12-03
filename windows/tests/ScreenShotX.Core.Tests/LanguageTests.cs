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
