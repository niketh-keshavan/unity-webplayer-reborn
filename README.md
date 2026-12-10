# unity-webplayer-reborn

An open-source reimplementation of the Unity Web Player in C# (.NET 10).

Point it at a `.unity3d` bundle and it unpacks the assets, loads the game's managed assemblies on modern .NET, and runs them against a reimplemented `UnityEngine` shim with OpenGL, OpenAL, and BepuPhysics backends. No Unity binaries are included in the repository, and this project is not affiliated with Unity Technologies.

> Cross-platform across macOS, Windows, and Linux (renamed from `unity-webplayer-silicon` to reflect this — see [#128](https://github.com/niketh-keshavan/unity-webplayer-silicon/issues/128)).

## What works right now

- **Bundle & asset loading:** Legacy `UnityWeb`/`UnityRaw` and `UnityFS` bundles, TypeTree/SerializedFile decoding, meshes, textures, shaders, audio clips, and multi-level loading.
- **Managed runtime:** Hosts game DLLs on .NET 10 with `MonoBehaviour` lifecycle, coroutines, messaging, and `UnityEngine` / `UnityEngine.UI` shims.
- **Windowed playback & CLI:** `uwp play` opens a Silk.NET OpenGL window with input, OpenAL audio, and BepuPhysics v2 (or built-in kinematic) physics. `uwp screenshot` and `uwp run-headless` let you render frames or step the loop without a window.

Compatibility varies by game—missing `UnityEngine` APIs and shader/rendering quirks are tracked in [issues](https://github.com/niketh-keshavan/unity-webplayer-reborn/issues) and [milestones](https://github.com/niketh-keshavan/unity-webplayer-reborn/milestones).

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
| `play <bundle> [--level N] [--width W] [--height H] [--fps N] [--frames N] [--physics bepu\|kinematic] [--mute] [--verbose]` | Launch the game in a window. `--mute` skips OpenAL; otherwise, an unavailable OpenAL device or library falls back to silence. `--verbose` shows OpenAL voice activity. |
| `screenshot <bundle> [--frames N] [-o out.png] [--level N] [--width W] [--height H] [--fps N] [--physics bepu\|kinematic] [--verbose]` | Run N frames and save a PNG |
| `run-headless <bundle> [--frames N] [--level N] [--json] [--physics bepu\|kinematic] [--verbose]` | Boot a level and step N frames without a window |
| `list <bundle>` | List files inside a bundle |

### Getting sound

`uwp play` uses Silk.NET.OpenAL bindings but does not bundle the native OpenAL library. If it cannot load the native library, it prints one `[audio] OpenAL unavailable (...); continuing silently.` line and continues without sound; pass `--mute` to skip audio initialization intentionally.

- **Windows:** install OpenAL Soft and put `soft_oal.dll` (or `OpenAL32.dll`) next to `uwp.dll` or somewhere on `PATH`. OpenAL Soft provides Windows binaries at [openal-soft.org](https://openal-soft.org/).
- **macOS:** the system OpenAL framework normally works. If it is unavailable, install OpenAL Soft with `brew install openal-soft`.
- **Linux:** install your distribution's `libopenal1` or `openal-soft` package.

Native OpenAL Soft packaging is tracked in [#198](https://github.com/niketh-keshavan/unity-webplayer-reborn/issues/198).
| `inspect <bundle>` | Print bundle header, storage blocks, and file table |
| `extract <bundle> [-o DIR]` | Extract bundle contents (defaults to `<bundle>_extracted`) |
| `dump-scene <bundle> [--json] [--file NAME]` | Dump decoded scene objects from serialized files |
| `api-audit <bundle> [--json] [--markdown PATH]` | List `UnityEngine` types and members referenced by the game |
| `shim-check <bundle> [--json]` | Check which referenced game APIs the current shim can bind |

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
