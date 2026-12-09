#nullable enable

using System;
using Silk.NET.OpenGL;
using Uwp.Backend.SilkGL.Assets;
using Uwp.Backend.SilkGL.Gui;
using Uwp.Runtime.Player;

namespace Uwp.Backend.SilkGL.Window;

/// <summary>
/// Composition point for the GL backend. The window host builds its texture cache and frame renderer through
/// these factories, so a component can be swapped by assigning a replacement before the host runs.
/// <para>
/// Defaults: <see cref="Textures.GlTextureCache"/> for shim textures, and a <see cref="GlFrameRenderer"/> that
/// draws enabled cameras (<see cref="GlSceneRenderer"/>) then the 2D/IMGUI pass (<see cref="GuiFramePass"/>).
/// The GUI pass runs OnGUI for the loop it is given, so the host defers IMGUI out of <c>PlayerLoop.Step</c>.
/// </para>
/// </summary>
public static class GlBackendFactory
{
    /// <summary>Creates the shim texture cache on the window thread once the GL context exists.</summary>
    public static Func<GL, IGlTextureCache> TextureCache { get; set; } = DefaultTextureCache;

    /// <summary>
    /// Creates the per-frame renderer on the window thread once the GL context exists. The loop is the one the
    /// host drives; its OnGUI is invoked from the GUI pass once per frame.
    /// </summary>
    public static Func<GL, PlayerLoop, IGlFrameRenderer> FrameRenderer { get; set; } = DefaultFrameRenderer;

    /// <summary>Restores the default factories.</summary>
    public static void Reset()
    {
        TextureCache = DefaultTextureCache;
        FrameRenderer = DefaultFrameRenderer;
    }

    private static IGlTextureCache DefaultTextureCache(GL gl) => new Textures.GlTextureCache(gl);

    private static IGlFrameRenderer DefaultFrameRenderer(GL gl, PlayerLoop loop)
    {
        // GlSceneRenderer clears and draws the cameras, so the GUI pass must not clear them again.
        // One glyph atlas cache for both text users: the 2D GUI pass and the 3D TextMesh pass bake each font once.
        var fonts = new FontAtlasCache(DefaultAssets.RegularFontBytes, DefaultAssets.BoldFontBytes);
        var gui = new GuiFramePass(loop, clearCameras: false, fonts);
        return new GlFrameRenderer(new GlSceneRenderer(fonts), gui);
    }
}
