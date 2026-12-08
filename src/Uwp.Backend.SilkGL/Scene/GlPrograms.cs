#nullable enable

using System;
using System.Collections.Generic;
using Silk.NET.OpenGL;

namespace Uwp.Backend.SilkGL;

/// <summary>A linked GL program with cached uniform locations.</summary>
public sealed class GlProgram : IDisposable
{
    private readonly GL _gl;
    private readonly Dictionary<string, int> _locations = new Dictionary<string, int>(StringComparer.Ordinal);
    private uint _id;

    public GlProgram(GL gl, string vertexSource, string fragmentSource)
    {
        _gl = gl;
        uint vs = 0;
        uint fs = 0;
        try
        {
            vs = Compile(ShaderType.VertexShader, vertexSource);
            fs = Compile(ShaderType.FragmentShader, fragmentSource);
            _id = _gl.CreateProgram();
            _gl.AttachShader(_id, vs);
            _gl.AttachShader(_id, fs);
            _gl.LinkProgram(_id);
            _gl.GetProgram(_id, GLEnum.LinkStatus, out int status);
            if (status == 0)
            {
                string log = _gl.GetProgramInfoLog(_id);
                _gl.DeleteProgram(_id);
                _id = 0;
                throw new InvalidOperationException("GL program link failed: " + log);
            }
        }
        finally
        {
            if (vs != 0) _gl.DeleteShader(vs);
            if (fs != 0) _gl.DeleteShader(fs);
        }
    }

    public uint Id => _id;

    public void Use()
    {
        _gl.UseProgram(_id);
    }

    public int Location(string name)
    {
        if (!_locations.TryGetValue(name, out int loc))
        {
            loc = _gl.GetUniformLocation(_id, name);
            _locations[name] = loc;
        }
        return loc;
    }

    public void SetInt(string name, int value) => _gl.Uniform1(Location(name), value);

    public void SetFloat(string name, float value) => _gl.Uniform1(Location(name), value);

    public void SetVec3(string name, float x, float y, float z) => _gl.Uniform3(Location(name), x, y, z);

    public void SetVec4(string name, float x, float y, float z, float w) => _gl.Uniform4(Location(name), x, y, z, w);

    /// <summary>Uploads a row-major 4x4 (converted to column-major here).</summary>
    public unsafe void SetMat4RowMajor(string name, float[] rowMajor)
    {
        float[] cm = SceneMath.ToColumnMajor(rowMajor);
        fixed (float* p = cm)
        {
            _gl.UniformMatrix4(Location(name), 1, false, p);
        }
    }

    /// <summary>Uploads a row-major 3x3 (converted to column-major here).</summary>
    public unsafe void SetMat3RowMajor(string name, float[] rowMajor)
    {
        float[] cm = SceneMath.ToColumnMajor3(rowMajor);
        fixed (float* p = cm)
        {
            _gl.UniformMatrix3(Location(name), 1, false, p);
        }
    }

    /// <summary>Uploads a float4 array uniform. values length must be count * 4.</summary>
    public unsafe void SetVec4Array(string name, float[] values)
    {
        fixed (float* p = values)
        {
            _gl.Uniform4(Location(name), (uint)(values.Length / 4), p);
        }
    }

    public void Dispose()
    {
        if (_id != 0)
        {
            _gl.DeleteProgram(_id);
            _id = 0;
        }
    }

    private uint Compile(ShaderType type, string source)
    {
        uint shader = _gl.CreateShader(type);
        _gl.ShaderSource(shader, source);
        _gl.CompileShader(shader);
        _gl.GetShader(shader, GLEnum.CompileStatus, out int status);
        if (status == 0)
        {
            string log = _gl.GetShaderInfoLog(shader);
            _gl.DeleteShader(shader);
            throw new InvalidOperationException(type + " compile failed: " + log);
        }
        return shader;
    }
}

/// <summary>GLSL 330 core sources for the Tier-1 built-in shader family.</summary>
public static class GlShaderSources
{
    /// <summary>
    /// Lights are passed in world space.
    /// uLightPos.w: 0 = directional (xyz = unit direction toward the light), 1 = point/spot (xyz = position).
    /// uLightColor.rgb = color * intensity, .a = range.
    /// uLightSpotDir.xyz = unit spot forward direction, .w = cos(halfSpotAngle) for spotlights or &lt;= -1.5 for non-spotlights.
    /// </summary>
    public const string Vertex = @"#version 330 core
layout(location = 0) in vec3 aPos;
layout(location = 1) in vec3 aNormal;
layout(location = 2) in vec2 aUv;
layout(location = 3) in vec4 aColor;
uniform mat4 uModel;
uniform mat4 uViewProj;
uniform mat3 uNormalMatrix;
uniform vec4 uMainST;
uniform vec3 uAmbient;
uniform int uLightCount;
uniform vec4 uLightPos[4];
uniform vec4 uLightColor[4];
uniform vec4 uLightSpotDir[4];
out vec2 vUv;
out vec4 vColor;
out vec3 vLight;
void main() {
    vec4 wp = uModel * vec4(aPos, 1.0);
    gl_Position = uViewProj * wp;
    vUv = aUv * uMainST.xy + uMainST.zw;
    vColor = aColor;
    vec3 n = uNormalMatrix * aNormal;
    float nl = length(n);
    n = nl > 1e-6 ? n / nl : vec3(0.0, 1.0, 0.0);
    vec3 light = uAmbient;
    for (int i = 0; i < uLightCount; i++) {
        vec3 L = uLightPos[i].xyz;
        float atten = 1.0;
        if (uLightPos[i].w > 0.5) {
            vec3 d = uLightPos[i].xyz - wp.xyz;
            float dist = length(d);
            L = d / max(dist, 1e-5);
            float q = dist / max(uLightColor[i].a, 1e-3);
            atten = clamp(1.0 - q * q, 0.0, 1.0);
            if (uLightSpotDir[i].w > -1.5) {
                float spotDot = dot(-L, uLightSpotDir[i].xyz);
                float cosOuter = uLightSpotDir[i].w;
                if (spotDot < cosOuter) {
                    atten = 0.0;
                } else {
                    atten *= clamp((spotDot - cosOuter) / max(1.0 - cosOuter, 1e-4), 0.0, 1.0);
                }
            }
        }
        light += uLightColor[i].rgb * (max(dot(n, L), 0.0) * atten);
    }
    vLight = light;
}
";

    public const string LitFragment = @"#version 330 core
in vec2 vUv;
in vec4 vColor;
in vec3 vLight;
uniform sampler2D uMainTex;
uniform vec4 uColor;
uniform float uCutoff;
uniform float uEmissive;
out vec4 fragColor;
void main() {
    vec4 tex = texture(uMainTex, vUv);
    vec4 c = tex * uColor * vColor;
    if (uCutoff >= 0.0 && c.a < uCutoff) discard;
    vec3 rgb = c.rgb * vLight + c.rgb * uEmissive;
    fragColor = vec4(rgb, c.a);
}
";

    public const string UnlitFragment = @"#version 330 core
in vec2 vUv;
in vec4 vColor;
in vec3 vLight;
uniform sampler2D uMainTex;
uniform vec4 uColor;
uniform float uCutoff;
uniform float uEmissive;
out vec4 fragColor;
void main() {
    vec4 c = texture(uMainTex, vUv) * uColor * vColor;
    if (uCutoff >= 0.0 && c.a < uCutoff) discard;
    fragColor = c;
}
";

    public const string ParticleFragment = @"#version 330 core
in vec2 vUv;
in vec4 vColor;
in vec3 vLight;
uniform sampler2D uMainTex;
uniform vec4 uColor;
uniform float uCutoff;
uniform float uEmissive;
out vec4 fragColor;
void main() {
    vec4 c = texture(uMainTex, vUv) * uColor * vColor;
    if (uCutoff >= 0.0 && c.a < uCutoff) discard;
    fragColor = c;
}
";
}
