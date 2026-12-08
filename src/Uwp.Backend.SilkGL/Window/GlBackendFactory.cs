#nullable enable

using System;
using Silk.NET.OpenGL;

namespace Uwp.Backend.SilkGL.Window;

/// <summary>
/// Composition point for the GL backend. The window host builds its texture cache and frame renderer through
/// these factories, so the Textures, Gui and Scene components plug in by assigning them (at startup, before the
/// host runs). Defaults are the trivial placeholders: a 1x1 white texture cache and a clear-only renderer.
/// </summary>
public static class GlBackendFactory
{
    /// <summary>Creates the shim texture cache on the window thread once the GL context exists.</summary>
    public static Func<GL, IGlTextureCache> TextureCache { get; set; } = gl => new Textures.GlTextureCache(gl);

    /// <summary>Creates the per-frame renderer on the window thread once the GL context exists.</summary>
    public static Func<GL, IGlFrameRenderer> FrameRenderer { get; set; } = _ => new ClearOnlyFrameRenderer();

    /// <summary>Restores the default factories.</summary>
    public static void Reset()
    {
        TextureCache = gl => new Textures.GlTextureCache(gl);
        FrameRenderer = _ => new ClearOnlyFrameRenderer();
    }
}
