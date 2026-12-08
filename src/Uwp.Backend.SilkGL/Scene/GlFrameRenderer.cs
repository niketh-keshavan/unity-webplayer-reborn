#nullable enable

using System;
using System.Collections.Generic;
using Silk.NET.OpenGL;
using UnityEngine;
using GL = Silk.NET.OpenGL.GL;
using Texture = UnityEngine.Texture;

namespace Uwp.Backend.SilkGL;

/// <summary>
/// Per-frame entry point: installs its GlSceneRenderer as UnityEngine's RenderHooks.Draw backend while active,
/// renders every enabled active camera in depth order, then runs the optional GUI overlay callback.
/// </summary>
public sealed class GlFrameRenderer : IGlFrameRenderer, IDisposable
{
    private readonly GlSceneRenderer _scene;
    private readonly IRenderBackend _previousRenderBackend;
    private bool _disposed;

    public GlFrameRenderer(GlSceneRenderer scene, Action<GlContext>? guiOverlay = null)
    {
        _scene = scene ?? throw new ArgumentNullException(nameof(scene));
        GuiOverlay = guiOverlay;
        _previousRenderBackend = RenderHooks.Draw;
        RenderHooks.Draw = _scene;
    }

    /// <summary>Runs after all cameras, with the full framebuffer viewport. Null disables the overlay.</summary>
    public Action<GlContext>? GuiOverlay { get; set; }

    public void RenderFrame(GlContext ctx)
    {
        GL gl = ctx.Gl;
        _scene.Context = ctx;
        gl.Disable(EnableCap.ScissorTest);
        gl.Disable(EnableCap.Blend);
        gl.DepthMask(true);

        int rendered = 0;
        foreach (Camera camera in SceneSorting.SortCameras(Camera.allCameras))
        {
            if (_scene.DrawCamera(ctx, camera))
                rendered++;
        }

        if (rendered == 0)
        {
            // No camera drew to the window: clear so a stale frame is not shown.
            gl.Viewport(0, 0, (uint)Math.Max(1, ctx.FramebufferWidth), (uint)Math.Max(1, ctx.FramebufferHeight));
            gl.ClearColor(0f, 0f, 0f, 1f);
            gl.DepthMask(true);
            gl.Clear((uint)(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit));
        }

        gl.Viewport(0, 0, (uint)Math.Max(1, ctx.FramebufferWidth), (uint)Math.Max(1, ctx.FramebufferHeight));
        gl.Disable(EnableCap.DepthTest);
        gl.Disable(EnableCap.Blend);
        gl.DepthMask(true);
        GuiOverlay?.Invoke(ctx);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (ReferenceEquals(RenderHooks.Draw, _scene))
            RenderHooks.Draw = _previousRenderBackend;
    }
}
