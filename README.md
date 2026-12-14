# unity-webplayer-reborn

An open-source reimplementation of the Unity Web Player in C# (.NET 10).

Point it at a `.unity3d` bundle and it unpacks the assets, loads the game's managed assemblies on modern .NET, and runs them against a reimplemented `UnityEngine` shim with OpenGL, OpenAL, and BepuPhysics backends. No Unity binaries are included in the repository, and this project is not affiliated with Unity Technologies.

> Cross-platform across macOS, Windows, and Linux (renamed from `unity-webplayer-silicon` to reflect this — see [#128](https://github.com/niketh-keshavan/unity-webplayer-silicon/issues/128)).

## History

In the late 2000s and early 2010s, many rich games on the web ran inside browser plugins. Adobe Flash was the best known. The Unity Web Player did the same job for 3D games built in Unity, loading `.unity3d` files embedded in web pages. Portals such as Kongregate, Miniclip and Nitrome hosted thousands of these games between them.

Both plugins depended on NPAPI (used by Firefox, Chrome, Safari and Opera) or ActiveX (used by Internet Explorer). Browsers then removed plugin support. Chrome disabled NPAPI by default in April 2015 and removed it in Chrome 45 in September 2015. Firefox dropped every NPAPI plugin except Flash in Firefox 52, released in March 2017. Microsoft Edge never supported them. Unity announced in 2015 that the Web Player was being deprecated and dropped it with Unity 5.4 in 2016, in favour of WebGL builds. Adobe ended Flash support on 31 December 2020 and began blocking Flash content in January 2021.

Flash content has emulators and preservation projects. Unity Web Player games mostly do not, and most were never rebuilt for WebGL. The original files still turn up on the web and in archives, but no current browser can run them.

This project exists to run those original files again on current systems, without a browser plugin.

## Building

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```sh
dotnet build UnityWebPlayerPort.sln
dotnet test UnityWebPlayerPort.sln
```

On macOS with Homebrew:

```sh
brew install dotnet@10
export DOTNET_ROOT="$(brew --prefix dotnet@10)/libexec"
export PATH="$(brew --prefix dotnet@10)/bin:$PATH"
```

Tests that depend on real game files look for a local `testdata/` directory at the repo root and are skipped if it isn't there.

## Quick start

`dotnet build` outputs the `uwp` CLI to `src/Uwp.Cli/bin/Debug/net10.0/uwp.dll`:

```sh
dotnet src/Uwp.Cli/bin/Debug/net10.0/uwp.dll play path/to/game.unity3d
```

### CLI commands

| Command | What it does |
|---|---|
| `play <bundle> [--level N] [--width W] [--height H] [--fps N] [--frames N] [--physics bepu\|kinematic] [--mute] [--host <player.unity3d>] [--verbose]` | Launch the game in a window. `--mute` skips OpenAL; otherwise, an unavailable OpenAL device or library falls back to silence. `--verbose` shows OpenAL voice activity. |
| `screenshot <bundle> [--frames N] [-o out.png] [--press KEY@FRAME[:HOLD]]... [--level N] [--width W] [--height H] [--fps N] [--physics bepu\|kinematic] [--trace-draws trace.json] [--host <player.unity3d>] [--verbose]` | Run N frames and save a PNG; `--trace-draws` also writes a JSON trace of the captured frame (cameras, renderers drawn or skipped with the reason, GUI draws, texture upload failures) |
| `run-headless <bundle> [--frames N] [--level N] [--json] [--physics bepu\|kinematic] [--press KEY@FRAME[:HOLD]]... [--host <player.unity3d>] [--verbose]` | Boot a level and step N frames without a window |
| `list <bundle>` | List files inside a bundle |
| `inspect <bundle>` | Print bundle header, storage blocks, and file table |
| `extract <bundle> [-o\|--output DIR]` | Extract bundle contents (defaults to `<bundle>_extracted`) |
| `dump-scene <bundle> [--json] [--file NAME]` | Dump decoded scene objects from serialized files |
| `api-audit <bundle> [--json] [--markdown PATH]` | List `UnityEngine` types and members referenced by the game |
| `shim-check <bundle> [--json]` | Check which referenced game APIs the current shim can bind |

### Simulating input

`screenshot` and `run-headless` have no keyboard, so input is scripted with `--press KEY@FRAME[:HOLD]`:

- `KEY` is a Unity `KeyCode` name (`Return`, `Space`, `LeftArrow`, ...); `Enter` also works.
- `FRAME` is the step the key goes down on, starting at 1 for the first frame after boot.
- `HOLD` is how many steps it stays down. It defaults to 1.

Pass `--press` once per key press. A `FRAME` beyond `--frames` is reported on stderr, since it would never happen. `play` uses the window's keyboard instead and rejects `--press`.

To get past BOXGAME's title screen and into the level:

```sh
uwp screenshot www.kongregate.com__boxgame.unity3d --frames 800 -o boxgame.png \
    --press Return@391:6 --press Return@403:6
```

### Streamed scene bundles

Some games ship levels as separate `.unity3d` files with no code in them (Dragons: Wild Skies keeps `assets/village.unity3d` next to its player `main.unity3d`). Their scripts live in the player bundle, so booting such a level on its own needs that bundle's assemblies. `--host <player.unity3d>` names it; without the option, a bundle that ships no managed assemblies looks one or two folders up for the only bundle that does, in the site's own layout or in the corpus' flattened `site__game__main.unity3d` naming. A candidate counts as shipping assemblies only if one of its `.dll` entries is a managed CLI image, so a bundle with only native plugin DLLs is not picked. In the site-folder layout the candidate is matched by location, not name: an unrelated neighbouring bundle one or two folders up is adopted when it is the only candidate at a level, so pass `--host` explicitly when a game shares a site with others.

`run-headless --json` lists every script it could not bind under `Report.UnresolvedScripts`, with the class, namespace, assembly, the cause (missing script reference, assembly not in the bundle, assembly load failure, type not found, type load failure, no assemblies at all) and how many MonoBehaviours were skipped.

### Getting sound

`uwp play` uses Silk.NET.OpenAL bindings but does not bundle the native OpenAL library. If it cannot load the native library, it prints one `[audio] OpenAL unavailable (...); continuing silently.` line and continues without sound; pass `--mute` to skip audio initialization intentionally.

- **Windows:** install OpenAL Soft and put `soft_oal.dll` (or `OpenAL32.dll`) next to `uwp.dll` or somewhere on `PATH`. OpenAL Soft provides Windows binaries at [openal-soft.org](https://openal-soft.org/).
- **macOS:** the system OpenAL framework normally works. If it is unavailable, install OpenAL Soft with `brew install openal-soft`.
- **Linux:** install your distribution's `libopenal1` or `openal-soft` package.

Native OpenAL Soft packaging is tracked in [#198](https://github.com/niketh-keshavan/unity-webplayer-reborn/issues/198).

## Repo layout

- `src/Uwp.Formats` — `.unity3d` containers, LZMA/LZ4 decompression, SerializedFile & TypeTree readers
- `src/Uwp.Runtime` — assembly hosting, binding rewriter, and player loop
- `src/UnityEngine` — `UnityEngine` API shim
- `src/UnityEngine.UI` — `UnityEngine.UI` shim
- `src/Uwp.Backend.SilkGL` — Silk.NET OpenGL renderer, windowing, input, and IMGUI/UI drawing
- `src/Uwp.Backend.OpenAL` — OpenAL audio backend
- `src/Uwp.Backend.Bepu` — BepuPhysics v2 physics backend
- `src/Uwp.Cli` — the `uwp` CLI
- `tests/` — unit and integration tests (`Uwp.Formats.Tests`, `UnityEngine.Tests`, `Uwp.Backend.SilkGL.Tests`, `Uwp.Backend.OpenAL.Tests`, `Uwp.Backend.Bepu.Tests`)
- `docs/` — reverse-engineered format notes

## Game files & credits

No Unity binaries or runtime DLLs are included in the repository. `testdata/`, `*.unity3d`, `*.asset`, and `extracted/` are gitignored so game files stay local. Format notes in [docs/format-notes.md](docs/format-notes.md) come from inspecting bundle bytes, public documentation and the original web player runtimes, cross-checked against AssetStudio, AssetRipper, UnityPackFF, OpenFusion, quickbms (`unity3d_webplayer.bms`), and UFunPlayer.

"Unity" is a trademark of Unity Technologies.

## Contributing & license

See [CONTRIBUTING.md](CONTRIBUTING.md). Licensed under AGPL-3.0 — see [LICENSE](LICENSE).
