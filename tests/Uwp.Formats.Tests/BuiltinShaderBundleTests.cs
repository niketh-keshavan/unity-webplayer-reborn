using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Uwp.Formats.Bundle;
using Uwp.Runtime.Player;
using UE = UnityEngine;

namespace Uwp.Formats.Tests;

/// <summary>
/// Material shader names in the sample bundles (issue #60). Skipped when a bundle is absent from testdata/.
/// Names come from the materials attached to renderers in every level of each bundle.
/// </summary>
public class BuiltinShaderBundleTests
{
    private sealed record Loaded(Dictionary<string, int> Shaders, List<string> Warnings);

    private static Loaded LoadShaders(string path)
    {
        var shaders = new Dictionary<string, int>(StringComparer.Ordinal);
        var warnings = new List<string>();
        var seen = new HashSet<UE.Material>(ReferenceEqualityComparer.Instance);

        using BundleFile bundle = BundleReader.Open(path);
        var loader = new SceneLoader(bundle, alc: null, new MonoBehaviourHydrator(), warnings.Add);
        for (int i = 0; i < loader.LevelCount; i++)
        {
            LoadedScene scene = loader.LoadLevel(i);
            foreach (UE.GameObject root in scene.RootObjects)
            {
                Walk(root, shaders, seen);
            }
        }

        return new Loaded(shaders, warnings);
    }

    private static void Walk(UE.GameObject go, Dictionary<string, int> shaders, HashSet<UE.Material> seen)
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

                string name = material.shader?.name ?? string.Empty;
                shaders[name] = shaders.GetValueOrDefault(name) + 1;
            }
        }

        foreach (UE.Transform child in go.transform.m_Children)
        {
            Walk(child.gameObject, shaders, seen);
        }
    }

    [SkippableTheory]
    [InlineData("tropical-skiing.unity3d")]
    [InlineData("angry-bots.unity3d")]
    [InlineData("lego-star-wars-yoda-chronicles.unity3d")]
    [InlineData("slender-eight-pages.unity3d")]
    [InlineData("www.unity3dgames.eu__wp-content__uploads__2014__05__the-lost-souls.unity3d")]
    [InlineData("blurst.com__paper-moon__paper-moon.unity3d")]
    [InlineData("chat.kongregate.com__gamez__0015__5243__live__WebPlayer.unity3d")]
    public void EveryMaterial_HasANamedShader_AndWarningsAreNotRepeated(string bundle)
    {
        Loaded loaded = LoadShaders(TestBundles.Require(bundle));

        Assert.DoesNotContain(string.Empty, loaded.Shaders.Keys);
        Assert.All(loaded.Shaders.Keys, name => Assert.False(string.IsNullOrWhiteSpace(name)));

        IEnumerable<string> shaderWarnings = loaded.Warnings.Where(w => w.Contains("shader #", StringComparison.Ordinal));
        Assert.Equal(shaderWarnings.Distinct().Count(), shaderWarnings.Count());
    }

    [SkippableFact]
    public void Lego_DefaultResourceDiffuse_ResolvesToDiffuse()
    {
        // Lego's pathID 7 materials carry only _MainTex and _Color; they must be named Diffuse.
        Loaded loaded = LoadShaders(TestBundles.Require("lego-star-wars-yoda-chronicles.unity3d"));

        Assert.True(loaded.Shaders.GetValueOrDefault("Diffuse") >= 20, "expected Diffuse for the pathID 7 materials");
        Assert.DoesNotContain(loaded.Warnings, w => w.Contains("shader #7 is 'Diffuse'", StringComparison.Ordinal));
    }

    [SkippableFact]
    public void LostSouls_BumpedSpecularReference_ResolvesToBumpedSpecular()
    {
        Loaded loaded = LoadShaders(TestBundles.Require("www.unity3dgames.eu__wp-content__uploads__2014__05__the-lost-souls.unity3d"));

        Assert.True(loaded.Shaders.GetValueOrDefault("Bumped Specular") > 0);
        Assert.True(loaded.Shaders.GetValueOrDefault("Transparent/Cutout/Bumped Specular") > 0);
    }

    [SkippableFact]
    public void PaperMoon_ParticleReference_ResolvesToParticleName()
    {
        Loaded loaded = LoadShaders(TestBundles.Require("blurst.com__paper-moon__paper-moon.unity3d"));

        Assert.Contains(loaded.Shaders.Keys, name => name.StartsWith("Particles/", StringComparison.Ordinal));
    }
}
