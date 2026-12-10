#nullable enable

using System;
using Silk.NET.OpenGL;
using UnityEngine;
using GL = Silk.NET.OpenGL.GL;
using Texture = UnityEngine.Texture;

namespace Uwp.Backend.SilkGL;

/// <summary>Draws a six-sided sky with no camera translation or depth writes.</summary>
internal sealed class GlSkybox : IDisposable
{
    private static readonly string[] FaceNames = { "_RightTex", "_LeftTex", "_UpTex", "_DownTex", "_FrontTex", "_BackTex" };
    private static readonly string[] UniformNames = { "uRight", "uLeft", "uUp", "uDown", "uFront", "uBack" };
    private GL? _gl;
    private GlProgram? _program;
    private uint _vao;

    private const string Vertex = """
        #version 330 core
        out vec2 vNdc;
        void main() {
            vNdc = vec2((gl_VertexID << 1) & 2, gl_VertexID & 2) * 2.0 - 1.0;
            gl_Position = vec4(vNdc, 0.0, 1.0);
        }
        """;

    private const string Fragment = """
        #version 330 core
        in vec2 vNdc;
        uniform vec3 uRightAxis, uUpAxis, uForwardAxis;
        uniform mat4 uInverseProjection;
        uniform int uOrtho;
        uniform float uRotation;
        uniform vec4 uTint;
        uniform float uExposure;
        uniform sampler2D uRight, uLeft, uUp, uDown, uFront, uBack;
        out vec4 fragColor;
        void main() {
            vec3 p = (uInverseProjection * vec4(vNdc, 1.0, 1.0)).xyz;
            vec3 d = uOrtho != 0 ? uForwardAxis : p.x*uRightAxis + p.y*uUpAxis + p.z*uForwardAxis;
            // _Rotation turns the sky; sampling the unrotated sky needs the inverse turn.
            float cs = cos(uRotation), sn = sin(uRotation);
            d = vec3(cs*d.x + sn*d.z, d.y, -sn*d.x + cs*d.z);
            vec3 a = abs(d);
            vec4 c;
            if (a.x >= a.y && a.x >= a.z) {
                vec2 uv = vec2(d.x > 0.0 ? -d.z : d.z, d.y) / a.x * 0.5 + 0.5;
                // Unity labels the left face +X and the right face -X.
                c = d.x > 0.0 ? texture(uLeft, uv) : texture(uRight, uv);
            } else if (a.y >= a.z) {
                vec2 uv = vec2(d.x, d.y > 0.0 ? -d.z : d.z) / a.y * 0.5 + 0.5;
                c = d.y > 0.0 ? texture(uUp, uv) : texture(uDown, uv);
            } else {
                vec2 uv = vec2(d.z > 0.0 ? d.x : -d.x, d.y) / a.z * 0.5 + 0.5;
                c = d.z > 0.0 ? texture(uFront, uv) : texture(uBack, uv);
            }
            fragColor = vec4(c.rgb * uTint.rgb * (2.0*uExposure), 1.0);
        }
        """;

    internal static Material? SelectMaterial(Camera camera)
    {
        if (camera.clearFlags != CameraClearFlags.Skybox) return null;
        Skybox local = camera.GetComponent<Skybox>();
        return local != null && local.enabled && local.material != null ? local.material : RenderSettings.skybox;
    }

    public void Draw(GlContext context, Camera camera)
    {
        Material? material = SelectMaterial(camera);
        if (material == null || material.shader == null ||
            !material.shader.shaderName.Contains("skybox", StringComparison.OrdinalIgnoreCase)) return;
        // A cubemap or unsupported shader must not paint a white background via the texture cache fallback.
        var faces = new Texture[FaceNames.Length];
        for (int i = 0; i < faces.Length; i++)
        {
            if (material.GetTexture(FaceNames[i]) is not Texture2D face || face == null) return;
            faces[i] = face;
        }

        GL gl = context.Gl;
        if (_program == null)
        {
            _gl = gl;
            _program = new GlProgram(gl, Vertex, Fragment);
            _vao = gl.GenVertexArray();
        }
        gl.Disable(EnableCap.DepthTest);
        gl.Disable(EnableCap.CullFace);
        gl.Disable(EnableCap.Blend);
        gl.DepthMask(false);
        _program.Use();
        _program.SetMat4RowMajor("uInverseProjection", SceneMath.FromShim(camera.projectionMatrix.inverse));
        // The shim camera looks along +Z. Transform directions ignore translation and scale.
        Axis("uRightAxis", camera.transform.right);
        Axis("uUpAxis", camera.transform.up);
        Axis("uForwardAxis", camera.transform.forward);
        _program.SetInt("uOrtho", camera.orthographic ? 1 : 0);
        _program.SetFloat("uRotation",
            (material.HasProperty("_Rotation") ? material.GetFloat("_Rotation") : 0f) * (float)(Math.PI / 180.0));
        Color tint = material.HasProperty("_Tint") ? material.GetColor("_Tint") : new Color(0.5f, 0.5f, 0.5f);
        _program.SetVec4("uTint", tint.r, tint.g, tint.b, tint.a);
        _program.SetFloat("uExposure", material.HasProperty("_Exposure") ? material.GetFloat("_Exposure") : 1f);
        // Lazy uploads bind on the current texture unit. Resolve all IDs before assigning sampler units.
        Span<uint> textures = stackalloc uint[6];
        gl.ActiveTexture(TextureUnit.Texture0);
        for (int i = 0; i < faces.Length; i++) textures[i] = context.Textures.Get(faces[i]);
        for (int i = 0; i < textures.Length; i++)
        {
            _program.SetInt(UniformNames[i], i);
            gl.ActiveTexture(TextureUnit.Texture0 + i);
            gl.BindTexture(TextureTarget.Texture2D, textures[i]);
        }
        gl.BindVertexArray(_vao);
        gl.DrawArrays(Silk.NET.OpenGL.PrimitiveType.Triangles, 0, 3);
        for (int i = 0; i < faces.Length; i++)
        {
            gl.ActiveTexture(TextureUnit.Texture0 + i);
            gl.BindTexture(TextureTarget.Texture2D, 0);
        }
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.DepthMask(true);

        void Axis(string name, Vector3 v) => _program.SetVec3(name, v.x, v.y, v.z);
    }

    public void Dispose()
    {
        if (_vao != 0) _gl!.DeleteVertexArray(_vao);
        _vao = 0;
        _program?.Dispose();
        _program = null;
        _gl = null;
    }
}
