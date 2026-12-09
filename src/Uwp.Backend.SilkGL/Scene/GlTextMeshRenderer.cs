// GL side of TextMesh drawing. Each TextMesh is one model-space vertex list (TextMeshGeometry) drawn with a
// small unlit alpha-coverage program. The glyph atlas comes from the same FontAtlasCache the GUI pass uses, so
// the 2D and 3D text share one font. Drawn after the opaque and transparent meshes, depth-tested, without depth
// writes, back to front.

#nullable enable

using System;
using System.Collections.Generic;
using Silk.NET.OpenGL;
using Uwp.Backend.SilkGL.Assets;
using Uwp.Backend.SilkGL.Gui;
using GL = Silk.NET.OpenGL.GL;
using PrimitiveType = Silk.NET.OpenGL.PrimitiveType;

namespace Uwp.Backend.SilkGL;

internal sealed unsafe class GlTextMeshRenderer : IDisposable
{
    private const string VertexSource = @"#version 330 core
layout(location = 0) in vec3 aPos;
layout(location = 1) in vec2 aUv;
layout(location = 2) in vec4 aColor;
uniform mat4 uModel;
uniform mat4 uViewProj;
out vec2 vUv;
out vec4 vColor;
void main() {
    gl_Position = uViewProj * (uModel * vec4(aPos, 1.0));
    vUv = aUv;
    vColor = aColor;
}
";

    private const string FragmentSource = @"#version 330 core
in vec2 vUv;
in vec4 vColor;
uniform sampler2D uTexture;
out vec4 fragColor;
void main() {
    float coverage = texture(uTexture, vUv).a;
    vec4 c = vec4(vColor.rgb, vColor.a * coverage);
    if (c.a <= 0.001) discard;
    fragColor = c;
}
";

    private GL? _gl;
    private GlProgram? _program;
    private uint _vao;
    private uint _vbo;
    private readonly Dictionary<(bool Bold, int Size), uint> _textures = new Dictionary<(bool, int), uint>();
    private readonly List<uint> _pendingTextureDeletes = new List<uint>();

    /// <param name="fonts">
    /// Glyph atlas cache. Pass the one the GUI pass uses so each font is baked once and both passes see the same
    /// LRU. The cache is not owned here; this renderer only releases the GL textures it uploaded from it.
    /// </param>
    public GlTextMeshRenderer(FontAtlasCache fonts)
    {
        _fonts = fonts ?? throw new ArgumentNullException(nameof(fonts));
        _fonts.Evicted += OnAtlasEvicted;
    }

    private readonly FontAtlasCache _fonts;

    /// <summary>Draws the items for one camera. Items must already be sorted back to front.</summary>
    public void Draw(GL gl, IReadOnlyList<TextMeshDrawItem> items, float[] viewProj)
    {
        try
        {
            if (items.Count == 0) return;
            EnsureResources(gl);

            gl.Enable(EnableCap.Blend);
            gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
            gl.DepthMask(false);
            gl.Disable(EnableCap.CullFace);

            _program!.Use();
            _program.SetInt("uTexture", 0);
            _program.SetMat4RowMajor("uViewProj", viewProj);
            gl.ActiveTexture(TextureUnit.Texture0);
            gl.BindVertexArray(_vao);
            gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);

            foreach (TextMeshDrawItem item in items)
            {
                if (item.QuadCount == 0) continue;
                float[] vertices = item.Geometry.Vertices;
                uint tex = GetAtlasTexture(gl, item.Atlas);
                _program.SetMat4RowMajor("uModel", item.Model);
                gl.BindTexture(TextureTarget.Texture2D, tex);
                fixed (float* p = vertices)
                {
                    gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(vertices.Length * sizeof(float)), p,
                                  BufferUsageARB.StreamDraw);
                }
                gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)(item.QuadCount * TextMeshGeometry.VerticesPerQuad));
            }
        }
        finally
        {
            gl.BindVertexArray(0);
            gl.BindTexture(TextureTarget.Texture2D, 0);
            gl.DepthMask(true);
            gl.Disable(EnableCap.Blend);
            FlushPendingTextureDeletes();
        }
    }

    public void Dispose()
    {
        _fonts.Evicted -= OnAtlasEvicted;
        GL? gl = _gl;
        if (gl != null)
        {
            foreach (uint tex in _textures.Values) gl.DeleteTexture(tex);
            foreach (uint tex in _pendingTextureDeletes) gl.DeleteTexture(tex);
            if (_vbo != 0) gl.DeleteBuffer(_vbo);
            if (_vao != 0) gl.DeleteVertexArray(_vao);
        }
        _program?.Dispose();
        _program = null;
        _textures.Clear();
        _pendingTextureDeletes.Clear();
        _vbo = 0;
        _vao = 0;
        _gl = null;
    }

    private void EnsureResources(GL gl)
    {
        if (_gl == gl && _program != null) return;
        Dispose();
        _gl = gl;
        _program = new GlProgram(gl, VertexSource, FragmentSource);

        _vao = gl.GenVertexArray();
        _vbo = gl.GenBuffer();
        gl.BindVertexArray(_vao);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        int stride = TextMeshGeometry.FloatsPerVertex * sizeof(float);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, (uint)stride, (void*)0);
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, (uint)stride, (void*)(3 * sizeof(float)));
        gl.EnableVertexAttribArray(2);
        gl.VertexAttribPointer(2, 4, VertexAttribPointerType.Float, false, (uint)stride, (void*)(5 * sizeof(float)));
        gl.BindVertexArray(0);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, 0);
    }

    private uint GetAtlasTexture(GL gl, FontAtlas atlas)
    {
        var key = (atlas.Bold, atlas.PixelSize);
        if (_textures.TryGetValue(key, out uint existing)) return existing;

        byte[] rgba = atlas.CreateRgba();
        gl.GetInteger(GetPName.TextureBinding2D, out int prevTex);
        uint tex = gl.GenTexture();
        gl.BindTexture(TextureTarget.Texture2D, tex);
        fixed (byte* p = rgba)
        {
            gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8,
                          (uint)atlas.Width, (uint)atlas.Height, 0,
                          PixelFormat.Rgba, PixelType.UnsignedByte, p);
        }
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)GLEnum.Linear);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)GLEnum.Linear);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)GLEnum.ClampToEdge);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)GLEnum.ClampToEdge);
        gl.BindTexture(TextureTarget.Texture2D, (uint)prevTex);

        _textures[key] = tex;
        return tex;
    }

    private void OnAtlasEvicted((bool Bold, int Size) key)
    {
        if (_textures.Remove(key, out uint tex))
        {
            // Deferred to the end of Draw so a texture still referenced by this frame's items stays valid.
            _pendingTextureDeletes.Add(tex);
        }
    }

    private void FlushPendingTextureDeletes()
    {
        if (_pendingTextureDeletes.Count == 0 || _gl == null) return;
        foreach (uint tex in _pendingTextureDeletes) _gl.DeleteTexture(tex);
        _pendingTextureDeletes.Clear();
    }
}
