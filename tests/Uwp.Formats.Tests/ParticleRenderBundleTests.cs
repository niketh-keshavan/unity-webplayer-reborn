using System;
using System.Collections.Generic;
using System.Linq;
using Uwp.Backend.SilkGL;
using Uwp.Formats.Bundle;
using Uwp.Formats.Serialized;
using Uwp.Runtime.Player;
using Uwp.Runtime.Player.Hydration;
using UE = UnityEngine;
using Xunit;

namespace Uwp.Formats.Tests;

/// <summary>
/// Issue #112 PR 2 on real data: BOXGAME's particle prefab (EllipsoidParticleEmitter, ParticleAnimator and
/// ParticleRenderer on one GameObject) is instantiated, simulated for N frames, and its live particles come back from
/// the CPU draw list as billboard quads with finite positions, colours and UVs.
/// </summary>
[Collection("PlayerLoop")]
public class ParticleRenderBundleTests
{
    private const string Bundle = "www.kongregate.com__boxgame.unity3d";
    private const string SharedAssets = "sharedassets1.assets";
    private const int ClassParticleAnimator = 12;
    private const int ClassEllipsoidParticleEmitter = 15;
    private const int ClassParticleRenderer = 26;
    private const int SimulatedFrames = 120;

    private static long OwnerOf(SerializedFile file, ObjectInfo o) =>
        TreeValues.PPtrField((TypeTreeObject)file.ReadObject(o)!, "m_GameObject").PathId;

    [SkippableFact]
    public void Boxgame_ParticlePrefab_SimulatedFramesProduceBillboardQuadsForEveryVisibleParticle()
    {
        string path = TestBundles.Require(Bundle);
        using BundleFile bundle = BundleReader.Open(path);
        var loader = new SceneLoader(bundle, alc: null, new MonoBehaviourHydrator(), log: null);
        var loop = new PlayerLoop(new PlayerOptions());
        loop.Boot(loader, 1);

        SerializedFile shared = Assert.Single(loader.Files, f => f.Name == SharedAssets);
        long owner = -1;
        foreach (ObjectInfo candidate in shared.Objects.Where(o => o.ClassId == ClassEllipsoidParticleEmitter))
        {
            long go = OwnerOf(shared, candidate);
            bool hasAnimator = shared.Objects.Any(o => o.ClassId == ClassParticleAnimator && OwnerOf(shared, o) == go);
            bool hasRenderer = shared.Objects.Any(o => o.ClassId == ClassParticleRenderer && OwnerOf(shared, o) == go);
            if (hasAnimator && hasRenderer)
            {
                owner = go;
                break;
            }
        }
        Assert.NotEqual(-1L, owner);

        var prefab = Assert.IsType<UE.GameObject>(loader.Resolve(shared, new PPtr(0, owner)));
        UE.GameObject clone = (UE.GameObject)UE.Object.Instantiate(prefab);
        UE.GameObject camGo = new UE.GameObject("particle-render-bundle-camera");
        try
        {
            clone.transform.position = UE.Vector3.zero;
            var emitter = Assert.IsType<UE.EllipsoidParticleEmitter>(clone.GetComponent<UE.EllipsoidParticleEmitter>());
            var renderer = Assert.IsType<UE.ParticleRenderer>(clone.GetComponent<UE.ParticleRenderer>());

            loop.Run(SimulatedFrames);
            Assert.True(emitter.particleCount > 0, "emitter produced no particles after simulated frames");

            // Camera 10 units in front of the emitter, looking down +z (the shim default).
            UE.Camera cam = camGo.AddComponent<UE.Camera>();
            cam.fieldOfView = 60f;
            camGo.transform.position = new UE.Vector3(0f, 0f, -10f);
            float[] view = SceneMath.FromShim(cam.worldToCameraMatrix);

            // Expected: every live particle in front of the camera (all of them, for an emitter this close).
            int expected = emitter.particles.Count(p => p.size > 0f && (view[8] * p.position.x + view[9] * p.position.y
                                                                         + view[10] * p.position.z + view[11]) > 0f);

            var list = new ParticleDrawList();
            List<ParticleDrawItem> items = list.Build(new[] { renderer }, cam, view, UE.Vector3.zero);

            // The renderer's material is an external engine built-in (fileID 2), so it is null here; the default
            // particle info applies. The draw list must not drop the emitter's particles because of it.
            Assert.True(items.Count == 1, $"expected one item, got {items.Count} (particles={emitter.particleCount})");
            ParticleDrawItem item = items[0];
            Assert.Equal(expected, item.QuadCount);
            Assert.True(item.QuadCount > 0, "no particle quads from the BOXGAME emitter");
            Assert.Equal(SceneShaderKind.Particle, item.Info.Kind);
            Assert.Equal(item.QuadCount * ParticleDrawList.VerticesPerQuad, list.VertexCount);

            float[] v = list.Vertices;
            for (int i = 0; i < list.VertexCount; i++)
            {
                for (int f = 0; f < ParticleDrawList.FloatsPerVertex; f++)
                    Assert.True(float.IsFinite(v[i * ParticleDrawList.FloatsPerVertex + f]), $"non-finite vertex {i}.{f}");
                float u = v[i * ParticleDrawList.FloatsPerVertex + 3];
                float w = v[i * ParticleDrawList.FloatsPerVertex + 4];
                Assert.InRange(u, 0f, 1f);
                Assert.InRange(w, 0f, 1f);
            }
        }
        finally
        {
            UE.Object.DestroyImmediate(camGo);
            UE.Object.DestroyImmediate(clone);
        }
    }
}
