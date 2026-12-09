# Third-party notices

## Liberation Sans (fallback UI font)

- Files: `src/Uwp.Backend.SilkGL/Assets/Fonts/LiberationSans-Regular.ttf`, `LiberationSans-Bold.ttf`
- Version: Liberation Fonts 2.1.5, from the official release at https://github.com/liberationfonts/liberation-fonts
- Copyright: Digitized data copyright (c) 2010 Google Corporation; Copyright (c) 2012 Red Hat, Inc.
- License: SIL Open Font License 1.1. The license text is in `src/Uwp.Backend.SilkGL/Assets/Fonts/LICENSE-LiberationSans.txt`.
- Used by the GL GUI backend to rasterize glyph atlases.

## StbTrueTypeSharp

- NuGet package `StbTrueTypeSharp` 1.26.13 (https://github.com/StbSharp/StbTrueTypeSharp; license: `Unlicense OR MIT`), used to bake glyph atlases.

## Silk.NET

- NuGet packages `Silk.NET.OpenGL`, `Silk.NET.Windowing`, `Silk.NET.Input` 2.23.0 (MIT), used for the GL context and bindings.

## BepuPhysics v2 (physics backend)

- NuGet packages `BepuPhysics` 2.5.0-beta.33 and its dependency `BepuUtilities` 2.5.0-beta.33, referenced by `src/Uwp.Backend.Bepu` only. The `UnityEngine` shim does not reference them. A 2.5 prerelease is used because 2.4.0 crashed with an access violation inside its compound contact reduction (`NonconvexReduction.ChooseMostDistinct`) on real bundles; 2.5 carries the upstream collision fixes made since 2.4.0.
- License: Apache License 2.0 (nuget.org `licenseExpression` Apache-2.0 for both packages; project https://github.com/bepu/bepuphysics2). The license text is not vendored in this repository.
- AGPL-3.0 compatibility: Apache-2.0 is listed by the FSF as compatible with GPL-3.0, and this repository is AGPL-3.0, so the Bepu packages can be combined into this project. Apache-2.0 requires the license text, and any NOTICE file, to accompany redistributed copies. This is a licence-compatibility reading, not legal advice.
- Used for: rigid body dynamics, contact generation and sweeps. No Unity or PhysX code is used or derived; behaviour follows the public Unity manual.

## Project-generated fallback assets

- Files: `src/Uwp.Backend.SilkGL/Assets/Textures/gui_box.png`, `missing_texture.png`
- License: Covered under the repository license (`LICENSE`, GNU AGPL-3.0).
