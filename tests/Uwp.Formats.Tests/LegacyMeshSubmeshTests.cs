#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Uwp.Backend.SilkGL;
using Uwp.Formats.Assets;
using Uwp.Formats.Bundle;
using Uwp.Formats.Serialized;
using Uwp.Runtime.Hosting;
using Uwp.Runtime.Player;
using Xunit;
using UE = UnityEngine;

namespace Uwp.Formats.Tests;

/// <summary>
/// Issue #168: BOXGAME's player model (SkinnedMeshRenderer Cube.001) is a legacy Mesh with no m_VertexData. Its
/// triangles sit in m_IndexBuffer as 16-bit triangle strips described by m_SubMeshes, and the loader ignored them,
/// so the submesh had no indices and drew nothing.
/// </summary>
// The BOXGAME frustum test loads a level into the static object registry; serialize with the other headless-load classes.
[Collection("PlayerLoop")]
public class LegacyMeshSubmeshTests
{
    private static TypeTreeObject Obj(string type, params (string Key, object? Value)[] fields)
    {
        var o = new TypeTreeObject { TypeName = type };
        foreach (var (k, v) in fields) o[k] = v;
        return o;
    }

    private static List<object?> List(params object?[] items) => items.ToList();

    private static byte[] U16(params ushort[] values)
    {
        var b = new byte[values.Length * 2];
        for (int i = 0; i < values.Length; i++)
        {
            b[i * 2] = (byte)(values[i] & 0xFF);
            b[i * 2 + 1] = (byte)(values[i] >> 8);
        }

        return b;
    }

    private static byte[] U32(params uint[] values)
    {
        var b = new byte[values.Length * 4];
        for (int i = 0; i < values.Length; i++)
        {
            BitConverter.GetBytes(values[i]).CopyTo(b, i * 4);
        }

        return b;
    }

    private static TypeTreeObject SubMesh(long firstByte, int indexCount, int isTriStrip) =>
        Obj("SubMesh", ("firstByte", firstByte), ("indexCount", indexCount), ("isTriStrip", isTriStrip),
            ("triangleCount", 0), ("firstVertex", 0), ("vertexCount", 0));

    [Fact]
    public void Legacy_16bit_triangle_strip_decodes_to_triangles()
    {
        // Strip 0,1,2,3 is the triangles (0,1,2) and (2,1,3); the odd triangle swaps its first two indices.
        var mesh = Obj("Mesh",
            ("m_Use16BitIndices", 1),
            ("m_IndexBuffer", U16(0, 1, 2, 3)),
            ("m_SubMeshes", List(SubMesh(0, 4, 2))));

        var warnings = new List<string>();
        IReadOnlyList<int[]>? subs = MeshGeometry.TryDecodeLegacySubMeshes(mesh, warnings);

        Assert.NotNull(subs);
        Assert.Single(subs!);
        Assert.Equal(new[] { 0, 1, 2, 2, 1, 3 }, subs![0]);
        Assert.Empty(warnings);
    }

    [Fact]
    public void Legacy_strip_drops_degenerate_triangles()
    {
        // (0,1,2) and (3,2,4) are kept; (1,2,2) and (2,2,3) repeat an index and are dropped.
        var mesh = Obj("Mesh",
            ("m_Use16BitIndices", 1),
            ("m_IndexBuffer", U16(0, 1, 2, 2, 3, 4)),
            ("m_SubMeshes", List(SubMesh(0, 6, 1))));

        IReadOnlyList<int[]>? subs = MeshGeometry.TryDecodeLegacySubMeshes(mesh, new List<string>());

        Assert.NotNull(subs);
        Assert.Equal(2 * 3, subs![0].Length);
        Assert.Equal(new[] { 0, 1, 2 }, subs[0].Take(3));
    }

    [Fact]
    public void Legacy_submesh_with_zero_isTriStrip_is_a_triangle_list()
    {
        var mesh = Obj("Mesh",
            ("m_Use16BitIndices", 1),
            ("m_IndexBuffer", U16(5, 6, 7, 8, 9, 10)),
            ("m_SubMeshes", List(SubMesh(0, 3, 0), SubMesh(6, 3, 0))));

        IReadOnlyList<int[]>? subs = MeshGeometry.TryDecodeLegacySubMeshes(mesh, new List<string>());

        Assert.NotNull(subs);
        Assert.Equal(new[] { 5, 6, 7 }, subs![0]);
        Assert.Equal(new[] { 8, 9, 10 }, subs[1]);
    }

    [Fact]
    public void Legacy_32bit_indices_are_read_when_use16BitIndices_is_zero()
    {
        var mesh = Obj("Mesh",
            ("m_Use16BitIndices", 0),
            ("m_IndexBuffer", U32(70000u, 1u, 2u)),
            ("m_SubMeshes", List(SubMesh(0, 3, 0))));

        IReadOnlyList<int[]>? subs = MeshGeometry.TryDecodeLegacySubMeshes(mesh, new List<string>());

        Assert.NotNull(subs);
        Assert.Equal(new[] { 70000, 1, 2 }, subs![0]);
    }

    [Fact]
    public void Legacy_submesh_outside_index_buffer_is_skipped_with_a_warning()
    {
        var mesh = Obj("Mesh",
            ("m_Use16BitIndices", 1),
            ("m_IndexBuffer", U16(0, 1, 2)),
            ("m_SubMeshes", List(SubMesh(0, 3, 0), SubMesh(4, 3, 0))));
        var warnings = new List<string>();

        IReadOnlyList<int[]>? subs = MeshGeometry.TryDecodeLegacySubMeshes(mesh, warnings);

        Assert.NotNull(subs);
        Assert.Equal(new[] { 0, 1, 2 }, subs![0]);
        Assert.Empty(subs[1]);
        Assert.Single(warnings);
    }

    [Fact]
    public void Legacy_decode_returns_null_without_index_data()
    {
        Assert.Null(MeshGeometry.TryDecodeLegacySubMeshes(
            Obj("Mesh", ("m_Vertices", List())), new List<string>()));
    }

    // ---- BOXGAME ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Issue #168 review: the legacy path is gated on the absence of m_VertexData, not on the modern decode failing. A
    /// modern mesh whose vertex data does not decode returns null from TryDecode, but its m_SubMeshes use topology and
    /// baseVertex, so it must not be read through the legacy strip rules. The same submesh table on a true legacy mesh
    /// (no m_VertexData) does decode.
    /// </summary>
    [Fact]
    public void Modern_layout_mesh_that_fails_to_decode_takes_no_legacy_path()
    {
        TypeTreeObject submesh = Obj("SubMesh", ("firstByte", 0L), ("indexCount", 4), ("topology", 1),
            ("baseVertex", 10), ("firstVertex", 0), ("vertexCount", 0));
        // m_VertexData present but empty (no channels, zero vertices): the modern decode fails.
        TypeTreeObject modern = Obj("Mesh",
            ("m_IndexFormat", 0),
            ("m_IndexBuffer", U16(0, 1, 2, 3)),
            ("m_VertexData", Obj("VertexData", ("m_VertexCount", 0u), ("m_DataSize", new byte[0]), ("m_Channels", List()))),
            ("m_SubMeshes", List(submesh)));
        var warnings = new List<string>();

        Assert.Null(MeshGeometry.TryDecode(modern, warnings));
        Assert.Null(MeshGeometry.TryDecodeLegacyLayout(modern, warnings));
        Assert.Empty(warnings);

        TypeTreeObject legacy = Obj("Mesh",
            ("m_Use16BitIndices", 1),
            ("m_IndexBuffer", U16(0, 1, 2, 3)),
            ("m_SubMeshes", List(Obj("SubMesh", ("firstByte", 0L), ("indexCount", 4), ("isTriStrip", 1)))));
        IReadOnlyList<int[]>? subs = MeshGeometry.TryDecodeLegacyLayout(legacy, new List<string>());
        Assert.NotNull(subs);
        Assert.Equal(new[] { 0, 1, 2, 2, 1, 3 }, subs![0]);

        // The same pair through the component factory, which is where the gate is applied: the malformed modern mesh
        // keeps no triangles (its m_SubMeshes are not read as legacy), the legacy mesh gets its strip.
        var binder = new ValueBinder(_ => null, (_, _) => { });
        var modernMesh = Assert.IsType<UE.Mesh>(BuiltinComponentFactory.CreateShell(ClassId.Mesh, modern, binder));
        BuiltinComponentFactory.Populate(modernMesh, ClassId.Mesh, modern, binder);
        Assert.Equal(0, Enumerable.Range(0, modernMesh.subMeshCount).Sum(s => modernMesh.GetTriangles(s).Length));

        var legacyMesh = Assert.IsType<UE.Mesh>(BuiltinComponentFactory.CreateShell(ClassId.Mesh, legacy, binder));
        BuiltinComponentFactory.Populate(legacyMesh, ClassId.Mesh, legacy, binder);
        Assert.Equal(new[] { 0, 1, 2, 2, 1, 3 }, legacyMesh.GetTriangles(0));
    }

    private const string Bundle = "www.kongregate.com__boxgame.unity3d";

    /// <summary>
    /// Every legacy mesh in BOXGAME (no m_VertexData) decodes to exactly as many non-degenerate triangles as its
    /// submesh's triangleCount, so the strip reading matches the file.
    /// </summary>
    [SkippableFact]
    public void BoxGame_legacy_meshes_decode_to_their_triangleCount()
    {
        string path = TestBundles.Require(Bundle);
        using BundleFile bundle = BundleReader.Open(path);

        int meshes = 0;
        var mismatches = new List<string>();
        foreach (var entry in bundle.Entries)
        {
            if (GameAssemblyLoadContext.IsDeniedEntryPath(entry.Path)) continue;
            SerializedFile sf;
            try { sf = SerializedFile.Parse(entry.ReadAllBytes(), entry.Path); }
            catch (Exception) { continue; }

            foreach (ObjectInfo oi in sf.Objects)
            {
                if (oi.ClassId != 43) continue;
                if (sf.ReadObject(oi) is not TypeTreeObject o || o.ContainsKey("m_VertexData")) continue;

                meshes++;
                IReadOnlyList<int[]>? subs = MeshGeometry.TryDecodeLegacySubMeshes(o, new List<string>());
                var raw = (List<object?>)o["m_SubMeshes"]!;
                Assert.NotNull(subs);
                Assert.Equal(raw.Count, subs!.Count);
                for (int s = 0; s < subs.Count; s++)
                {
                    var sm = (TypeTreeObject)raw[s]!;
                    int expected = Convert.ToInt32(sm["triangleCount"]);
                    if (subs[s].Length / 3 != expected)
                        mismatches.Add($"{o["m_Name"]} pathId={oi.PathId} sub{s}: {subs[s].Length / 3} != {expected}");
                }
            }
        }

        Assert.True(meshes > 0, "no legacy meshes found in BOXGAME");
        Assert.Empty(mismatches);
    }

    /// <summary>
    /// The player's SkinnedMeshRenderer (Cube.001, 487 vertices) has triangles at level 1 frame 534, and at least
    /// some of them project inside the Main Camera frustum, so the renderer has geometry to draw.
    /// </summary>
    [SkippableFact]
    public void BoxGame_Level1_player_skinned_mesh_has_triangles_inside_the_camera_frustum()
    {
        string path = TestBundles.Require(Bundle);
        // Other tests in this collection leave their objects registered; start from an empty registry.
        foreach (UE.Object o in UnityEngine.Internal.ObjectRegistry.Snapshot())
        {
            if (!o.m_IsDestroyed) UnityEngine.Internal.ObjectLifetime.DestroyNow(o);
        }

        var loop = new PlayerLoop(new PlayerOptions
        {
            KeyPresses = new List<ScriptedKeyPress>
            {
                new ScriptedKeyPress(UE.KeyCode.Return, 391, 6),
                new ScriptedKeyPress(UE.KeyCode.Return, 403, 6),
            },
        });
        loop.Boot(TestBundles.NewLoader(path, new MonoBehaviourHydrator(), log: null), 1);
        for (int i = 0; i < 534; i++) loop.Step();

        UE.SkinnedMeshRenderer? player = UnityEngine.Internal.ObjectRegistry
            .OfType<UE.SkinnedMeshRenderer>()
            .FirstOrDefault(r => !r.m_IsDestroyed && r.enabled && r.gameObject.activeInHierarchy && r.sharedMesh != null
                                 && r.sharedMesh.vertexCount == 487);
        Assert.NotNull(player);

        UE.Mesh mesh = player!.sharedMesh;
        Assert.Equal(1, mesh.subMeshCount);
        int[] tris = mesh.GetTriangles(0);
        Assert.Equal(970 * 3, tris.Length);
        Assert.All(tris, i => Assert.InRange(i, 0, mesh.vertexCount - 1));

        UE.Camera? camera = UnityEngine.Internal.ObjectRegistry.OfType<UE.Camera>()
            .FirstOrDefault(c => c.enabled && c.gameObject.activeInHierarchy && c.gameObject.name == "Main Camera");
        Assert.NotNull(camera);
        float[] viewProj = SceneMath.ViewProjection(camera!);
        float[] model = SceneMath.FromShim(player.transform.localToWorldMatrix);
        UE.Vector3[] verts = mesh.vertices;
        var clip = new (float X, float Y, float Z, float W)[verts.Length];
        for (int i = 0; i < verts.Length; i++)
        {
            SceneMath.TransformPoint(model, verts[i].x, verts[i].y, verts[i].z, out float wx, out float wy, out float wz, out _);
            SceneMath.TransformPoint(viewProj, wx, wy, wz, out float cx, out float cy, out float cz, out float cw);
            clip[i] = (cx, cy, cz, cw);
        }

        int inside = 0;
        for (int t = 0; t < tris.Length; t += 3)
        {
            bool all = true;
            for (int k = 0; k < 3 && all; k++)
            {
                var c = clip[tris[t + k]];
                all = c.W > 0 && Math.Abs(c.X) <= c.W && Math.Abs(c.Y) <= c.W && Math.Abs(c.Z) <= c.W;
            }

            if (all) inside++;
        }

        Assert.True(inside > 0, "no player triangle lies inside the Main Camera frustum");
    }
}
