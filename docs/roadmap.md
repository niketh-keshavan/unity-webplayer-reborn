# Roadmap

Milestones are tracked as GitHub milestones. Open items are GitHub issues. This page
gives the outline and the acceptance test for each milestone.

| Milestone | Scope | Status |
|-----------|-------|--------|
| M0 | Container parser | Done |
| M1 | Serialized files and core asset decoders | Done, with open gaps |
| M2 | Managed hosting and `UnityEngine` shim | Done, with open gaps |
| M3 | OpenGL renderer and window/input backend | In progress |
| M4 | First playable game end to end | Not started |
| M5 | Audio, physics, streaming, browser target | Not started |

## M0: container parser

`UnityWeb`, `UnityRaw`, and `UnityFS` headers. LZMA and LZ4 block decompression, and the
`list`, `inspect`, and `extract` commands.

Acceptance: contents of real bundles from several Unity versions can be listed and
extracted. Met on the sample set.

## M1: serialized files

TypeTree reader, object tables, and decoders for the core asset types. `dump-scene` and
`api-audit` read these.

Acceptance: an object list and a texture from a simple game. Met for the objects. Texture
decode at end of file is not confirmed.

Open: SerializedFile versions 10 to 22 (blob type trees, string tables, v14+ type IDs, v20+
reference types), UnityFS bundles, and Unity 5.x web player builds have no samples yet.

## M2: managed hosting and shim

Load the bundle's assemblies on .NET with a custom resolver. Build the `UnityEngine` shim:
MonoBehaviour lifecycle, GameObject and Component, math types, Time, Input, Screen,
PlayerPrefs, Resources, coroutines, IMGUI, and asset stubs. `run-headless` and `shim-check`
verify it.

Acceptance: a sample game's `Start()` runs headless. Met for all four sample games.

Open: exceptions in two of the sample games, loader gaps (modern Mesh data, compressed
textures, built-in shaders, unsupported classes), and some non-shim binding gaps.

## M3: renderer

OpenGL 3.3 Core through Silk.NET. GUI and 2D path first, then meshes. Includes window and
input, a bundled fallback font and primitives, texture upload, and a left-handed to
right-handed projection for the 3D pass.

Acceptance: the first game frame is visible in a window.

## M4: first playable game

Run one real, simple web game from start to finish: title screen, gameplay, restart.
Includes multi-level loading, basic collision and raycasts, and prefab instantiation with
pointer remapping. Ends with a headless smoke check.

Acceptance: playable from a user-supplied `.unity3d` with keyboard input.

## M5: audio, physics, streaming, browser

OpenAL playback for `AudioClip` and `AudioSource`. Physics for rigidbodies, triggers, and
character controllers. Legacy `Animation` and skinned meshes. Streamed levels and
`AssetBundle.CreateFromMemory`. Shader tier 2 (ShaderLab subshaders). A WebGL2 and WebAudio
backend for the browser.
