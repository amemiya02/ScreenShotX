namespace ScreenShotX.App.Pin;

internal static partial class NameDialog
{
    /// <summary>Called instead of showing the window, with the name there is; returns what was "typed", or null for Cancel.</summary>
    public static Func<string, string?>? Answer { get; set; }

    public static Fluent.FluentForm? Current => _open;

    static partial void Intercept(string initial, Func<string, string?> problem, Action<string> named, ref bool answered)
    {
        if (Answer is not { } answer) return;
        answered = true;
        if (answer(initial)?.Trim() is { Length: > 0 } typed && problem(typed) is null) named(typed);
    }
}
