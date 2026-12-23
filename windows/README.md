# ScreenShotX for Windows

Native Windows implementation. What it does is defined by `docs/spec/`; how it does it, and what
is not done yet, is in `docs/platform/windows.md`. This file is about working on it: how the
code is laid out, how to build, check and measure it, and what has and has not been verified.

## Layout

```
ScreenShotX.slnx
Directory.Build.props   Rules for every project: warnings stop the build, analyzers are on
BannedSymbols.txt       Calls that caused bugs here and are not allowed again, with the reason
src/
  ScreenShotX.Core/     Everything that can be decided without a window: geometry, selection,
                        annotations and undo, joining a scrolled page, image kernels, PNG, the
                        formats of the settings and the pin manifest, command line, update rules
  ScreenShotX.App/      The program: tray, shortcuts, commands, clipboard, files, updates
    Capture/            Reading the screen, the capture windows, annotating, scrolling capture,
                        history, text recognition, printing
    Pin/                Pin windows, what can be pinned, pins on disk, groups, animated pictures
    Fluent/             The WinUI side: preferences and the small dialogs
    SelfTest*.cs        The self-test, compiled in only with -p:SelfTest=true
tests/
  ScreenShotX.Core.Tests/   Unit and property tests
  ScreenShotX.App.Tests/    Tests that need Windows: files, codecs, windows, text recognition
  ScreenShotX.Benchmarks/   Timings of the hot paths
tools/
  package.ps1           Builds the release zip and prints its SHA-256
  smoke-test.ps1        Drives a published build with real mouse and keyboard input
```

## Build and run

Needs the .NET 11 SDK and the Visual Studio C++ build tools (for the NativeAOT linker).

```
dotnet publish windows/src/ScreenShotX.App -c Release -o <output directory outside the repo>
```

The result is a folder with `ScreenShotX.exe` and the Windows App SDK files that the preferences
window loads when it is first opened. There is no installer and the exe is not signed, so
SmartScreen may warn on the first start. A release zip is made with:

```
pwsh windows/tools/package.ps1 -Out <directory outside the repo>
```

It builds the version of the project file and prints the zip's SHA-256. GitHub shows the same
value as the asset's digest once the zip is part of a release; a running copy checks its download
against that, so compare the two after uploading. The script uploads nothing.

Only one instance runs per user: a second start hands its command to the first. `--help` lists the
commands (spec 04 §4.7).

## Check

```
dotnet test windows/tests/ScreenShotX.Core.Tests
dotnet test windows/tests/ScreenShotX.App.Tests
```

Both run in CI, with the build and its analyzers. Two more checks need a desktop:

**Self-test.** A build with `-p:SelfTest=true` has one more command:

```
ScreenShotX.exe --selftest <directory> [--clipboard] [--only pins|windows|scroll]
```

It drives the real capture, annotation, pin and preferences code on the live desktop and writes
`report.txt` and pictures of every screen into the directory. It covers the screen for a moment
several times, so leave the mouse and keyboard alone; with `--clipboard` it overwrites the
clipboard. The pictures show whatever is on the desktop: keep the directory outside the
repository. It uses pins and settings of its own.

**Smoke test.** `pwsh windows/tools/smoke-test.ps1 -Exe <published exe> -Dir <empty directory>`
presses real keys and moves the real mouse for about fifteen seconds. It needs a screen of at least
1920×1080 at 100 % and no other running ScreenShotX.

## Benchmarks

```
dotnet publish windows/tests/ScreenShotX.Benchmarks -c Release -r win-x64 -o <directory outside the repo>
<directory>/ScreenShotX.Benchmarks.exe
```

Measure the published program only. NativeAOT compiles for a baseline without AVX, so what is fast
under `dotnet run` can be slow in what is shipped; 256-bit vectors are banned for that reason. Every
line gives the median, the 90th percentile and the memory allocated per run.

## Files the program keeps

Next to the settings file, which is `%APPDATA%\ScreenShotX\settings.json` or the one given with
`--config`:

| File | Content |
|---|---|
| `settings.json` | Settings that differ from the defaults (spec 05 §5.5). Saved by hand, it applies at once |
| `toolstyles.json` | The style last used with each annotation tool |
| `regions.txt` | Regions of earlier captures |
| `update-check.txt` | When the last update check got an answer |
| `pins\` | `manifest.json` and one picture per pin (spec 03 §3.10) |
| `snips\` | Capture history: the frozen screen, its region, its annotations |

The log is always `%APPDATA%\ScreenShotX\logs\screenshotx.log`. It holds no window titles, no text
and nothing of what was captured; an error in it can name the path of a file.
