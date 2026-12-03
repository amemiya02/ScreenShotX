# ScreenShotX behavior spec

ScreenShotX is an independently developed screenshot-and-pin tool, functionally modeled on Snipaste 2 (called "the reference product" below). This folder is the single source of behavior that both platform implementations follow: change the spec first, then the code.

## Scope

- Platforms: macOS (first) and Windows (later, implemented from the same spec by a separate development line).
- Tech stack: Swift + AppKit on macOS; C# + .NET on Windows. The two share this spec, the data formats and the test cases, not code.
- Code, icons, name and UI text are all our own; no resources of the reference product are reused.

## Sources and boundaries

The reference product's license forbids reverse engineering, decompiling and disassembling the software. This spec uses only the following sources:

| Tag | Source |
|---|---|
| `[docs]` | The reference product's public documentation (basic usage, shortcuts, advanced settings, command line, Pro comparison, troubleshooting) |
| `[changelog]` | The reference product's public changelog (v1.0 to v2.11.3). It is a scattered per-version record, and early behavior may have been changed by later versions, so these entries are less reliable than `[docs]`; confirm by observation before implementing |
| `[observed]` | UI and behavior seen by running the 2.11.3 free edition on macOS as an ordinary user, plus the config and logs it writes in the user's home folder. Entries confirmed during interactive observation name the platform and version, as `[observed macOS 2.11.3]`; the record is in [observations/macos-reference-2.11.3.md](observations/macos-reference-2.11.3.md) |
| `[to verify]` | Details the docs do not make clear and that need hands-on confirmation; see [observation-checklist.md](observation-checklist.md) |
| `[decision]` | ScreenShotX's own decision, unrelated to or deliberately different from the reference product |

What has not been done and will not be done: loading the reference product's executable into a disassembler or decompiler, or extracting its translation files, icons or sounds.

## Document index

| File | Content |
|---|---|
| [spec/01-capture.md](spec/01-capture.md) | Capture: triggers, selection, window and UI element detection, magnifier, color picking, capture history, whiteboard, text recognition |
| [spec/02-annotation.md](spec/02-annotation.md) | Annotation: tools, modifier key behavior, text, re-editing, palette, toolbar |
| [spec/03-pin.md](spec/03-pin.md) | Pin: content sources, window operations, close and destroy, groups, backup and restore |
| [spec/04-commands-hotkeys.md](spec/04-commands-hotkeys.md) | Global hotkeys, built-in key table, command-line interface, tray |
| [spec/05-settings-output.md](spec/05-settings-output.md) | Settings, config file, output formats and file naming |
| [spec/06-nonfunctional.md](spec/06-nonfunctional.md) | Performance targets, multiple displays and DPI, permissions, data storage |
| [observation-checklist.md](observation-checklist.md) | Items that still need hands-on observation (maintained by the macOS line) |
| [observations/macos-reference-2.11.3.md](observations/macos-reference-2.11.3.md) | First-hand observation log of the reference product 2.11.3 on macOS |
| [observations/windows-reference-2.11.3.md](observations/windows-reference-2.11.3.md) | First-hand observation log of the reference product 2.11.3 on Windows (capture screen, initial state only) |
| [platform/macos.md](platform/macos.md) | macOS tech stack, toolchain and milestones |
| [platform/macos-manual-test.md](platform/macos-manual-test.md) | Hands-on test pass for the macOS app |
| [platform/windows.md](platform/windows.md) | Windows tech stack, state and milestones |

Working rules and the split between the two development lines are in `AGENTS.md` at the repository root.

## Notation

- `Mod`: the primary modifier key, ⌘ on macOS and Ctrl on Windows. The reference product's docs write Ctrl; for the Mac version it is replaced by ⌘ throughout.
- Tier: `Free` / `Pro` says whether a feature belongs to the free or the Pro edition of the reference product. It is only used to describe the source. Whether ScreenShotX will have editions is not decided.
- Priority: `P0` the minimal usable loop (hotkey → frozen capture → selection → copy / save / pin); `P1` needed for daily use; `P2` advanced features. Priorities are first-draft suggestions and can change.

## Current status

- All documentation sources have been read and written into the spec.
- The non-intrusive observations are done (app metadata, structure of the config and history folders, timings in the log).
- Interactive observation on macOS (the parts that take over the screen) is partly done: the capture screen, the annotation toolbar, pin placement and context menu, the tray menu, and every preferences page with its defaults. Results are in [observations/macos-reference-2.11.3.md](observations/macos-reference-2.11.3.md) and folded into the spec as `[observed macOS 2.11.3]`. The remaining items are listed in the observation checklist.
