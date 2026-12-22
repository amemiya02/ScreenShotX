using System.Globalization;

namespace ScreenShotX.Core;

/// <summary>A command: what hotkeys, the tray, and the command line all end up running (spec 04 §4.1).</summary>
public abstract record Command;

public enum CaptureRegion
{
    /// <summary>The user selects.</summary>
    Interactive,
    /// <summary>An explicit rectangle in screen pixels.</summary>
    Area,
    /// <summary>A fixed size centred on the pointer.</summary>
    Size,
    /// <summary>The whole virtual screen.</summary>
    Full,
    /// <summary>The monitor the pointer is on.</summary>
    Screen,
    /// <summary>The region of the last successful capture.</summary>
    Last,
    /// <summary>The active window (Windows only).</summary>
    Window,
}

/// <summary>
/// Where a capture goes. The values are in the fixed order of spec 01 §1.11, which is the
/// order they run in whatever order they were asked for.
/// </summary>
[Flags]
public enum CaptureOutputs
{
    None = 0,
    File = 1,
    FileDialog = 2,
    Print = 4,
    QuickSave = 8,
    Clipboard = 16,
    /// <summary>Recognize the text in the picture and copy it (spec 01 §1.10).</summary>
    Ocr = 32,
    Pin = 64,
}

public sealed record CaptureCommand : Command
{
    public CaptureRegion Region { get; init; }

    /// <summary>The rectangle for <see cref="CaptureRegion.Area"/>; for <see cref="CaptureRegion.Size"/> only its size counts.</summary>
    public RectI Area { get; init; }
    public CaptureOutputs Outputs { get; init; }

    /// <summary>Full paths for <see cref="CaptureOutputs.File"/>, each once.</summary>
    public IReadOnlyList<string> Files { get; init; } = [];
    public double DelaySeconds { get; init; }

    /// <summary>Join what scrolls through the region, once there is one (spec 01 §1.15).</summary>
    public bool Scroll { get; init; }

    /// <summary>
    /// A preset region with an output needs no user interface at all (spec 04 §4.7), except for
    /// scrolling, which only the user can end.
    /// </summary>
    public bool IsSilent => Region != CaptureRegion.Interactive && Outputs != CaptureOutputs.None && !Scroll;
}

public sealed record PinCommand : Command
{
    /// <summary>Pin this text, always as text, never as a colour card (spec 04 §4.7).</summary>
    public string? Text { get; init; }
    public IReadOnlyList<string> Files { get; init; } = [];
    public PointI? Position { get; init; }
}

public enum Toggle
{
    On,
    Off,
    Flip,
}

/// <summary>Show, hide or toggle all pins.</summary>
public sealed record PinsCommand(Toggle Visible) : Command;

/// <summary>Destroy every pin of the current group.</summary>
public sealed record ClearGroupCommand : Command;

/// <summary>Move pins that cannot be reached on any screen back into view.</summary>
public sealed record RestorePinsCommand : Command;

public enum GroupAction
{
    New,
    Switch,
    Next,
    Close,
    Rename,
    /// <summary>Back to the group that was current before the last switch.</summary>
    Previous,
    /// <summary>Open the group manager window.</summary>
    Manager,
}

/// <summary>A pin group command (spec 04 §4.7). Name is the group; NewName only for a rename.</summary>
public sealed record GroupCommand(GroupAction Action, string Name = "", string NewName = "") : Command;

/// <summary>
/// Convert what is on the clipboard and paste it into the program in front (spec 03 §3.8): text
/// as a picture of it, or formatted text as plain text.
/// </summary>
public sealed record PasteConvertedCommand(bool AsImage) : Command;

/// <summary>Delete the capture record and the remembered regions.</summary>
public sealed record ClearHistoryCommand : Command;

/// <summary>Enable, disable or toggle the global hotkeys.</summary>
public sealed record HotkeysCommand(Toggle Enabled) : Command;

/// <summary>The click-through switch: the pin under the pointer, or all pins back to normal.</summary>
public sealed record ClickThroughCommand : Command;

public sealed record PreferencesCommand : Command;

/// <summary>Ask for a region and a delay, then capture (spec 04 §4.7).</summary>
public sealed record CustomCaptureCommand : Command;

/// <summary>Look for a newer release and always answer (spec 06 §6.7).</summary>
public sealed record CheckUpdatesCommand : Command;
/// <summary>A blank screen to draw on (spec 01 §1.9).</summary>
public sealed record WhiteboardCommand : Command
{
    /// <summary>The fill colour as 0xRRGGBB; white when not given.</summary>
    public uint Color { get; init; } = 0xFFFFFF;
    /// <summary>Only the display under the pointer.</summary>
    public bool CurrentScreen { get; init; }
}

public sealed record QuitCommand : Command;

/// <summary>Print the usage. Answered by the invoking process itself.</summary>
public sealed record HelpCommand : Command;

/// <summary>Print the version. Answered by the invoking process itself.</summary>
public sealed record VersionCommand : Command;

/// <summary>One command line: the settings file to start with, if given, and the command, if any.</summary>
public sealed record Invocation(string? ConfigPath, Command? Command);

/// <summary>The command-line interface (spec 04 §4.7).</summary>
public static class CommandLine
{
    public const string Usage = """
        Usage: ScreenShotX [--config PATH] <command> [options]

        Commands:
          capture                         Start a capture
            --area X Y W H                Preset region (physical pixels, primary screen's top-left is 0 0)
            --size W H                    Fixed size centred on the pointer
            --full                        All displays
            --screen                      The display under the pointer
            --last                        Region of the last successful capture
            --window                      The active window
            --delay SECONDS               Wait before freezing the screen (0-3600, may be fractional)
            -o, --output TARGETS          clipboard | pin | quick-save | file-dialog | file:PATH
                                          | ocr | print. Several targets joined with ';'
            --scroll                      Join what scrolls through the region into one tall picture
          custom-capture                  Ask for a region and a delay, then capture
          whiteboard                      A blank screen to draw on
            --color RRGGBB                Fill colour instead of white
            --screen                      Only the display under the pointer
          pin                             Pin the clipboard content
            --text TEXT                   Pin this text instead
            --file PATH [PATH...]         Pin these image files instead
            --pos X Y                     Top-left corner of the pin
          show-pins | hide-pins | toggle-pins
          restore-pins                    Move pins that are off every display back into view
          group new NAME                  Create a pin group and switch to it
          group switch NAME | group next | group previous
          group close NAME                Close a group and destroy its pins
          group rename OLD NEW
          group manager                   Open the window that renames, closes and reorders groups
          paste-as-image                  Paste the clipboard's text into the program in front, as a picture
          paste-as-text                   Paste the clipboard's formatted text there as plain text
          clear-group                     Destroy every pin in the current group
          clear-history                   Delete the capture history
          enable-hotkeys | disable-hotkeys | toggle-hotkeys
          click-through                   Toggle click-through on the pin under the pointer, or turn it off on all
          preferences                     Open the settings
          check-updates                   Look for a newer release
          quit
          --help, --version

        --config PATH names the settings file when the app starts; pins and history live next to it.
        """;

    /// <param name="args">The program's arguments.</param>
    /// <param name="baseDirectory">Directory relative paths are resolved against: the caller's, not the app's.</param>
    /// <param name="error">Why parsing failed, in English, for the log and the caller's console.</param>
    /// <returns>Null on a usage error.</returns>
    public static Invocation? Parse(IReadOnlyList<string> args, string baseDirectory, out string? error)
    {
        error = null;
        string? config = null;
        int i = 0;
        if (i < args.Count && args[i] == "--config")
        {
            if (i + 1 >= args.Count || args[i + 1].Length == 0 || !TryFullPath(args[i + 1], baseDirectory, out config))
            {
                error = "--config needs the path of a settings file";
                return null;
            }
            i += 2;
        }
        if (i >= args.Count) return new Invocation(config, null);

        var rest = new Reader(args, i + 1);
        Command? command = args[i] switch
        {
            "capture" => ParseCapture(rest, baseDirectory),
            "pin" => ParsePin(rest, baseDirectory),
            "whiteboard" => ParseWhiteboard(rest),
            "show-pins" => rest.End(new PinsCommand(Toggle.On)),
            "hide-pins" => rest.End(new PinsCommand(Toggle.Off)),
            "toggle-pins" => rest.End(new PinsCommand(Toggle.Flip)),
            "restore-pins" => rest.End(new RestorePinsCommand()),
            "group" => ParseGroup(rest),
            "clear-group" => rest.End(new ClearGroupCommand()),
            "paste-as-image" => rest.End(new PasteConvertedCommand(AsImage: true)),
            "paste-as-text" => rest.End(new PasteConvertedCommand(AsImage: false)),
            "clear-history" => rest.End(new ClearHistoryCommand()),
            "enable-hotkeys" => rest.End(new HotkeysCommand(Toggle.On)),
            "disable-hotkeys" => rest.End(new HotkeysCommand(Toggle.Off)),
            "toggle-hotkeys" => rest.End(new HotkeysCommand(Toggle.Flip)),
            "click-through" => rest.End(new ClickThroughCommand()),
            "preferences" => rest.End(new PreferencesCommand()),
            "custom-capture" => rest.End(new CustomCaptureCommand()),
            "check-updates" => rest.End(new CheckUpdatesCommand()),
            "quit" => rest.End(new QuitCommand()),
            "--help" or "-h" => rest.End(new HelpCommand()),
            "--version" => rest.End(new VersionCommand()),
            "--config" => rest.Fail("--config must come before the command"),
            _ => rest.Fail($"unknown command '{args[i]}'"),
        };
        error = rest.Error;
        return command is null ? null : new Invocation(config, command);
    }

    /// <summary>
    /// Splits a command line kept as one text (a hot corner's, spec 04 §4.7) into words. Words are
    /// separated by white space; double quotes keep a text with spaces together.
    /// </summary>
    public static string[] SplitWords(string line)
    {
        var words = new List<string>();
        var word = new System.Text.StringBuilder();
        bool quoted = false, started = false;
        foreach (char c in line)
        {
            if (c == '"') { quoted = !quoted; started = true; }
            else if (char.IsWhiteSpace(c) && !quoted)
            {
                if (started) words.Add(word.ToString());
                word.Clear();
                started = false;
            }
            else { word.Append(c); started = true; }
        }
        if (started) words.Add(word.ToString());
        return [.. words];
    }

    private static CaptureCommand? ParseCapture(Reader r, string baseDirectory)
    {
        var command = new CaptureCommand();
        var files = new List<string>();
        bool regionSet = false;

        bool SetRegion(string option)
        {
            if (regionSet) { r.Fail($"{option}: only one region option can be given"); return false; }
            regionSet = true;
            return true;
        }

        while (r.Next() is { } option)
        {
            switch (option)
            {
                case "--area":
                    if (!SetRegion(option) || r.Ints(option, 4) is not { } a) return null;
                    if (a[2] < 1 || a[3] < 1) return r.Fail<CaptureCommand>("--area needs a positive width and height");
                    command = command with { Region = CaptureRegion.Area, Area = new RectI(a[0], a[1], a[2], a[3]) };
                    break;
                case "--size":
                    if (!SetRegion(option) || r.Ints(option, 2) is not { } s) return null;
                    if (s[0] < 1 || s[1] < 1) return r.Fail<CaptureCommand>("--size needs a positive width and height");
                    command = command with { Region = CaptureRegion.Size, Area = new RectI(0, 0, s[0], s[1]) };
                    break;
                case "--full": if (!SetRegion(option)) return null; command = command with { Region = CaptureRegion.Full }; break;
                case "--screen": if (!SetRegion(option)) return null; command = command with { Region = CaptureRegion.Screen }; break;
                case "--last": if (!SetRegion(option)) return null; command = command with { Region = CaptureRegion.Last }; break;
                case "--window": if (!SetRegion(option)) return null; command = command with { Region = CaptureRegion.Window }; break;
                case "--scroll": command = command with { Scroll = true }; break;
                case "--delay":
                    if (!double.TryParse(r.Next(), NumberStyles.Float, CultureInfo.InvariantCulture, out double delay) ||
                        !double.IsFinite(delay) || delay < 0 || delay > 3600)
                        return r.Fail<CaptureCommand>("--delay needs a number of seconds from 0 to 3600");
                    command = command with { DelaySeconds = delay };
                    break;
                case "-o":
                case "--output":
                    if (r.Next() is not { } list) return r.Fail<CaptureCommand>($"{option} needs one or more targets");
                    var outputs = command.Outputs;
                    int targets = 0;
                    foreach (string item in list.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                    {
                        targets++;
                        switch (item)
                        {
                            case "clipboard": outputs |= CaptureOutputs.Clipboard; break;
                            case "pin": outputs |= CaptureOutputs.Pin; break;
                            case "quick-save": outputs |= CaptureOutputs.QuickSave; break;
                            case "file-dialog": outputs |= CaptureOutputs.FileDialog; break;
                            case "ocr": outputs |= CaptureOutputs.Ocr; break;
                            case "print": outputs |= CaptureOutputs.Print; break;
                            default:
                                if (!item.StartsWith("file:", StringComparison.Ordinal) || item.Length == 5)
                                    return r.Fail<CaptureCommand>($"unknown output target '{item}'");
                                if (!TryFullPath(item[5..], baseDirectory, out string path))
                                    return r.Fail<CaptureCommand>($"invalid file path '{item[5..]}'");
                                // The same target named twice runs once.
                                if (!files.Contains(path, StringComparer.OrdinalIgnoreCase)) files.Add(path);
                                outputs |= CaptureOutputs.File;
                                break;
                        }
                    }
                    if (targets == 0) return r.Fail<CaptureCommand>($"{option} needs one or more targets");
                    command = command with { Outputs = outputs };
                    break;
                default:
                    return r.Fail<CaptureCommand>($"unknown option '{option}' for capture");
            }
        }
        return command with { Files = files };
    }

    private static WhiteboardCommand? ParseWhiteboard(Reader r)
    {
        var command = new WhiteboardCommand();
        while (r.Next() is { } option)
        {
            switch (option)
            {
                case "--color":
                    if (ParseColor(r.Next()) is not { } color) return r.Fail<WhiteboardCommand>("--color needs a colour as RRGGBB, for example 202020");
                    command = command with { Color = color };
                    break;
                case "--screen": command = command with { CurrentScreen = true }; break;
                default:
                    return r.Fail<WhiteboardCommand>($"unknown option '{option}' for whiteboard");
            }
        }
        return command;
    }

    /// <summary>Six hexadecimal digits, with or without a leading #.</summary>
    public static uint? ParseColor(string? text)
    {
        if (text is null) return null;
        var digits = text.AsSpan().Trim();
        if (digits.StartsWith("#")) digits = digits[1..];
        return digits.Length == 6 && uint.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out uint rgb) ? rgb : null;
    }

    private static Command? ParseGroup(Reader r)
    {
        string? verb = r.Next();
        (GroupAction Action, int Names)? form = verb switch
        {
            "new" => (GroupAction.New, 1),
            "switch" => (GroupAction.Switch, 1),
            "next" => (GroupAction.Next, 0),
            "close" => (GroupAction.Close, 1),
            "rename" => (GroupAction.Rename, 2),
            "previous" => (GroupAction.Previous, 0),
            "manager" => (GroupAction.Manager, 0),
            _ => null,
        };
        if (form is not { } f)
            return r.Fail(verb is null ? "group needs new, switch, next, previous, close, rename or manager" : $"unknown group command '{verb}'");

        var names = new string[2] { "", "" };
        for (int i = 0; i < f.Names; i++)
        {
            // A name is taken as it is, whatever it starts with; only an empty one is refused.
            if (r.Next() is not { } name || PinManifest.NormalizeGroupName(name).Length == 0)
                return r.Fail(f.Names == 2 ? "group rename needs the old and the new name" : $"group {verb} needs a name");
            names[i] = PinManifest.NormalizeGroupName(name);
        }
        return r.End(new GroupCommand(f.Action, names[0], names[1]));
    }

    private static PinCommand? ParsePin(Reader r, string baseDirectory)
    {
        var command = new PinCommand();
        bool sourceSet = false;
        while (r.Next() is { } option)
        {
            switch (option)
            {
                case "--text":
                    if (sourceSet) return r.Fail<PinCommand>("only one of --text and --file can be given");
                    // The text is taken as it is, even when it starts with "--".
                    if (r.Next() is not { } text) return r.Fail<PinCommand>("--text needs the text");
                    command = command with { Text = text };
                    sourceSet = true;
                    break;
                case "--file":
                    if (sourceSet) return r.Fail<PinCommand>("only one of --text and --file can be given");
                    var files = new List<string>();
                    while (r.Peek() is { } next && !next.StartsWith("--", StringComparison.Ordinal))
                    {
                        string raw = r.Next()!;
                        if (!TryFullPath(raw, baseDirectory, out string full))
                            return r.Fail<PinCommand>($"invalid file path '{raw}'");
                        files.Add(full);
                    }
                    if (files.Count == 0) return r.Fail<PinCommand>("--file needs at least one path");
                    command = command with { Files = files };
                    sourceSet = true;
                    break;
                case "--pos":
                    if (r.Ints(option, 2) is not { } p) return null;
                    command = command with { Position = new PointI(p[0], p[1]) };
                    break;
                default:
                    return r.Fail<PinCommand>($"unknown option '{option}' for pin");
            }
        }
        return command;
    }

    private static bool TryFullPath(string raw, string baseDirectory, out string full)
    {
        full = "";
        if (string.IsNullOrWhiteSpace(raw) || raw.Contains('\0')) return false;
        try
        {
            full = Path.GetFullPath(raw, baseDirectory);
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>Walks the words after the command name and remembers the first error.</summary>
    private sealed class Reader(IReadOnlyList<string> args, int start)
    {
        private int _next = start;

        public string? Error { get; private set; }

        public string? Next() => _next < args.Count ? args[_next++] : null;

        public string? Peek() => _next < args.Count ? args[_next] : null;

        /// <summary>The command takes no options: anything left over is an error.</summary>
        public Command? End(Command command) => Peek() is { } extra ? Fail($"unexpected argument '{extra}'") : command;

        public T? Fail<T>(string message) where T : class
        {
            Error ??= message;
            return null;
        }

        public Command? Fail(string message) => Fail<Command>(message);

        /// <summary>Whole numbers of physical pixels (spec 04 §4.7).</summary>
        public int[]? Ints(string option, int count)
        {
            var values = new int[count];
            for (int k = 0; k < count; k++)
                if (!int.TryParse(Next(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out values[k]))
                    return Fail<int[]>($"{option} needs {count} whole numbers of pixels");
            return values;
        }
    }
}
