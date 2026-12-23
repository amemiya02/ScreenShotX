namespace ScreenShotX.App;

internal static unsafe partial class Autostart
{
    /// <summary>The state can be read but nothing is ever changed, and nobody is asked for rights.</summary>
    public static bool ReadOnly { get; set; }

    static partial void Intercept(ref bool refused) => refused = ReadOnly;
}
