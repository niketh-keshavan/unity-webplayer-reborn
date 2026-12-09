# Third-party notices

## Liberation Sans (fallback UI font)

- Files: `src/Uwp.Backend.SilkGL/Assets/Fonts/LiberationSans-Regular.ttf`, `LiberationSans-Bold.ttf`
- Version: Liberation Fonts 2.1.5 (https://github.com/liberationfonts/liberation-fonts)
- Copyright: Digitized data copyright (c) 2010 Google Corporation; Copyright (c) 2012 Red Hat, Inc.
- License: SIL Open Font License 1.1 (`src/Uwp.Backend.SilkGL/Assets/Fonts/LICENSE-LiberationSans.txt`)
- Used by the GL GUI backend to rasterize glyph atlases.

## StbTrueTypeSharp

- NuGet package `StbTrueTypeSharp` 1.26.13 (https://github.com/StbSharp/StbTrueTypeSharp)
- License: `Unlicense OR MIT`
- Used to bake glyph atlases.

## Silk.NET

- NuGet packages `Silk.NET.OpenGL`, `Silk.NET.Windowing`, `Silk.NET.Input` 2.23.0
- License: MIT
- Used for the OpenGL context, windowing, and input.

## BepuPhysics v2

- NuGet packages `BepuPhysics` and `BepuUtilities` `2.5.0-beta.33` (https://github.com/bepu/bepuphysics2), referenced by `src/Uwp.Backend.Bepu` only.
- Note: `2.5.0-beta.33` is pinned because `2.4.0` hit an access violation inside `NonconvexReduction.ChooseMostDistinct` on real bundles; `2.5` includes the upstream collision fixes.
- License: Apache License 2.0 (license text not vendored in this repo; AGPL-3.0 compatible per FSF GPLv3 compatibility list).
- Used for rigid-body dynamics, contact generation, and sweeps.

## Project-generated fallback assets

- Files: `src/Uwp.Backend.SilkGL/Assets/Textures/gui_box.png`, `missing_texture.png`
- License: GNU AGPL-3.0 (`LICENSE`).
