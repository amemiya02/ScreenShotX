namespace ScreenShotX.App;

internal static unsafe partial class Updater
{
    /// <summary>Answers requests in place of the network, when set: host, path with query, extra header lines.</summary>
    public static Func<string, string, string?, Answer?>? Serve { get; set; }

    static partial void Intercept(string host, string path, string? headers, ref bool intercepted, ref Answer? answer)
    {
        if (Serve is not { } serve) return;
        intercepted = true;
        answer = serve(host, path, headers);
    }
}
