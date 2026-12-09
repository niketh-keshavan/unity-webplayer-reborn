# Contributing

Thanks for helping out! A few ground rules to keep things clean and easy to review:

## Clean-room & game files

- **No proprietary code or binaries.** Don't paste code from Unity's runtime or other projects. Describe formats from observed bytes or public docs, and note where any new format facts in [docs/format-notes.md](docs/format-notes.md) came from (mark unconfirmed details `[verify]`).
- **Don't commit game files.** `testdata/`, `*.unity3d`, `*.asset`, and `extracted/` are gitignored—keep it that way.

## Building & testing

```sh
dotnet build UnityWebPlayerPort.sln --no-restore -warnaserror
dotnet test UnityWebPlayerPort.sln
```

CI runs with `-warnaserror` on .NET 10 (`nullable` enabled via `Directory.Build.props`). Keep warnings at zero and tests green. If you ran tests against local bundles in `testdata/`, mention that in your PR.

## Code & PRs

- Keep the `UnityEngine` shim faithful to Unity's public API. If a behavior isn't confirmed yet, leave a short comment instead of guessing silently.
- Add tests for new behavior—synthetic bundles are preferred over real game data so CI can run them.
- Branch from `main`, keep PRs focused on one topic, and link any related [issues](https://github.com/niketh-keshavan/unity-webplayer-silicon/issues).

## License

By contributing, you agree that your changes are licensed under AGPL-3.0, same as the rest of the repo.
