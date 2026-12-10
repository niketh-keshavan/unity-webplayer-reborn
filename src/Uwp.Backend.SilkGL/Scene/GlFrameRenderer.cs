#nullable enable

using System;
using System.Collections.Generic;
using Silk.NET.OpenGL;
using Uwp.Backend.SilkGL.Gui;
using UnityEngine;
using UnityEngine.Internal;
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
    private readonly GuiFramePass? _gui;
    private readonly bool _ownsScene;
    private bool _disposed;

    /// <summary>Renders cameras with <paramref name="scene"/>, which the caller keeps owning and disposing.</summary>
    public GlFrameRenderer(GlSceneRenderer scene, Action<GlContext>? guiOverlay = null)
    {
        _scene = scene ?? throw new ArgumentNullException(nameof(scene));
        GuiOverlay = guiOverlay;
        _previousRenderBackend = RenderHooks.Draw;
        RenderHooks.Draw = _scene;
    }

    /// <summary>
    /// Renders cameras, then runs <paramref name="gui"/> (GUI elements and the OnGUI pass) as the overlay.
    /// The frame renderer owns both <paramref name="scene"/> and <paramref name="gui"/>: Dispose releases their GL
    /// objects, so the scene is not leaked when the factory hands it over.
    /// </summary>
    public GlFrameRenderer(GlSceneRenderer scene, GuiFramePass gui)
        : this(scene, (gui ?? throw new ArgumentNullException(nameof(gui)))
            .Draw)
    {
        _gui = gui;
        _ownsScene = true;
    }

    /// <summary>Runs after all cameras, with the full framebuffer viewport. Null disables the overlay.</summary>
    public Action<GlContext>? GuiOverlay { get; set; }

    /// <summary>
    /// When set, the next frames record their cameras, renderer decisions and GUI draws into it. The host installs a
    /// fresh trace for the frame it captures and clears it afterwards.
    /// </summary>
    public DrawTrace? Trace { get; set; }

    public void RenderFrame(GlContext ctx)
    {
        DrawTrace? trace = Trace;
        _scene.Trace = trace;
        if (_gui != null) _gui.Trace = trace;
        if (trace != null) BeginTrace(trace, ctx);
        try
        {
            RenderFrameCore(ctx, trace);
        }
        finally
        {
            _scene.Trace = null;
            if (_gui != null) _gui.Trace = null;
        }
    }

    private static void BeginTrace(DrawTrace trace, GlContext ctx)
    {
        trace.ScreenWidth = Screen.width;
        trace.ScreenHeight = Screen.height;
        trace.FramebufferWidth = ctx.FramebufferWidth;
        trace.FramebufferHeight = ctx.FramebufferHeight;
        trace.RendererTypes.Clear();
        foreach (Renderer r in ObjectRegistry.OfType<Renderer>())
        {
            string type = r.GetType().Name;
            trace.RendererTypes[type] = trace.RendererTypes.TryGetValue(type, out int n) ? n + 1 : 1;
        }

        // Disabled or inactive cameras never reach DrawCamera; list them so "no camera" is distinguishable from
        // "camera switched off".
        foreach (Camera c in ObjectRegistry.OfType<Camera>())
        {
            if (c.isActiveAndEnabled) continue;
            CameraTrace ct = DrawTraceRecorder.Camera(c, null);
            ct.SkipReason = c.gameObject != null && !c.gameObject.activeInHierarchy ? "inactive" : "disabled";
            trace.Cameras.Add(ct);
        }
    }

    private void RenderFrameCore(GlContext ctx, DrawTrace? trace)
    {
        GL gl = ctx.Gl;
        _scene.Context = ctx;
        gl.Disable(EnableCap.ScissorTest);
        gl.Disable(EnableCap.Blend);
        gl.DepthMask(true);

        // The presented frame is opaque. Unity ignores camera background alpha on screen, and blended scene or GUI
        // draws must not leave partial alpha in the window or the screenshot. Clear alpha to 1 once, then keep
        // every draw in this frame from writing alpha (RGB only).
        try
        {
            gl.ColorMask(false, false, false, true);
            gl.Viewport(0, 0, (uint)Math.Max(1, ctx.FramebufferWidth), (uint)Math.Max(1, ctx.FramebufferHeight));
            gl.ClearColor(0f, 0f, 0f, 1f);
            gl.Clear((uint)ClearBufferMask.ColorBufferBit);
            gl.ColorMask(true, true, true, false);

            int rendered = 0;
            foreach (Camera camera in SceneSorting.SortCameras(Camera.allCameras))
            {
                if (_scene.DrawCamera(ctx, camera))
                    rendered++;
            }
            if (trace != null) trace.CamerasRendered = rendered;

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
        finally
        {
            // Later GL users of this context (the window blit, screenshots, other renderers) expect all channels.
            gl.ColorMask(true, true, true, true);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (ReferenceEquals(RenderHooks.Draw, _scene))
            RenderHooks.Draw = _previousRenderBackend;
        if (_ownsScene)
        {
            _scene.Context = null;
            _scene.Dispose();
        }
        _gui?.Dispose();
    }
}
