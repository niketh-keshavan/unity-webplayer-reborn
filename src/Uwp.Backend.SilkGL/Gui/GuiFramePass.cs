// The 2D frame pass: optional camera clearing (by depth, clearFlags, backgroundColor, viewport),
// then GUITexture/GUIText elements in Unity GUILayer depth order (ties keep scene order),
// then the IMGUI pass (every OnGUI, via GuiPass.Run) drawn on top. Both record into one
// GlGuiBackend batch that is flushed once at the end.

using System;
using System.Collections.Generic;
using System.Linq;
using Silk.NET.OpenGL;
using Uwp.Backend.SilkGL.Assets;
using Uwp.Runtime.Player;
using UnityEngine;
using GL = Silk.NET.OpenGL.GL;

namespace Uwp.Backend.SilkGL.Gui
{
    /// <summary>Computed clear operation for one screen-targeting camera.</summary>
    internal readonly struct CameraClearPlan
    {
        public CameraClearPlan(bool clearColor, bool clearDepth, Color color,
                               bool useScissor, int scissorX, int scissorY, int scissorWidth, int scissorHeight)
        {
            ClearColor = clearColor;
            ClearDepth = clearDepth;
            Color = color;
            UseScissor = useScissor;
            ScissorX = scissorX;
            ScissorY = scissorY;
            ScissorWidth = scissorWidth;
            ScissorHeight = scissorHeight;
        }

        public bool ClearColor { get; }
        public bool ClearDepth { get; }
        public Color Color { get; }
        public bool UseScissor { get; }
        public int ScissorX { get; }
        public int ScissorY { get; }
        public int ScissorWidth { get; }
        public int ScissorHeight { get; }
    }

    public sealed class GuiFramePass : IDisposable
    {
        private readonly Action? _runImgui;
        private readonly bool _clearCameras;
        private readonly FontAtlasCache? _fonts;
        private GlGuiBackend? _backend;

        /// <param name="drawAllOnGui">Invokes every MonoBehaviour.OnGUI. May be null (no IMGUI).</param>
        /// <param name="clearCameras">
        /// When true (default), clears enabled screen-targeting cameras by depth/clearFlags before drawing 2D GUI.
        /// Set to false when a 3D scene pass has already cleared and rendered cameras this frame.
        /// </param>
        public GuiFramePass(Action? drawAllOnGui, bool clearCameras = true)
        {
            _runImgui = drawAllOnGui == null ? null : () => GuiPass.Run(drawAllOnGui);
            _clearCameras = clearCameras;
        }

        /// <summary>
        /// Creates a 2D pass wired to a <see cref="PlayerLoop"/> whose OnGUI has been deferred to the renderer
        /// (<see cref="PlayerLoop.DeferImguiToRenderer"/>), so <c>OnGUI</c> runs once per frame inside the GL pass.
        /// </summary>
        public GuiFramePass(PlayerLoop loop, bool clearCameras = true)
        {
            if (loop == null) throw new ArgumentNullException(nameof(loop));
            _runImgui = loop.DrawOnGui;
            _clearCameras = clearCameras;
        }

        /// <param name="fonts">
        /// Glyph atlas cache to share with other GL text users (the TextMesh pass). Null creates a private cache.
        /// </param>
        internal GuiFramePass(PlayerLoop loop, bool clearCameras, FontAtlasCache? fonts)
            : this(loop, clearCameras)
        {
            _fonts = fonts;
        }

        /// <summary>The GL backend, created on first Draw. Null before that.</summary>
        internal GlGuiBackend? Backend => _backend;

        /// <summary>When set, Draw records every GUITexture/GUIText/OnGUI draw (and skipped GUIElements) into it.</summary>
        public DrawTrace? Trace { get; set; }

        /// <summary>Clears cameras (if enabled), then draws GUIElements and the IMGUI pass. Requires GL context current.</summary>
        public void Draw(GlContext ctx)
        {
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));
            DefaultAssets.InstallDefaultGuiSkin();
            GlGuiBackend backend = _backend ??= _fonts != null
                ? new GlGuiBackend(ctx.Gl, ctx.Textures, _fonts)
                : new GlGuiBackend(ctx.Gl, ctx.Textures);

            if (_clearCameras)
            {
                ClearCameras(ctx);
            }

            float logicalW = Screen.width, logicalH = Screen.height;
            backend.BeginFrame(ctx.FramebufferWidth, ctx.FramebufferHeight, logicalW, logicalH);

            bool completed = false;
            IGuiBackend previous = RenderHooks.Gui;
            RenderHooks.Gui = backend;
            DrawTrace? trace = Trace;
            backend.Trace = trace;
            try
            {
                DrawGuiElements(backend, logicalH, trace);
                if (trace != null) trace.GuiSource = "OnGUI";
                if (_runImgui != null)
                {
                    _runImgui();
                }
                completed = true;
            }
            finally
            {
                backend.Trace = null;
                RenderHooks.Gui = previous;
                if (completed)
                {
                    backend.EndFrame();
                }
                else
                {
                    // Flush whatever valid GUI was recorded before the callback threw, without masking
                    // the callback's exception if GL flushing also fails.
                    try { backend.EndFrame(); }
                    catch { backend.DiscardFrame(); }
                }
            }
        }

        /// <summary>Clears all enabled screen-targeting cameras in ascending depth order.</summary>
        public static void ClearCameras(GlContext ctx)
        {
            if (ctx == null) throw new ArgumentNullException(nameof(ctx));
            List<CameraClearPlan> plans = BuildCameraClearPlans(Camera.allCameras, ctx.FramebufferWidth, ctx.FramebufferHeight);
            if (plans.Count == 0) return;

            GL gl = ctx.Gl;
            Span<float> prevClearColor = stackalloc float[4];
            gl.GetFloat(GetPName.ColorClearValue, prevClearColor);
            bool prevScissor = gl.IsEnabled(EnableCap.ScissorTest);
            Span<int> prevScissorBox = stackalloc int[4];
            gl.GetInteger(GetPName.ScissorBox, prevScissorBox);

            try
            {
                foreach (CameraClearPlan plan in plans)
                {
                    ClearBufferMask mask = 0;
                    if (plan.ClearColor)
                    {
                        gl.ClearColor(plan.Color.r, plan.Color.g, plan.Color.b, plan.Color.a);
                        mask |= ClearBufferMask.ColorBufferBit;
                    }
                    if (plan.ClearDepth)
                    {
                        mask |= ClearBufferMask.DepthBufferBit;
                    }
                    if (mask == 0) continue;

                    if (plan.UseScissor)
                    {
                        gl.Enable(EnableCap.ScissorTest);
                        gl.Scissor(plan.ScissorX, plan.ScissorY,
                                   (uint)Math.Max(0, plan.ScissorWidth), (uint)Math.Max(0, plan.ScissorHeight));
                    }
                    else
                    {
                        gl.Disable(EnableCap.ScissorTest);
                    }

                    gl.Clear(mask);
                }
            }
            finally
            {
                gl.ClearColor(prevClearColor[0], prevClearColor[1], prevClearColor[2], prevClearColor[3]);
                gl.Scissor(prevScissorBox[0], prevScissorBox[1],
                           (uint)Math.Max(0, prevScissorBox[2]), (uint)Math.Max(0, prevScissorBox[3]));
                if (prevScissor) gl.Enable(EnableCap.ScissorTest);
                else gl.Disable(EnableCap.ScissorTest);
            }
        }

        /// <summary>Builds ordered clear plans for all enabled screen-targeting cameras (pure, GL-free for testing).</summary>
        internal static List<CameraClearPlan> BuildCameraClearPlans(IEnumerable<Camera> cameras, int fbWidth, int fbHeight)
        {
            var plans = new List<CameraClearPlan>();
            if (cameras == null || fbWidth <= 0 || fbHeight <= 0) return plans;

            var eligible = cameras.Where(c => c != null && c.isActiveAndEnabled && c.targetTexture == null);
            foreach (Camera cam in OrderByDepth(eligible, c => c.depth))
            {
                bool clearColor = cam.clearFlags == CameraClearFlags.Skybox || cam.clearFlags == CameraClearFlags.SolidColor;
                bool clearDepth = clearColor || cam.clearFlags == CameraClearFlags.Depth;
                if (!clearColor && !clearDepth) continue;

                Rect r = cam.rect;
                float x0 = Math.Clamp(r.x, 0f, 1f);
                float y0 = Math.Clamp(r.y, 0f, 1f);
                float x1 = Math.Clamp(r.x + r.width, 0f, 1f);
                float y1 = Math.Clamp(r.y + r.height, 0f, 1f);
                bool full = x0 <= 0f && y0 <= 0f && x1 >= 1f && y1 >= 1f;

                int sx = (int)MathF.Floor(x0 * fbWidth);
                int sy = (int)MathF.Floor(y0 * fbHeight);
                int sw = Math.Max(0, (int)MathF.Ceiling(x1 * fbWidth) - sx);
                int sh = Math.Max(0, (int)MathF.Ceiling(y1 * fbHeight) - sy);
                if (!full && (sw == 0 || sh == 0)) continue;

                plans.Add(new CameraClearPlan(clearColor, clearDepth, cam.backgroundColor, !full, sx, sy, sw, sh));
            }
            return plans;
        }

        /// <summary>Test seam that exercises the full DrawGuiElements + GuiPass.Run + RenderHooks lifecycle with any IGuiBackend.</summary>
        internal void DrawWithBackend(IGuiBackend backend, float screenHeight, Action? onEndFrame = null)
        {
            if (backend == null) throw new ArgumentNullException(nameof(backend));
            DefaultAssets.InstallDefaultGuiSkin();
            IGuiBackend previous = RenderHooks.Gui;
            RenderHooks.Gui = backend;
            try
            {
                DrawGuiElements(backend, screenHeight, Trace);
                if (_runImgui != null)
                {
                    _runImgui();
                }
            }
            finally
            {
                RenderHooks.Gui = previous;
                onEndFrame?.Invoke();
            }
        }

        public void Dispose()
        {
            _backend?.Dispose();
            _backend = null;
        }

        /// <summary>Stable ascending sort by depth. Ties keep scene order.</summary>
        internal static IEnumerable<T> OrderByDepth<T>(IEnumerable<T> items, Func<T, float> depth)
        {
            return items.OrderBy(depth);
        }

        /// <summary>Converts a bottom-left-origin screen rect (shim GUIElement space) to IMGUI top-left space.</summary>
        internal static Rect ToTopLeftOrigin(Rect bottomLeft, float screenHeight)
        {
            return new Rect(bottomLeft.x, screenHeight - (bottomLeft.y + bottomLeft.height), bottomLeft.width, bottomLeft.height);
        }

        private static void DrawGuiElements(IGuiBackend backend, float screenHeight, DrawTrace? trace)
        {
            // Collect all GUIElements in a single pass so GUITexture and GUIText at equal depth
            // preserve their scene/creation order rather than grouping by type.
            var elements = new List<GUIElement>();
            foreach (GUIElement e in UnityEngine.Object.FindObjectsOfType<GUIElement>())
                if (e.isActiveAndEnabled) elements.Add(e);

            GlGuiBackend? glBackend = backend as GlGuiBackend;

            foreach (GUIElement element in OrderByDepth(elements, e => e.transform.position.z))
            {
                if (element is GUITexture gt)
                {
                    if (trace != null) trace.GuiSource = "GUITexture " + gt.gameObject.name;
                    if (gt.texture == null)
                    {
                        trace?.GuiSkipped.Add($"GUITexture {gt.gameObject.name}: no texture");
                        continue;
                    }
                    Rect r = ToTopLeftOrigin(gt.GetScreenRectForInset(), screenHeight);
                    backend.DrawTexture(r, gt.texture, gt.DrawTint());
                }
                else if (element is GUIText gtext)
                {
                    if (trace != null) trace.GuiSource = "GUIText " + gtext.gameObject.name;
                    if (string.IsNullOrEmpty(gtext.text))
                    {
                        trace?.GuiSkipped.Add($"GUIText {gtext.gameObject.name}: empty text");
                        continue;
                    }
                    Rect bottomLeft = MeasureGuiTextRect(gtext, glBackend);
                    Rect r = ToTopLeftOrigin(bottomLeft, screenHeight);
                    if (glBackend != null)
                    {
                        glBackend.DrawText(r, gtext.text, gtext.font, gtext.fontSize, gtext.fontStyle,
                                           AlignmentToAnchor(gtext.alignment), gtext.color, false,
                                           gtext.lineSpacing, gtext.tabSize, gtext.richText);
                    }
                    else
                    {
                        string textToDraw = gtext.richText ? GuiRichText.StripTags(gtext.text) : gtext.text;
                        backend.DrawText(r, textToDraw, gtext.font, gtext.fontSize, gtext.fontStyle,
                                         AlignmentToAnchor(gtext.alignment), gtext.color, false);
                    }
                }
            }
        }

        private static Rect MeasureGuiTextRect(GUIText gtext, GlGuiBackend? glBackend)
        {
            if (glBackend == null)
            {
                return gtext.GetScreenRect(null);
            }

            Vector2 a = gtext.ViewportAnchor();
            int size = gtext.fontSize > 0 ? gtext.fontSize : FixedAdvanceFontMetrics.DefaultFontSize;
            Vector2 measured = glBackend.MeasureText(gtext.text, gtext.font, size, gtext.fontStyle,
                                                     gtext.lineSpacing, gtext.tabSize, gtext.richText);
            float x = a.x + gtext.pixelOffset.x;
            float y = a.y + gtext.pixelOffset.y;
            switch (gtext.anchor)
            {
                case TextAnchor.UpperCenter: case TextAnchor.MiddleCenter: case TextAnchor.LowerCenter:
                    x -= measured.x * 0.5f; break;
                case TextAnchor.UpperRight: case TextAnchor.MiddleRight: case TextAnchor.LowerRight:
                    x -= measured.x; break;
            }
            switch (gtext.anchor)
            {
                case TextAnchor.MiddleLeft: case TextAnchor.MiddleCenter: case TextAnchor.MiddleRight:
                    y -= measured.y * 0.5f; break;
                case TextAnchor.UpperLeft: case TextAnchor.UpperCenter: case TextAnchor.UpperRight:
                    y -= measured.y; break;
            }
            return new Rect(x, y, measured.x, measured.y);
        }

        private static TextAnchor AlignmentToAnchor(TextAlignment alignment)
        {
            switch (alignment)
            {
                case TextAlignment.Center: return TextAnchor.UpperCenter;
                case TextAlignment.Right: return TextAnchor.UpperRight;
                default: return TextAnchor.UpperLeft;
            }
        }
    }
}
