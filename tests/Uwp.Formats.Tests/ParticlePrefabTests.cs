using System;
using System.Collections.Generic;
using System.Linq;
using Uwp.Formats.Bundle;
using Uwp.Formats.Serialized;
using Uwp.Runtime.Player;
using Uwp.Runtime.Player.Hydration;
using UE = UnityEngine;
using Xunit;

namespace Uwp.Formats.Tests;

/// <summary>
/// Issue #112 PR 1 on real data: BOXGAME's particle prefab (EllipsoidParticleEmitter 15, ParticleAnimator 12,
/// ParticleRenderer 26 on one GameObject) loads through the loader, hydrates from the TypeTree, and emits particles
/// once the player runs frames.
/// </summary>
[Collection("PlayerLoop")]
public class ParticlePrefabTests
{
    private const string Bundle = "www.kongregate.com__boxgame.unity3d";
    private const string SharedAssets = "sharedassets1.assets";
    private const int ClassGameObject = 1;
    private const int ClassParticleAnimator = 12;
    private const int ClassEllipsoidParticleEmitter = 15;
    private const int ClassParticleRenderer = 26;

    /// <summary>Path id of the GameObject owning this component, read from the component's m_GameObject.</summary>
    private static long OwnerOf(SerializedFile file, ObjectInfo o) =>
        TreeValues.PPtrField((TypeTreeObject)file.ReadObject(o)!, "m_GameObject").PathId;

    [SkippableFact]
    public void Boxgame_ParticlePrefab_HydratesTheThreeLegacyComponentsFromTheTypeTree()
    {
        string path = TestBundles.Require(Bundle);
        using BundleFile bundle = BundleReader.Open(path);
        var loader = new SceneLoader(bundle, alc: null, new MonoBehaviourHydrator(), log: null);
        var loop = new PlayerLoop(new PlayerOptions());
        loop.Boot(loader, 1);

        SerializedFile shared = Assert.Single(loader.Files, f => f.Name == SharedAssets);

        // Find a GameObject that owns all three components (the particle prefab).
        var emitters = shared.Objects.Where(o => o.ClassId == ClassEllipsoidParticleEmitter).ToList();
        Assert.Equal(21, emitters.Count);
        ObjectInfo? emitterInfo = null;
        long owner = 0;
        foreach (ObjectInfo candidate in emitters)
        {
            long go = OwnerOf(shared, candidate);
            bool hasAnimator = shared.Objects.Any(o => o.ClassId == ClassParticleAnimator && OwnerOf(shared, o) == go);
            bool hasRenderer = shared.Objects.Any(o => o.ClassId == ClassParticleRenderer && OwnerOf(shared, o) == go);
            if (hasAnimator && hasRenderer)
            {
                emitterInfo = candidate;
                owner = go;
                break;
            }
        }

        Assert.NotNull(emitterInfo);
        ObjectInfo animatorInfo = shared.Objects.Single(o => o.ClassId == ClassParticleAnimator && OwnerOf(shared, o) == owner);
        ObjectInfo rendererInfo = shared.Objects.Single(o => o.ClassId == ClassParticleRenderer && OwnerOf(shared, o) == owner);

        // Raw TypeTree values for the three components.
        var emitterRaw = (TypeTreeObject)shared.ReadObject(emitterInfo!)!;
        var animatorRaw = (TypeTreeObject)shared.ReadObject(animatorInfo)!;
        var rendererRaw = (TypeTreeObject)shared.ReadObject(rendererInfo)!;

        // Instantiate the prefab through the loader so the components hydrate exactly as a scene would.
        var prefab = Assert.IsType<UE.GameObject>(loader.Resolve(shared, new PPtr(0, owner)));
        UE.GameObject clone = (UE.GameObject)UE.Object.Instantiate(prefab);
        try
        {
            var emitter = Assert.IsType<UE.EllipsoidParticleEmitter>(clone.GetComponent<UE.EllipsoidParticleEmitter>());
            var animator = Assert.IsType<UE.ParticleAnimator>(clone.GetComponent<UE.ParticleAnimator>());
            var renderer = Assert.IsType<UE.ParticleRenderer>(clone.GetComponent<UE.ParticleRenderer>());

            // Emitter (class 15) fields against the TypeTree.
            Assert.Equal(TreeValues.Bool(TreeValues.Get(emitterRaw, "m_Emit")), emitter.emit);
            Assert.Equal(TreeValues.Float(TreeValues.Get(emitterRaw, "minEmission")), emitter.minEmission, 4);
            Assert.Equal(TreeValues.Float(TreeValues.Get(emitterRaw, "maxEmission")), emitter.maxEmission, 4);
            Assert.Equal(TreeValues.Float(TreeValues.Get(emitterRaw, "minEnergy")), emitter.minEnergy, 4);
            Assert.Equal(TreeValues.Float(TreeValues.Get(emitterRaw, "maxEnergy")), emitter.maxEnergy, 4);
            Assert.Equal(TreeValues.Float(TreeValues.Get(emitterRaw, "emitterVelocityScale")), emitter.emitterVelocityScale, 4);
            Assert.Equal(TreeValues.Bool(TreeValues.Get(emitterRaw, "Simulate in Worldspace?")), emitter.useWorldSpace);
            Assert.Equal(TreeValues.Bool(TreeValues.Get(emitterRaw, "m_OneShot")), emitter.oneShot);
            Assert.Equal(TreeValues.Float(TreeValues.Get(emitterRaw, "m_MinEmitterRange")), emitter.minEmitterRange, 4);
            Assert.Equal(TreeValues.Float(TreeValues.Get(FieldOf(emitterRaw, "m_Ellipsoid"), "x")), emitter.ellipsoid.x, 4);
            Assert.Equal(TreeValues.Float(TreeValues.Get(FieldOf(emitterRaw, "m_Ellipsoid"), "y")), emitter.ellipsoid.y, 4);
            Assert.Equal(TreeValues.Float(TreeValues.Get(FieldOf(emitterRaw, "m_Ellipsoid"), "z")), emitter.ellipsoid.z, 4);
            Assert.Equal(TreeValues.Float(TreeValues.Get(FieldOf(emitterRaw, "worldVelocity"), "x")), emitter.worldVelocity.x, 4);

            // ParticleAnimator (class 12) fields.
            Assert.Equal(TreeValues.Bool(TreeValues.Get(animatorRaw, "Does Animate Color?")), animator.doesAnimateColor);
            Assert.Equal(TreeValues.Float(TreeValues.Get(animatorRaw, "damping")), animator.damping, 4);
            Assert.Equal(TreeValues.Float(TreeValues.Get(animatorRaw, "sizeGrow")), animator.sizeGrow, 4);
            Assert.Equal(TreeValues.Bool(TreeValues.Get(animatorRaw, "autodestruct")), animator.autodestruct);
            Assert.Equal(TreeValues.Float(TreeValues.Get(FieldOf(animatorRaw, "force"), "y")), animator.force.y, 4);

            // ParticleRenderer (class 26) fields.
            Assert.Equal(TreeValues.Float(TreeValues.Get(rendererRaw, "m_LengthScale")), renderer.lengthScale, 4);
            Assert.Equal(TreeValues.Float(TreeValues.Get(rendererRaw, "m_MaxParticleSize")), renderer.maxParticleSize, 4);
            Assert.Equal((UE.ParticleRenderMode)TreeValues.Int(TreeValues.Get(rendererRaw, "m_StretchParticles")), renderer.particleRenderMode);
            Assert.Equal(TreeValues.Int(TreeValues.Get(FieldOf(rendererRaw, "UV Animation"), "x Tile")), renderer.uvAnimationXTile);
            Assert.Equal(TreeValues.Int(TreeValues.Get(FieldOf(rendererRaw, "UV Animation"), "y Tile")), renderer.uvAnimationYTile);
            Assert.Equal(TreeValues.Float(TreeValues.Get(FieldOf(rendererRaw, "UV Animation"), "cycles")), renderer.uvAnimationCycles, 4);

            // Run frames: the emitter is live and must produce particles at finite positions near its transform.
            loop.Run(120);
            Assert.True(emitter.particleCount > 0, "emitter produced no particles after 120 frames");

            UE.Vector3 origin = emitter.transform.position;
            foreach (UE.Particle p in emitter.particles)
            {
                Assert.True(IsFinite(p.position), $"non-finite particle position {p.position}");
                Assert.True((p.position - origin).magnitude < 1000f, $"particle far from its emitter: {p.position}");
                Assert.True(p.energy > 0f, "dead particle kept in the live set");
            }
        }
        finally
        {
            UE.Object.DestroyImmediate(clone);
        }
    }

    private static bool IsFinite(UE.Vector3 v) =>
        float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

    private static IDictionary<string, object?> FieldOf(TypeTreeObject raw, string name) =>
        (IDictionary<string, object?>)TreeValues.Get(raw, name)!;
}
