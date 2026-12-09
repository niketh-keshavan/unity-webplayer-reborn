// GL side of the legacy particle pass. ParticleDrawList builds the quads on the CPU; this uploads them into one
// reused dynamic buffer per camera and draws each item as a run of triangles. The buffer grows when a frame needs
// more room and is otherwise updated with BufferSubData, so steady-state frames allocate nothing on the GPU.

#nullable enable

using System;
using Silk.NET.OpenGL;
using GL = Silk.NET.OpenGL.GL;
using PrimitiveType = Silk.NET.OpenGL.PrimitiveType;

namespace Uwp.Backend.SilkGL;

internal sealed unsafe class GlParticleRenderer : IDisposable
{
    private const string VertexSource = @"#version 330 core
layout(location = 0) in vec3 aPos;
layout(location = 1) in vec2 aUv;
layout(location = 2) in vec4 aColor;
uniform mat4 uViewProj;
out vec2 vUv;
out vec4 vColor;
void main() {
    gl_Position = uViewProj * vec4(aPos, 1.0);
    vUv = aUv;
    vColor = aColor;
}
";

    // Vertex colour already carries the material tint (ParticleDrawList), so the fragment only multiplies texture x colour.
    private const string FragmentSource = @"#version 330 core
in vec2 vUv;
in vec4 vColor;
uniform sampler2D uTexture;
out vec4 fragColor;
void main() {
    vec4 c = texture(uTexture, vUv) * vColor;
    if (c.a <= 0.001) discard;
    fragColor = c;
}
";

    private GL? _gl;
    private GlProgram? _program;
    private uint _vao;
    private uint _vbo;
    private int _capacityFloats;

    /// <summary>Uploads the first vertexCount vertices of vertices. Call once per camera, before Begin.</summary>
    public void Upload(GL gl, float[] vertices, int vertexCount)
    {
        if (vertexCount <= 0) return;
        EnsureResources(gl);

        int floats = vertexCount * ParticleDrawList.FloatsPerVertex;
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, _vbo);
        if (floats > _capacityFloats)
        {
            int capacity = Math.Max(floats, _capacityFloats * 2);
            gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(capacity * sizeof(float)), (void*)0,
                          BufferUsageARB.DynamicDraw);
            _capacityFloats = capacity;
        }
        fixed (float* p = vertices)
        {
            gl.BufferSubData(BufferTargetARB.ArrayBuffer, (nint)0, (nuint)(floats * sizeof(float)), p);
        }
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, 0);
    }

    /// <summary>
    /// Sets the per-camera uniforms. Pair with End. Uniform values stay with the program object, so Draw re-binds the
    /// program and VAO itself: mesh items can sit between particle items in the sorted transparent queue.
    /// </summary>
    public void Begin(GL gl, float[] viewProj)
    {
        EnsureResources(gl);
        _program!.Use();
        _program.SetInt("uTexture", 0);
        _program.SetMat4RowMajor("uViewProj", viewProj);
    }

    /// <summary>Draws one item: vertices [firstVertex, firstVertex + vertexCount) of the last upload.</summary>
    public void Draw(GL gl, uint texture, int firstVertex, int vertexCount)
    {
        _program!.Use();
        gl.BindVertexArray(_vao);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, texture);
        gl.DrawArrays(PrimitiveType.Triangles, firstVertex, (uint)vertexCount);
    }

    public void End(GL gl)
    {
        gl.BindVertexArray(0);
        gl.BindTexture(TextureTarget.Texture2D, 0);
    }

    public void Dispose()
    {
        GL? gl = _gl;
        if (gl != null)
        {
            if (_vbo != 0) gl.DeleteBuffer(_vbo);
            if (_vao != 0) gl.DeleteVertexArray(_vao);
        }
        _program?.Dispose();
        _program = null;
        _vbo = 0;
        _vao = 0;
        _capacityFloats = 0;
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
        int stride = ParticleDrawList.FloatsPerVertex * sizeof(float);
        gl.EnableVertexAttribArray(0);
        gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, (uint)stride, (void*)0);
        gl.EnableVertexAttribArray(1);
        gl.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, (uint)stride, (void*)(3 * sizeof(float)));
        gl.EnableVertexAttribArray(2);
        gl.VertexAttribPointer(2, 4, VertexAttribPointerType.Float, false, (uint)stride, (void*)(5 * sizeof(float)));
        gl.BindVertexArray(0);
        gl.BindBuffer(BufferTargetARB.ArrayBuffer, 0);
        _capacityFloats = 0;
    }
}
