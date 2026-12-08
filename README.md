# unity-webplayer-silicon

A clean-room reimplementation of the Unity Web Player, written in C# on .NET 10.

It reads `.unity3d` bundles that you supply, loads the game's managed assemblies on a
modern .NET runtime, and provides its own `UnityEngine` API surface. No Unity binaries
are used or included. The project is not affiliated with Unity Technologies.

## Status

The bundle container, serialized-file, and managed hosting layers work on the sample bundles.
The renderer has no window output yet. Progress is tracked in
[issues](https://github.com/niketh-keshavan/unity-webplayer-silicon/issues) and
[milestones](https://github.com/niketh-keshavan/unity-webplayer-silicon/milestones).

## Building

You need the .NET 10 SDK.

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

Real-bundle tests need game files in a `testdata/` directory at the repository root.
Without them those tests are reported as skipped, and CI runs everything else.

## Command-line tool

`dotnet build` produces the `uwp` command as a managed assembly. Run it with `dotnet`:

```sh
dotnet src/Uwp.Cli/bin/Debug/net10.0/uwp.dll --help
```

| Command | Purpose |
|---------|---------|
| `list <bundle>` | List the files in a bundle |
| `inspect <bundle>` | Show the header and file table (plus storage blocks for UnityFS bundles) |
| `extract <bundle> [-o DIR]` | Extract files (default: `<bundle>_extracted`) |
| `dump-scene <bundle> [--json] [--file NAME]` | Dump scene objects from the serialized files |
| `api-audit <bundle> [--json] [--markdown PATH]` | List the `UnityEngine` types and members the game references |
| `shim-check <bundle> [--json]` | Check which game references the shim can bind |
| `run-headless <bundle> [--frames N] [--level N] [--json] [--verbose]` | Boot a level without a window and run N frames |

Examples:

```sh
uwp() { dotnet src/Uwp.Cli/bin/Debug/net10.0/uwp.dll "$@"; }

uwp list path/to/game.unity3d
uwp extract path/to/game.unity3d -o extracted/
uwp run-headless path/to/game.unity3d --frames 60
```

`api-audit --markdown` writes one section per bundle, delimited by `uwp-api-audit:begin`/`end`
marker comments. Re-running on the same bundle file name replaces that section in place.

## Layout

- `src/Uwp.Formats`: bundle containers, decompression, SerializedFile and TypeTree readers.
- `src/Uwp.Runtime`: assembly hosting and the player loop.
- `src/UnityEngine`: the clean-room `UnityEngine` API surface.
- `src/Uwp.Cli`: the `uwp` command.
- `src/Uwp.Backend.SilkGL`: OpenGL backend (skeleton).
- `tests/`: `Uwp.Formats.Tests` and `UnityEngine.Tests`.
- `docs/`: format notes.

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
