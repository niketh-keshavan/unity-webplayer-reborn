using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
    private const int Frames = 30;

    private static Dictionary<string, long> BootAndRun(string path)
    {
        var loop = new PlayerLoop(new PlayerOptions());
        loop.Boot(TestBundles.NewLoader(path, new MonoBehaviourHydrator(), log: null), 0);
        for (int i = 0; i < Frames; i++) loop.Step();
        return new Dictionary<string, long>(loop.Report().LifecycleCalls);
    }

    private static bool Defines(UE.MonoBehaviour mb, string name) =>
        mb.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) is not null;

    [SkippableFact]
    public void Boot_DeliversNothingToAnotherGamesLeftoverBehaviours()
    {
        string boxgame = TestBundles.Require("www.kongregate.com__boxgame.unity3d");
        string paperMoon = TestBundles.Require("blurst.com__paper-moon__paper-moon.unity3d");

        Dictionary<string, long> baseline = BootAndRun(boxgame);

        LoadedScene? leftover = null;
        try
        {
            // Another loader (its own game assembly load context) leaves Paper Moon's scene registered and live.
            SceneLoader other = TestBundles.NewLoader(paperMoon, new MonoBehaviourHydrator(), log: null);
            leftover = other.LoadLevel(0);
            UE.MonoBehaviour[] live = leftover.Behaviours
                .Where(b => b is not null && b.IsActiveInHierarchy && b.m_Enabled)
                .ToArray();
            Assert.Contains(live, b => Defines(b, "OnLevelWasLoaded")); // Global and PlayerData
            Assert.Contains(live, b => Defines(b, "Start") || Defines(b, "OnGUI"));

            // Boot and frames deliver exactly what a clean boot does: no OnLevelWasLoaded, Start or OnGUI reaches
            // the leftovers.
            Assert.Equal(baseline.OrderBy(kv => kv.Key), BootAndRun(boxgame).OrderBy(kv => kv.Key));
            Assert.All(live, b => Assert.True(b.m_Quarantined));
        }
        finally
        {
            // Quarantined, so destroying them calls no OnDestroy either. Paper Moon's prefab assets stay registered;
            // they are never live and receive nothing.
            foreach (UE.GameObject root in leftover?.RootObjects ?? new List<UE.GameObject>())
            {
                if (root != null) UE.Object.DestroyImmediate(root);
            }
        }
    }
}
