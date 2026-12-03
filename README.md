<div align="center">

<img src="docs/assets/icon.png" width="128" height="128" alt="ScreenShotX icon">

# ScreenShotX

**Capture the screen, mark it up, and pin it on top of everything else.**

A native screenshot-and-pin tool for macOS and Windows.

[![CI](https://github.com/amemiya02/ScreenShotX/actions/workflows/ci.yml/badge.svg)](https://github.com/amemiya02/ScreenShotX/actions/workflows/ci.yml)
[![Platform](https://img.shields.io/badge/platform-macOS%2014%2B%20%7C%20Windows%2010%2B-blue)](#platform-support)
[![Swift](https://img.shields.io/badge/Swift-6-F05138?logo=swift&logoColor=white)](macos/)
[![.NET](https://img.shields.io/badge/.NET-11-512BD4?logo=dotnet&logoColor=white)](windows/)
[![Status](https://img.shields.io/badge/status-alpha-orange)](#project-status)
[![Release](https://img.shields.io/github/v/release/amemiya02/ScreenShotX)](https://github.com/amemiya02/ScreenShotX/releases/latest)
[![Last commit](https://img.shields.io/github/last-commit/amemiya02/ScreenShotX)](https://github.com/amemiya02/ScreenShotX/commits/main)
[![License](https://img.shields.io/badge/license-MIT-green)](LICENSE)
[![Stars](https://img.shields.io/github/stars/amemiya02/ScreenShotX?style=flat)](https://github.com/amemiya02/ScreenShotX/stargazers)

**English** · [简体中文](README.zh-CN.md)

<img src="docs/assets/macos-capture.png" width="820" alt="The capture screen on macOS: a selected region with a rectangle, an arrow, text, step numbers, a mosaic and a highlighter stroke, and the toolbar below it">

</div>

## What it does

Press a hotkey and the screen freezes. Drag out a region, or click the window under the pointer. Draw on it, then copy it, save it, or pin it: a pin is a small borderless window that stays above every other window until you close it. Text, colors and images from the clipboard can be pinned the same way.

## Features

**Capture**

- Freezes every display at once; a region can span displays.
- Offers the window under the pointer as the region; Tab switches to individual buttons and fields.
- Magnifier with pixel position and color value; `C` copies the color.
- Pixel-level control from the keyboard: move, grow and shrink the region one point at a time.
- Capture history: `,` and `.` step back and forward through earlier captures, region and annotations included.
- Silent captures from the command line, to the clipboard, a file or a pin.

**Annotate**

- Rectangle, ellipse, line, arrow, pencil, marker, mosaic, blur, text, step numbers and eraser.
- Undo and redo; stroke size with the wheel; color presets.
- What you see is what is saved: one renderer draws the preview and the output.

**Pin**

- Pin a capture where it was taken, or pin the clipboard: images, text, color values, image files.
- Move, zoom, change opacity, rotate, flip, shrink to a thumbnail, make click-through.
- Close and bring back; hide and show all; pins survive a restart.
- Annotate a pin, and sort pins into groups.

**Everything else**

- Lives in the menu bar (macOS) or the tray (Windows). No main window, no dock icon.
- Interface in English and Simplified Chinese; it follows the system by default and can be switched without a restart.
- Configurable global hotkeys, a command line for scripting, and a JSON settings file that can be edited by hand.
- A whiteboard to draw on, and hot corners that run a command.
- Text recognition in a region, done on the device; on macOS also QR codes and barcodes.
- Printing of a capture or a pin.
- Updates are checked for and, when you choose, installed in place: the new version is downloaded, checked and started.
- Nothing leaves the machine. The only network requests are the optional update check and, when you choose to install it, the download of the new version.

## Screenshots

The screenshots show the macOS app.

| Pins floating over other windows | Settings |
|---|---|
| <img src="docs/assets/macos-pins.png" alt="Three pins over a window: an annotated capture, a text note and a color card"> | <img src="docs/assets/macos-settings.png" width="360" alt="The hotkeys page of the settings window"> |

## Platform support

Each platform has its own native implementation; the two share a behavior spec and data formats, not code.

| | macOS | Windows |
|---|---|---|
| System | macOS 14 or later | Windows 10 2004 or later, x64 |
| Built with | Swift 6, AppKit, ScreenCaptureKit | C# on .NET 11 (NativeAOT), Win32, Direct2D |
| Region capture, window detection, magnifier | ✅ | ✅ |
| UI element detection | ✅ | ✅ |
| Basic annotation tools | ✅ | ✅ |
| Step numbers, eraser | ✅ | ✅ |
| Pins: zoom, opacity, rotate, flip, thumbnail, click-through | ✅ | ✅ |
| Pin groups, annotating a pin | ✅ | ✅ |
| Capture history | ✅ | ✅ |
| Whiteboard, hot corners, update check | ✅ | ✅ |
| Text recognition, printing, installing updates in place | ✅ | ✅ |
| QR codes and barcodes | ✅ | — |
| Command line, hotkeys, settings window | ✅ | ✅ |

The full lists, including what is not done, are in [docs/platform/macos.md](docs/platform/macos.md) and [docs/platform/windows.md](docs/platform/windows.md).

## Getting started

### Download (macOS)

1. Download `ScreenShotX-<version>-macos.zip` from the [latest release](https://github.com/amemiya02/ScreenShotX/releases/latest), unzip it and move `ScreenShotX.app` to the Applications folder. It runs on Apple silicon and Intel Macs with macOS 14 or later.
2. The app is not notarized by Apple yet, so the first launch is blocked. Open System Settings → Privacy & Security, scroll down and choose **Open Anyway**.
3. Press the capture hotkey and grant the permission described below.

Later versions install themselves: the menu's **Check for Updates…** offers "Install and Restart", which downloads the new version, checks it and starts it. After an update macOS asks for the Screen Recording permission again. If the switch for ScreenShotX is already on and the app still reports no permission, select ScreenShotX in that list, remove it with −, then add it again with + or grant the permission again on the next capture.

### Download (Windows)

1. Download `ScreenShotX-<version>-windows-x64.zip` from the [latest release](https://github.com/amemiya02/ScreenShotX/releases/latest) and unzip it anywhere. It needs Windows 10 2004 or later, x64, and no installer.
2. Run `ScreenShotX.exe` from that folder (keep the files next to it together); an icon appears in the tray. The file is not signed, so Windows SmartScreen may warn on the first start: choose **More info**, then **Run anyway**.
3. Press `F1` to capture. If another program already holds `F1` or `F3`, the app says so; pick other keys under Preferences → Hotkeys.

Later versions install themselves: when the update check finds a newer release, the app offers to install it and restart. It downloads the new version, checks its SHA-256 digest against the one the release lists and its version number, puts its files in place of the program's and starts it; if anything fails, the running version stays as it was. A copy that cannot replace itself, for example one that runs as administrator, opens the download page instead. Version 0.1.0 came before this, so a copy of 0.1.0 is updated by replacing the file by hand.

### Build on macOS

Needs macOS 14 or later and Xcode 16 or later (Swift 6).

```sh
git clone https://github.com/amemiya02/ScreenShotX.git
cd ScreenShotX/macos
Scripts/bundle.sh release
open build/ScreenShotX.app
```

On the first capture macOS asks for the **Screen Recording** permission. Grant it under System Settings → Privacy & Security, then quit and reopen the app. UI element detection also needs the **Accessibility** permission; everything else works without it.

`F1` and `F3` are media keys on a Mac keyboard unless "Use F1, F2, etc. keys as standard function keys" is on. Hold `Fn`, or pick other keys under Settings → Hotkeys.

### Build on Windows

Needs the .NET 11 SDK and the Visual Studio C++ build tools.

```sh
git clone https://github.com/amemiya02/ScreenShotX.git
cd ScreenShotX
dotnet publish windows/src/ScreenShotX.App -c Release -o <output folder>
```

Run `ScreenShotX.exe`; an icon appears in the tray. More in [windows/README.md](windows/README.md).

## Usage

### Global hotkeys

`Mod` is ⌘ on macOS and Ctrl on Windows. All of them can be changed.

| Action | Default |
|---|---|
| Capture | `F1` |
| Capture and copy as soon as a region is chosen | `Mod+F1` |
| Custom capture: enter a position, size and delay | `Shift+F1` |
| Pin the clipboard, or bring back the last closed pin | `F3` |
| Hide / show all pins | `Shift+F3` |
| Switch pin group | `Mod+F3` |

### During a capture

| Key | Action |
|---|---|
| `Enter`, `Mod+C`, double-click | Copy the region |
| `Mod+T`, middle click | Pin the region where it is |
| `Mod+S` / `Shift+Mod+S` | Save as… / quick save |
| Arrow keys | Move the region by one point |
| `Mod` / `Shift` + arrow | Grow / shrink one edge |
| `C` | Copy the color under the pointer |
| `,` / `.` | Earlier / later capture |
| Right click | Choose again; once more to leave |
| `Esc` | Leave |

### On a pin

| Input | Action |
|---|---|
| Drag | Move |
| Wheel | Zoom |
| `Mod` + wheel | Opacity |
| `1` / `2`, `3` / `4` | Rotate, flip |
| `Shift` + double-click | Thumbnail |
| `Esc`, double-click | Close (the pin hotkey brings it back) |
| `Shift+Esc` | Destroy |
| Right click | Menu |

The complete key table is in [docs/spec/04-commands-hotkeys.md](docs/spec/04-commands-hotkeys.md).

### Command line

The app's own executable is also its command-line client. While the app runs, a second launch hands over its command and exits.

```sh
screenshotx capture                                   # start a capture
screenshotx capture --full -o clipboard               # copy all displays, showing nothing
screenshotx capture --area 100 100 400 300 -o file:shot.png
screenshotx capture --delay 3 -o pin                  # pin what is selected, 3 s from now
screenshotx pin --text "Remember the milk" --pos 100 100
screenshotx toggle-pins
```

On macOS the executable is `ScreenShotX.app/Contents/MacOS/ScreenShotX`; on Windows it is `ScreenShotX.exe`. `--help` lists every command.

## How the project is built

- **Spec first.** [docs/spec/](docs/spec/) describes the product's behavior, and both platforms implement from it. A behavior change goes into the spec before, or together with, the code. Every entry carries a tag that says where it comes from.
- **Two native apps, no shared code.** What is shared is the spec and the data formats: settings, pin manifest and annotation data are identical on both platforms.
- **Tested logic.** On each platform, whatever can be decided without a window lives in a core library with unit tests.

```
docs/
  spec/            behavior spec shared by both platforms
  platform/        implementation notes per platform
macos/             macOS app (Swift, AppKit)
windows/           Windows app (C#, .NET)
AGENTS.md          working rules for contributors and coding assistants
```

## Project status

Alpha. Both apps run and cover the daily loop of capture, annotate, pin. Each has been exercised on one machine with a single display; setups with several displays at different scale factors have not been checked yet. What has and has not been verified is written down per platform: [macOS](docs/platform/macos.md), [Windows](docs/platform/windows.md).

## Contributing

Issues and pull requests are welcome. Before you start:

1. Read [AGENTS.md](AGENTS.md). It holds the rules for the platform split, the spec and commit messages.
2. Start from the spec overview in [docs/README.md](docs/README.md), then the notes for your platform.
3. For a behavior change, change `docs/spec/` in the same pull request.

## License

ScreenShotX is released under the [MIT License](LICENSE).
