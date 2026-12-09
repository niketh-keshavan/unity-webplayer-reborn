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
/// drawn through their MeshRenderers' m_SubsetIndices. The test runs every loaded mesh renderer through
/// <see cref="GlSceneRenderer.AppendMeshRendererItems"/>, the same code AddRenderer uses to produce draw items, and
/// checks the items it emits. Removing the subset wiring from that path makes these assertions fail.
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

        var renderer = new GlSceneRenderer();
        float[] identity = SceneMath.Identity();
        float[] normal = SceneMath.NormalMatrix3(identity);

        int subsetRenderers = 0;
        int subsetItems = 0;       // draw items the scene path emits for renderers that carry a subset list
        int wouldDrawAll = 0;      // what those renderers would emit if every non-empty submesh were drawn
        int allRendererItems = 0;  // every enabled mesh renderer's draw items this frame
        var violations = new List<string>();

        foreach (UE.MeshRenderer mr in UnityEngine.Internal.ObjectRegistry.OfType<UE.MeshRenderer>())
        {
            if (mr.m_IsDestroyed || !mr.enabled || !mr.gameObject.activeInHierarchy) continue;
            UE.Mesh? mesh = mr.gameObject.GetComponent<UE.MeshFilter>()?.sharedMesh;
            if (mesh is null) continue;

            // Stand-in for the uploaded submeshes: vao = submesh index + 1, IndexCount = the mesh's index count.
            int subCount = mesh.subMeshCount;
            var submeshes = new GpuSubmesh[subCount];
            for (int s = 0; s < subCount; s++)
            {
                submeshes[s] = new GpuSubmesh((uint)(s + 1), 0, mesh.GetTriangles(s).Length);
            }

            var opaque = new List<GlSceneRenderer.DrawItem>();
            var transparent = new List<GlSceneRenderer.DrawItem>();
            renderer.AppendMeshRendererItems(mr, mesh, submeshes, identity, normal, 0f, false, null, null, opaque, transparent);
            int items = opaque.Count + transparent.Count;
            allRendererItems += items;

            if (mr.SubsetIndices.Length == 0) continue;
            subsetRenderers++;
            subsetItems += items;
            wouldDrawAll += Enumerable.Range(0, subCount).Count(s => submeshes[s].IndexCount > 0);

            // Every emitted item must come from a submesh this renderer's list selects, each at most once.
            var emitted = opaque.Concat(transparent).Select(d => (int)d.Submesh.Vao - 1).ToList();
            var allowed = new HashSet<int>(mr.SubsetIndices.Where(s => s >= 0 && s < subCount));
            if (emitted.Any(s => !allowed.Contains(s)) || emitted.Distinct().Count() != emitted.Count)
            {
                violations.Add($"{mr.gameObject.name} mesh={mesh.name} subsets=[{string.Join(",", mr.SubsetIndices)}] emitted=[{string.Join(",", emitted)}]");
            }
        }

        _out.WriteLine($"angry-bots level 0, frame {Frames}: mesh renderers emit {allRendererItems} draw items total");
        _out.WriteLine($"  static-batch renderers with m_SubsetIndices: {subsetRenderers}");
        _out.WriteLine($"  their emitted draw items: {subsetItems}; if every submesh were drawn: {wouldDrawAll}");

        Assert.True(subsetRenderers > 1000, $"expected the ~2420 static-batch renderers, found {subsetRenderers}");
        Assert.Empty(violations);
        Assert.True(subsetItems * 100 < wouldDrawAll,
            $"subset draws {subsetItems} are not far below the all-submesh count {wouldDrawAll}");
        Assert.True(allRendererItems < 20000, $"frame emits {allRendererItems} draw items, expected under 20000");
    }
}
