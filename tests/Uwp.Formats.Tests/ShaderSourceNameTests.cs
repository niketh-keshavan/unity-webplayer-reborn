using System;
using System.Collections.Generic;
using Uwp.Formats.Bundle;
using Uwp.Formats.Serialized;
using Uwp.Runtime.Player;
using Uwp.Runtime.Player.Hydration;
using UE = UnityEngine;

namespace Uwp.Formats.Tests;

/// <summary>
/// Shader asset names (issue #71). Unity reports Shader.name as the name declared in the ShaderLab source, not the
/// asset's m_Name. slender-eight-pages stores its overlay shaders as 'Alpha-Diffuse' whose source declares
/// 'Transparent/Diffuse'; the wrong name made the transparency classifier draw those quads opaque.
/// </summary>
public class ShaderSourceNameTests
{
    [SkippableFact]
    public void SlenderLevel0_BundleShaderNameIsTheSourceDeclaredName()
    {
        var loader = TestBundles.NewLoader(TestBundles.Require("slender-eight-pages.unity3d"), new MonoBehaviourHydrator(), null);
        LoadedScene scene = loader.LoadLevel(0);

        var names = new Dictionary<string, int>(StringComparer.Ordinal);
        var seen = new HashSet<UE.Material>(ReferenceEqualityComparer.Instance);
        foreach (UE.GameObject root in scene.RootObjects)
        {
            Collect(root, names, seen);
        }

        Assert.True(names.GetValueOrDefault("Transparent/Diffuse") >= 26,
            "expected the 26 overlay quads to report 'Transparent/Diffuse'; got: " + string.Join(", ", names));
        Assert.False(names.ContainsKey("Alpha-Diffuse"), "asset m_Name leaked into Shader.shaderName");
        Assert.False(names.ContainsKey("Normal-Diffuse"), "asset m_Name leaked into Shader.shaderName");
    }

    private static void Collect(UE.GameObject go, Dictionary<string, int> names, HashSet<UE.Material> seen)
    {
        UE.Renderer? renderer = go.GetComponent<UE.Renderer>();
        if (renderer is not null)
        {
            foreach (UE.Material material in renderer.sharedMaterials)
            {
                if (material is null || !seen.Add(material))
                {
                    continue;
                }

                string name = material.shader?.shaderName ?? string.Empty;
                names[name] = names.GetValueOrDefault(name) + 1;
            }
        }

        foreach (UE.Transform child in go.transform.m_Children)
        {
            Collect(child.gameObject, names, seen);
        }
    }

    [Theory]
    [InlineData("Shader \"Transparent/Diffuse\" {\n}", "Transparent/Diffuse")]
    [InlineData("Shader \"Legacy Shaders/Transparent/Cutout/Bumped Specular\" {\n}", "Legacy Shaders/Transparent/Cutout/Bumped Specular")]
    [InlineData("Shader \"Diffuse\"{Properties{_MainTex(\"Base\", 2D) = \"white\" {}}}", "Diffuse")]
    [InlineData("// Shader \"Wrong/Commented\"\n/* Shader \"Also/Wrong\" */\nShader \"Diffuse\" {\n}", "Diffuse")]
    [InlineData("// header comment\r\n\r\nShader \"Self-Illumin/Diffuse\" {\r\n}", "Self-Illumin/Diffuse")]
    [InlineData("\uFEFFShader\t\"Bumped Diffuse\"\r\n{\r\n\tProperties { }\r\n}", "Bumped Diffuse")]
    [InlineData("MyShader \"Not/This\"\nShader \"Particles/Additive\" {\n}", "Particles/Additive")]
    [InlineData("Shader \"Diffuse\" { Fallback \"Other/Name\" }", "Diffuse")]
    public void DeclaredName_ReadsTheFirstShaderDeclaration(string source, string expected)
    {
        Assert.Equal(expected, ShaderSourceName.DeclaredName(source));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \r\n  ")]
    [InlineData("#pragma target 3.0\nSubShader { Pass { } }")]
    [InlineData("// Shader \"Only/In/A/Comment\"\n")]
    [InlineData("Shader Diffuse {\n}")]
    [InlineData("Shader \"Unterminated {\n}")]
    [InlineData("Shader \"\" {\n}")]
    public void DeclaredName_NullWhenThereIsNoDeclaration(string? source)
    {
        // Compiled shaders (no ShaderLab text) and malformed declarations fall back to the asset m_Name.
        Assert.Null(ShaderSourceName.DeclaredName(source));
    }

    [Fact]
    public void ShaderAssetName_PrefersTheDeclaredNameAndFallsBackToMName()
    {
        var declared = Raw("Alpha-Diffuse", "Shader \"Transparent/Diffuse\" {\n}");
        Assert.Equal("Transparent/Diffuse", BuiltinComponentFactory.ShaderAssetName(declared));

        var compiled = Raw("Normal-Diffuse", "#pragma target 3.0");
        Assert.Equal("Normal-Diffuse", BuiltinComponentFactory.ShaderAssetName(compiled));

        var bytes = Raw("Bytes-Shader", System.Text.Encoding.UTF8.GetBytes("Shader \"Diffuse\" {\n}"));
        Assert.Equal("Diffuse", BuiltinComponentFactory.ShaderAssetName(bytes));
    }

    private static TypeTreeObject Raw(string mName, object? script)
    {
        return new TypeTreeObject
        {
            ["m_Name"] = mName,
            ["m_Script"] = script,
        };
    }
}
