#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;

namespace Uwp.Runtime.Player;

/// <summary>
/// Names the engine built-in shaders that a material references through an external file ('unity default resources'
/// or 'unity_builtin_extra'). The bundle does not carry these shaders, so the reference is mapped to the legacy
/// Unity 3.x/4.x shader name by pathID. Each table entry is checked against the material's property set: when the
/// properties contradict the entry, or the pathID is not in the table, the name is inferred from the properties.
/// When nothing can be inferred, the shader is named Hidden/Builtin/&lt;pathID&gt; so unknown references stay distinct.
/// </summary>
/// <remarks>
/// Entries marked [verify] come from memory of the built-in fileID layout and are not confirmed against an engine
/// binary. The required-property checks in <see cref="RequiredPropertiesFor"/> are what keep a wrong entry from being
/// used silently.
/// </remarks>
public static class BuiltinShaders
{
    public enum Source
    {
        /// <summary>Externals named 'library/unity default resources'.</summary>
        DefaultResources,

        /// <summary>Externals named 'resources/unity_builtin_extra'.</summary>
        BuiltinExtra,

        /// <summary>Any other external file: not an engine resource, so only inference applies.</summary>
        Other,
    }

    private sealed record Entry(string Name, string Confidence);

    /// <summary>
    /// Properties a family needs. Only missing required properties count as a disagreement: Unity keeps the
    /// properties of a previously assigned shader in m_SavedProperties, so an extra property (e.g. _Cutoff on a
    /// Diffuse material) says nothing about the shader. Null for names without a signature.
    /// </summary>
    private static string[]? RequiredPropertiesFor(string name)
    {
        if (name.StartsWith("Particles/", StringComparison.Ordinal))
        {
            return new[] { "_TintColor" };
        }

        return name switch
        {
            "Diffuse" => Array.Empty<string>(),
            "Bumped Diffuse" => new[] { "_BumpMap" },
            "Specular" => new[] { "_SpecColor", "_Shininess" },
            "Bumped Specular" => new[] { "_BumpMap", "_SpecColor", "_Shininess" },
            "Self-Illumin/Diffuse" => new[] { "_Illum" },
            "Self-Illumin/Specular" => new[] { "_Illum", "_SpecColor" },
            "Transparent/Diffuse" => Array.Empty<string>(),
            "Transparent/Cutout/Diffuse" => new[] { "_Cutoff" },
            "Transparent/Cutout/Specular" => new[] { "_Cutoff", "_SpecColor", "_Shininess" },
            "Transparent/Cutout/Bumped Specular" => new[] { "_Cutoff", "_BumpMap", "_SpecColor", "_Shininess" },
            "Nature/Tree Creator Bark (Optimized)" => new[] { "_BaseLight", "_AO" },
            "Nature/Tree Creator Leaves (Optimized)" => new[] { "_BaseLight", "_AO", "_Cutoff" },
            _ => null,
        };
    }

    /// <summary>
    /// Built-in fileIDs. Keyed by external file and pathID. Entries marked [verify] are not confirmed.
    /// </summary>
    private static readonly Dictionary<(Source Source, long PathId), Entry> Table = new()
    {
        // Default resources. Fingerprints of 7, 2, 3 and 4 match the names exactly.
        [(Source.DefaultResources, 7)] = new Entry("Diffuse", "high"),
        [(Source.DefaultResources, 2)] = new Entry("Bumped Diffuse", "medium"),
        [(Source.DefaultResources, 3)] = new Entry("Specular", "medium"),
        [(Source.DefaultResources, 4)] = new Entry("Bumped Specular", "medium"),
        [(Source.DefaultResources, 14)] = new Entry("Self-Illumin/Specular", "medium"), // [verify] _Illum plus spec, no bump
        [(Source.DefaultResources, 30)] = new Entry("Transparent/Diffuse", "low"),     // [verify] issue hint, no cutoff
        [(Source.DefaultResources, 50)] = new Entry("Transparent/Cutout/Specular", "low"), // [verify]
        [(Source.DefaultResources, 53)] = new Entry("Transparent/Cutout/Specular", "low"), // [verify]
        [(Source.DefaultResources, 51)] = new Entry("Transparent/Cutout/Diffuse", "medium"), // [verify]
        [(Source.DefaultResources, 54)] = new Entry("Transparent/Cutout/Bumped Specular", "medium"), // [verify]
        [(Source.DefaultResources, 200)] = new Entry("Particles/Additive", "low"),      // [verify]
        [(Source.DefaultResources, 201)] = new Entry("Particles/Alpha Blended", "low"), // [verify] _EmisColor, name unsure
        [(Source.DefaultResources, 202)] = new Entry("Particles/Alpha Blended", "low"), // [verify]
        [(Source.DefaultResources, 10509)] = new Entry("Nature/Tree Creator Bark (Optimized)", "low"),   // [verify]
        [(Source.DefaultResources, 10511)] = new Entry("Nature/Tree Creator Leaves (Optimized)", "low"), // [verify]

        // Built-in extra resources.
        [(Source.BuiltinExtra, 7)] = new Entry("Diffuse", "low"), // [verify]
    };

    /// <summary>Classifies an external file path (as stored in the bundle) into a built-in source.</summary>
    public static Source Classify(string? externalPath)
    {
        if (string.IsNullOrEmpty(externalPath))
        {
            return Source.Other;
        }

        string key = SceneLoader.NormalizeKey(externalPath);
        return key switch
        {
            "unity default resources" => Source.DefaultResources,
            "unity_builtin_extra" => Source.BuiltinExtra,
            _ => Source.Other,
        };
    }

    /// <summary>
    /// Returns the shader name for a built-in reference. <paramref name="properties"/> holds the material's saved
    /// property names. <paramref name="report"/> receives one message per key (the loader deduplicates the keys).
    /// </summary>
    public static string Resolve(Source source, long pathId, IReadOnlySet<string> properties, Action<string, string> report)
    {
        string label = Label(source);
        string id = $"builtin-shader:{source}:{pathId}";
        string? inferred = Infer(properties);

        if (Table.TryGetValue((source, pathId), out Entry? entry))
        {
            string[]? required = RequiredPropertiesFor(entry.Name);
            string? conflict = required is null ? null : Conflict(required, properties);
            if (conflict is null)
            {
                return entry.Name;
            }

            string chosen = inferred ?? entry.Name;
            report($"{id}:mismatch", $"{label} shader #{pathId} is '{entry.Name}' in the built-in table, but its material properties disagree ({conflict}); using '{chosen}'");
            return chosen;
        }

        if (inferred is not null)
        {
            report(id, $"{label} shader #{pathId} is not in the built-in table; inferred '{inferred}' from the material properties");
            return inferred;
        }

        string hidden = source switch
        {
            Source.DefaultResources => $"Hidden/Builtin/{pathId}",
            Source.BuiltinExtra => $"Hidden/Builtin/Extra/{pathId}",
            _ => $"Hidden/Builtin/Other/{pathId}",
        };
        report(id, $"{label} shader #{pathId} is unknown and its material properties match no built-in family; named '{hidden}'");
        return hidden;
    }

    /// <summary>Infers the closest legacy built-in family from property names. Null when nothing identifies a family.</summary>
    public static string? Infer(IReadOnlySet<string> p)
    {
        bool bump = p.Contains("_BumpMap");
        bool spec = p.Contains("_SpecColor") || p.Contains("_Shininess");
        bool cutout = p.Contains("_Cutoff");
        bool illum = p.Contains("_Illum");
        bool particle = p.Contains("_TintColor") || p.Contains("_InvFade");
        bool nature = p.Contains("_BaseLight") || p.Contains("_AO");

        if (particle)
        {
            return "Particles/Alpha Blended";
        }

        if (nature)
        {
            return cutout ? "Nature/Tree Creator Leaves (Optimized)" : "Nature/Tree Creator Bark (Optimized)";
        }

        string family = (bump, spec) switch
        {
            (true, true) => "Bumped Specular",
            (true, false) => "Bumped Diffuse",
            (false, true) => "Specular",
            _ => "Diffuse",
        };

        if (cutout)
        {
            return "Transparent/Cutout/" + family;
        }

        if (illum)
        {
            return "Self-Illumin/" + family;
        }

        if (bump || spec || p.Contains("_MainTex") || p.Contains("_Color"))
        {
            return family;
        }

        return null;
    }

    private static string? Conflict(string[] required, IReadOnlySet<string> properties)
    {
        var missing = required.Where(r => !properties.Contains(r)).Select(r => $"missing {r}").ToList();
        return missing.Count == 0 ? null : string.Join(", ", missing);
    }

    private static string Label(Source source) => source switch
    {
        Source.DefaultResources => "unity default resources",
        Source.BuiltinExtra => "unity_builtin_extra",
        _ => "external",
    };
}
