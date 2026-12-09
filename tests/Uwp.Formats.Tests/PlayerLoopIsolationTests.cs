using System;
using System.Linq;
using Uwp.Formats.Bundle;
using Uwp.Runtime.Player;
using UE = UnityEngine;

namespace Uwp.Formats.Tests;

/// <summary>
/// Issue #149: the shim's object registry is process-wide, so behaviours another loader created (another bundle in the
/// same test process) stay registered. A boot must never deliver messages to another game's scripts; calling Paper
/// Moon's Global.OnLevelWasLoaded from later boots crashed the Windows test host with an access violation.
/// </summary>
[Collection("PlayerLoop")]
public class PlayerLoopIsolationTests
{
    private static long OnLevelWasLoadedCalls(PlayerReport report) =>
        report.LifecycleCalls.TryGetValue("OnLevelWasLoaded", out long n) ? n : 0;

    private static long BootBoxgame(string path)
    {
        var loop = new PlayerLoop(new PlayerOptions());
        loop.Boot(TestBundles.NewLoader(path, new MonoBehaviourHydrator(), log: null), 0);
        return OnLevelWasLoadedCalls(loop.Report());
    }

    [SkippableFact]
    public void Boot_DoesNotSendOnLevelWasLoadedToAnotherGamesLeftoverBehaviours()
    {
        string boxgame = TestBundles.Require("www.kongregate.com__boxgame.unity3d");
        string paperMoon = TestBundles.Require("blurst.com__paper-moon__paper-moon.unity3d");

        long baseline = BootBoxgame(boxgame);

        // Another loader (its own game assembly load context) leaves Paper Moon's scene registered and live.
        SceneLoader other = TestBundles.NewLoader(paperMoon, new MonoBehaviourHydrator(), log: null);
        LoadedScene leftover = other.LoadLevel(0);
        UE.MonoBehaviour[] receivers = leftover.Behaviours
            .Where(b => b is not null && b.GetType().GetMethod("OnLevelWasLoaded",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic) is not null)
            .ToArray();
        Assert.NotEmpty(receivers); // Global and PlayerData define OnLevelWasLoaded
        Assert.All(receivers, r => Assert.True(r.IsActiveInHierarchy && r.m_Enabled));

        try
        {
            Assert.Equal(baseline, BootBoxgame(boxgame));
        }
        finally
        {
            foreach (UE.GameObject root in leftover.RootObjects)
            {
                if (root != null) UE.Object.DestroyImmediate(root);
            }
        }
    }
}
