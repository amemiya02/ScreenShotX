namespace ScreenShotX.App;

internal static partial class Lang
{
    /// <summary>Every pair of wordings asked for is collected here.</summary>
    public static HashSet<(string English, string Chinese)>? Recorded { get; set; }

    static partial void Record(string english, string simplifiedChinese) => Recorded?.Add((english, simplifiedChinese));
}
