using System;
using System.Linq;
using UnityEngine;
using UnityEngine.Internal;
using Uwp.Formats.Bundle;
using Uwp.Runtime.Player;
using Log = PlayerProbes.Log;

// The shim's object registry and scheduler are process-wide statics. Other test classes create shim objects
// and leave them alive, so no test in this assembly may run in parallel with another.
namespace PlayerProbes
{
    /// <summary>Records OnLevelWasLoaded calls; add DontDestroyOnLoad to keep it across a transition.</summary>
    public class LoadedCallbackProbe : MonoBehaviour
    {
        public int Loads;

        private void OnLevelWasLoaded(int level)
        {
            Loads++;
            Log.Events.Add("LoadedCallback:" + level);
        }
    }
}

namespace Uwp.Formats.Tests
{
    /// <summary>
    /// Multi-level loading (#39, #85) against real multi-scene bundles. Web bundle layout, confirmed from the
    /// container headers and download checkpoints of the samples: the first build scene ships inside mainData
    /// (together with the global managers), and each following build scene is one levelN file, so build scene N
    /// (N >= 1) lives in the file level(N-1) and the level table count equals 1 + the number of levelN files.
    /// </summary>
    [Collection("PlayerLoop")]
    public class MultiLevelLoadingTests
    {
        // (bundle name, level table count, level 1 file name, level 1 root count, level 1 behaviour count)
        // Root/behaviour counts come from the bundle's own level0 SerializedFile and are stable across runs.
        // Tron's behaviour count includes MainGame and TronTrail, which construct once the Lang stubs bind (#91).
        private static readonly (string Bundle, int Levels, string File1, int Roots1, int Behaviours1)[] Samples =
        {
            ("angry-bots.unity3d", 4, "level0", 9, 1033),
            ("blurst.com__paper-moon__paper-moon.unity3d", 11, "level0", 8, 10),
            ("a.dolimg.com__franchise__tron___unity__tron.unity3d", 2, "level0", 22, 184),
        };

        private static SceneLoader OpenLoader(string path, out BundleFile bundle)
        {
            bundle = BundleReader.Open(path);
            return new SceneLoader(bundle, alc: null, new MonoBehaviourHydrator(), log: null);
        }

        private static long Calls(PlayerReport report, string key) =>
            report.LifecycleCalls.TryGetValue(key, out long v) ? v : 0;

        /// <summary>Destroys every shim object left alive by earlier tests so counts and ticks start clean.</summary>
        private static void Isolate()
        {
            foreach (UnityEngine.Object o in ObjectRegistry.Snapshot())
            {
                if (!o.m_IsDestroyed)
                {
                    ObjectLifetime.DestroyNow(o);
                }
            }

            Scheduler.Reset();
        }

        private static T Place<T>(string name) where T : MonoBehaviour
        {
            var go = new GameObject(name);
            go.m_ActiveSelf = false;
            T c = go.AddComponent<T>();
            go.m_ActiveSelf = true;
            return c;
        }

        [SkippableTheory]
        [InlineData("angry-bots.unity3d", 4)]
        [InlineData("blurst.com__paper-moon__paper-moon.unity3d", 11)]
        [InlineData("a.dolimg.com__franchise__tron___unity__tron.unity3d", 2)]
        public void LevelCount_matches_the_bundle_level_table(string bundle, int expectedLevels)
        {
            string path = TestBundles.Require(bundle);
            SceneLoader loader = OpenLoader(path, out BundleFile b);
            using (b)
            {
                Assert.Equal(expectedLevels, loader.LevelCount);
                for (int i = 0; i < loader.LevelCount; i++)
                {
                    LoadedScene scene = loader.LoadLevel(i);
                    string expectedFile = i == 0 ? "mainData" : "level" + (i - 1);
                    Assert.Equal(expectedFile, scene.FileName);
                    Assert.NotEmpty(scene.RootObjects);
                }
            }
        }

        [SkippableTheory]
        [InlineData("angry-bots.unity3d", 9, 1033)]
        [InlineData("blurst.com__paper-moon__paper-moon.unity3d", 8, 10)]
        [InlineData("a.dolimg.com__franchise__tron___unity__tron.unity3d", 22, 184)]
        public void Level1_is_the_scene_in_the_level0_file(string bundle, int expectedRoots, int expectedBehaviours)
        {
            // Before #85 was fixed, file level0 was never loaded: boot index 0 was mainData and index 1 was file
            // level1, so these counts are the proof that the second build scene now comes from the level0 file.
            string path = TestBundles.Require(bundle);
            SceneLoader loader = OpenLoader(path, out BundleFile b);
            using (b)
            {
                LoadedScene scene = loader.LoadLevel(1);
                Assert.Equal("level0", scene.FileName);
                Assert.Equal(expectedRoots, scene.RootObjects.Count);
                Assert.Equal(expectedBehaviours, scene.Behaviours.Count);
            }
        }

        [SkippableFact]
        public void AngryBots_LoadLevel_transitions_scenes_and_updates_Application_state()
        {
            string path = TestBundles.Require("angry-bots.unity3d");
            Isolate();
            Log.Events.Clear();
            try
            {
                SceneLoader loader = OpenLoader(path, out BundleFile b);
                using (b)
                {
                    var loop = new PlayerLoop();
                    // Game-code stand-ins. They are not part of any LoadedScene, so the loop's ActivateScene
                    // does not wake them; Wake gives them the Awake/OnEnable pair a real placement would.
                    var callback = Place<PlayerProbes.LoadedCallbackProbe>("Callback");
                    UnityEngine.Object.DontDestroyOnLoad(callback.gameObject);
                    var doomed = Place<PlayerProbes.DoomedProbe>("Doomed");
                    Lifecycle.Wake(callback);
                    Lifecycle.Wake(doomed);

                    loop.Boot(loader, 0);
                    Assert.Equal(0, Application.loadedLevel);
                    Assert.Equal("mainData", Application.loadedLevelName);

                    long startsBefore = Calls(loop.Report(), "Start");

                    Application.LoadLevel(1);
                    loop.Run(2);

                    PlayerReport report = loop.Report();
                    Assert.Equal(1, Application.loadedLevel);
                    Assert.Equal("level0", Application.loadedLevelName);

                    // The applied transition came from the bundle's level0 file, freshly hydrated.
                    LevelChange change = report.LevelChanges.Last();
                    Assert.Equal(1, change.LevelIndex);
                    Assert.Equal("level0", change.LevelName);
                    Assert.False(change.Additive);
                    Assert.Equal("LoadLevel", change.Reason);
                    Assert.Equal(9, report.SceneRootObjects);
                    Assert.Equal(1033, report.SceneBehaviours);
                    Assert.True(Calls(report, "Start") > startsBefore, "the new scene's game scripts must run Start");

                    // Scene objects were unloaded; the DontDestroyOnLoad object survived and was told about the load.
                    Assert.Contains("Doomed.OnDestroy", Log.Events);
                    Assert.True(doomed.m_IsDestroyed, "the non-persistent probe must be destroyed by the load");
                    Assert.False(callback.m_IsDestroyed, "the DontDestroyOnLoad probe must survive the load");
                    Assert.Contains("LoadedCallback:1", Log.Events);
                    // The loop reports OnLevelWasLoaded for the boot scene's activation (level 0) too.
                    Assert.Equal(2, callback.Loads);
                }
            }
            finally
            {
                Resources.LoadHook = null;
                Resources.LoadAllHook = null;
            }
        }

        [SkippableFact]
        public void Tron_reaches_the_real_first_scene_from_the_bootstrap_level()
        {
            // tron ships mainData (a Preloader bootstrap scene) plus the real game in file level0. Before #85
            // was fixed, LevelCount was 1 and no LoadLevel call could ever leave the bootstrap scene.
            string path = TestBundles.Require("a.dolimg.com__franchise__tron___unity__tron.unity3d");
            Isolate();
            try
            {
                SceneLoader loader = OpenLoader(path, out BundleFile b);
                using (b)
                {
                    var loop = new PlayerLoop();
                    loop.Boot(loader, 0);
                    Assert.Equal(2, loader.LevelCount); // mainData + the file level0

                    Application.LoadLevel(1);
                    loop.Run(2);

                    PlayerReport report = loop.Report();
                    Assert.Equal(1, Application.loadedLevel);
                    Assert.Equal("level0", Application.loadedLevelName);
                    Assert.Equal(22, report.SceneRootObjects);
                    // 184, not 182: MainGame and TronTrail now construct (they were skipped while Boo.Lang and
                    // UnityScript.Lang did not resolve, see #91).
                    Assert.Equal(184, report.SceneBehaviours);
                }
            }
            finally
            {
                Resources.LoadHook = null;
                Resources.LoadAllHook = null;
            }
        }

        [SkippableFact]
        public void LoadLevelAdditive_keeps_the_previous_scene_alive()
        {
            string path = TestBundles.Require("blurst.com__paper-moon__paper-moon.unity3d");
            Isolate();
            try
            {
                SceneLoader loader = OpenLoader(path, out BundleFile b);
                using (b)
                {
                    var loop = new PlayerLoop();
                    loop.Boot(loader, 0);
                    GameObject[] bootRoots = UnityEngine.Object.FindObjectsOfType(typeof(GameObject)).Cast<GameObject>()
                        .Where(g => g.transform.parent is null).ToArray();

                    Application.LoadLevelAdditive(1);
                    loop.Run(1);

                    PlayerReport report = loop.Report();
                    LevelChange change = report.LevelChanges.Last();
                    Assert.Equal(1, change.LevelIndex);
                    Assert.True(change.Additive);
                    Assert.Equal("LoadLevelAdditive", change.Reason);
                    Assert.Equal(1, Application.loadedLevel);
                    Assert.Equal("level0", Application.loadedLevelName);
                    Assert.Equal(8, report.SceneRootObjects); // the additive scene is the level0 file's scene

                    // Additive: nothing from the previous scene was destroyed.
                    Assert.All(bootRoots, root => Assert.False(root.m_IsDestroyed, $"{root.name} must survive an additive load"));
                }
            }
            finally
            {
                Resources.LoadHook = null;
                Resources.LoadAllHook = null;
            }
        }
    }
}
