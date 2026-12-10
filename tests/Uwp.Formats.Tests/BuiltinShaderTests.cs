using System;
using System.Collections.Generic;
using System.Linq;
using Uwp.Runtime.Player;
using UE = UnityEngine;

namespace Uwp.Formats.Tests;

/// <summary>Table, inference and naming rules for built-in shader references (issue #60).</summary>
public class BuiltinShaderTests
{
    private static HashSet<string> Props(params string[] names) => new(names, StringComparer.Ordinal);

    private static readonly string[] Plain = { "_MainTex", "_Color" };
    private static readonly string[] BumpSpec = { "_MainTex", "_BumpMap", "_Shininess", "_Color", "_SpecColor" };

    private static string Resolve(BuiltinShaders.Source source, long id, HashSet<string> props, List<string>? warnings = null) =>
        BuiltinShaders.Resolve(source, id, props, (key, msg) => warnings?.Add($"{key}|{msg}"));

    [Theory]
    [InlineData(7, "Diffuse")]
    [InlineData(2, "Bumped Diffuse")]
    [InlineData(3, "Specular")]
    [InlineData(4, "Bumped Specular")]
    public void DefaultResources_TableEntry_MatchesItsFingerprint(long id, string expected)
    {
        var props = expected switch
        {
            "Diffuse" => Props(Plain),
            "Bumped Diffuse" => Props("_MainTex", "_BumpMap", "_Color"),
            "Specular" => Props("_MainTex", "_Shininess", "_Color", "_SpecColor"),
            _ => Props(BumpSpec),
        };

        var warnings = new List<string>();
        Assert.Equal(expected, Resolve(BuiltinShaders.Source.DefaultResources, id, props, warnings));
        Assert.Empty(warnings);
    }

    [Fact]
    public void Particles_ResolveToParticleNames()
    {
        var props = Props("_MainTex", "_InvFade", "_Color", "_TintColor");
        Assert.Equal("Particles/Additive", Resolve(BuiltinShaders.Source.DefaultResources, 200, props));
        Assert.StartsWith("Particles/", Resolve(BuiltinShaders.Source.DefaultResources, 202, props));
    }

    [Fact]
    public void Cutout_And_SelfIllum_Entries_Resolve()
    {
        Assert.Equal("Transparent/Cutout/Diffuse", Resolve(BuiltinShaders.Source.DefaultResources, 51, Props("_MainTex", "_Cutoff", "_Color")));
        Assert.Equal("Transparent/Cutout/Bumped Specular",
            Resolve(BuiltinShaders.Source.DefaultResources, 54, Props("_MainTex", "_BumpMap", "_Cutoff", "_Shininess", "_Color", "_SpecColor")));
        Assert.Equal("Self-Illumin/VertexLit",
            Resolve(BuiltinShaders.Source.DefaultResources, 14, Props("_MainTex", "_Illum", "_Shininess", "_EmissionLM", "_Color", "_SpecColor")));
    }

    /// <summary>
    /// The fallback map must name the same shader as the generated built-in table (#202) for the pathIDs both carry;
    /// a material carrying each shader's own properties resolves without a warning.
    /// </summary>
    [Theory]
    [InlineData(14, "Self-Illumin/VertexLit", "_MainTex _Illum _Color _SpecColor _Shininess _Emission")]
    [InlineData(30, "Transparent/Diffuse", "_MainTex _Color")]
    [InlineData(50, "Transparent/Cutout/VertexLit", "_MainTex _Cutoff _Color _SpecColor _Shininess _Emission")]
    [InlineData(51, "Transparent/Cutout/Diffuse", "_MainTex _Cutoff _Color")]
    [InlineData(53, "Transparent/Cutout/Specular", "_MainTex _Cutoff _Color _SpecColor _Shininess")]
    [InlineData(200, "Particles/Additive", "_MainTex _TintColor _InvFade")]
    [InlineData(201, "Particles/~Additive-Multiply", "_MainTex _TintColor _InvFade")]
    [InlineData(202, "Particles/Additive (Soft)", "_MainTex _InvFade")]
    [InlineData(10509, "Nature/Soft Occlusion Bark", "_MainTex _Color _BaseLight _AO")]
    [InlineData(10511, "Nature/Soft Occlusion Leaves", "_MainTex _Color _BaseLight _AO _Cutoff")]
    public void FallbackEntries_MatchTheGeneratedTable(long id, string expected, string properties)
    {
        var warnings = new List<string>();
        Assert.Equal(expected, Resolve(BuiltinShaders.Source.DefaultResources, id, Props(properties.Split(' ')), warnings));
        Assert.Empty(warnings);
        foreach (string version in new[] { "2.5.1f5", "2.6.1f3", "3.5.7f6", "4.1.5f1" })
        {
            var row = Uwp.Runtime.Builtins.BuiltinResourceTable.Find(version, BuiltinShaders.Source.DefaultResources, id);
            if (row is not null) Assert.Equal(expected, row.Name);
        }
    }

    [Fact]
    public void Disagreeing_Entry_FallsBackToInference_AndWarnsWithBothNames()
    {
        // 4 says Bumped Specular, but this material has no bump map: inference picks Specular.
        var warnings = new List<string>();
        string name = Resolve(BuiltinShaders.Source.DefaultResources, 4, Props("_MainTex", "_Shininess", "_Color", "_SpecColor"), warnings);

        Assert.Equal("Specular", name);
        string warning = Assert.Single(warnings);
        Assert.Contains("'Bumped Specular'", warning);
        Assert.Contains("missing _BumpMap", warning);
        Assert.Contains("'Specular'", warning);
    }

    [Fact]
    public void UnknownId_WithFamilyProperties_IsInferred()
    {
        var warnings = new List<string>();
        Assert.Equal("Bumped Specular", Resolve(BuiltinShaders.Source.DefaultResources, 9999, Props(BumpSpec), warnings));
        Assert.Single(warnings);
    }

    [Fact]
    public void UnknownId_WithoutRecognisableProperties_IsHiddenAndDistinct()
    {
        var warnings = new List<string>();
        string a = Resolve(BuiltinShaders.Source.DefaultResources, 8001, Props(), warnings);
        string b = Resolve(BuiltinShaders.Source.DefaultResources, 8002, Props(), warnings);

        Assert.Equal("Hidden/Builtin/8001", a);
        Assert.Equal("Hidden/Builtin/8002", b);
        Assert.Equal(2, warnings.Count);
    }

    [Fact]
    public void Warnings_UseOneKeyPerId()
    {
        var warnings = new List<string>();
        Resolve(BuiltinShaders.Source.DefaultResources, 8001, Props(), warnings);
        Resolve(BuiltinShaders.Source.DefaultResources, 8001, Props(), warnings);

        Assert.Equal(2, warnings.Count);
        Assert.All(warnings, w => Assert.StartsWith("builtin-shader:DefaultResources:8001|", w));
    }

    [Fact]
    public void BuiltinExtra_IsKeyedSeparatelyFromDefaultResources()
    {
        Assert.Equal("Diffuse", Resolve(BuiltinShaders.Source.BuiltinExtra, 7, Props(Plain)));
        Assert.Equal("Hidden/Builtin/Extra/42", Resolve(BuiltinShaders.Source.BuiltinExtra, 42, Props()));
    }

    [Theory]
    [InlineData("library/unity default resources", BuiltinShaders.Source.DefaultResources)]
    [InlineData("Library/Unity Default Resources", BuiltinShaders.Source.DefaultResources)]
    [InlineData("resources/unity_builtin_extra", BuiltinShaders.Source.BuiltinExtra)]
    [InlineData("RESOURCES/UNITY_BUILTIN_EXTRA", BuiltinShaders.Source.BuiltinExtra)]
    [InlineData("unity default resources", BuiltinShaders.Source.DefaultResources)]
    [InlineData("Library\\unity default resources", BuiltinShaders.Source.DefaultResources)]
    [InlineData("archive:/library/unity default resources", BuiltinShaders.Source.DefaultResources)]
    [InlineData("library/some_other.unity3d", BuiltinShaders.Source.Other)]
    [InlineData("assets/textures/unity default resources", BuiltinShaders.Source.Other)]
    [InlineData("C:/projects/game/unity_builtin_extra", BuiltinShaders.Source.Other)]
    [InlineData("library/unity default resources.bak", BuiltinShaders.Source.Other)]
    [InlineData("", BuiltinShaders.Source.Other)]
    [InlineData(null, BuiltinShaders.Source.Other)]
    public void Classify_MapsExternalPaths(string? path, BuiltinShaders.Source expected)
    {
        Assert.Equal(expected, BuiltinShaders.Classify(path));
    }

    [Theory]
    [InlineData("_BumpMap _SpecColor _Shininess", "Bumped Specular")]
    [InlineData("_BumpMap", "Bumped Diffuse")]
    [InlineData("_SpecColor _Shininess", "Specular")]
    [InlineData("_Illum _SpecColor _Shininess", "Self-Illumin/Specular")]
    [InlineData("_Illum", "Self-Illumin/Diffuse")]
    [InlineData("_Cutoff _Color", "Transparent/Cutout/Diffuse")]
    [InlineData("_Cutoff _BumpMap _SpecColor _Shininess", "Transparent/Cutout/Bumped Specular")]
    [InlineData("_TintColor _InvFade", "Particles/Alpha Blended")]
    [InlineData("_BaseLight _AO _Cutoff", "Nature/Tree Creator Leaves (Optimized)")]
    [InlineData("_BaseLight _AO", "Nature/Tree Creator Bark (Optimized)")]
    [InlineData("_MainTex _Color", "Diffuse")]
    public void Infer_PicksClosestFamily(string names, string expected)
    {
        var props = Props(names.Split(' ').Append("_MainTex").ToArray());
        Assert.Equal(expected, BuiltinShaders.Infer(props));
    }

    [Fact]
    public void Infer_ReturnsNull_WhenNothingIdentifiesAFamily()
    {
        Assert.Null(BuiltinShaders.Infer(Props("_Scale")));
        Assert.Null(BuiltinShaders.Infer(Props()));
    }

    [Fact]
    public void Shader_Find_SharesOneInstancePerName_AndExposesName()
    {
        UE.Shader first = UE.Shader.Find("Bumped Specular")!;
        UE.Shader second = UE.Shader.Find("Bumped Specular")!;

        Assert.True(ReferenceEquals(first, second));
        Assert.Equal("Bumped Specular", first.name);
        Assert.Equal("Bumped Specular", first.shaderName);
        Assert.False(ReferenceEquals(first, UE.Shader.Find("Specular")));
    }
}
