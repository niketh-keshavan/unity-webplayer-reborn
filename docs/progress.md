# Status snapshot

Last updated: 2026-12-07.

Day-to-day progress is tracked in
[GitHub issues](https://github.com/niketh-keshavan/unity-webplayer-silicon/issues) and
[milestones](https://github.com/niketh-keshavan/unity-webplayer-silicon/milestones).
This page is a short summary. Check the tracker for current state.

## Where things stand

- M0 and M1 are done. M2 is done for the four sample games, with known exceptions.
- M3 (renderer) has a project skeleton only.
- `dotnet build UnityWebPlayerPort.sln` builds with no warnings or errors.
- `dotnet test UnityWebPlayerPort.sln` passes 416 tests: 237 in `Uwp.Formats.Tests` and 179
  in `UnityEngine.Tests`.
- `uwp run-headless` exits 0 for all four sample bundles at 60 frames.

## Known gaps

- Two sample games log exceptions during the first 60 frames. Tracked as issues.
- Loader gaps: modern Mesh vertex data and index buffers, compressed or streamed textures,
  built-in shaders, the `unity default resources` external, and several unsupported
  built-in classes.
- Binding gaps reported by `shim-check`: Boo delegate `BeginInvoke`/`EndInvoke`, `__Internal`
  P/Invokes in one game, and `AppDomainSetup.set_ApplicationBase`.
- No UnityFS samples yet, so UnityFS parsing is untested against real data.
- `inspect` labels decompressed-stream offsets as "Offset" and prints `FileInfoHeaderSize`
  for format version 2.
