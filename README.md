# ScreenShotX

A screenshot-and-pin tool: capture the screen, annotate, and pin images or text as small always-on-top windows that float on the screen. Functionally modeled on Snipaste 2; the code, icons, name and UI text are all our own.

## Status

The behavior spec is in its first draft. The macOS app exists and runs; the Windows app has not been started.

| Part | Status |
|---|---|
| Behavior spec | First draft complete. Interactive observation on macOS is partly done, with results in [docs/observations/macos-reference-2.11.3.md](docs/observations/macos-reference-2.11.3.md); about 35 items are still `[to verify]`, listed in [docs/observation-checklist.md](docs/observation-checklist.md) |
| macOS implementation | Builds and runs as a menu-bar app: capture with history replay and whiteboard, annotation, pins with groups, text recognition, hot corners. Exercised end to end on a single display; multi-display, trackpad and input-method behavior are not yet checked; see [docs/platform/macos.md](docs/platform/macos.md) |
| Windows implementation | Not started; handover notes in [docs/platform/windows.md](docs/platform/windows.md) |

## Layout

```
docs/
  README.md                 spec overview, source tags, information boundary
  spec/                     behavior spec shared by both platforms
  observations/             first-hand observation logs of the reference product
  platform/macos.md         macOS implementation notes
  platform/windows.md       Windows implementation notes and handover guide
  observation-checklist.md  items still to be observed on macOS
macos/                      macOS app (Swift + AppKit)
windows/                    Windows app (C# + .NET), not created yet
AGENTS.md                   working rules for coding assistants and collaborators
```

Each platform has its own native implementation, with no shared code. What is shared is the behavior spec, the data formats and the test cases in `docs/spec/`.

## Where to start

- Working on Windows: read [AGENTS.md](AGENTS.md), then [docs/platform/windows.md](docs/platform/windows.md).
- Working on macOS: read [AGENTS.md](AGENTS.md), then [docs/platform/macos.md](docs/platform/macos.md).
- To understand the product's behavior: start at [docs/README.md](docs/README.md).

## License

No open-source license has been chosen yet. Until one is, all rights to the contents of this repository are reserved.
