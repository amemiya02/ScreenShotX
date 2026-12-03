using System.Text;
using Windows.Win32.Networking.WinHttp;

namespace ScreenShotX.App;

/// <summary>
/// The update check (spec 06 §6.7): one HTTPS request to the project's public release page,
/// answered by <see cref="UpdateCheck.Evaluate"/>. The request names the program and its
/// version and nothing else: no cookies, no identifiers, nothing about the machine or the user.
/// It goes through WinHTTP, which is part of Windows, and uses the system's proxy settings.
/// </summary>
internal static unsafe class Updater
{
    private const int MaxAnswerBytes = 1024 * 1024;

    public static string Version => typeof(Updater).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    /// <summary>Where the time of the last check is kept, beside the settings file. Private to this platform.</summary>
    private static string StateFile => Path.Combine(Path.GetDirectoryName(AppSettings.FilePath)!, "update-check.txt");

    public static DateTime? LastCheckUtc
    {
        get
        {
            try
            {
                return File.Exists(StateFile) ? UpdateCheck.ParseTime(File.ReadAllText(StateFile)) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    public static void MarkChecked(DateTime utc)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StateFile)!);
            File.WriteAllText(StateFile, UpdateCheck.FormatTime(utc));
        }
        catch (Exception ex)
        {
            // Without the file the next start simply checks again.
            Log.Warn($"The time of the update check could not be written: {ex.GetType().Name}");
        }
    }

    /// <summary>Asks the release page and waits for the answer. Call from a worker thread.</summary>
    public static UpdateOutcome Check()
    {
        int status = Fetch(out string? body);
        return UpdateCheck.Evaluate(status, body, Version);
    }

    /// <summary>
    /// Acts on a check's result (spec 06 §6.7): a check the user asked for always answers, the
    /// daily one only speaks up, with a notification, when there is a newer release. Either way
    /// the user is only ever offered the release page; nothing is downloaded or installed.
    /// </summary>
    /// <param name="answer">The user asked for this check.</param>
    /// <param name="current">The running version.</param>
    /// <param name="notify">Shows a tray notification: title, text, warning, what a click does.</param>
    /// <returns>
    /// Null when the check says nothing about releases (it failed); otherwise the outcome, whose
    /// release is the newer one to remember, or null when there is none.
    /// </returns>
    public static UpdateOutcome? Present(UpdateOutcome outcome, bool answer, string current, Action<string, string, bool, Action?> notify)
    {
        Log.Info($"Update check: {outcome.Result}{(outcome.Release is { } found ? " " + found.Version : "")}{(outcome.Status != 0 ? $" (status {outcome.Status})" : "")}");
        // Without an answer from the server the daily check tries again within the hour.
        if (outcome.Result != UpdateResult.NoConnection) MarkChecked(DateTime.UtcNow);

        switch (outcome.Result)
        {
            case UpdateResult.Newer when outcome.Release is { } release:
                if (!answer)
                    notify(string.Format(Strings.UpdateAvailableTitle, release.Version),
                        string.Format(Strings.UpdateAvailableBalloon, release.Version, current), false, () => Dialogs.Open(release.PageUrl));
                else if (Dialogs.Ask(default, Strings.UpdateTitle, string.Format(Strings.UpdateAvailableAsk, release.Version, current)))
                    Dialogs.Open(release.PageUrl);
                return outcome;
            case UpdateResult.UpToDate:
                if (answer) Dialogs.Info(default, Strings.UpdateTitle, string.Format(Strings.UpdateUpToDate, "", current));
                return outcome;
            default:
                if (answer)
                    Dialogs.Warn(default, Strings.UpdateTitle, outcome.Result switch
                    {
                        UpdateResult.NoConnection => Strings.UpdateNoConnection,
                        UpdateResult.ServerError => string.Format(Strings.UpdateServerError, outcome.Status),
                        _ => Strings.UpdateUnreadable,
                    });
                return null;
        }
    }

    /// <returns>The HTTP status, or 0 when there was no answer.</returns>
    private static int Fetch(out string? body)
    {
        body = null;
        void* session = null, connection = null, request = null;
        try
        {
            session = PInvoke.WinHttpOpen(UpdateCheck.UserAgent(Version), WINHTTP_ACCESS_TYPE.WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY, null, null, 0);
            if (session is null) return 0;
            PInvoke.WinHttpSetTimeouts(session, 10_000, 10_000, 10_000, 15_000);

            connection = PInvoke.WinHttpConnect(session, UpdateCheck.Host, 443, 0);
            if (connection is null) return 0;

            request = PInvoke.WinHttpOpenRequest(connection, "GET", UpdateCheck.Path, null, null, null, WINHTTP_OPEN_REQUEST_FLAGS.WINHTTP_FLAG_SECURE);
            if (request is null) return 0;

            const string headers = "Accept: application/vnd.github+json\r\n";
            fixed (char* h = headers)
                if (!PInvoke.WinHttpSendRequest(request, h, (uint)headers.Length, null, 0, 0, 0)) return 0;
            if (!PInvoke.WinHttpReceiveResponse(request, null)) return 0;

            uint status = 0, size = sizeof(uint);
            if (!PInvoke.WinHttpQueryHeaders(request, PInvoke.WINHTTP_QUERY_STATUS_CODE | PInvoke.WINHTTP_QUERY_FLAG_NUMBER, null, &status, &size, null)) return 0;

            using var answer = new MemoryStream();
            byte[] buffer = new byte[16 * 1024];
            fixed (byte* p = buffer)
            {
                while (answer.Length < MaxAnswerBytes)
                {
                    uint read = 0;
                    if (!PInvoke.WinHttpReadData(request, p, (uint)buffer.Length, &read)) return 0;
                    if (read == 0) break;
                    answer.Write(buffer, 0, (int)read);
                }
            }
            body = Encoding.UTF8.GetString(answer.GetBuffer(), 0, (int)answer.Length);
            return (int)status;
        }
        catch (Exception ex)
        {
            Log.Warn($"Update check: {ex.GetType().Name}");
            return 0;
        }
        finally
        {
            if (request is not null) PInvoke.WinHttpCloseHandle(request);
            if (connection is not null) PInvoke.WinHttpCloseHandle(connection);
            if (session is not null) PInvoke.WinHttpCloseHandle(session);
        }
    }
}
