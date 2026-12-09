using System;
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
