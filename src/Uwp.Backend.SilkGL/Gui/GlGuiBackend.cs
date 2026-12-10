// GL implementation of the shim's IGuiBackend. IMGUI and GUIText/GUITexture calls record quads
// into a GuiBatch during the frame; EndFrame uploads one dynamic VBO and issues one draw per
// (texture, clip) run. Coordinates are top-left logical pixels (Unity IMGUI space); the projection
// maps Screen.width x Screen.height onto the framebuffer, while glyph atlases are baked at native
// framebuffer DPI scale so HiDPI text stays crisp.
// All calls must happen on the window thread inside a frame.

using System;
using System.Collections.Generic;
using Silk.NET.OpenGL;
using Uwp.Backend.SilkGL.Assets;
using UnityEngine;
using GL = Silk.NET.OpenGL.GL;
using Texture = UnityEngine.Texture;
using PrimitiveType = Silk.NET.OpenGL.PrimitiveType;

namespace Uwp.Backend.SilkGL.Gui
{
    internal sealed unsafe class GlGuiBackend : IGuiBackend, IDisposable
    {
        private readonly GL _gl;
        private readonly IGlTextureCache _textures;
        private readonly FontAtlasCache _fonts;
        private readonly GuiBatch _batch = new GuiBatch();
        private readonly Dictionary<(bool Bold, int Size), uint> _atlasTextures = new Dictionary<(bool, int), uint>();
        private readonly List<uint> _pendingTextureDeletes = new List<uint>();

        private uint _program;
        private uint _vao;
        private uint _vbo;
        private int _projectionLocation;
        private int _textureLocation;
        private bool _disposed;

        private int _framebufferWidth = 1;
        private int _framebufferHeight = 1;
        private float _logicalWidth = 1f;
        private float _logicalHeight = 1f;
        private float _dpiScale = 1f;

        public GlGuiBackend(GL gl, IGlTextureCache textures)
        {
            _gl = gl ?? throw new ArgumentNullException(nameof(gl));
            _textures = textures ?? throw new ArgumentNullException(nameof(textures));
            _fonts = new FontAtlasCache(DefaultAssets.RegularFontBytes, DefaultAssets.BoldFontBytes,
                                        FontAtlasCache.DefaultCapacity, OnAtlasEvicted);
            DefaultAssets.InstallDefaultGuiSkin();
            CreatePipeline();
        }

        internal GlGuiBackend(GL gl, IGlTextureCache textures, FontAtlasCache fonts)
        {
            _gl = gl ?? throw new ArgumentNullException(nameof(gl));
            _textures = textures ?? throw new ArgumentNullException(nameof(textures));
            _fonts = fonts ?? throw new ArgumentNullException(nameof(fonts));
            // The cache is shared (e.g. with the 3D TextMesh pass): release this backend's texture when any atlas is evicted.
            _fonts.Evicted += OnAtlasEvicted;
            DefaultAssets.InstallDefaultGuiSkin();
            CreatePipeline();
        }

        /// <summary>Number of vertices recorded in the current frame.</summary>
        internal int QueuedVertexCount => _batch.VertexCount;

        /// <summary>Starts a frame. Logical size is Screen.width x Screen.height; framebuffer is the GL target.</summary>
        public void BeginFrame(int framebufferWidth, int framebufferHeight, float logicalWidth, float logicalHeight)
        {
            ThrowIfDisposed();
            _framebufferWidth = Math.Max(1, framebufferWidth);
            _framebufferHeight = Math.Max(1, framebufferHeight);
            _logicalWidth = logicalWidth > 0f ? logicalWidth : _framebufferWidth;
            _logicalHeight = logicalHeight > 0f ? logicalHeight : _framebufferHeight;
            _dpiScale = Math.Clamp(MathF.Max(_framebufferWidth / _logicalWidth, _framebufferHeight / _logicalHeight), 1f, 4f);
            _batch.Clear();
        }

        /// <summary>Sets the clip for subsequent draws (top-left logical pixels). Null removes it.</summary>
        public void SetClip(Rect? clip)
        {
            _batch.Clip = clip.HasValue ? ToPixelRect(clip.Value) : (PixelRect?)null;
        }

        /// <summary>Sets the clip for subsequent draws (top-left logical pixels). Null removes it.</summary>
        internal void SetClip(PixelRect? clip)
        {
            _batch.Clip = clip;
        }

        /// <summary>Uploads and draws everything recorded since BeginFrame, then clears the batch.</summary>
        public void EndFrame()
        {
            ThrowIfDisposed();
            try
            {
                if (_batch.Commands.Count > 0) Flush();
            }
            finally
            {
                _batch.Clear();
                FlushPendingTextureDeletes();
            }
        }

        /// <summary>Drops all queued quads for the current frame without issuing GL draws.</summary>
        internal void DiscardFrame()
        {
            if (_disposed) return;
            _batch.Clear();
            FlushPendingTextureDeletes();
        }

        /// <summary>When set (by GuiFramePass for a traced frame), every draw call is recorded into it.</summary>
        internal DrawTrace? Trace { get; set; }

        public void FillRect(Rect rect, Color color, Texture texture)
        {
            uint tex = _textures.Get(texture);
            Trace?.AddGui("fill", rect, texture, TextureState(texture, tex), color);
            _batch.AddQuad(ToPixelRect(rect), GuiUv.Full, color, tex);
        }

        public void DrawTexture(Rect rect, Texture texture, Color tint)
        {
            uint tex = _textures.Get(texture);
            Trace?.AddGui("texture", rect, texture, TextureState(texture, tex), tint);
            _batch.AddQuad(ToPixelRect(rect), GuiUv.Full, tint, tex);
        }

        public void DrawTextureUv(Rect rect, Texture texture, Rect uv, Color tint)
        {
            if (texture == null) return;
            uint tex = _textures.Get(texture);
            Trace?.AddGui("texture-uv", rect, texture, TextureState(texture, tex), tint);
            _batch.AddQuad(ToPixelRect(rect), GuiUv.FromTextureRect(uv.x, uv.y, uv.width, uv.height), tint, tex);
        }

        private string TextureState(Texture? texture, uint name) =>
            texture == null ? "none" : name == _textures.White ? "fallback" : "ok";

        public void DrawText(Rect rect, string text, Font font, int fontSize, FontStyle fontStyle,
                             TextAnchor anchor, Color color, bool wordWrap)
        {
            DrawText(rect, text, font, fontSize, fontStyle, anchor, color, wordWrap, 1f, GuiTextLayout.TabSpaces, false);
        }

        internal void DrawText(Rect rect, string text, Font? font, int fontSize, FontStyle fontStyle,
                               TextAnchor anchor, Color color, bool wordWrap,
                               float lineSpacing, float tabSize, bool richText)
        {
            if (string.IsNullOrEmpty(text) || color.a <= 0f) return;
            Trace?.AddGui("text", rect, null, "none", color, text);

            if (richText && text.IndexOf('<') >= 0)
            {
                DrawRichText(rect, text, fontSize, fontStyle, anchor, color, lineSpacing, tabSize);
                return;
            }

            int logicalSize = FontAtlasCache.NormalizeSize(fontSize);
            int bakedSize = FontAtlasCache.NormalizeSize((int)MathF.Round(logicalSize * _dpiScale));
            float atlasToLogical = (float)logicalSize / bakedSize;

            FontAtlas atlas = _fonts.Get(fontStyle, bakedSize);
            float hf = GuiTextLayout.HorizontalFactor(anchor);
            float vf = GuiTextLayout.VerticalFactor(anchor);
            float wrapAtlasWidth = wordWrap ? rect.width / atlasToLogical : 0f;
            TextLayoutResult layout = GuiTextLayout.Layout(atlas, text, wrapAtlasWidth, hf, lineSpacing, tabSize);

            float layoutW = layout.Width * atlasToLogical;
            float layoutH = layout.Height * atlasToLogical;
            float originX = MathF.Round(rect.x + (rect.width - layoutW) * hf);
            float originY = MathF.Round(rect.y + (rect.height - layoutH) * vf);
            uint tex = GetAtlasTexture(atlas);
            float aw = atlas.Width, ah = atlas.Height;

            foreach (LaidOutGlyph g in layout.Glyphs)
            {
                GlyphMetrics m = atlas.Glyph(g.Codepoint);
                float w = (m.X1 - m.X0) * atlasToLogical;
                float h = (m.Y1 - m.Y0) * atlasToLogical;
                if (!(w > 0f) || !(h > 0f)) continue;
                PixelRect dst = new PixelRect(
                    originX + (g.X + m.XOff) * atlasToLogical,
                    originY + (g.BaselineY + m.YOff) * atlasToLogical,
                    w, h);
                // Atlas row 0 is the top row, so top edges sample the small v values.
                GuiUv uv = new GuiUv(m.X0 / aw, m.Y0 / ah, m.X1 / aw, m.Y1 / ah);
                _batch.AddQuad(dst, uv, color, tex);
            }
        }

        public Vector2 MeasureText(string text, Font font, int fontSize, FontStyle fontStyle)
        {
            return MeasureText(text, font, fontSize, fontStyle, 1f, GuiTextLayout.TabSpaces, false);
        }

        internal Vector2 MeasureText(string text, Font? font, int fontSize, FontStyle fontStyle,
                                     float lineSpacing, float tabSize, bool richText)
        {
            if (string.IsNullOrEmpty(text)) return new Vector2(0f, 0f);
            string plain = richText ? GuiRichText.StripTags(text) : text;
            if (string.IsNullOrEmpty(plain)) return new Vector2(0f, 0f);
            FontAtlas atlas = _fonts.Get(fontStyle, fontSize);
            (float w, float h) = GuiTextLayout.Measure(atlas, plain, lineSpacing, tabSize);
            return new Vector2(w, h);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _fonts.Evicted -= OnAtlasEvicted;
            FlushPendingTextureDeletes();
            foreach (uint tex in _atlasTextures.Values) _gl.DeleteTexture(tex);
            _atlasTextures.Clear();
            if (_vbo != 0) _gl.DeleteBuffer(_vbo);
            if (_vao != 0) _gl.DeleteVertexArray(_vao);
            if (_program != 0) _gl.DeleteProgram(_program);
            _vbo = _vao = _program = 0;
        }

        private void DrawRichText(Rect rect, string text, int baseFontSize, FontStyle baseStyle,
                                  TextAnchor anchor, Color baseColor, float lineSpacing, float tabSize)
        {
            List<RichTextSpan> spans = GuiRichText.Parse(text, baseStyle, baseColor,
                                                         FontAtlasCache.NormalizeSize(baseFontSize));
            if (spans.Count == 0) return;

            int baseLogical = FontAtlasCache.NormalizeSize(baseFontSize);
            FontAtlas baseAtlas = _fonts.Get(baseStyle, baseLogical);
            float effectiveLineSpacing = lineSpacing > 0f ? lineSpacing : 1f;
            float lineHeight = baseAtlas.LineHeight * effectiveLineSpacing;

            // Measure plain lines for alignment.
            string plain = GuiRichText.StripTags(text).Replace("\r\n", "\n").Replace('\r', '\n');
            string[] plainLines = plain.Split('\n');
            float[] lineWidths = new float[plainLines.Length];
            float blockWidth = 0f;
            for (int i = 0; i < plainLines.Length; i++)
            {
                lineWidths[i] = GuiTextLayout.LineWidth(baseAtlas, plainLines[i], tabSize);
                if (lineWidths[i] > blockWidth) blockWidth = lineWidths[i];
            }
            float blockHeight = plainLines.Length * lineHeight;

            float hf = GuiTextLayout.HorizontalFactor(anchor);
            float vf = GuiTextLayout.VerticalFactor(anchor);
            float originX = MathF.Round(rect.x + (rect.width - blockWidth) * hf);
            float originY = MathF.Round(rect.y + (rect.height - blockHeight) * vf);

            int lineIndex = 0;
            float penX = originX + (blockWidth - lineWidths[0]) * hf;
            float baselineY = originY + baseAtlas.Ascent;
            int prevCp = -1;

            foreach (RichTextSpan span in spans)
            {
                int spanLogical = FontAtlasCache.NormalizeSize(span.FontSize);
                int bakedSize = FontAtlasCache.NormalizeSize((int)MathF.Round(spanLogical * _dpiScale));
                float atlasToLogical = (float)spanLogical / bakedSize;
                FontAtlas atlas = _fonts.Get(span.Style, bakedSize);
                uint tex = GetAtlasTexture(atlas);
                float aw = atlas.Width, ah = atlas.Height;
                float tabSpaces = tabSize >= 0f ? tabSize : GuiTextLayout.TabSpaces;

                string normalized = span.Text.Replace("\r\n", "\n").Replace('\r', '\n');
                foreach (char ch in normalized)
                {
                    if (ch == '\n')
                    {
                        lineIndex++;
                        float lw = lineIndex < lineWidths.Length ? lineWidths[lineIndex] : 0f;
                        penX = originX + (blockWidth - lw) * hf;
                        baselineY = originY + lineIndex * lineHeight + baseAtlas.Ascent;
                        prevCp = -1;
                        continue;
                    }
                    if (ch == '\t')
                    {
                        penX += tabSpaces * atlas.Advance(' ') * atlasToLogical;
                        prevCp = -1;
                        continue;
                    }
                    int cp = ch;
                    if (prevCp >= 0) penX += atlas.Kerning(prevCp, cp) * atlasToLogical;
                    GlyphMetrics m = atlas.Glyph(cp);
                    float w = (m.X1 - m.X0) * atlasToLogical;
                    float h = (m.Y1 - m.Y0) * atlasToLogical;
                    if (w > 0f && h > 0f && span.Color.a > 0f)
                    {
                        PixelRect dst = new PixelRect(
                            penX + m.XOff * atlasToLogical,
                            baselineY + m.YOff * atlasToLogical,
                            w, h);
                        GuiUv uv = new GuiUv(m.X0 / aw, m.Y0 / ah, m.X1 / aw, m.Y1 / ah);
                        _batch.AddQuad(dst, uv, span.Color, tex);
                    }
                    penX += m.Advance * atlasToLogical;
                    prevCp = cp;
                }
            }
        }

        private void OnAtlasEvicted((bool Bold, int Size) key)
        {
            if (_atlasTextures.Remove(key, out uint tex))
            {
                // Defer GL deletion until after EndFrame() so queued draw commands keep valid texture IDs.
                _pendingTextureDeletes.Add(tex);
            }
        }

        private void FlushPendingTextureDeletes()
        {
            if (_pendingTextureDeletes.Count == 0) return;
            foreach (uint tex in _pendingTextureDeletes) _gl.DeleteTexture(tex);
            _pendingTextureDeletes.Clear();
        }

        private static PixelRect ToPixelRect(Rect r) => new PixelRect(r.x, r.y, r.width, r.height);

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException(nameof(GlGuiBackend));
        }

        private uint GetAtlasTexture(FontAtlas atlas)
        {
            var key = (atlas.Bold, atlas.PixelSize);
            if (_atlasTextures.TryGetValue(key, out uint existing)) return existing;

            byte[] rgba = atlas.CreateRgba();
            _gl.GetInteger(GetPName.TextureBinding2D, out int prevTex);
            uint tex = _gl.GenTexture();
            _gl.BindTexture(TextureTarget.Texture2D, tex);
            fixed (byte* p = rgba)
            {
                _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8,
                               (uint)atlas.Width, (uint)atlas.Height, 0,
                               PixelFormat.Rgba, PixelType.UnsignedByte, p);
            }
            _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)GLEnum.Linear);
            _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)GLEnum.Linear);
            _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)GLEnum.ClampToEdge);
            _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)GLEnum.ClampToEdge);
            _gl.BindTexture(TextureTarget.Texture2D, (uint)prevTex);

            _atlasTextures[key] = tex;
            return tex;
        }

        private void CreatePipeline()
        {
            uint vs = 0, fs = 0, program = 0, vao = 0, vbo = 0;
            try
            {
                vs = CompileShader(ShaderType.VertexShader, GuiShaders.Vertex);
                fs = CompileShader(ShaderType.FragmentShader, GuiShaders.Fragment);
                program = _gl.CreateProgram();
                _gl.AttachShader(program, vs);
                _gl.AttachShader(program, fs);
                _gl.LinkProgram(program);
                _gl.GetProgram(program, GLEnum.LinkStatus, out int linked);
                string? log = linked == 0 ? _gl.GetProgramInfoLog(program) : null;
                _gl.DetachShader(program, vs);
                _gl.DetachShader(program, fs);
                _gl.DeleteShader(vs);
                vs = 0;
                _gl.DeleteShader(fs);
                fs = 0;
                if (linked == 0) throw new InvalidOperationException("GUI shader link failed: " + log);

                _projectionLocation = _gl.GetUniformLocation(program, "uProjection");
                _textureLocation = _gl.GetUniformLocation(program, "uTexture");

                _gl.GetInteger(GetPName.VertexArrayBinding, out int prevVao);
                _gl.GetInteger(GetPName.ArrayBufferBinding, out int prevVbo);

                vao = _gl.GenVertexArray();
                vbo = _gl.GenBuffer();
                _gl.BindVertexArray(vao);
                _gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);
                int stride = GuiBatch.FloatsPerVertex * sizeof(float);
                _gl.EnableVertexAttribArray(0);
                _gl.VertexAttribPointer(0, 2, VertexAttribPointerType.Float, false, (uint)stride, (void*)0);
                _gl.EnableVertexAttribArray(1);
                _gl.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, (uint)stride, (void*)(2 * sizeof(float)));
                _gl.EnableVertexAttribArray(2);
                _gl.VertexAttribPointer(2, 4, VertexAttribPointerType.Float, false, (uint)stride, (void*)(4 * sizeof(float)));
                _gl.BindVertexArray((uint)prevVao);
                _gl.BindBuffer(BufferTargetARB.ArrayBuffer, (uint)prevVbo);

                _program = program;
                _vao = vao;
                _vbo = vbo;
            }
            catch
            {
                if (vs != 0) _gl.DeleteShader(vs);
                if (fs != 0) _gl.DeleteShader(fs);
                if (program != 0) _gl.DeleteProgram(program);
                if (vbo != 0) _gl.DeleteBuffer(vbo);
                if (vao != 0) _gl.DeleteVertexArray(vao);
                throw;
            }
        }

        private uint CompileShader(ShaderType type, string source)
        {
            uint shader = _gl.CreateShader(type);
            _gl.ShaderSource(shader, source);
            _gl.CompileShader(shader);
            _gl.GetShader(shader, ShaderParameterName.CompileStatus, out int ok);
            if (ok == 0)
            {
                string log = _gl.GetShaderInfoLog(shader);
                _gl.DeleteShader(shader);
                throw new InvalidOperationException($"GUI {type} compile failed: {log}");
            }
            return shader;
        }

        private void Flush()
        {
            float[] vertices = _batch.ToVertexArray();
            float sx = _framebufferWidth / _logicalWidth;
            float sy = _framebufferHeight / _logicalHeight;

            // Save all GL state that this pass modifies so callers never inherit GUI state.
            bool prevBlend = _gl.IsEnabled(EnableCap.Blend);
            bool prevDepth = _gl.IsEnabled(EnableCap.DepthTest);
            bool prevCull = _gl.IsEnabled(EnableCap.CullFace);
            bool prevScissor = _gl.IsEnabled(EnableCap.ScissorTest);
            Span<int> prevViewport = stackalloc int[4];
            _gl.GetInteger(GetPName.Viewport, prevViewport);
            Span<int> prevScissorBox = stackalloc int[4];
            _gl.GetInteger(GetPName.ScissorBox, prevScissorBox);
            _gl.GetInteger(GetPName.BlendSrcRgb, out int prevBlendSrcRgb);
            _gl.GetInteger(GetPName.BlendDstRgb, out int prevBlendDstRgb);
            _gl.GetInteger(GetPName.BlendSrcAlpha, out int prevBlendSrcAlpha);
            _gl.GetInteger(GetPName.BlendDstAlpha, out int prevBlendDstAlpha);
            _gl.GetInteger(GetPName.CurrentProgram, out int prevProgram);
            _gl.GetInteger(GetPName.VertexArrayBinding, out int prevVao);
            _gl.GetInteger(GetPName.ArrayBufferBinding, out int prevVbo);
            _gl.GetInteger(GetPName.ActiveTexture, out int prevActiveTex);
            _gl.ActiveTexture(TextureUnit.Texture0);
            _gl.GetInteger(GetPName.TextureBinding2D, out int prevTex0);

            try
            {
                _gl.Enable(EnableCap.Blend);
                // Source-over blending for both RGB and alpha so compositing translucent output preserves alpha.
                _gl.BlendFuncSeparate(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha,
                                      BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
                _gl.Disable(EnableCap.DepthTest);
                _gl.Disable(EnableCap.CullFace);
                _gl.Viewport(0, 0, (uint)_framebufferWidth, (uint)_framebufferHeight);

                float[] projection =
                {
                    2f / _logicalWidth, 0f, 0f, 0f,
                    0f, -2f / _logicalHeight, 0f, 0f,
                    0f, 0f, -1f, 0f,
                    -1f, 1f, 0f, 1f,
                };

                _gl.UseProgram(_program);
                fixed (float* pm = projection) _gl.UniformMatrix4(_projectionLocation, 1, false, pm);
                _gl.Uniform1(_textureLocation, 0);

                _gl.BindVertexArray(_vao);
                _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
                fixed (float* pv = vertices)
                    _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(vertices.Length * sizeof(float)), pv, BufferUsageARB.StreamDraw);

                foreach (GuiDrawCommand cmd in _batch.Commands)
                {
                    if (cmd.Clip is PixelRect clip)
                    {
                        // GL scissor is bottom-left and in framebuffer pixels.
                        int x = (int)MathF.Floor(clip.X * sx);
                        int y = (int)MathF.Floor(_framebufferHeight - (clip.Y + clip.Height) * sy);
                        int w = (int)MathF.Ceiling(clip.Width * sx);
                        int h = (int)MathF.Ceiling(clip.Height * sy);
                        _gl.Enable(EnableCap.ScissorTest);
                        _gl.Scissor(x, y, (uint)Math.Max(0, w), (uint)Math.Max(0, h));
                    }
                    else
                    {
                        _gl.Disable(EnableCap.ScissorTest);
                    }
                    _gl.BindTexture(TextureTarget.Texture2D, cmd.Texture);
                    _gl.DrawArrays(PrimitiveType.Triangles, cmd.FirstVertex, (uint)cmd.VertexCount);
                }
            }
            finally
            {
                _gl.ActiveTexture(TextureUnit.Texture0);
                _gl.BindTexture(TextureTarget.Texture2D, (uint)prevTex0);
                _gl.ActiveTexture((TextureUnit)prevActiveTex);
                _gl.BindBuffer(BufferTargetARB.ArrayBuffer, (uint)prevVbo);
                _gl.BindVertexArray((uint)prevVao);
                _gl.UseProgram((uint)prevProgram);
                _gl.BlendFuncSeparate((BlendingFactor)prevBlendSrcRgb, (BlendingFactor)prevBlendDstRgb,
                                      (BlendingFactor)prevBlendSrcAlpha, (BlendingFactor)prevBlendDstAlpha);
                _gl.Scissor(prevScissorBox[0], prevScissorBox[1],
                            (uint)Math.Max(0, prevScissorBox[2]), (uint)Math.Max(0, prevScissorBox[3]));
                _gl.Viewport(prevViewport[0], prevViewport[1],
                             (uint)Math.Max(0, prevViewport[2]), (uint)Math.Max(0, prevViewport[3]));
                SetFlag(EnableCap.Blend, prevBlend);
                SetFlag(EnableCap.DepthTest, prevDepth);
                SetFlag(EnableCap.CullFace, prevCull);
                SetFlag(EnableCap.ScissorTest, prevScissor);
            }
        }

        private void SetFlag(EnableCap cap, bool on)
        {
            if (on) _gl.Enable(cap);
            else _gl.Disable(cap);
        }
    }
}
