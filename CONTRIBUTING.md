# Contributing

Thanks for looking at this. The project is small, and the rules below are short.

## Before you start

- Work is tracked in [issues](https://github.com/niketh-keshavan/unity-webplayer-silicon/issues).
  Check there before you start, and open an issue for anything bigger than a bug fix or a
  doc change.
- When you pick up an issue, add the `in progress` label so nobody else starts on it.
  Remove the label if you stop.
- If you find an unrelated bug while working, open a new issue for it (what happens, how to
  reproduce, where you found it) and link it from your PR. Fix it in the same PR only if it
  blocks the work you are doing.

## Repository rules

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
- Describe what changed and how you tested it. Link the issue.
- Commits should describe the change in the subject line.
- Label PRs and issues using the repository's labels:
  - **PR review status**: add `needs review` when opening a PR or after addressing review
    feedback. Reviewers apply `changes requested` when issues must be fixed before merge, or
    `looks good` when reviewed with no blocking issues.
  - **Categorization** (issues and PRs): apply the relevant milestone (`M1`–`M5`), area
    (`runtime`, `loader`, `renderer`, `gui`, `interop`, `game-compat`, `docs`), and type
    (`bug 🐜`, `enhancement`, `duplicate`) labels. For issues tied to a milestone, also set
    the GitHub milestone (`Pre-M0`, `M0`–`M5`).

## License

By contributing, you agree that your contributions are licensed under AGPL-3.0, the same as
the rest of the project.
