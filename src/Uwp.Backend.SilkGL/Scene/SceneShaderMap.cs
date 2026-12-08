#nullable enable

using System;

namespace Uwp.Backend.SilkGL;

/// <summary>Built-in GLSL 330 program family used for a material.</summary>
public enum SceneShaderKind
{
    /// <summary>Per-vertex Lambert with up to 4 lights and ambient. Diffuse, VertexLit, fallback.</summary>
    Lit = 0,
    /// <summary>Texture times color, no lighting. Unlit/*.</summary>
    Unlit = 1,
    /// <summary>Texture times vertex color. Particles/*.</summary>
    Particle = 2,
}

public enum SceneBlendMode
{
    Opaque = 0,
    /// <summary>SrcAlpha, OneMinusSrcAlpha; depth write off.</summary>
    Alpha = 1,
    /// <summary>One, One; depth write off.</summary>
    Additive = 2,
}

/// <summary>Resolved draw state for a material shader name.</summary>
public readonly struct SceneShaderInfo
{
    public SceneShaderInfo(SceneShaderKind kind, SceneBlendMode blend, bool alphaTest, bool emissive)
    {
        Kind = kind;
        Blend = blend;
        AlphaTest = alphaTest;
        Emissive = emissive;
    }

    public SceneShaderKind Kind { get; }
    public SceneBlendMode Blend { get; }
    /// <summary>Discard fragments below the material's _Cutoff (Cutout shaders).</summary>
    public bool AlphaTest { get; }
    /// <summary>Adds the texture as self-illumination (approximation of Self-Illumin shaders).</summary>
    public bool Emissive { get; }

    /// <summary>Drawn in the transparent pass, back-to-front.</summary>
    public bool IsTransparent => Blend != SceneBlendMode.Opaque;
}

/// <summary>
/// Tier-1 mapping from Unity built-in shader names to the GLSL program family. Pure logic, no GL.
/// Anything unrecognized falls back to Lit (Diffuse).
/// </summary>
public static class SceneShaderMap
{
    /// <summary>Queue value at and above which a material is treated as transparent.</summary>
    public const int TransparentQueue = 3000;

    public static SceneShaderInfo Classify(string? shaderName, int renderQueue)
    {
        string n = (shaderName ?? string.Empty).Trim().ToLowerInvariant();
        if (n.StartsWith("legacy shaders/", StringComparison.Ordinal))
            n = n.Substring("legacy shaders/".Length);

        bool particle = n.StartsWith("particles", StringComparison.Ordinal) || n.Contains("/particles") || n.Contains("particle");
        bool cutout = n.Contains("cutout");
        bool additive = n.Contains("additive");
        // Cutout shaders (e.g. "Transparent/Cutout/Diffuse") are alpha-tested in the opaque pass unless
        // explicitly placed in the transparent queue or marked as particle/additive.
        bool transparentName = n.Contains("transparent") && !cutout;
        bool transparent = renderQueue >= TransparentQueue || transparentName || particle || additive;
        bool selfIllum = n.Contains("self-illumin") || n.Contains("selfillum");
        bool unlit = n.StartsWith("unlit", StringComparison.Ordinal);

        SceneShaderKind kind;
        if (particle) kind = SceneShaderKind.Particle;
        else if (unlit) kind = SceneShaderKind.Unlit;
        else kind = SceneShaderKind.Lit;

        SceneBlendMode blend;
        if (additive) blend = SceneBlendMode.Additive;
        else if (transparent) blend = SceneBlendMode.Alpha;
        else blend = SceneBlendMode.Opaque;

        return new SceneShaderInfo(kind, blend, cutout, selfIllum && kind == SceneShaderKind.Lit);
    }
}
