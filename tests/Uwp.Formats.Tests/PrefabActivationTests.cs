using System;
using UE = UnityEngine;
using Uwp.Formats.Bundle;
using Uwp.Formats.Serialized;
using Uwp.Runtime.Player;

namespace Uwp.Formats.Tests;

/// <summary>
/// Unity before 4.0 stores every GameObject in an asset file with m_IsActive = 0 (#141). Prefabs from those files are
/// loaded active, so an instantiated BOXGAME level prefab runs its Player's Start and MasterScript.FixedUpdate stops
/// dereferencing a null playerScript.
/// </summary>
[Collection("PlayerLoop")]
public class PrefabActivationTests
{
    private static SerializedFile File(string name, string unityVersion)
    {
        SerializedSpec baseSpec = SerializedSpec.Standard(8, false, trees: true);
        var spec = new SerializedSpec
        {
            Version = baseSpec.Version,
            BigEndian = baseSpec.BigEndian,
            EnableTypeTree = baseSpec.EnableTypeTree,
            UnityVersion = unityVersion,
            ForceVersionString = true,
            TargetPlatform = baseSpec.TargetPlatform,
            UserInfo = baseSpec.UserInfo,
            Types = baseSpec.Types,
            Objects = baseSpec.Objects,
            Externals = baseSpec.Externals,
        };
        return SerializedFile.Parse(SerializedFileBuilder.Build(spec), name);
    }

    [Theory]
    [InlineData("sharedassets1.assets", "3.2.0f4", true)]
    [InlineData("resources.assets", "3.5.7f6", true)]
    [InlineData("sharedassets0.assets", "2.6.1f3", true)]
    [InlineData("sharedassets1.assets", "4.0.1f2", false)]
    [InlineData("sharedassets1.assets", "4.6.3f1", false)]
    [InlineData("level0", "3.2.0f4", false)]
    [InlineData("mainData", "3.4.2f2", false)]
    public void StoresPrefabsInactive_OnlyForPre4AssetFiles(string name, string version, bool expected)
    {
        Assert.Equal(expected, SceneLoader.StoresPrefabsInactive(File(name, version)));
    }

    [SkippableFact]
    public void Boxgame_Level1_InstantiatedPlayerStarts_NoMasterScriptFixedUpdateExceptions()
    {
        string path = TestBundles.Require("www.kongregate.com__boxgame.unity3d");
        using BundleFile bundle = BundleReader.Open(path);
        var loader = new SceneLoader(bundle, alc: null, new MonoBehaviourHydrator(), log: null);
        var loop = new PlayerLoop(new PlayerOptions());
        loop.Boot(loader, 1);
        loop.Run(120);

        PlayerReport report = loop.Report();
        Assert.DoesNotContain(report.Exceptions, e => (e.GameFrame ?? string.Empty).Contains("MasterScript.FixedUpdate", StringComparison.Ordinal));
    }

    [SkippableFact]
    public void Boxgame_DefaultBoot_ThroughSceneMain_NoMasterScriptFixedUpdateExceptions()
    {
        string path = TestBundles.Require("www.kongregate.com__boxgame.unity3d");
        using BundleFile bundle = BundleReader.Open(path);
        var loader = new SceneLoader(bundle, alc: null, new MonoBehaviourHydrator(), log: null);
        var loop = new PlayerLoop(new PlayerOptions());
        loop.Boot(loader, 0);
        loop.Run(500);

        PlayerReport report = loop.Report();
        Assert.Contains(report.LevelChanges, c => c.LevelIndex == 1);
        Assert.DoesNotContain(report.Exceptions, e => (e.GameFrame ?? string.Empty).Contains("MasterScript.FixedUpdate", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("sharedassets0.assets", true)]
    [InlineData("resources.assets", true)]
    [InlineData("level0", false)]
    [InlineData("mainData", false)]
    public void IsAssetFile_OnlyForAssetFiles(string name, bool expected)
    {
        Assert.Equal(expected, SceneLoader.IsAssetFile(File(name, "3.2.0f4")));
    }

    [Fact]
    public void PrefabReachedThroughSceneResolve_IsAnAsset_AndItsCloneIsLive()
    {
        var loader = new SceneLoader(ResourcesFixture.BuildBundleEntries(), alc: null, new StubHydrator(), log: null);
        UE.GameObject? clone = null;
        try
        {
            loader.LoadLevel(0);

            // A scene component's prefab field resolves the prefab outside Resources.Load (angry-bots' Spawner caches).
            SerializedFile shared = Assert.Single(loader.Files, f => f.Name == "sharedassets0.assets");
            var prefab = Assert.IsType<UE.GameObject>(loader.Resolve(shared, new PPtr(0, 10)));
            Assert.True(prefab.m_IsAsset);
            Assert.False(prefab.activeInHierarchy);
            Assert.All(prefab.m_Components, c => Assert.True(c.m_IsAsset));
            Assert.DoesNotContain(prefab, UE.Object.FindObjectsOfType(typeof(UE.GameObject)));

            clone = (UE.GameObject)UE.Object.Instantiate(prefab);
            Assert.False(clone.m_IsAsset);
            Assert.True(clone.activeInHierarchy);
        }
        finally
        {
            if (clone is not null) UE.Object.DestroyImmediate(clone);
            UE.Resources.LoadHook = null;
            UE.Resources.LoadAllHook = null;
            UE.Resources.UnloadUnusedAssets();
        }
    }

    [SkippableFact]
    public void AngryBots_BulletPrefabAssets_DoNotRunUpdate()
    {
        // Review of #150: pre-4.0 prefab assets reached through Spawner caches ran Update once activated
        // (SimpleBullet.Update / SeekerBullet.Update NREs). Assets must stay out of the player loop.
        string path = TestBundles.Require("angry-bots.unity3d");
        using BundleFile bundle = BundleReader.Open(path);
        var loader = new SceneLoader(bundle, alc: null, new MonoBehaviourHydrator(), log: null);
        var loop = new PlayerLoop(new PlayerOptions());
        loop.Boot(loader, 0);
        loop.Run(120);

        PlayerReport report = loop.Report();
        Assert.DoesNotContain(report.Exceptions, e => (e.GameFrame ?? string.Empty).Contains("SimpleBullet.Update", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Exceptions, e => (e.GameFrame ?? string.Empty).Contains("SeekerBullet.Update", StringComparison.Ordinal));
    }

    [SkippableFact]
    public void Boxgame_Level1_NoParticleScriptStartExceptions()
    {
        // ParticleScript.Start dereferences Component.particleEmitter (Assembly-CSharp IL). The prefab carries an
        // EllipsoidParticleEmitter (class 15), so the loader must create it or Start throws a NullReferenceException.
        string path = TestBundles.Require("www.kongregate.com__boxgame.unity3d");
        using BundleFile bundle = BundleReader.Open(path);
        var loader = new SceneLoader(bundle, alc: null, new MonoBehaviourHydrator(), log: null);
        var loop = new PlayerLoop(new PlayerOptions());
        loop.Boot(loader, 1);
        loop.Run(120);

        PlayerReport report = loop.Report();
        Assert.DoesNotContain(report.Exceptions, e => (e.GameFrame ?? string.Empty).Contains("ParticleScript.Start", StringComparison.Ordinal));
    }

    [SkippableFact]
    public void Boxgame_DefaultBoot_ThroughSceneMain_NoParticleScriptStartExceptions()
    {
        string path = TestBundles.Require("www.kongregate.com__boxgame.unity3d");
        using BundleFile bundle = BundleReader.Open(path);
        var loader = new SceneLoader(bundle, alc: null, new MonoBehaviourHydrator(), log: null);
        var loop = new PlayerLoop(new PlayerOptions());
        loop.Boot(loader, 0);
        loop.Run(600);

        PlayerReport report = loop.Report();
        Assert.Contains(report.LevelChanges, c => c.LevelIndex == 1);
        Assert.DoesNotContain(report.Exceptions, e => (e.GameFrame ?? string.Empty).Contains("ParticleScript.Start", StringComparison.Ordinal));
    }
}
