using System;
using System.Linq;
using Uwp.Formats.Bundle;
using Uwp.Runtime.Player;
using UE = UnityEngine;

namespace Uwp.Formats.Tests;

/// <summary>
/// BOXGAME exceptions at --level 1 (#141). Three causes, each with its own fix: BuildSettings scene names were
/// ignored (so splash's Application.LoadLevel("scene_Main") failed), the GUISkin assets are MonoBehaviours whose
/// script is the engine's built-in (unresolved, so theSkin was null), and FindObjectsOfType returned Object[] where
/// Unity returns the requested type (KongregateAPI.Awake's isinst KongregateAPI[] read null).
/// </summary>
[Collection("PlayerLoop")]
public class BoxgameGuiSkinSceneTests
{
    [Fact]
    public void FindObjectsOfType_ReturnsArrayOfRequestedType()
    {
        var go = new UE.GameObject("typed-array-probe");
        try
        {
            UE.Object[] found = UE.Object.FindObjectsOfType(typeof(UE.GameObject));
            Assert.IsType<UE.GameObject[]>(found);
            Assert.Contains(found, o => ReferenceEquals(o, go));
        }
        finally
        {
            UE.Object.Destroy(go);
        }
    }

    [SkippableFact]
    public void Boxgame_Level1Boot_NoGuiSkinOrKongregateAwakeExceptions()
    {
        string path = TestBundles.Require("www.kongregate.com__boxgame.unity3d");
        using BundleFile bundle = BundleReader.Open(path);
        var loader = new SceneLoader(bundle, alc: null, new MonoBehaviourHydrator(), log: null);

        Assert.True(loader.TryFindBuildScene("scene_Main", out int mainIndex));
        Assert.Equal(1, mainIndex);

        var loop = new PlayerLoop(new PlayerOptions());
        loop.Boot(loader, 1);
        loop.Run(120);

        PlayerReport report = loop.Report();
        Assert.DoesNotContain(report.Exceptions, e => (e.GameFrame ?? string.Empty).Contains("MasterScript.OnGUI", StringComparison.Ordinal));
        Assert.DoesNotContain(report.Exceptions, e => (e.GameFrame ?? string.Empty).Contains("KongregateAPI.Awake", StringComparison.Ordinal));
    }

    [SkippableFact]
    public void Boxgame_DefaultBoot_SplashLoadsSceneMainByName()
    {
        // Splash (level 0) calls Application.LoadLevel("scene_Main") after its fade; the build name must resolve to level 1.
        string path = TestBundles.Require("www.kongregate.com__boxgame.unity3d");
        using BundleFile bundle = BundleReader.Open(path);
        var loader = new SceneLoader(bundle, alc: null, new MonoBehaviourHydrator(), log: null);
        var loop = new PlayerLoop(new PlayerOptions());
        loop.Boot(loader, 0);
        loop.Run(400);

        PlayerReport report = loop.Report();
        Assert.Contains(report.LevelChanges, c => c.LevelIndex == 1);
        Assert.DoesNotContain(report.Logs, l => l.Message.Contains("no level named", StringComparison.Ordinal));
    }
}
