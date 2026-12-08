# Contributing

Thanks for looking at this. The project is small, and the rules below are short.

## Before you start

- Open an issue for anything bigger than a bug fix or a doc change, so the work fits the
  current milestone.
- Check the [milestones](https://github.com/niketh-keshavan/unity-webplayer-silicon/milestones)
  to see what is in progress.

## Clean-room rules

- Do not paste code from Unity's runtime, Unity's binaries, or from any other project.
  Describe formats from observed bytes or public documentation.
- Do not commit game files, bundles, or extracted assets. `testdata/`, `*.unity3d`,
  `*.asset`, and `extracted/` are gitignored. Keep it that way.
- If you add a format fact, add it to `docs/format-notes.md` with a note on where it came
  from. Mark anything unconfirmed with `[verify]`.

## Building and testing

```sh
dotnet build UnityWebPlayerPort.sln
dotnet test UnityWebPlayerPort.sln
```

Keep the build free of warnings and the tests green. Real-bundle tests run only when a
local `testdata/` directory exists. Say in the PR whether you ran them.

## Code

- Target `net10.0` with nullable reference types on. These come from `Directory.Build.props`.
- Keep the shim faithful to Unity's public API. If a behavior is unknown, say so in a
  comment and in the PR instead of guessing silently.
- Add tests with the change. Synthetic bundles are preferred over real game data.

## Pull requests

- Branch from `main`. Keep one topic per PR.
- Describe what changed and how you tested it. Link the issue or milestone.
- Commits should describe the change in the subject line.

## License

By contributing, you agree that your contributions are licensed under AGPL-3.0, the same as
the rest of the project.
