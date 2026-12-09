#nullable enable

using System.Collections.Generic;
using System.Linq;
using Uwp.Backend.SilkGL;
using Uwp.Runtime.Hosting;
using Uwp.Runtime.Player;
using Xunit;
using Xunit.Abstractions;
using UE = UnityEngine;

namespace Uwp.Formats.Tests;

/// <summary>
/// Issue #188 on real data: angry-bots' level 0 static batches (six "Combined Mesh" meshes, 2433 submeshes) are
/// drawn through their MeshRenderers' m_SubsetIndices, so each renderer draws its own submesh(es) rather than every
/// submesh of the combined mesh.
/// </summary>
// Loads a level into the static object registry; serialize with the other headless-load classes.
[Collection("PlayerLoop")]
public class StaticBatchSubsetBundleTests
{
    private const string Bundle = "angry-bots.unity3d";
    private const int Frames = 60;
    private readonly ITestOutputHelper _out;

    public StaticBatchSubsetBundleTests(ITestOutputHelper output)
    {
        _out = output;
    }

    [SkippableFact]
    public void AngryBots_static_batch_renderers_draw_bounded_disjoint_submeshes()
    {
        string path = TestBundles.Require(Bundle);
        // Other tests in this collection leave their objects registered; start from an empty registry.
        foreach (UE.Object o in UnityEngine.Internal.ObjectRegistry.Snapshot())
        {
            if (!o.m_IsDestroyed) UnityEngine.Internal.ObjectLifetime.DestroyNow(o);
        }

        var loop = new PlayerLoop(new PlayerOptions());
        loop.Boot(TestBundles.NewLoader(path, new MonoBehaviourHydrator(), log: null), 0);
        for (int i = 0; i < Frames; i++) loop.Step();

        int subsetRenderers = 0;
        int subsetDraws = 0;      // draw items from renderers that carry a subset list (after the fix)
        int wouldDrawAll = 0;     // what those renderers drew before the fix: every non-empty submesh
        int allRendererDraws = 0; // every enabled mesh renderer's draw items this frame
        var repeated = new List<string>();

        foreach (UE.MeshRenderer mr in UnityEngine.Internal.ObjectRegistry.OfType<UE.MeshRenderer>())
        {
            if (!mr.enabled || !mr.gameObject.activeInHierarchy) continue;
            UE.Mesh? mesh = mr.gameObject.GetComponent<UE.MeshFilter>()?.sharedMesh;
            if (mesh is null) continue;

            int subCount = mesh.subMeshCount;
            int nonEmpty = Enumerable.Range(0, subCount).Count(s => mesh.GetTriangles(s).Length > 0);
            List<(int Submesh, int Material)> plan = GlSceneRenderer.PlanSubmeshes(mr.SubsetIndices, subCount, mr.sharedMaterials.Length);
            int planned = plan.Count(p => mesh.GetTriangles(p.Submesh).Length > 0);
            allRendererDraws += planned;

            if (mr.SubsetIndices.Length == 0) continue;
            subsetRenderers++;
            subsetDraws += planned;
            wouldDrawAll += nonEmpty;

            if (plan.Select(p => p.Submesh).Distinct().Count() != plan.Count)
            {
                repeated.Add($"{mr.gameObject.name} mesh={mesh.name}");
            }
        }

        _out.WriteLine($"angry-bots level 0, frame {Frames}: MeshRenderers drawing {allRendererDraws} submesh items total");
        _out.WriteLine($"  static-batch renderers with m_SubsetIndices: {subsetRenderers}");
        _out.WriteLine($"  their draw items with subsets: {subsetDraws}; if every submesh were drawn: {wouldDrawAll}");

        Assert.True(subsetRenderers > 1000, $"expected the ~2420 static-batch renderers, found {subsetRenderers}");
        Assert.Empty(repeated);
        Assert.True(subsetDraws <= subsetRenderers * 2,
            $"static-batch renderers drew {subsetDraws} submeshes for {subsetRenderers} renderers (each has 1 or 2 subsets)");
        Assert.True(subsetDraws * 100 < wouldDrawAll,
            $"subset draws {subsetDraws} are not far below the all-submesh count {wouldDrawAll}");
        Assert.True(allRendererDraws < 20000, $"frame draws {allRendererDraws} submesh items, expected under 20000");
    }
}
