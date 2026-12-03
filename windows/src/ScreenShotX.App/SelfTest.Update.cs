using System.Diagnostics;
using System.Text;
using ScreenShotX.App.Pin;

namespace ScreenShotX.App;

/// <summary>
/// Self-test of installing an update in place (spec 06 §6.7). No release is ever asked for
/// over the network: each case gets a folder with a copy of this program, and a fixture
/// (the release page's answer, a package, and where each address leads) that the copy is
/// answered from. The copy is started with <c>--selftest … --update-fixture</c> and then runs
/// the same code as the app, from the check to the restart; this process looks at what it
/// left behind.
/// </summary>
internal static unsafe partial class SelfTest
{
    private const string FixtureArgument = "--update-fixture";

    /// <summary>
    /// The file that marks a folder as a copy the self-test made to be updated. Without it beside
    /// the program the update mode does nothing: a shortcut that points an installed copy at a
    /// prepared folder cannot make it replace itself.
    /// </summary>
    private const string CopyMarker = "ScreenShotX.selftest-copy";
    private const string PretendVersion = "0.0.1";
    private const string LibraryName = "Library.dll";
    private const string ApiUrl = "https://" + UpdateCheck.Host + UpdateCheck.Path;
    private const string StoreUrl = "https://release-assets.githubusercontent.com/github-production-release-asset/1/2?sig=abc%2Fdef&sp=r";

    // ---- The copy: the "running instance" that updates itself ----

    /// <summary>An answer served from the fixture instead of the network.</summary>
    private sealed class FixtureAnswer : Updater.Answer
    {
        private readonly FileStream? _file;

        public FixtureAnswer(int status, string? location, string? file, bool sayLength)
        {
            Status = status;
            Location = location;
            if (file is null) return;
            _file = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (sayLength) Length = _file.Length;
        }

        public override int Read(byte[] buffer) => _file?.Read(buffer, 0, buffer.Length) ?? 0;

        public override void Dispose() => _file?.Dispose();
    }

    /// <summary>The window the worker thread posts to, as the app's host window is.</summary>
    private sealed class FlowHost : Win32Window
    {
        public const uint Posted = PInvoke.WM_APP + 60;
        public const nuint TimerId = 7;

        public UpdateFlow? Flow;

        public FlowHost() => Create("ScreenShotX.SelfTestUpdateHost", "", WINDOW_STYLE.WS_POPUP, WINDOW_EX_STYLE.WS_EX_TOOLWINDOW, new RectI(0, 0, 0, 0));

        protected override LRESULT OnMessage(uint msg, WPARAM wParam, LPARAM lParam)
        {
            if (msg == Posted)
            {
                Flow?.OnPosted(wParam.Value, lParam.Value);
                return default;
            }
            if (msg == PInvoke.WM_TIMER && wParam.Value == TimerId)
            {
                Flow?.TryCommit();
                return default;
            }
            return Default(msg, wParam, lParam);
        }
    }

    /// <summary>
    /// Runs when the program is started with <c>--selftest OUT --update-fixture FIXTURE</c>: checks
    /// for an update, answers "install and restart", and lets the app's own code do the rest,
    /// with every request answered from the fixture folder:
    /// <c>routes.txt</c> (one line per address: address, status, file or next address, optionally
    /// "nolength", separated by tabs), <c>settings.json</c>, and optionally <c>capture-open-ms</c>.
    /// The self-test always writes <c>routes.txt</c>; a fixture made by hand without it sends the
    /// real requests of the update check and the download, and nothing else.
    /// Writes <c>result.txt</c>. Null when the arguments are not these.
    /// </summary>
    public static int? RunUpdateFixture(string[] args)
    {
        int at = Array.IndexOf(args, FixtureArgument);
        if (at < 0 || at + 1 >= args.Length) return null;
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, CopyMarker))) return 5;
        string output = args[1], fixture = Path.GetFullPath(args[at + 1]);
        var lines = new List<string>();
        bool quit = false;
        try
        {
            Directory.CreateDirectory(output);
            // This process stands for the running app, so it holds the app's single-instance lock.
            using var instance = new Mutex(initiallyOwned: true, Program.InstanceMutexName, out bool first);
            if (!first)
            {
                File.WriteAllText(Path.Combine(output, "result.txt"), "error: another instance is running\n");
                return 3;
            }
            Dialogs.Silent = true;
            Feedback.Mute = true;
            AppSettings.Load(Path.Combine(fixture, "settings.json"));
            // The self-test's language, whatever the fixture's settings say (spec 05 §5.7).
            AppSettings.Current.Language = "en";
            Lang.Apply("en");

            var routes = new Dictionary<string, string[]>(StringComparer.Ordinal);
            // Without routes.txt the requests are the real ones: for trying a published release by hand.
            string routesFile = Path.Combine(fixture, "routes.txt");
            bool served = File.Exists(routesFile);
            foreach (string line in served ? File.ReadAllLines(routesFile) : [])
                if (line.Split('\t') is { Length: >= 3 } parts) routes[parts[0]] = parts;
            var requests = new List<string>();
            if (served) Updater.Open = (host, path, headers) =>
            {
                string url = "https://" + host + path;
                lock (requests) requests.Add(url);
                if (!routes.TryGetValue(url, out string[]? route)) return null;
                int status = int.Parse(route[1]);
                return status == 200
                    ? new FixtureAnswer(200, null, Path.Combine(fixture, route[2]), sayLength: route.Length < 4 || route[3] != "nolength")
                    : new FixtureAnswer(status, route[2], null, false);
            };

            // A pin, as a user would have one open: it must be back after the restart.
            PinStore.Directory = Path.Combine(fixture, "pins");
            PinStore.Restore();
            var primary = Monitors.Enumerate().FirstOrDefault(m => m.IsPrimary).Bounds;
            var pixels = new byte[60 * 40 * 4];
            Array.Fill(pixels, (byte)0xC0);
            PinWindow.Create(pixels, 60, 40, new PointI(primary.X + 240, primary.Y + 200), 1f);
            Pump(100);

            // A capture that opens while the package is being fetched and stays open for a while.
            int captureMilliseconds = File.Exists(Path.Combine(fixture, "capture-open-ms")) ? int.Parse(File.ReadAllText(Path.Combine(fixture, "capture-open-ms")).Trim()) : 0;
            int asked = 0, deferred = 0;
            long openedAt = 0;
            bool CaptureOpen()
            {
                if (asked++ == 0 || captureMilliseconds == 0) return false;
                if (openedAt == 0) openedAt = Stopwatch.GetTimestamp();
                if (Stopwatch.GetElapsedTime(openedAt).TotalMilliseconds >= captureMilliseconds) return false;
                deferred++;
                return true;
            }

            var host = new FlowHost();
            void Notify(string title, string text, bool warning, Action? click) => lines.Add($"note: {title} / {text}");
            var flow = new UpdateFlow(host.Handle, FlowHost.Posted, FlowHost.TimerId, CaptureOpen, Notify, () => quit = true);
            host.Flow = flow;

            // From here on it is the app's own path: the check, the question, the download, the checks, the swap, the restart.
            var outcome = Updater.Check(PretendVersion);
            lines.Add($"check: {outcome.Result} {outcome.Release?.Version}");
            Dialogs.SilentChoice = Strings.UpdateInstallButton;
            Updater.Present(outcome, answer: true, PretendVersion, Notify, flow.Offer);
            long started = Stopwatch.GetTimestamp();
            while (flow.Installing && !quit && Stopwatch.GetElapsedTime(started).TotalSeconds < 120) Pump(20);
            if (flow.Installing && !quit)
            {
                lines.Add("error: the installation did not come to an end");
                flow.Abandon();
            }

            lines.Add($"quit: {quit}");
            lines.Add($"deferred: {deferred}");
            lock (requests) lines.AddRange(requests.Select(r => "request: " + r));
            lines.AddRange(Dialogs.Shown.Select(d => "shown: " + d.ReplaceLineEndings(" ")));
            // What the app does when it exits: the pins stay on disk for the next start.
            PinWindow.ShutDown();
            host.Destroy();
        }
        catch (Exception ex)
        {
            lines.Add("error: " + ex.ToString().ReplaceLineEndings(" "));
            quit = false;
        }
        try
        {
            File.WriteAllLines(Path.Combine(output, "result.txt"), lines);
        }
        catch (Exception)
        {
            return 4;
        }
        return quit ? 0 : 1;
    }

    // ---- The test: this process prepares the cases and judges the outcome ----

    private sealed record CaseResult(int Exit, string Text, bool Untouched, string[] Files)
    {
        public string[] Requests => [.. Text.Split('\n').Where(l => l.StartsWith("request: ", StringComparison.Ordinal)).Select(l => l["request: ".Length..].Trim())];

        public string Summary => $"exit {Exit}, files [{string.Join(", ", Files)}], untouched {Untouched}: {Text.ReplaceLineEndings(" | ")}";
    }

    private static void UpdateInstall(string directory, Action<string, bool, string> check)
    {
        void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

        // The pieces that ask the system.
        string abc = Convert.ToHexString(UpdateInstaller.Sha256("abc"u8) ?? []).ToLowerInvariant();
        string empty = Convert.ToHexString(UpdateInstaller.Sha256([]) ?? []).ToLowerInvariant();
        Check("update install: SHA-256 gives the published test values",
            abc == "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad" && empty == "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", abc);

        string own = Environment.ProcessPath!;
        string version = Updater.Version;
        bool read = UpdateInstaller.ReadVersion(own, out uint most, out uint least, out string? product);
        Check("update install: the program file's version resource names this program and this version",
            read && product == UpdatePackage.ProductName && VersionNumber.IsFileVersion(version, most, least) && !VersionNumber.IsFileVersion("9.9.9", most, least),
            $"{product} {most >> 16}.{most & 0xFFFF}.{least >> 16}.{least & 0xFFFF}");
        Check("update install: a text file has no version", !UpdateInstaller.ReadVersion(Path.Combine(directory, "report.txt"), out _, out _, out _) && !UpdateInstaller.ReadVersion(AppSettings.FilePath, out _, out _, out _));

        string secret = new('0', 32);
        Check("update install: the restart marker is only taken with a process number and the secret word",
            UpdateInstaller.IsRestart([UpdateInstaller.RestartArgument, "1234", secret, "--config", "x"], out var previous, out string[] rest) && previous == ("1234", secret) && rest is ["--config", "x"]
            && !UpdateInstaller.IsRestart([UpdateInstaller.RestartArgument], out _, out _) && !UpdateInstaller.IsRestart([UpdateInstaller.RestartArgument, "12x4", secret], out _, out _)
            && !UpdateInstaller.IsRestart([UpdateInstaller.RestartArgument, "1234"], out _, out _) && !UpdateInstaller.IsRestart([UpdateInstaller.RestartArgument, "1234", @"..\x"], out _, out _)
            && !UpdateInstaller.IsRestart([UpdateInstaller.RestartArgument, "1234", secret.ToUpperInvariant().Replace('0', 'A')], out _, out _)
            && !UpdateInstaller.IsRestart(["capture", UpdateInstaller.RestartArgument, "1", secret], out _, out _));

        // The progress window, for a look at its layout.
        Dialogs.Silent = false;
        var progress = UpdateProgressWindow.Open("9.9.9", () => { });
        Dialogs.Silent = true;
        progress.Show(1_300_000, 2_000_000);
        Pump(150);
        SaveWindow(Path.Combine(directory, "update-progress.png"), progress.Handle);
        Check("update install: the progress window opens", PInvoke.IsWindowVisible(progress.Handle));
        progress.Destroy();

        // A release this copy could install: the question offers it, and "later" does nothing.
        byte[] program = File.ReadAllBytes(own);
        string root = Path.Combine(directory, "update");
        ResetFolder(root);

        string packageName = ReleaseInfo.PackageName(version, ReleaseInfo.WindowsPlatform);
        string packageUrl = $"{UpdatePackage.DownloadPrefix}v{version}/{packageName}";
        var installable = ReleaseInfo.Parse(Feed(version, packageUrl, new string('a', 64), 1000))!;
        var notes = new List<string>();
        var flow = new UpdateFlow(default, 0, 0, () => true, (title, text, warning, click) => notes.Add(title), () => { });
        Dialogs.Shown.Clear();
        Dialogs.SilentChoice = Strings.UpdateLaterButton;
        flow.Offer(installable);
        bool offered = Dialogs.Shown is [var question] && question.EndsWith($"[{Strings.UpdateInstallButton}|{Strings.UpdateNotesButton}|{Strings.UpdateLaterButton}]", StringComparison.Ordinal);
        // "Install", while a capture is open: said so, and nothing is started.
        Dialogs.SilentChoice = Strings.UpdateInstallButton;
        flow.Offer(installable);
        Dialogs.SilentChoice = null;
        Check("update install: a release with package, digest and the right address is offered for installing; never while a capture is open",
            Environment.IsPrivilegedProcess || (offered && notes is [var note] && note == Strings.UpdateCaptureOpenTitle && !flow.Installing && Dialogs.Shown.Count == 2),
            string.Join(" | ", Dialogs.Shown).ReplaceLineEndings(" "));
        Dialogs.Shown.Clear();

        // The next version: this program with a few bytes added at the end, so the two can be told apart.
        byte[] next = [.. program, .. "\nScreenShotX self-test: the next version"u8];
        byte[] license = "A license text.\n"u8.ToArray();
        // The program comes with files of its own, in folders too; one of them replaces a file the copy has.
        byte[] oldLibrary = "the library of this version"u8.ToArray(), newLibrary = "the library of the next version"u8.ToArray();
        byte[] strings = "localized strings"u8.ToArray(), asset = "an asset"u8.ToArray();
        (string, byte[], bool)[] nextFiles =
        [
            ("LICENSE", license, false), (LibraryName, newLibrary, true), ("zh-CN/Library.dll.mui", strings, true),
            ("Library/Assets/asset.txt", asset, false), (UpdatePackage.ProgramName, next, true),
        ];
        byte[] good = MakeZip(nextFiles);

        CaseResult Run(string name, string release, byte[] package, string? digestOf = null, string sendOnTo = StoreUrl, bool oversize = false, int captureOpen = 0, bool lockFolder = false)
        {
            string folder = Path.Combine(root, name), fixture = Path.Combine(root, name + "-data"), output = Path.Combine(root, name + "-out");
            Directory.CreateDirectory(folder);
            Directory.CreateDirectory(fixture);
            string exe = Path.Combine(folder, UpdatePackage.ProgramName);
            // The program alone runs: what WinUI needs is loaded only when an ordinary window opens.
            File.Copy(own, exe);
            File.WriteAllBytes(Path.Combine(folder, LibraryName), oldLibrary);
            File.WriteAllText(Path.Combine(folder, CopyMarker), "");

            string asset = ReleaseInfo.PackageName(release, ReleaseInfo.WindowsPlatform);
            string url = $"{UpdatePackage.DownloadPrefix}v{release}/{asset}";
            string digest = digestOf ?? Convert.ToHexString(UpdateInstaller.Sha256(package) ?? []).ToLowerInvariant();
            File.WriteAllText(Path.Combine(fixture, "feed.json"), Feed(release, url, digest, package.Length));
            File.WriteAllBytes(Path.Combine(fixture, "package.zip"), package);
            if (oversize)
            {
                // The release says the package is small; what arrives does not end.
                using var grown = new FileStream(Path.Combine(fixture, "package.zip"), FileMode.Open, FileAccess.Write);
                grown.SetLength(UpdatePackage.MaxPackageBytes + 1L);
            }
            File.WriteAllLines(Path.Combine(fixture, "routes.txt"),
            [
                $"{ApiUrl}\t200\tfeed.json",
                $"{url}\t302\t{sendOnTo}",
                $"{sendOnTo}\t200\tpackage.zip{(oversize ? "\tnolength" : "")}",
            ]);
            // The restarted app must stay quiet: no hotkeys, and above all no update check of its own.
            File.WriteAllText(Path.Combine(fixture, "settings.json"), """{ "version": 1, "hotkeysEnabled": false, "checkForUpdates": false }""");
            if (captureOpen > 0) File.WriteAllText(Path.Combine(fixture, "capture-open-ms"), captureOpen.ToString());

            if (lockFolder && Acl(folder, "/deny", "*S-1-1-0:(WD,AD)") != 0) return new CaseResult(-2, "the folder could not be made unwritable", false, []);
            int exit = -1;
            try
            {
                var start = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = folder };
                foreach (string argument in new[] { "--selftest", output, FixtureArgument, fixture }) start.ArgumentList.Add(argument);
                using var child = Process.Start(start)!;
                if (child.WaitForExit(150_000)) exit = child.ExitCode;
                else child.Kill();
            }
            finally
            {
                if (lockFolder) Acl(folder, "/remove:d", "*S-1-1-0");
            }
            string result = Path.Combine(output, "result.txt");
            bool untouched = File.ReadAllBytes(exe).AsSpan().SequenceEqual(program) && File.ReadAllBytes(Path.Combine(folder, LibraryName)).AsSpan().SequenceEqual(oldLibrary);
            return new CaseResult(exit, File.Exists(result) ? File.ReadAllText(result) : "no result", untouched,
                [.. Directory.GetFileSystemEntries(folder).Select(f => Path.GetFileName(f)!).Where(f => f != CopyMarker).Order(StringComparer.Ordinal)]);
        }

        // Every way it must not install: the running copy is as it was, nothing is left beside it, and the user is told why.
        void Refused(string what, CaseResult result, UpdateProblem problem, params string[] requests)
        {
            Check($"update install: {what} leaves the running copy untouched, with a message",
                result.Exit == 1 && result.Untouched && result.Files is [LibraryName, UpdatePackage.ProgramName] && result.Text.Contains("quit: False")
                && result.Text.Contains("shown: ") && result.Text.Contains(Strings.UpdateProblemText(problem)) && result.Requests.SequenceEqual(requests),
                result.Summary);
        }
        string Address(string release) => $"{UpdatePackage.DownloadPrefix}v{release}/{ReleaseInfo.PackageName(release, ReleaseInfo.WindowsPlatform)}";

        Refused("a package that does not match the release's digest", Run("digest", version, good, digestOf: new string('0', 63) + "1"),
            UpdateProblem.DigestMismatch, ApiUrl, packageUrl, StoreUrl);
        Refused("a package with the program of another version", Run("version", "9.9.9", good),
            UpdateProblem.WrongVersion, ApiUrl, Address("9.9.9"), StoreUrl);
        Refused("a package without the program at its top", Run("noexe", version, MakeZip(("LICENSE", license, false), ("bin/ScreenShotX.exe", next, true), ("screenshotx.exe", next, false))),
            UpdateProblem.NoProgram, ApiUrl, packageUrl, StoreUrl);
        // A name that would put a file outside the program's folder: the whole package is refused, nothing is written anywhere.
        var escaping = Run("traversal", version, MakeZip([.. nextFiles, ("../escaped.dll", asset, false)]));
        Refused("a package with a file name that leads out of the program's folder", escaping, UpdateProblem.UnsafeName, ApiUrl, packageUrl, StoreUrl);
        Check("update install: no file of a refused package is written anywhere",
            !File.Exists(Path.Combine(root, "escaped.dll")) && !Directory.EnumerateFileSystemEntries(root, "escaped.dll", SearchOption.AllDirectories).Any());
        Refused("a package with two names for the same file", Run("twice", version, MakeZip([.. nextFiles, ("library.DLL", asset, false)])),
            UpdateProblem.NotAPackage, ApiUrl, packageUrl, StoreUrl);
        Refused("a package with a damaged library", Run("damaged", version, MakeZip([.. nextFiles, ("Broken.dll", asset, true)], damage: "Broken.dll")),
            UpdateProblem.Damaged, ApiUrl, packageUrl, StoreUrl);
        Refused("a package whose ScreenShotX.exe is not a program", Run("notprogram", version, MakeZip((UpdatePackage.ProgramName, Encoding.ASCII.GetBytes(new string('x', 5000)), true))),
            UpdateProblem.WrongProgram, ApiUrl, packageUrl, StoreUrl);
        Refused("a download that does not stop at the size limit", Run("oversize", version, good, oversize: true),
            UpdateProblem.TooLarge, ApiUrl, packageUrl, StoreUrl);
        // The address it is sent on to would even deliver the package; it is never asked.
        Refused("a download sent on to another host", Run("redirect", version, good, sendOnTo: "https://downloads.example.net/ScreenShotX.zip"),
            UpdateProblem.ForeignRedirect, ApiUrl, packageUrl);
        // A folder that cannot be written to: nothing is downloaded at all, the download page is offered.
        var locked = Run("locked", version, good, lockFolder: true);
        Refused("a program folder that cannot be written to", locked, UpdateProblem.FolderNotWritable, ApiUrl);
        Check("update install: a copy that cannot replace itself offers the download page instead",
            locked.Text.Contains($"[{Strings.UpdatePageButton}|{Strings.UpdateLaterButton}]") && !locked.Text.Contains(Strings.UpdateInstallButton), locked.Summary);

        // A new version that does not start (here: built for another kind of processor): every file
        // that was put in place is taken out again, and the library it replaced is back.
        byte[] broken = (byte[])next.Clone();
        int header = BitConverter.ToInt32(broken, 0x3C);
        (broken[header + 4], broken[header + 5]) = (0x64, 0xAA);
        Refused("a new version with its files that does not start", Run("notstarting", version, MakeZip([.. nextFiles[..^1], (UpdatePackage.ProgramName, broken, true)])),
            UpdateProblem.NotStarted, ApiUrl, packageUrl, StoreUrl);

        // And the way it must: the right package, with a capture open when the package is ready.
        var done = Run("install", version, good, captureOpen: 1200);
        string folder = Path.Combine(root, "install"), exe = Path.Combine(folder, UpdatePackage.ProgramName), old = UpdateInstaller.BackupFolder(exe);
        bool deferred = done.Text.Split('\n').Any(l => l.StartsWith("deferred: ", StringComparison.Ordinal) && int.Parse(l["deferred: ".Length..]) >= 1);
        Check("update install: the right package is installed once the capture is closed, and the copy asks to exit",
            done.Exit == 0 && done.Text.Contains("quit: True") && deferred && !done.Text.Contains(Strings.UpdateFailedTitle) && !done.Text.Contains("error: "),
            done.Summary);
        Check("update install: the requests are the check, the package and where the release page sent it on to",
            done.Requests.SequenceEqual([ApiUrl, packageUrl, StoreUrl]), string.Join(" ", done.Requests));

        // The new instance waits for the old one, removes its file and is then the running app.
        HWND app = default;
        for (int i = 0; i < 200 && (app.IsNull || Directory.Exists(old)); i++)
        {
            Thread.Sleep(100);
            app = PInvoke.FindWindow(AppHost.ClassName, null);
        }
        uint processId = 0;
        if (!app.IsNull) PInvoke.GetWindowThreadProcessId(app, &processId);
        string[] installed = [.. Directory.GetFileSystemEntries(folder, "*", SearchOption.AllDirectories).Where(File.Exists)
            .Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/')).Where(f => f != CopyMarker).Order(StringComparer.Ordinal)];
        Check("update install: every file of the new version is in place and it runs; the previous files and the staging folder are gone",
            !app.IsNull && !Directory.Exists(old) && File.ReadAllBytes(exe).AsSpan().SequenceEqual(next)
            && nextFiles.All(f => File.ReadAllBytes(Path.Combine(folder, f.Item1)).AsSpan().SequenceEqual(f.Item2))
            && installed.SequenceEqual(nextFiles.Select(f => f.Item1).Order(StringComparer.Ordinal))
            && !Directory.EnumerateDirectories(folder, "ScreenShotX.update-*").Any(),
            $"window {!app.IsNull}, files [{string.Join(", ", installed)}]");

        // The pin that was open before the update is back, in the new process.
        HWND pin = default;
        for (int i = 0; i < 50 && pin.IsNull; i++)
        {
            Thread.Sleep(100);
            // The self-test's own process may still hold pin windows from earlier sections: look for the new process's.
            for (var w = PInvoke.FindWindowEx(default, default, "ScreenShotX.Pin", null); !w.IsNull && pin.IsNull; w = PInvoke.FindWindowEx(default, w, "ScreenShotX.Pin", null))
            {
                uint owner = 0;
                PInvoke.GetWindowThreadProcessId(w, &owner);
                if (owner == processId && processId != 0) pin = w;
            }
        }
        uint pinProcess = 0;
        if (!pin.IsNull) PInvoke.GetWindowThreadProcessId(pin, &pinProcess);
        Check("update install: the pin comes back after the restart", !pin.IsNull && pinProcess == processId && processId != 0 && PInvoke.IsWindowVisible(pin));

        // It runs with the settings file the old one was started with, and takes commands: quit.
        bool gone = false;
        try
        {
            using var running = processId != 0 ? Process.GetProcessById((int)processId) : null;
            var quit = new ProcessStartInfo(exe) { UseShellExecute = false };
            quit.ArgumentList.Add("quit");
            using var sender = Process.Start(quit)!;
            bool sent = sender.WaitForExit(15_000) && sender.ExitCode == 0;
            gone = sent && running is not null && running.WaitForExit(15_000);
            if (!gone && running is { HasExited: false }) running.Kill();
        }
        catch (Exception ex)
        {
            Check("update install: no exception while ending the new instance", false, ex.Message);
        }
        string manifest = Path.Combine(root, "install-data", "pins", "manifest.json");
        Check("update install: the new instance uses the same settings file, keeps the pin and exits when told",
            gone && File.Exists(manifest) && PinManifest.FromJson(File.ReadAllText(manifest)).Pins.Count == 1
            && File.Exists(Path.Combine(root, "install-data", "update-check.txt")));
    }

    /// <summary>The release page's answer for one release with one Windows package.</summary>
    private static string Feed(string version, string url, string digest, long size) => $$"""
        { "tag_name": "v{{version}}", "html_url": "{{UpdateCheck.ReleasesPage}}/tag/v{{version}}",
          "assets": [ { "name": "{{ReleaseInfo.PackageName(version, ReleaseInfo.WindowsPlatform)}}", "browser_download_url": "{{url}}", "digest": "sha256:{{digest}}", "size": {{size}} } ] }
        """;

    /// <summary>Empties a folder of an earlier run, including the one that was made unwritable.</summary>
    private static void ResetFolder(string root)
    {
        if (Directory.Exists(root))
        {
            string locked = Path.Combine(root, "locked");
            if (Directory.Exists(locked)) Acl(locked, "/remove:d", "*S-1-1-0");
            Directory.Delete(root, recursive: true);
        }
        Directory.CreateDirectory(root);
    }

    /// <summary>Changes who may write to a folder, with the system's own tool; no special rights are needed for a folder of one's own.</summary>
    private static int Acl(string folder, string action, string who)
    {
        try
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "icacls.exe")) { UseShellExecute = false, CreateNoWindow = true };
            foreach (string argument in new[] { folder, action, who }) start.ArgumentList.Add(argument);
            using var tool = Process.Start(start)!;
            return tool.WaitForExit(20_000) ? tool.ExitCode : -1;
        }
        catch (Exception)
        {
            return -1;
        }
    }

    /// <summary>
    /// A zip archive. "Deflated" entries are written as deflate data made of stored blocks:
    /// valid for any reader, and no compressor is needed here.
    /// </summary>
    private static byte[] MakeZip(params (string Name, byte[] Data, bool Deflated)[] entries) => MakeZip(entries, damage: null);

    /// <param name="damage">An entry whose checksum is written wrong.</param>
    private static byte[] MakeZip((string Name, byte[] Data, bool Deflated)[] entries, string? damage)
    {
        using var file = new MemoryStream();
        using var directory = new MemoryStream();
        var writer = new BinaryWriter(file);
        var index = new BinaryWriter(directory);
        foreach (var (name, data, deflated) in entries)
        {
            byte[] packed = data;
            if (deflated)
            {
                using var blocks = new MemoryStream();
                for (int at = 0; at == 0 || at < data.Length; at += 0xFFFF)
                {
                    int length = Math.Min(0xFFFF, data.Length - at);
                    blocks.WriteByte((byte)(at + length >= data.Length ? 1 : 0));
                    blocks.Write([(byte)length, (byte)(length >> 8), (byte)~length, (byte)(~length >> 8)]);
                    blocks.Write(data, at, length);
                }
                packed = blocks.ToArray();
            }
            uint offset = (uint)file.Position, checksum = Crc32.Compute(data) ^ (name == damage ? 1u : 0u);
            byte[] nameBytes = Encoding.ASCII.GetBytes(name);
            ushort method = (ushort)(deflated ? 8 : 0);

            writer.Write(0x04034B50u); writer.Write((ushort)20); writer.Write((ushort)0); writer.Write(method);
            writer.Write(0u); writer.Write(checksum); writer.Write((uint)packed.Length); writer.Write((uint)data.Length);
            writer.Write((ushort)nameBytes.Length); writer.Write((ushort)0); writer.Write(nameBytes); writer.Write(packed);

            index.Write(0x02014B50u); index.Write((ushort)20); index.Write((ushort)20); index.Write((ushort)0); index.Write(method);
            index.Write(0u); index.Write(checksum); index.Write((uint)packed.Length); index.Write((uint)data.Length);
            index.Write((ushort)nameBytes.Length); index.Write((ushort)0); index.Write((ushort)0); index.Write((ushort)0);
            index.Write((ushort)0); index.Write(0u); index.Write(offset); index.Write(nameBytes);
        }
        uint directoryAt = (uint)file.Position;
        writer.Write(directory.ToArray());
        writer.Write(0x06054B50u); writer.Write((ushort)0); writer.Write((ushort)0);
        writer.Write((ushort)entries.Length); writer.Write((ushort)entries.Length);
        writer.Write((uint)directory.Length); writer.Write(directoryAt); writer.Write((ushort)0);
        return file.ToArray();
    }
}
