#nullable enable

using System.Collections.Generic;
using Uwp.Backend.SilkGL;
using Xunit;
using UE = UnityEngine;

namespace Uwp.Backend.SilkGL.Tests;

/// <summary>
/// Issue #188: a static-batch MeshRenderer draws only the submeshes its m_SubsetIndices select, with material i for
/// subset i. The planner is pure, so these tests use a synthetic combined mesh and real shim renderers.
/// </summary>
public class StaticBatchSubmeshPlanTests
{
    /// <summary>Plans a renderer's submeshes through the production planner, into a fresh list.</summary>
    private static List<(int Submesh, int Material)> Plan(int[] subsets, int subCount, int materialCount)
    {
        var plan = new List<(int Submesh, int Material)>();
        GlSceneRenderer.PlanSubmeshes(subsets, subCount, materialCount, plan);
        return plan;
    }

    /// <summary>A combined mesh with <paramref name="submeshes"/> triangle submeshes (one triangle each).</summary>
    private static UE.Mesh CombinedMesh(int submeshes)
    {
        var mesh = new UE.Mesh();
        mesh.subMeshCount = submeshes;
        for (int s = 0; s < submeshes; s++)
        {
            mesh.SetTriangles(new[] { 0, 1, 2 }, s);
        }

        return mesh;
    }

    private static UE.MeshRenderer Renderer(string name, UE.Mesh mesh, int[] subsets, int materials)
    {
        var go = new UE.GameObject(name);
        var mr = go.AddComponent<UE.MeshRenderer>();
        mr.SubsetIndices = subsets;
        mr.sharedMaterials = new UE.Material[materials];
        var mf = go.AddComponent<UE.MeshFilter>();
        mf.sharedMesh = mesh;
        return mr;
    }

    [Fact]
    public void Two_renderers_on_disjoint_subsets_draw_only_their_own_submeshes()
    {
        UE.Mesh combined = CombinedMesh(4);
        UE.MeshRenderer a = Renderer("batchA", combined, new[] { 0, 1 }, materials: 2);
        UE.MeshRenderer b = Renderer("batchB", combined, new[] { 2, 3 }, materials: 2);

        List<(int Submesh, int Material)> planA = Plan(a.SubsetIndices, combined.subMeshCount, a.sharedMaterials.Length);
        List<(int Submesh, int Material)> planB = Plan(b.SubsetIndices, combined.subMeshCount, b.sharedMaterials.Length);

        Assert.Equal(new[] { (0, 0), (1, 1) }, planA);
        Assert.Equal(new[] { (2, 0), (3, 1) }, planB);

        // Disjoint: each combined submesh is drawn by exactly one renderer.
        var all = new List<int>();
        all.AddRange(planA.ConvertAll(p => p.Submesh));
        all.AddRange(planB.ConvertAll(p => p.Submesh));
        all.Sort();
        Assert.Equal(new[] { 0, 1, 2, 3 }, all);
    }

    [Fact]
    public void Renderer_without_a_subset_list_still_draws_every_submesh()
    {
        UE.Mesh mesh = CombinedMesh(3);
        UE.MeshRenderer plain = Renderer("plain", mesh, System.Array.Empty<int>(), materials: 1);

        List<(int Submesh, int Material)> plan = Plan(plain.SubsetIndices, mesh.subMeshCount, plain.sharedMaterials.Length);

        // Material min(s, last): one material serves every submesh.
        Assert.Equal(new[] { (0, 0), (1, 0), (2, 0) }, plan);
    }

    [Fact]
    public void Out_of_range_and_repeated_subsets_are_dropped_so_no_submesh_is_drawn_twice()
    {
        // 9 and -1 are invalid for a 4-submesh mesh; the second 1 repeats subset 1.
        List<(int Submesh, int Material)> plan = Plan(new[] { 1, 1, 9, -1, 2 }, 4, 5);

        Assert.Equal(new[] { (1, 0), (2, 4) }, plan);
    }

    [Fact]
    public void Extra_subsets_beyond_the_material_count_share_the_last_material()
    {
        List<(int Submesh, int Material)> plan = Plan(new[] { 0, 1, 2 }, 3, 1);

        Assert.Equal(new[] { (0, 0), (1, 0), (2, 0) }, plan);
    }

    [Fact]
    public void Renderer_without_materials_plans_submeshes_with_no_material()
    {
        List<(int Submesh, int Material)> plan = Plan(new[] { 2 }, 4, 0);

        Assert.Equal(new[] { (2, -1) }, plan);
    }
}
