using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Internal;
using Uwp.Cli;
using Uwp.Runtime.Player;
using Log = PlayerProbes.Log;

// The shim's object registry and scheduler are process-wide statics. Other test classes create shim objects
// and leave them alive, so no test in this assembly may run in parallel with another.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

// Probe behaviours act as "game code". Their namespace must not start with Uwp./UnityEngine. so that
// exception stack frames are attributed to them rather than filtered as engine frames.
namespace PlayerProbes
{
    public static class Log
    {
        public static readonly List<string> Events = new List<string>();
    }

    public class OrderProbe : MonoBehaviour
    {
        public string Tag = string.Empty;
        private void Awake() => Log.Events.Add("Awake:" + Tag);
        private void OnEnable() => Log.Events.Add("OnEnable:" + Tag);
        private void Start() => Log.Events.Add("Start:" + Tag);
        private void FixedUpdate() => Log.Events.Add("FixedUpdate:" + Tag);
        private void Update() => Log.Events.Add("Update:" + Tag);
        private void LateUpdate() => Log.Events.Add("LateUpdate:" + Tag);
        private void OnGUI() => Log.Events.Add("OnGUI:" + Tag);
    }

    public class CoProbe : MonoBehaviour
    {
        public int UpdatesSeen;
        public int StartedAt = -1;
        public int ResumedAt = -1;

        private void Start() => StartCoroutine(Wait());

        private System.Collections.IEnumerator Wait()
        {
            StartedAt = UpdatesSeen;
            yield return new WaitForSeconds(0.1f);
            ResumedAt = UpdatesSeen;
        }

        private void Update() => UpdatesSeen++;
    }

    public class ThrowProbe : MonoBehaviour
    {
        public int Calls;

        private void Update()
        {
            Calls++;
            throw new InvalidOperationException("boom in update");
        }
    }

    public class PersistProbe : MonoBehaviour
    {
        private bool _requested;

        private void Update()
        {
            Log.Events.Add("Persist.Update");
            if (!_requested && Time.frameCount == 2)
            {
                _requested = true;
                Application.LoadLevel(1);
            }
        }

        private void OnLevelWasLoaded(int level) => Log.Events.Add("Persist.OnLevelWasLoaded:" + level);
    }

    public class DoomedProbe : MonoBehaviour
    {
        private void Update() => Log.Events.Add("Doomed.Update");
        private void OnDestroy() => Log.Events.Add("Doomed.OnDestroy");
    }

    public class FreshProbe : MonoBehaviour
    {
        private void Awake() => Log.Events.Add("Fresh.Awake");
        private void Start() => Log.Events.Add("Fresh.Start");
    }

    public class GuiSpawnProbe : MonoBehaviour
    {
        /// <summary>The object OnGUI allocated most recently.</summary>
        public static GameObject? Spawned;

        private void OnGUI() => Spawned = new GameObject("spawned-in-ongui");
    }

    public class AsyncProbe : MonoBehaviour
    {
        public AsyncOperation? Op;
        public bool DoneAtStart;
        public bool DoneOnNextFrame;

        private void Start()
        {
            Op = Application.LoadLevelAsync(1);
            DoneAtStart = Op.isDone;
        }

        private void Update()
        {
            if (Time.frameCount == 2 && Op is not null) DoneOnNextFrame = Op.isDone;
        }
    }
}

namespace Uwp.Formats.Tests
{
    /// <summary>The shim keeps static state; loop tests run one at a time.</summary>
    [CollectionDefinition("PlayerLoop", DisableParallelization = true)]
    public sealed class PlayerLoopCollection
    {
    }

    [Collection("PlayerLoop")]
    public class PlayerLoopTests
    {
        private sealed class FakeSceneLoader : ISceneLoader
        {
            private readonly Func<int, LoadedScene> _load;

            public FakeSceneLoader(int levelCount, Func<int, LoadedScene> load)
            {
                LevelCount = levelCount;
                _load = load;
            }

            public int LevelCount { get; }

            public LoadedScene LoadLevel(int index) => _load(index);
        }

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
            // AddComponent wakes only active objects; keep it inactive while attaching, then activate.
            go.m_ActiveSelf = false;
            T c = go.AddComponent<T>();
            go.m_ActiveSelf = true;
            return c;
        }

        private static LoadedScene Scene(string file, params MonoBehaviour[] behaviours) =>
            new LoadedScene(file, new GameObject[0], behaviours, new string[0]);

        [Fact]
        public void Boot_RejectsOutOfRangeLevel()
        {
            Isolate();
            var loop = new PlayerLoop();
            var loader = new FakeSceneLoader(1, _ => Scene("level0"));
            Assert.Throws<PlayerBootException>(() => loop.Boot(loader, 5));
        }

        [Fact]
        public void Frames_RunInUnityOrder_AwakeAllThenOnEnableThenStartThenFixedUpdateUpdateLateUpdateOnGui()
        {
            Isolate();
            Log.Events.Clear();
            var a = Place<PlayerProbes.OrderProbe>("A");
            a.Tag = "A";
            var b = Place<PlayerProbes.OrderProbe>("B");
            b.Tag = "B";

            var loop = new PlayerLoop();
            loop.Boot(new FakeSceneLoader(1, _ => Scene("level0", a, b)), 0);
            Assert.Equal(new[] { "Awake:A", "Awake:B", "OnEnable:A", "OnEnable:B" }, Log.Events);

            // Frame 1: 1/60 s accumulates less than one 1/50 s fixed step, so no FixedUpdate yet.
            loop.Step();
            string[] frame1 = Log.Events.Skip(4).ToArray();
            Assert.Equal(
                new[]
                {
                    "Start:A", "Start:B",
                    "Update:A", "Update:B",
                    "LateUpdate:A", "LateUpdate:B",
                    "OnGUI:A", "OnGUI:B", "OnGUI:A", "OnGUI:B", // layout pass + repaint pass
                },
                frame1);

            // Frame 2: accumulated time reaches one fixed step, so FixedUpdate runs before Update.
            loop.Step();
            string[] frame2 = Log.Events.Skip(4 + frame1.Length).ToArray();
            Assert.Equal(
                new[]
                {
                    "FixedUpdate:A", "FixedUpdate:B",
                    "Update:A", "Update:B",
                    "LateUpdate:A", "LateUpdate:B",
                    "OnGUI:A", "OnGUI:B", "OnGUI:A", "OnGUI:B",
                },
                frame2);

            Assert.Equal(2, loop.FrameCount);
            Assert.Equal(2L, loop.Report().LifecycleCalls["Start"]);
        }

        [Fact]
        public void Coroutine_WaitForSeconds_ResumesOnTheFrameWhoseSimulatedTimeCrossesTheDelay()
        {
            Isolate();
            var co = Place<PlayerProbes.CoProbe>("Co");
            var loop = new PlayerLoop();
            loop.Boot(new FakeSceneLoader(1, _ => Scene("level0", co)), 0);

            loop.Run(10);

            // Started during Start (before any Update): 0 updates seen.
            Assert.Equal(0, co.StartedAt);
            // 0.1 s at 1/60 s per frame: crossed after the 6th Update (6 * 1/60 = 0.1000...1 >= 0.1).
            Assert.Equal(6, co.ResumedAt);
        }

        [Fact]
        public void Exception_InUpdate_IsRecordedDeduplicatedAndLoopContinues()
        {
            Isolate();
            var thrower = Place<PlayerProbes.ThrowProbe>("Thrower");
            var counter = Place<PlayerProbes.CoProbe>("Counter");
            var loop = new PlayerLoop();
            loop.Boot(new FakeSceneLoader(1, _ => Scene("level0", thrower, counter)), 0);

            int ran = loop.Run(5);
            PlayerReport report = loop.Report();

            Assert.Equal(5, ran);
            Assert.Equal(5, report.FramesCompleted);
            Assert.Equal(5, counter.UpdatesSeen); // the other behaviour kept running

            ExceptionRecord ex = Assert.Single(report.Exceptions);
            Assert.Equal("System.InvalidOperationException", ex.ExceptionType);
            Assert.Equal("boom in update", ex.Message);
            Assert.Equal(5, ex.Count);
            Assert.Equal("Update", ex.Origin);
            Assert.EndsWith("ThrowProbe", ex.BehaviourType);
            Assert.NotNull(ex.GameFrame);
            Assert.Contains("ThrowProbe.Update", ex.GameFrame);
            Assert.Equal(5, report.ExceptionTotal);
        }

        [Fact]
        public void LoadLevel_IsDeferredToEndOfFrame_DestroysNonPersistent_KeepsDontDestroyOnLoad_AndSendsOnLevelWasLoaded()
        {
            Isolate();
            Log.Events.Clear();
            var persist = Place<PlayerProbes.PersistProbe>("Persist");
            ObjectLifetime.MarkPersistent(persist);
            var doomed = Place<PlayerProbes.DoomedProbe>("Doomed");

            var loop = new PlayerLoop();
            loop.Boot(new FakeSceneLoader(2, index => index == 0
                ? Scene("level0", persist, doomed)
                : Scene("level1", Place<PlayerProbes.FreshProbe>("Fresh"))), 0);

            loop.Run(3);

            // The request is made in frame 2's Update; the doomed object still updates in that frame, and is destroyed after.
            int lastDoomedUpdate = Log.Events.LastIndexOf("Doomed.Update");
            int destroyedAt = Log.Events.IndexOf("Doomed.OnDestroy");
            Assert.True(lastDoomedUpdate >= 0 && destroyedAt > lastDoomedUpdate, "Doomed must update in the request frame, then be destroyed");

            // New scene: Awake at the load, Start on the following frame.
            Assert.Contains("Fresh.Awake", Log.Events);
            Assert.Contains("Fresh.Start", Log.Events);
            Assert.Contains("Persist.OnLevelWasLoaded:1", Log.Events);

            PlayerReport report = loop.Report();
            Assert.Equal(1, report.CurrentLevel);
            Assert.Equal(2, report.LevelChanges.Count);
            Assert.Equal(2, report.LevelChanges[1].Frame);
            Assert.Equal("LoadLevel", report.LevelChanges[1].Reason);
            Assert.Equal(2, report.LiveBehaviours); // Persist + Fresh; Doomed is gone
        }

        [Fact]
        public void LoadLevelAsync_CompletesAtEndOfRequestFrame()
        {
            Isolate();
            var probe = Place<PlayerProbes.AsyncProbe>("Async");
            ObjectLifetime.MarkPersistent(probe);

            var loop = new PlayerLoop();
            loop.Boot(new FakeSceneLoader(2, index => Scene("level" + index)), 0);

            loop.Run(2);

            Assert.False(probe.DoneAtStart);
            Assert.True(probe.DoneOnNextFrame);
            Assert.Equal(1, loop.Report().CurrentLevel);
        }

        [Fact]
        public void ObjectsCreatedInDeferredOnGui_AreTrackedForNextBootCleanup()
        {
            Isolate();
            PlayerProbes.GuiSpawnProbe.Spawned = null;
            var spawner = Place<PlayerProbes.GuiSpawnProbe>("Spawner");

            // The render pass runs OnGUI after Step, so instances it allocates must be recorded by DrawOnGui.
            var loop = new PlayerLoop();
            loop.DeferImguiToRenderer();
            loop.Boot(new FakeSceneLoader(1, _ => Scene("level0", spawner)), 0);
            loop.Step();
            loop.DrawOnGui();

            GameObject spawned = PlayerProbes.GuiSpawnProbe.Spawned ?? throw new InvalidOperationException("OnGUI did not run");
            Assert.False(spawned.m_IsDestroyed);

            // The next Boot tears down what the previous run saw; the OnGUI-created object must go with it.
            new PlayerLoop().Boot(new FakeSceneLoader(1, _ => Scene("level0")), 0);
            Assert.True(spawned.m_IsDestroyed, "object created in OnGUI was not tracked by the run");
        }

        [SkippableTheory]
        [InlineData("angry-bots.unity3d")]
        [InlineData("lego-star-wars-yoda-chronicles.unity3d")]
        [InlineData("slender-eight-pages.unity3d")]
        [InlineData("tropical-skiing.unity3d")]
        public void RunHeadless_CompletesSixtyFramesOnRealBundle(string bundle)
        {
            string path = TestBundles.Require(bundle);

            var stdout = new StringWriter();
            var stderr = new StringWriter();
            int exit = CliApp.Run(new[] { "run-headless", path, "--frames", "60" }, stdout, stderr);

            Assert.True(exit == 0, "stderr: " + stderr);
            Assert.Contains("60/60 completed", stdout.ToString());
        }
    }
}
