using System.Text;
using Windows.Win32.Networking.WinHttp;

namespace ScreenShotX.App;

/// <summary>What a download came to: the bytes, or why there are none.</summary>
internal readonly record struct DownloadResult(UpdateProblem Problem, byte[]? Data = null, int Status = 0);

/// <summary>
/// The update check (spec 06 §6.7): one HTTPS request to the project's public release page,
/// answered by <see cref="UpdateCheck.Evaluate"/>, and the download of a release's package.
/// A request names the program and its version and nothing else: no cookies, no identifiers,
/// nothing about the machine or the user. It goes through WinHTTP, which is part of Windows,
/// and uses the system's proxy settings.
/// </summary>
internal static unsafe partial class Updater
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
            SafeFile.WriteText(StateFile, UpdateCheck.FormatTime(utc));
        }
        catch (Exception ex)
        {
            // Without the file the next start simply checks again.
            Log.Warn($"The time of the update check could not be written: {ex.GetType().Name}");
        }
    }

    /// <summary>Asks the release page and waits for the answer. Call from a worker thread.</summary>
    /// <param name="current">The version to compare with; the running one unless the self-test says otherwise.</param>
    public static UpdateOutcome Check(string? current = null)
    {
        var answer = Get(UpdateCheck.Host, UpdateCheck.Path, "Accept: application/vnd.github+json\r\n", MaxAnswerBytes, null, null, out _);
        // An answer that could not be read to its end is no answer; one that is too long is not a release.
        int status = answer.Problem is UpdateProblem.None or UpdateProblem.TooLarge ? answer.Status : 0;
        return UpdateCheck.Evaluate(status, answer.Data is { } body ? Encoding.UTF8.GetString(body) : null, current ?? Version);
    }

    /// <summary>
    /// Acts on a check's result (spec 06 §6.7): a check the user asked for always answers, the
    /// daily one only speaks up, with a notification, when there is a newer release. A newer
    /// release is offered: installed in place when this copy can do that, its page otherwise.
    /// </summary>
    /// <param name="answer">The user asked for this check.</param>
    /// <param name="current">The running version.</param>
    /// <param name="notify">Shows a tray notification: title, text, warning, what a click does.</param>
    /// <param name="offer">Asks the user what to do about a newer release.</param>
    /// <returns>
    /// Null when the check says nothing about releases (it failed); otherwise the outcome, whose
    /// release is the newer one to remember, or null when there is none.
    /// </returns>
    public static UpdateOutcome? Present(UpdateOutcome outcome, bool answer, string current, Action<string, string, bool, Action?> notify, Action<ReleaseInfo> offer)
    {
        Log.Info($"Update check: {outcome.Result}{(outcome.Release is { } found ? " " + found.Version : "")}{(outcome.Status != 0 ? $" (status {outcome.Status})" : "")}");
        // Without an answer from the server the daily check tries again within the hour.
        if (outcome.Result != UpdateResult.NoConnection) MarkChecked(DateTime.UtcNow);

        switch (outcome.Result)
        {
            case UpdateResult.Newer when outcome.Release is { } release:
                // Finding out writes to the program's folder, so once, and the menu is told.
                bool installable = UpdateInstaller.Obstacle(release, out _) == UpdateProblem.None;
                if (answer) offer(release);
                else
                    notify(string.Format(Strings.UpdateAvailableTitle, release.Version),
                        string.Format(installable ? Strings.UpdateAvailableBalloonInstall : Strings.UpdateAvailableBalloon, release.Version, current),
                        false, () => offer(release));
                return outcome with { Installable = installable };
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

    /// <summary>
    /// Downloads a release's package into memory (spec 06 §6.7). The address must be on the
    /// project's release page; the server may send the request on, and each new address must be
    /// the release page or one of GitHub's file stores, over HTTPS. Call from a worker thread.
    /// </summary>
    /// <param name="maxBytes">The download is given up when it turns out longer.</param>
    /// <param name="progress">Called with the bytes received and the total (-1 when the server does not say).</param>
    /// <param name="cancelled">Asked between reads; true ends the download.</param>
    public static DownloadResult Download(string url, int maxBytes, Action<long, long> progress, Func<bool> cancelled)
    {
        for (int hop = 0; hop <= UpdatePackage.MaxRedirects; hop++)
        {
            bool allowed = hop == 0 ? UpdatePackage.IsReleaseDownload(url) : UpdatePackage.IsAllowedRedirect(url);
            if (!allowed || !UpdatePackage.SplitUrl(url, out string host, out string path))
            {
                Log.Warn(hop == 0 ? "Update: the package's address is not on the release page" : "Update: the download was sent on to an address that is not allowed");
                return new DownloadResult(hop == 0 ? UpdateProblem.ForeignAddress : UpdateProblem.ForeignRedirect);
            }

            var answer = Get(host, path, null, maxBytes, progress, cancelled, out string? location);
            if (answer.Problem != UpdateProblem.None) return answer;
            if (answer.Status is 301 or 302 or 303 or 307 or 308)
            {
                if (location is null) return new DownloadResult(UpdateProblem.ServerError, Status: answer.Status);
                url = location;
                continue;
            }
            return answer.Status == 200 && answer.Data is not null ? answer : new DownloadResult(UpdateProblem.ServerError, Status: answer.Status);
        }
        return new DownloadResult(UpdateProblem.ForeignRedirect);
    }

    /// <summary>
    /// One HTTPS GET, read into memory. Redirects are not followed: the status and the address
    /// in "Location" come back for the caller to judge. The body is read for status 200 only.
    /// </summary>
    private static DownloadResult Get(string host, string path, string? headers, int maxBytes, Action<long, long>? progress, Func<bool>? cancelled, out string? location)
    {
        location = null;
        try
        {
            using var answer = Open(host, path, headers);
            if (answer is null) return new DownloadResult(UpdateProblem.NoConnection);
            if (answer.Status is >= 300 and < 400) location = answer.Location;
            if (answer.Status != 200) return new DownloadResult(UpdateProblem.None, Status: answer.Status);

            // What the server says the length is: refused at once when it is too much, and shown as the total.
            long total = answer.Length;
            if (total > maxBytes) return new DownloadResult(UpdateProblem.TooLarge, Status: 200);

            using var body = new MemoryStream();
            byte[] buffer = new byte[64 * 1024];
            while (true)
            {
                if (cancelled?.Invoke() == true) return new DownloadResult(UpdateProblem.Cancelled);
                int read = answer.Read(buffer);
                if (read < 0) return new DownloadResult(UpdateProblem.NoConnection);
                if (read == 0) break;
                // The length the server gave is not trusted either: counting is what holds the limit.
                if (body.Length + read > maxBytes) return new DownloadResult(UpdateProblem.TooLarge, Status: 200);
                body.Write(buffer, 0, read);
                progress?.Invoke(body.Length, total);
            }
            // A connection that closed early must not pass for the whole file.
            if (total >= 0 && body.Length != total) return new DownloadResult(UpdateProblem.NoConnection);
            return new DownloadResult(UpdateProblem.None, body.ToArray(), 200);
        }
        catch (Exception ex)
        {
            Log.Warn($"Update request: {ex.GetType().Name}");
            return new DownloadResult(UpdateProblem.NoConnection);
        }
    }

    /// <summary>The server's answer to one request: status, where it sends the request on to, and the body to read.</summary>
    internal abstract class Answer : IDisposable
    {
        public int Status { get; protected init; }

        /// <summary>The "Location" header of a redirect.</summary>
        public string? Location { get; protected init; }

        /// <summary>The body's length as the server gives it, or -1.</summary>
        public long Length { get; protected init; } = -1;

        /// <returns>The number of bytes read, 0 at the end, -1 when the connection failed.</returns>
        public abstract int Read(byte[] buffer);

        public virtual void Dispose() { }
    }

    /// <summary>
    /// Sends one HTTPS GET to a host: host, path with query, extra header lines. Null when there
    /// was no answer.
    /// </summary>
    private static Answer? Open(string host, string path, string? headers)
    {
        Answer? answer = null;
        bool intercepted = false;
        Intercept(host, path, headers, ref intercepted, ref answer);
        return intercepted ? answer : WinHttpAnswer.Request(host, path, headers);
    }

    static partial void Intercept(string host, string path, string? headers, ref bool intercepted, ref Answer? answer);

    /// <summary>The real thing: WinHTTP, over TLS, with the system's proxy settings.</summary>
    private sealed class WinHttpAnswer : Answer
    {
        // WINHTTP_DISABLE_COOKIES | WINHTTP_DISABLE_REDIRECTS | WINHTTP_DISABLE_AUTHENTICATION: nothing is
        // kept between requests, no credentials are ever offered, and where a request is sent on to is
        // decided by this program, not by the system.
        private const uint DisabledFeatures = 0x1 | 0x2 | 0x4;

        private void* _session, _connection, _request;

        private WinHttpAnswer(void* session, void* connection, void* request, int status, string? location, long length)
        {
            _session = session;
            _connection = connection;
            _request = request;
            Status = status;
            Location = location;
            Length = length;
        }

        public static Answer? Request(string host, string path, string? headers)
        {
            void* session = null, connection = null, request = null;
            bool keep = false;
            try
            {
                session = PInvoke.WinHttpOpen(UpdateCheck.UserAgent(Version), WINHTTP_ACCESS_TYPE.WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY, null, null, 0);
                if (session is null) return null;
                PInvoke.WinHttpSetTimeouts(session, 10_000, 10_000, 10_000, 30_000);

                connection = PInvoke.WinHttpConnect(session, host, 443, 0);
                if (connection is null) return null;

                // Always TLS; the system checks the server's certificate.
                request = PInvoke.WinHttpOpenRequest(connection, "GET", path, null, null, null, WINHTTP_OPEN_REQUEST_FLAGS.WINHTTP_FLAG_SECURE);
                if (request is null) return null;
                uint disabled = DisabledFeatures;
                if (!PInvoke.WinHttpSetOption(request, PInvoke.WINHTTP_OPTION_DISABLE_FEATURE, &disabled, sizeof(uint))) return null;

                fixed (char* h = headers)
                    if (!PInvoke.WinHttpSendRequest(request, h, (uint)(headers?.Length ?? 0), null, 0, 0, 0)) return null;
                if (!PInvoke.WinHttpReceiveResponse(request, null)) return null;

                uint status = 0, size = sizeof(uint);
                if (!PInvoke.WinHttpQueryHeaders(request, PInvoke.WINHTTP_QUERY_STATUS_CODE | PInvoke.WINHTTP_QUERY_FLAG_NUMBER, null, &status, &size, null)) return null;

                string? location = null;
                if (status is >= 300 and < 400)
                {
                    const int capacity = 4200;
                    char* text = stackalloc char[capacity];
                    size = capacity * sizeof(char);
                    if (PInvoke.WinHttpQueryHeaders(request, PInvoke.WINHTTP_QUERY_LOCATION, null, text, &size, null))
                        location = new string(text, 0, (int)(size / sizeof(char)));
                }

                uint declared = 0;
                size = sizeof(uint);
                long length = PInvoke.WinHttpQueryHeaders(request, PInvoke.WINHTTP_QUERY_CONTENT_LENGTH | PInvoke.WINHTTP_QUERY_FLAG_NUMBER, null, &declared, &size, null) ? declared : -1;

                keep = true;
                return new WinHttpAnswer(session, connection, request, (int)status, location, length);
            }
            finally
            {
                if (!keep) Close(session, connection, request);
            }
        }

        public override int Read(byte[] buffer)
        {
            uint read = 0;
            fixed (byte* p = buffer)
                return _request is not null && PInvoke.WinHttpReadData(_request, p, (uint)buffer.Length, &read) ? (int)read : -1;
        }

        public override void Dispose()
        {
            Close(_session, _connection, _request);
            _session = _connection = _request = null;
        }

        private static void Close(void* session, void* connection, void* request)
        {
            if (request is not null) PInvoke.WinHttpCloseHandle(request);
            if (connection is not null) PInvoke.WinHttpCloseHandle(connection);
            if (session is not null) PInvoke.WinHttpCloseHandle(session);
        }
    }
}
