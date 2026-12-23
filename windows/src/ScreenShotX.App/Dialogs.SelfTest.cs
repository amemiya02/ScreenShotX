namespace ScreenShotX.App;

internal static partial class Dialogs
{
    /// <summary>Nothing is shown or opened, it is only recorded in <see cref="Shown"/>.</summary>
    public static bool Silent { get; set; }

    public static List<string> Shown { get; } = new();

    /// <summary>Which button a question gets while <see cref="Silent"/>, by its text; null means none.</summary>
    public static string? SilentChoice { get; set; }

    static partial void Note(string what) => Shown.Add(what);

    static partial void AnswerFor(string[] buttons, ref int choice) => choice = Array.IndexOf(buttons, SilentChoice);
}
