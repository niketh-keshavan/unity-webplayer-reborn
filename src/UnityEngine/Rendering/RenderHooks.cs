// UnityEngine shim: render/GUI backend hooks (area S4).
// The shim is headless in M2. Everything that would touch a GPU or a window goes through
// these interfaces; the runtime (Uwp.Runtime / M3) installs real implementations.
// Defaults are no-ops, except text measurement, which uses a fixed-advance model.

using System;

namespace UnityEngine
{
    /// <summary>IMGUI drawing + text metrics. Called by GUI/GUILayout during the Repaint pass.</summary>
    internal interface IGuiBackend
    {
        /// <summary>Fill a rectangle (optionally textured). Coordinates are window-absolute.</summary>
        void FillRect(Rect rect, Color color, Texture texture);

        void DrawTexture(Rect rect, Texture texture, Color tint);

        /// <summary>
        /// Draw a texture sampling only the normalized region uv (bottom-left origin, as Graphics.DrawTexture's
        /// sourceRect). Default: no-op, so backends that predate it keep compiling.
        /// </summary>
        void DrawTextureUv(Rect rect, Texture texture, Rect uv, Color tint) { }

        void DrawText(Rect rect, string text, Font font, int fontSize, FontStyle fontStyle,
                      TextAnchor anchor, Color color, bool wordWrap);

        /// <summary>Text size in pixels (x = width, y = height). Must not be negative.</summary>
        Vector2 MeasureText(string text, Font font, int fontSize, FontStyle fontStyle);

        /// <summary>Sets the active clip rectangle (window-absolute, top-left origin). Null clears clipping.</summary>
        void SetClip(Rect? clip);
    }

    /// <summary>Scene rendering, texture upload, blits, immediate-mode GL and gizmo lines.</summary>
    internal interface IRenderBackend
    {
        void RenderCamera(Camera camera, Shader replacementShader, string replacementTag);

        void Blit(Texture source, RenderTexture destination, Material material, int pass);

        void BlitMultiTap(Texture source, RenderTexture destination, Material material, Vector2[] offsets);

        /// <summary>Called after Texture2D pixel data changes (Apply) or a render texture is created/released.</summary>
        void TextureChanged(Texture texture);

        /// <summary>Copy a region of the active render target into a texture's pixel store.</summary>
        void ReadPixels(Texture2D target, Rect source, int destX, int destY);

        /// <summary>Flush a GL.Begin/GL.End primitive batch. mode uses GL.LINES/TRIANGLES/... values.</summary>
        void GLImmediate(int mode, Vector3[] vertices, Vector2[] texCoords, bool revertBackfacing);

        void GizmoLine(Vector3 from, Vector3 to, Color color);

        /// <summary>Bind a material pass. Returns false if the pass cannot be bound.</summary>
        bool SetPass(Material material, int pass);
    }

    /// <summary>Fixed-advance font metrics used when no backend supplies real measurement.</summary>
    internal static class FixedAdvanceFontMetrics
    {
        internal const float AdvanceEm = 0.6f;
        internal const float LineEm = 1.2f;
        internal const int DefaultFontSize = 12;

        internal static Vector2 Measure(string text, int fontSize)
        {
            if (string.IsNullOrEmpty(text)) return new Vector2(0f, 0f);
            int size = fontSize > 0 ? fontSize : DefaultFontSize;
            int lines = 1, longest = 0, current = 0;
            foreach (char c in text)
            {
                if (c == '\n') { lines++; if (current > longest) longest = current; current = 0; }
                else current++;
            }
            if (current > longest) longest = current;
            return new Vector2(longest * size * AdvanceEm, lines * size * LineEm);
        }
    }

    internal sealed class NullGuiBackend : IGuiBackend
    {
        public void FillRect(Rect rect, Color color, Texture texture) { }
        public void DrawTexture(Rect rect, Texture texture, Color tint) { }
        public void DrawTextureUv(Rect rect, Texture texture, Rect uv, Color tint) { }
        public void DrawText(Rect rect, string text, Font font, int fontSize, FontStyle fontStyle,
                             TextAnchor anchor, Color color, bool wordWrap) { }
        public Vector2 MeasureText(string text, Font font, int fontSize, FontStyle fontStyle)
        {
            return FixedAdvanceFontMetrics.Measure(text, fontSize);
        }
        public void SetClip(Rect? clip) { }
    }

    internal sealed class NullRenderBackend : IRenderBackend
    {
        public void RenderCamera(Camera camera, Shader replacementShader, string replacementTag) { }
        public void Blit(Texture source, RenderTexture destination, Material material, int pass) { }
        public void BlitMultiTap(Texture source, RenderTexture destination, Material material, Vector2[] offsets) { }
        public void TextureChanged(Texture texture) { }
        public void ReadPixels(Texture2D target, Rect source, int destX, int destY) { }
        public void GLImmediate(int mode, Vector3[] vertices, Vector2[] texCoords, bool revertBackfacing) { }
        public void GizmoLine(Vector3 from, Vector3 to, Color color) { }
        public bool SetPass(Material material, int pass) { return true; }
    }

    /// <summary>Install points for the runtime. Setting null restores the no-op default.</summary>
    internal static class RenderHooks
    {
        private static IGuiBackend _gui = new NullGuiBackend();
        private static IRenderBackend _draw = new NullRenderBackend();

        /// <summary>Raised whenever a texture's pixel data changes (Apply, LoadImage, RenderTexture.Create).</summary>
        internal static event Action<Texture> TextureChanged;

        /// <summary>Raised when a <see cref="Texture"/> is destroyed via Object.Destroy / DestroyImmediate.</summary>
        internal static event Action<Texture> TextureDestroyed;

        internal static IGuiBackend Gui
        {
            get { return _gui; }
            set { _gui = value ?? new NullGuiBackend(); }
        }

        internal static IRenderBackend Draw
        {
            get { return _draw; }
            set { _draw = value ?? new NullRenderBackend(); }
        }

        internal static void NotifyTextureChanged(Texture texture)
        {
            _draw.TextureChanged(texture);
            Action<Texture> handlers = TextureChanged;
            if (handlers != null) handlers(texture);
        }

        internal static void NotifyTextureDestroyed(Texture texture)
        {
            Action<Texture> handlers = TextureDestroyed;
            if (handlers != null) handlers(texture);
        }
    }
}
