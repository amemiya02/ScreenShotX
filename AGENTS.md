# Working rules

This file is for coding assistants and collaborators working in this repository. Read all of it before you start.

## What the project is

ScreenShotX is an independently developed screenshot-and-pin tool, functionally modeled on Snipaste 2 (called "the reference product" in the docs). It targets macOS and Windows only. Each platform is implemented with native technology, with no shared code.

## Platform split

The repository is driven by two development lines, each on its own machine:

| Line | Machine | Owned paths |
|---|---|---|
| macOS | Mac | `macos/`, `docs/platform/macos.md`, `docs/platform/macos-manual-test.md`, `docs/observation-checklist.md`, and files in `docs/observations/` whose name starts with `macos-` |
| Windows | Windows PC | `windows/`, `docs/platform/windows.md`; may add `windows-*.md` files in `docs/observations/` |

First work out which machine you are on, then touch only the paths you own. On Windows do not change `macos/`; on the Mac do not change `windows/`. You can neither build nor verify the other platform's code.

The shared paths `docs/spec/`, `docs/README.md`, `README.md` and `AGENTS.md` can be changed by both lines; the rules are in the next section.

## The spec is the only source of truth

- `docs/spec/` describes the product's behavior, and both platforms implement from it. When in doubt about a behavior, check the spec first. If the spec does not cover it, or marks it `[to verify]`, do not guess one and quietly implement it.
- To change or add behavior: change the spec first, then the code, in the same commit or the same PR.
- When changing the spec, describe only behavior, not one platform's implementation details. Implementation details go into the matching `docs/platform/*.md`.
- If a behavior exists on only one platform, or the two platforms differ on purpose, mark the platform explicitly in the spec; do not leave it visible only in the code.
- When you confirm a `[to verify]` item by observation on your platform, write the result back into the spec and change the tag to `[observed]`, naming the platform and the reference product version, for example `[observed macOS 2.11.3]`.
- The meaning of the source tags (`[docs]`, `[changelog]`, `[observed]`, `[to verify]`, `[decision]`) is in `docs/README.md`. Every new entry must carry a tag.

## Information boundary

The reference product's license forbids reverse engineering, decompiling and disassembling. Therefore:

- Allowed: read its public documentation and changelog; run it as an ordinary user and observe its UI and behavior; read the config and logs it writes in the user's home folder.
- Not allowed: load its executable or libraries into any disassembler, decompiler, debugger or injection tool; extract or reuse its icons, sounds, translation files or UI text.
- The repository holds no files of the reference product, including screenshots that show its full UI. When its UI needs recording, describe it in words.
- The free edition of the reference product 2.x is for personal, non-commercial use only.

## Collaboration conventions

- Shared data formats (settings, pin manifest, annotation data) must be identical on both platforms. The format definitions live under `docs/spec/`. To change a format, change the definition first and say "affects the other platform" in the commit message.
- Commit messages start with the platform: `macos:`, `windows:`, `spec:`, `docs:`.
- One commit touches one platform plus the spec changes it needs, so the other line can see which spec changes it has to follow.
- Before starting work, pull the latest code and read through the changes to `docs/spec/` since last time.
- Do not commit build products, personal IDE settings, signing certificates or keys.

## Writing docs

- Documentation, code comments and commit messages are written in English.
- `README.zh-CN.md` is the Simplified Chinese version of `README.md`, and the only Chinese document. Change both in the same commit and keep their structure identical.
- Pictures for the READMEs live in `docs/assets/`. Screenshots show only ScreenShotX over made-up content: nothing from a real desktop, and nothing of the reference product.
- Shortcut notation: `Mod` is the primary modifier key, ⌘ on macOS and Ctrl on Windows.
