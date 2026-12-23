<div align="center">

<img src="docs/assets/icon.png" width="128" height="128" alt="ScreenShotX icon">

# ScreenShotX

**Capture the screen, mark it up, and pin it on top of everything else.**

A native screenshot-and-pin tool for macOS and Windows.

[![CI](https://github.com/amemiya02/ScreenShotX/actions/workflows/ci.yml/badge.svg)](https://github.com/amemiya02/ScreenShotX/actions/workflows/ci.yml)
[![Release](https://img.shields.io/github/v/release/amemiya02/ScreenShotX)](https://github.com/amemiya02/ScreenShotX/releases/latest)
[![License](https://img.shields.io/badge/license-MIT-green)](LICENSE)

**English** · [简体中文](README.zh-CN.md)

<img src="docs/assets/macos-capture.png" width="820" alt="The capture screen on macOS: a selected region with annotations and the toolbar below it">

</div>

## Features

- **Capture:** freezes every display; pick a region or the window under the pointer; magnifier with color values; keyboard control to the pixel; capture history. On Windows, scrolling capture joins a long page into one picture.
- **Annotate:** shapes, arrows, pencil, marker, mosaic, blur, text, step numbers, eraser, with undo and redo.
- **Pin:** keep a capture, text, a color or an image from the clipboard on top of all windows; zoom, rotate, change opacity, click through, group; pins survive a restart.
- **Also:** text and QR code recognition, whiteboard, hot corners, printing, a command line, in-place updates. English and Simplified Chinese interface. Nothing leaves the machine except the optional update check.

## Install

Download the zip for your platform from the [latest release](https://github.com/amemiya02/ScreenShotX/releases/latest).

**macOS 14 or later** (Apple silicon and Intel): unzip and move `ScreenShotX.app` to Applications. The app is not notarized yet, so allow the first launch under System Settings → Privacy & Security → **Open Anyway**. On the first capture, grant **Screen Recording** in the same place, then reopen the app. If, after an update, the switch is on but the app still reports no permission, remove ScreenShotX from the list with −, then add it again with +.

**Windows 10 2004 or later, x64:** unzip anywhere and run `ScreenShotX.exe`; an icon appears in the tray. If SmartScreen warns, choose **More info** → **Run anyway**.

Later versions are installed from the app's update check.

## Usage

| Action | Default hotkey |
|---|---|
| Capture | `F1` |
| Pin the clipboard, or bring back the last closed pin | `F3` |
| Hide / show all pins | `Shift+F3` |

During a capture: `Enter` copies, `Mod+T` pins, `Mod+S` saves, `Esc` leaves. On Windows, `L` starts a scrolling capture of the selection and `H` lists all keys. `Mod` is ⌘ on macOS and Ctrl on Windows. On a Mac keyboard, hold `Fn` for `F1`, or change the hotkeys in the settings. All keys are listed in [docs/spec/04-commands-hotkeys.md](docs/spec/04-commands-hotkeys.md).

The executable is also a command-line client (`--help` lists the commands):

```sh
ScreenShotX capture --area 100 100 400 300 -o file:shot.png
ScreenShotX pin --text "Remember the milk" --pos 100 100
```

## Build

```sh
# macOS (Xcode 16 or later)
cd macos && Scripts/bundle.sh release && open build/ScreenShotX.app

# Windows (.NET 11 SDK, Visual Studio C++ build tools)
dotnet publish windows/src/ScreenShotX.App -c Release -o <output folder>
```

## Contributing

The two platforms are separate native apps that share a behavior spec, [docs/spec/](docs/spec/), but no code. Read [AGENTS.md](AGENTS.md) before you start. Implementation notes and status are in [docs/platform/macos.md](docs/platform/macos.md) and [docs/platform/windows.md](docs/platform/windows.md).

## License

[MIT](LICENSE)
