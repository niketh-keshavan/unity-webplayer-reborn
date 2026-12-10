using System;
using System.IO;
using System.Linq;
using Uwp.Backend.SilkGL;
using Uwp.Formats.Bundle;
using Uwp.Formats.Serialized;
using Uwp.Runtime.Builtins;
using Uwp.Runtime.Player;
using Uwp.Runtime.Player.Hydration;
using Uwp.Tools.BuiltinResources;
using UE = UnityEngine;

namespace Uwp.Formats.Tests;

/// <summary>
/// Issue #202: external PPtrs into the engine's built-in files resolve through the generated descriptor table to our
/// own materials, procedural meshes, generated textures and fonts. Nothing here reads a Unity runtime file.
/// </summary>
public class BuiltinResourceTests
{
    private const string DefaultResources = "library/unity default resources";

    // ---- table --------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("3.5.7f6", "3.5")]
    [InlineData("4.6.1f1", "4.6")]
    [InlineData("2.6.1f3", "2.6")]
    [InlineData("10.12.0", "10.12")]
    [InlineData("", "")]
    [InlineData("garbage", "")]
    public void FamilyIsMajorMinor(string version, string family) =>
        Assert.Equal(family, BuiltinResourceTable.Family(version));

    [Fact]
    public void TableCoversTheParticleSpriteFontAndPrimitiveObjects()
    {
        var particle = Assert.IsType<BuiltinResource>(BuiltinResourceTable.Find("3.2.0f4", BuiltinShaders.Source.DefaultResources, 10301));
        Assert.Equal(Uwp.Formats.Assets.ClassId.Material, particle.ClassId);
        Assert.Equal("Particles/Alpha Blended Premultiply", particle.Material!.Shader);
        BuiltinSlot slot = Assert.Single(particle.Material.Slots);
        Assert.Equal(("_MainTex", 10300L), (slot.Name, slot.Texture));

        var texture = Assert.IsType<BuiltinResource>(BuiltinResourceTable.Find("3.2.0f4", BuiltinShaders.Source.DefaultResources, 10300));
        Assert.Equal(("Default-Particle", 64, 64), (texture.Name, texture.Width, texture.Height));

        var sprite = Assert.IsType<BuiltinResource>(BuiltinResourceTable.Find("4.5.0f6", BuiltinShaders.Source.DefaultResources, 10754));
        Assert.Equal("Sprites/Default", sprite.Material!.Shader);

        Assert.Equal("Diffuse", BuiltinResourceTable.Find("4.3.4f1", BuiltinShaders.Source.BuiltinExtra, 7)?.Name);
        Assert.Equal("Arial", BuiltinResourceTable.Find("3.4.2f2", BuiltinShaders.Source.DefaultResources, 10102)?.Name);
        Assert.Null(BuiltinResourceTable.Find("3.4.2f2", BuiltinShaders.Source.BuiltinExtra, 10102));
        Assert.Null(BuiltinResourceTable.Find("9.9.9", BuiltinShaders.Source.DefaultResources, 10301));
    }

    [Fact]
    public void EveryTableRowIsWellFormed()
    {
        var rows = BuiltinResourceTable.Entries.ToList();
        Assert.True(rows.Count > 500, $"only {rows.Count} rows");
        foreach (var (key, value) in rows)
        {
            Assert.Matches(@"^\d+\.\d+$", key.Family);
            Assert.NotEqual(BuiltinShaders.Source.Other, key.Source);
            Assert.False(string.IsNullOrWhiteSpace(value.Name), $"{key} has no name");
            if (value.Material is { } material)
            {
                Assert.False(string.IsNullOrWhiteSpace(material.Shader), $"{key} material has no shader");
                foreach (BuiltinSlot s in material.Slots.Where(s => s.Texture != 0))
                {
                    var target = BuiltinResourceTable.Find(key.Family, key.Source, s.Texture);
                    Assert.True(target?.ClassId == Uwp.Formats.Assets.ClassId.Texture2D, $"{key} slot {s.Name} -> {s.Texture}");
                }
            }

            if (value.ClassId == Uwp.Formats.Assets.ClassId.Mesh && value.Name != "polySurface2")
            {
                Assert.True(Enum.TryParse(value.Name, out UE.PrimitiveType _), $"{key} mesh '{value.Name}' is not a primitive");
            }
        }
    }

    // ---- PPtr resolution --------------------------------------------------------------------------------------

    [Fact]
    public void LegacyParticleReferenceResolvesToItsMaterialShaderAndGeneratedTexture()
    {
        var (loader, file) = Open("3.2.0f4");
        var reference = new PPtr(1, 10301);
        var material = Assert.IsType<UE.Material>(loader.Resolve(file, reference));
        Assert.Equal("Default-Particle", material.name);
        Assert.Equal("Particles/Alpha Blended Premultiply", material.shader.name);
        Assert.Same(material, loader.Resolve(file, reference));
        Assert.Equal(UE.Color.white, material.GetColor("_Color"));
        Assert.Equal(new UE.Color(0.5f, 0.5f, 0.5f, 1f), material.GetColor("_SpecColor"));
        Assert.Equal(0.078125f, material.GetFloat("_Shininess"));

        var texture = Assert.IsType<UE.Texture2D>(material.mainTexture);
        Assert.Equal(("Default-Particle", 64, 64), (texture.name, texture.width, texture.height));
        Assert.Same(texture, loader.Resolve(file, new PPtr(1, 10300)));

        // The renderer draws it with the particle program and alpha blending (not additive).
        SceneShaderInfo info = SceneShaderMap.Classify(material.shader.name, 3000);
        Assert.Equal((SceneShaderKind.Particle, SceneBlendMode.Alpha), (info.Kind, info.Blend));
    }

    [Fact]
    public void SpriteMaterialReferenceResolvesForUnity45()
    {
        var (loader, file) = Open("4.5.0f6");
        var material = Assert.IsType<UE.Material>(loader.Resolve(file, new PPtr(1, 10754)));
        Assert.Equal("Sprites-Default", material.name);
        Assert.Equal("Sprites/Default", material.shader.name);
        Assert.Equal(UE.Color.white, material.GetColor("_Color"));
        Assert.Null(material.mainTexture);
        Assert.Same(UE.Shader.Find("Sprites/Default"), loader.Resolve(file, new PPtr(1, 10753)));
    }

    [Theory]
    [InlineData("3.2.0f4", "Arial", 16)]
    [InlineData("4.3.4f1", "Arial", 0)]
    [InlineData("2.6.1f3", "Arial Rounded Bold", 0)]
    public void DefaultFontReferenceResolvesToShimFont(string version, string name, int size)
    {
        var (loader, file) = Open(version);
        var font = Assert.IsType<UE.Font>(loader.Resolve(file, new PPtr(1, 10102)));
        Assert.Equal((name, size), (font.name, font.fontSize));
    }

    [Theory]
    [InlineData("3.5.7f6", 7, "Diffuse")]
    [InlineData("3.5.7f6", 14, "Self-Illumin/VertexLit")]
    [InlineData("3.5.7f6", 202, "Particles/Additive (Soft)")]
    [InlineData("2.6.1f3", 41, "Lightmapped/Diffuse")]
    public void BuiltinShaderReferencesResolveToTheirDeclaredNames(string version, long pathId, string shader)
    {
        var (loader, file) = Open(version);
        Assert.Same(UE.Shader.Find(shader), loader.Resolve(file, new PPtr(1, pathId)));
    }

    [Fact]
    public void DefaultDiffuseMaterialCarriesItsColour()
    {
        var (loader, file) = Open("3.4.2f2");
        var material = Assert.IsType<UE.Material>(loader.Resolve(file, new PPtr(1, 10302)));
        Assert.Equal(("Default-Diffuse", "Diffuse"), (material.name, material.shader.name));
        Assert.Equal(new UE.Color(1f, 1f, 1f, 0.5f), material.GetColor("_Color"));
    }

    [Theory]
    [InlineData(10202, "Cube", 1, 1, 1)]
    [InlineData(10206, "Cylinder", 1, 2, 1)]
    [InlineData(10207, "Sphere", 1, 1, 1)]
    [InlineData(10208, "Capsule", 1, 2, 1)]
    [InlineData(10209, "Plane", 10, 0, 10)]
    [InlineData(10210, "Quad", 1, 1, 0)]
    public void PrimitiveReferencesResolveToProceduralGeometry(long pathId, string name, float x, float y, float z)
    {
        var (loader, file) = Open("4.5.0f6");
        var mesh = Assert.IsType<UE.Mesh>(loader.Resolve(file, new PPtr(1, pathId)));
        Assert.Equal(name, mesh.name);
        Assert.Equal(x, mesh.bounds.size.x, 3);
        Assert.Equal(y, mesh.bounds.size.y, 3);
        Assert.Equal(z, mesh.bounds.size.z, 3);
        Assert.Same(mesh, loader.Resolve(file, new PPtr(1, pathId)));
    }

    [Fact]
    public void VersionsOutsideTheTableKeepThePrimitiveAndSpriteFallbacks()
    {
        var (loader, file) = Open("5.3.4f1");
        Assert.Equal("Cube", Assert.IsType<UE.Mesh>(loader.Resolve(file, new PPtr(1, 10202))).name);
        Assert.Equal("Sprites-Default", Assert.IsType<UE.Material>(loader.Resolve(file, new PPtr(1, 10754))).name);
        Assert.Null(loader.Resolve(file, new PPtr(1, 10301)));
    }

    [Theory]
    [InlineData("assets/not-a-builtin.assets", 10301)]
    [InlineData(DefaultResources, long.MaxValue)]
    [InlineData(DefaultResources, 12000)] // MonoScript: handled by the GUISkin path, not the table
    public void UnrecognizedReferencesStayUnresolved(string external, long pathId)
    {
        var (loader, file) = Open("3.2.0f4", external);
        Assert.Null(loader.Resolve(file, new PPtr(1, pathId)));
    }

    [Fact]
    public void BuiltinExtraPathIsRecognisedFromItsLastSegment()
    {
        Assert.Equal(BuiltinShaders.Source.BuiltinExtra, BuiltinShaders.Classify("resources/unity_builtin_extra"));
        Assert.Equal(BuiltinShaders.Source.DefaultResources, BuiltinShaders.Classify("Library/unity default resources"));
        var (loader, file) = Open("4.3.4f1", "resources/unity_builtin_extra");
        Assert.Same(UE.Shader.Find("Diffuse"), loader.Resolve(file, new PPtr(1, 7)));
    }

    [Fact]
    public void EachLoaderGetsItsOwnMaterialInstance()
    {
        var (first, firstFile) = Open("3.2.0f4");
        var (second, secondFile) = Open("3.2.0f4");
        var a = Assert.IsType<UE.Material>(first.Resolve(firstFile, new PPtr(1, 10301)));
        var b = Assert.IsType<UE.Material>(second.Resolve(secondFile, new PPtr(1, 10301)));
        Assert.NotSame(a, b);
        a.SetColor("_Color", UE.Color.red);
        Assert.Equal(UE.Color.white, b.GetColor("_Color"));
    }

    // ---- generated textures -----------------------------------------------------------------------------------

    [Fact]
    public void DefaultParticleTextureIsAGeneratedSoftWhiteBlob()
    {
        UE.Color[] pixels = Assert.IsType<UE.Color[]>(BuiltinTextures.Pixels("Default-Particle", 64, 64));
        Assert.Equal(64 * 64, pixels.Length);
        Assert.All(pixels, p => Assert.Equal((1f, 1f, 1f), (p.r, p.g, p.b)));
        Assert.True(pixels[32 * 64 + 32].a > 0.99f, "centre should be opaque");
        Assert.Equal(0f, pixels[0].a);
        Assert.Equal(0f, pixels[63 * 64 + 63].a);
        // Monotonic falloff along a row from the centre outwards, and symmetric.
        for (int x = 33; x < 64; x++) Assert.True(pixels[32 * 64 + x].a <= pixels[32 * 64 + x - 1].a);
        Assert.Equal(pixels[32 * 64 + 10].a, pixels[32 * 64 + 53].a, 5);
        Assert.Same(pixels, BuiltinTextures.Pixels("Default-Particle", 64, 64));
    }

    [Theory]
    [InlineData("white", 1f, 1f, 1f)]
    [InlineData("Default-Black", 0f, 0f, 0f)]
    [InlineData("grey", 0.5f, 0.5f, 0.5f)]
    public void PlainDefaultTexturesAreSolid(string name, float r, float g, float b)
    {
        UE.Color[] pixels = Assert.IsType<UE.Color[]>(BuiltinTextures.Pixels(name, 4, 4));
        Assert.All(pixels, p => Assert.Equal((r, g, b, 1f), (p.r, p.g, p.b, p.a)));
    }

    [Fact]
    public void TexturesWithoutAGeneratorAreNotInvented()
    {
        Assert.False(BuiltinTextures.CanGenerate("button active"));
        Assert.Null(BuiltinTextures.Pixels("Font Texture", 256, 128));
        Assert.Null(BuiltinTextures.Pixels("Default-Particle", 0, 0));
        var (loader, file) = Open("3.5.7f6");
        Assert.Null(loader.Resolve(file, new PPtr(1, 11002)));
    }

    // ---- procedural meshes ------------------------------------------------------------------------------------

    [Theory]
    [InlineData(UE.PrimitiveType.Cube, 24, 12)]
    [InlineData(UE.PrimitiveType.Quad, 4, 2)]
    [InlineData(UE.PrimitiveType.Plane, 121, 200)]
    [InlineData(UE.PrimitiveType.Sphere, 439, 760)]
    [InlineData(UE.PrimitiveType.Cylinder, 86, 80)]
    [InlineData(UE.PrimitiveType.Capsule, 502, 800)]
    public void ProceduralPrimitivesHaveUnitNormalsOutwardClockwiseTrianglesAndUnitUvs(UE.PrimitiveType type, int vertices, int triangles)
    {
        var (loader, _) = Open("4.5.0f6");
        UE.Mesh mesh = loader.GetBuiltinMesh(type);
        UE.Vector3[] v = mesh.vertices;
        UE.Vector3[] n = mesh.normals;
        UE.Vector2[] uv = mesh.uv;
        int[] t = mesh.triangles;
        Assert.Equal(vertices, v.Length);
        Assert.Equal(triangles, t.Length / 3);
        Assert.Equal(v.Length, n.Length);
        Assert.Equal(v.Length, uv.Length);
        Assert.True(mesh.bounds.center.magnitude < 1e-5f, $"{type} pivot is not centred: {mesh.bounds.center}");
        for (int i = 0; i < v.Length; i++)
        {
            Assert.Equal(1f, n[i].magnitude, 4);
            Assert.True(UE.Vector3.Dot(n[i], v[i]) >= -1e-5f, $"{type} normal {i} points inwards");
            Assert.InRange(uv[i].x, 0f, 1f);
            Assert.InRange(uv[i].y, 0f, 1f);
        }

        for (int i = 0; i < t.Length; i += 3)
        {
            // Unity's front faces are clockwise from outside: the raw cross product points along the normals.
            UE.Vector3 face = UE.Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]);
            UE.Vector3 normal = n[t[i]] + n[t[i + 1]] + n[t[i + 2]];
            Assert.True(face.sqrMagnitude > 1e-12f, $"{type} triangle {i / 3} is degenerate");
            Assert.True(UE.Vector3.Dot(face, normal) > 0f, $"{type} triangle {i / 3} faces inwards");
        }
    }

    [Fact]
    public void PrimitiveUvLayoutMatchesTheEngineOrientation()
    {
        var (loader, _) = Open("4.5.0f6");
        UE.Mesh plane = loader.GetBuiltinMesh(UE.PrimitiveType.Plane);
        Assert.Equal(new UE.Vector2(0f, 0f), UvAt(plane, new UE.Vector3(5f, 0f, 5f)));
        Assert.Equal(new UE.Vector2(1f, 1f), UvAt(plane, new UE.Vector3(-5f, 0f, -5f)));

        UE.Mesh cube = loader.GetBuiltinMesh(UE.PrimitiveType.Cube);
        Assert.Equal(new UE.Vector2(0f, 0f), UvAt(cube, new UE.Vector3(0.5f, -0.5f, 0.5f), new UE.Vector3(0f, 0f, 1f)));
        Assert.Equal(new UE.Vector2(0f, 1f), UvAt(cube, new UE.Vector3(0.5f, -0.5f, -0.5f), new UE.Vector3(0f, 0f, -1f)));
        Assert.Equal(new UE.Vector2(0f, 0f), UvAt(cube, new UE.Vector3(0.5f, 0.5f, 0.5f), new UE.Vector3(0f, 1f, 0f)));

        UE.Mesh quad = loader.GetBuiltinMesh(UE.PrimitiveType.Quad);
        Assert.Equal(new UE.Vector2(1f, 1f), UvAt(quad, new UE.Vector3(0.5f, 0.5f, 0f)));

        // Sphere seam: U = 0 on the equator lies at 198 degrees (x = cos, z = sin).
        UE.Mesh sphere = loader.GetBuiltinMesh(UE.PrimitiveType.Sphere);
        int seam = Enumerable.Range(0, sphere.vertexCount).Single(i => sphere.uv[i] == new UE.Vector2(0f, 0.5f));
        double angle = Math.Atan2(sphere.vertices[seam].z, sphere.vertices[seam].x) * 180.0 / Math.PI;
        Assert.Equal(-162.0, angle, 3);

        UE.Mesh cylinder = loader.GetBuiltinMesh(UE.PrimitiveType.Cylinder);
        float bottom = cylinder.uv.Where((_, i) => cylinder.vertices[i].y < 0f && cylinder.normals[i].y == 0f).Max(u => u.y);
        Assert.Equal((float)(1.0 / (2.0 * Math.PI)), bottom, 5);
    }

    private static UE.Vector2 UvAt(UE.Mesh mesh, UE.Vector3 position, UE.Vector3? normal = null)
    {
        int i = Enumerable.Range(0, mesh.vertexCount).Single(k =>
            (mesh.vertices[k] - position).sqrMagnitude < 1e-8f && (normal is null || mesh.normals[k] == normal.Value));
        return mesh.uv[i];
    }

    // ---- real bundle (#174) -----------------------------------------------------------------------------------

    [SkippableFact]
    public void Boxgame_ParticleRenderersResolveTheBuiltinParticleMaterial()
    {
        string path = TestBundles.Require("www.kongregate.com__boxgame.unity3d");
        using BundleFile bundle = BundleReader.Open(path);
        var loader = new SceneLoader(bundle, alc: null, new MonoBehaviourHydrator(), log: null);
        int checkedRenderers = 0;
        foreach (SerializedFile file in loader.Files)
        {
            foreach (ObjectInfo info in file.Objects.Where(o => o.ClassId == 26))
            {
                var raw = (TypeTreeObject)file.ReadObject(info)!;
                foreach (object? item in TreeValues.Items(TreeValues.Get(raw, "m_Materials")))
                {
                    PPtr pptr = TypeTreeDeserializer.ToPPtr(item);
                    if (pptr.FileId == 0 || pptr.PathId != 10301) continue;
                    var material = Assert.IsType<UE.Material>(loader.Resolve(file, pptr));
                    Assert.Equal("Particles/Alpha Blended Premultiply", material.shader.name);
                    Assert.Equal(("Default-Particle", 64), (material.mainTexture.name, material.mainTexture.width));
                    checkedRenderers++;
                }
            }
        }

        Assert.True(checkedRenderers > 0, "BOXGAME has no ParticleRenderer pointing at built-in material 10301");
    }

    // ---- committed table matches a fresh extraction ------------------------------------------------------------

    /// <summary>
    /// Re-runs the dev extractor when a local folder of reference built-in files is configured
    /// (UWP_BUILTIN_REFERENCE_DIR) and checks the committed table is exactly what it generates.
    /// </summary>
    [SkippableFact]
    public void CommittedTableMatchesAFreshExtraction()
    {
        string? reference = Environment.GetEnvironmentVariable("UWP_BUILTIN_REFERENCE_DIR");
        Skip.If(string.IsNullOrEmpty(reference) || !Directory.Exists(reference), "UWP_BUILTIN_REFERENCE_DIR is not set");
        string corpus = Path.GetDirectoryName(TestBundles.Require("www.kongregate.com__boxgame.unity3d"))!;
        Skip.If(Directory.GetFiles(corpus, "*.unity3d").Length < 100, "the full bundle corpus is not present");
        string committed = FindUp(Path.Combine("src", "Uwp.Runtime", "Builtins", "BuiltinResourceTable.Generated.cs"));

        ExtractionResult result = Extractor.Run(reference, corpus, TextWriter.Null);
        Assert.Equal(File.ReadAllText(committed).ReplaceLineEndings("\n"), result.Code.ReplaceLineEndings("\n"));
    }

    private static string FindUp(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate)) return candidate;
        }

        throw new FileNotFoundException(relative);
    }

    private static (SceneLoader, SerializedFile) Open(string version, string external = DefaultResources)
    {
        var entries = new[] { ("mainData", SerializedFileBuilder.Build(new SerializedSpec
        {
            Version = 9,
            UnityVersion = version,
            Externals = { new("", Guid.Empty, 0, external) },
        })) };
        var loader = new SceneLoader(entries, null, new StubHydrator(), null);
        return (loader, Assert.Single(loader.Files));
    }
}
