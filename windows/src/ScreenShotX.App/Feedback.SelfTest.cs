namespace ScreenShotX.App;

internal static partial class Feedback
{
    /// <summary>Sounds are counted, not played.</summary>
    public static bool Mute { get; set; }

    public static int SoundsPlayed { get; private set; }

    static partial void Intercept(ref bool muted)
    {
        SoundsPlayed++;
        muted = Mute;
    }
}
