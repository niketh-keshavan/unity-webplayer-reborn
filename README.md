# unity-webplayer-silicon

A clean-room reimplementation of the Unity Web Player, written in C# on .NET 10.

It reads `.unity3d` bundles that you supply, loads the game's managed assemblies on a
modern .NET runtime, and provides its own `UnityEngine` API surface. No Unity binaries
are used or included. The project is not affiliated with Unity Technologies.

## Status

Milestones M0 through M2 are done. M3 (renderer) is in progress. Open work is tracked in
[issues](https://github.com/niketh-keshavan/unity-webplayer-silicon/issues) and
[milestones](https://github.com/niketh-keshavan/unity-webplayer-silicon/milestones).

- **M0, container parser.** `UnityWeb`, `UnityRaw`, and legacy `UnityFS` bundles. `list`,
  `inspect`, and `extract` work on the sample bundles.
- **M1, serialized files.** SerializedFile parser (format versions 6 to 22), TypeTrees, and
  decoders for the core asset types. Validated on real bundles at format versions 6, 8, and 9.
  Versions 10 to 22 and UnityFS bundles have no sample coverage yet.
- **M2, managed hosting.** Game assemblies load from memory, and the `UnityEngine` shim covers
  lifecycle, GameObject and Component, math types, Time, Input, PlayerPrefs, and more.
  `run-headless` boots all four sample games and runs 60 frames with exit code 0. Some games
  still log exceptions or unsupported classes; those are tracked as issues.
- **M3, renderer.** `Uwp.Backend.SilkGL` is a project skeleton. There is no window output yet.

See [docs/roadmap.md](docs/roadmap.md) for the full plan.

## Building

You need the .NET 10 SDK.

```sh
dotnet build UnityWebPlayerPort.sln
dotnet test UnityWebPlayerPort.sln
```

On macOS with Homebrew:

```sh
brew install dotnet@10
export DOTNET_ROOT=/opt/homebrew/opt/dotnet@10/libexec
export PATH="/opt/homebrew/opt/dotnet@10/bin:$PATH"
```

Real-bundle tests run only when a `testdata/` directory exists at the repository root.
Without it, those tests are skipped and the rest of the suite still runs.

## Command-line tool

`dotnet build` produces the `uwp` command as a managed assembly. Run it with `dotnet`:

```sh
dotnet src/Uwp.Cli/bin/Debug/net10.0/uwp.dll --help
```

| Command | Purpose |
|---------|---------|
| `list <bundle>` | List the files in a bundle |
| `inspect <bundle>` | Show the header, storage blocks, and file table |
| `extract <bundle> [-o DIR]` | Extract files (default: `<bundle>_extracted`) |
| `dump-scene <bundle> [--json] [--file NAME]` | Dump scene objects from the serialized files |
| `api-audit <bundle> [--json] [--markdown PATH]` | List the `UnityEngine` types and members the game references |
| `shim-check <bundle> [--json]` | Check which game references the shim can bind |
| `run-headless <bundle> [--frames N] [--level N] [--json] [--verbose]` | Boot a level without a window and run N frames |

Examples:

```sh
UWP="dotnet src/Uwp.Cli/bin/Debug/net10.0/uwp.dll"

$UWP list path/to/game.unity3d
$UWP extract path/to/game.unity3d -o extracted/
$UWP run-headless path/to/game.unity3d --frames 60
```

`api-audit --markdown` appends a new section each time it runs. Remove the old section
before re-running on the same bundle.

## Layout

- `src/Uwp.Formats`: bundle containers, decompression, SerializedFile and TypeTree readers.
- `src/Uwp.Runtime`: assembly hosting and the player loop.
- `src/UnityEngine`: the clean-room `UnityEngine` API surface.
- `src/Uwp.Cli`: the `uwp` command.
- `src/Uwp.Backend.SilkGL`: OpenGL backend (skeleton).
- `tests/`: `Uwp.Formats.Tests` and `UnityEngine.Tests`.
- `docs/`: format notes, API coverage, and the roadmap.

## Legal and clean-room policy

- The repository contains no Unity binaries, no Unity runtime DLLs, and no game files.
  Bundles you supply stay on your machine. `testdata/`, `*.unity3d`, `*.asset`, and
  `extracted/` are gitignored.
- Nothing is copied from Unity's proprietary runtime, and nothing hooks it. The format notes
  come from observed bytes and public documentation.
- Other open-source projects were read for cross-checking only. Check a project's license
  before quoting from it.
- "Unity" is a trademark of Unity Technologies.

## Credits

Format knowledge draws on AssetStudio, AssetRipper, UnityPackFF, OpenFusion, the quickbms
`unity3d_webplayer.bms` script, and UFunPlayer (as a behavioral reference only). See
[docs/format-notes.md](docs/format-notes.md) for how each is used.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md).

## License

AGPL-3.0. See [LICENSE](LICENSE).
