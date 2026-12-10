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

    public class GuiExitProbe : MonoBehaviour
    {
        private void OnGUI() => GUIUtility.ExitGUI();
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

    /// <summary>Logs every OnMouse* callback and Update, so tests can check picking runs before Update.</summary>
    public class MouseProbe : MonoBehaviour
    {
        private void OnMouseEnter() => Log.Events.Add("Enter");
        private void OnMouseOver() => Log.Events.Add("Over");
        private void OnMouseExit() => Log.Events.Add("Exit");
        private void OnMouseDown() => Log.Events.Add("Down");
        private void OnMouseDrag() => Log.Events.Add("Drag");
        private void OnMouseUp() => Log.Events.Add("Up");
        private void OnMouseUpAsButton() => Log.Events.Add("UpAsButton");
        private void Update() => Log.Events.Add("Update");
    }

    public sealed class LoadProbe : MonoBehaviour
    {
        public Action? OnAwake;
        public Action? OnStart;
        public Action? OnUpdate;
        private void Awake() => OnAwake?.Invoke();
        private void Start() => OnStart?.Invoke();
        private void Update() => OnUpdate?.Invoke();
    }

    public static class StaticLoadProbe
    {
        static StaticLoadProbe() => Application.LoadLevel(1);
        public static void Initialize() { }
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

        /// <summary>Synthetic pointer. The test edits it between Steps; PlayerLoop reads it through Input.BeginFrame.</summary>
        private sealed class ScriptedPointer : IInputSource
        {
            public float X;
            public float Y;
            public bool Down;

            public bool IsKeyHeld(KeyCode key) => key == KeyCode.Mouse0 && Down;
            public float MouseX => X;
            public float MouseY => Y;
            public float MouseDeltaX => 0f;
            public float MouseDeltaY => 0f;
            public float ScrollDelta => 0f;
            public string InputString => string.Empty;
            public Touch[] Touches => Array.Empty<Touch>();
            public Vector3 Acceleration => default;
            public float JoystickAxis(int joystick, int axis) => 0f;
        }

        /// <summary>A 4x4x4 box collider with a MouseProbe, placed inactive and then activated like <see cref="Place{T}"/>.</summary>
        private static PlayerProbes.MouseProbe PlaceMouseTarget(Vector3 position)
        {
            var go = new GameObject("MouseTarget");
            go.m_ActiveSelf = false;
            go.transform.position = position;
            go.AddComponent<BoxCollider>().size = new Vector3(4f, 4f, 4f);
            PlayerProbes.MouseProbe probe = go.AddComponent<PlayerProbes.MouseProbe>();
            go.m_ActiveSelf = true;
            return probe;
        }

        private static Camera PlaceCamera(Vector3 position)
        {
            var go = new GameObject("MainCamera");
            go.m_ActiveSelf = false;
            go.transform.position = position;
            Camera cam = go.AddComponent<Camera>();
            cam.pixelRect = new Rect(0f, 0f, 960f, 600f); // matches the default PlayerOptions screen size
            go.m_ActiveSelf = true;
            return cam;
        }

        [Theory]
        [InlineData("Awake", 1)]
        [InlineData("Start", 2)]
        [InlineData("Update", 3)]
        public void BootLoad_LastRequestWinsAtEndOfFirstFrame(string phase, int target)
        {
            Isolate();
            var observations = new List<(int Index, string Name, bool Loading)>();
            var loop = new PlayerLoop();
            loop.Boot(new FakeSceneLoader(4, index =>
            {
                if (index != 0) return Scene($"level{index - 1}");
                var probe = Place<PlayerProbes.LoadProbe>("Boot requests");
                probe.OnAwake = () => Application.LoadLevel(1);
                probe.OnStart = () =>
                {
                    if (phase is "Start" or "Update") Application.LoadLevel(2);
                };
                probe.OnUpdate = () =>
                {
                    if (phase == "Update") Application.LoadLevelAdditive("level2");
                    observations.Add((Application.loadedLevel, Application.loadedLevelName, Application.isLoadingLevel));
                };
                return Scene("mainData", probe);
            }));

            Assert.Equal(0, Application.loadedLevel);
            Assert.Equal("mainData", Application.loadedLevelName);
            Assert.True(Application.isLoadingLevel);
            loop.Step();

            Assert.Equal((0, "mainData", true), Assert.Single(observations));
            Assert.Equal(target, Application.loadedLevel);
            Assert.Equal($"level{target - 1}", Application.loadedLevelName);
            Assert.False(Application.isLoadingLevel);
            var report = loop.Report();
            Assert.Equal(target, report.CurrentLevel);
            Assert.Equal(Application.loadedLevelName, report.CurrentLevelName);
            Assert.Equal(new LevelChange(1, target, $"level{target - 1}", phase == "Update",
                phase == "Update" ? "LoadLevelAdditive" : "LoadLevel"), report.LevelChanges[1]);
        }

        [Fact]
        public void BootLoad_StaticConstructorAndAwakeOfNextSceneCanQueueLoads()
        {
            Isolate();
            var loop = new PlayerLoop();
            var observations = new List<(int Index, string Name, bool Loading)>();
            loop.Boot(new FakeSceneLoader(3, index =>
            {
                if (index == 0)
                {
                    PlayerProbes.StaticLoadProbe.Initialize();
                    return Scene("mainData");
                }
                if (index == 2) return Scene("level1");

                var probe = Place<PlayerProbes.LoadProbe>("Redirect");
                probe.OnAwake = () =>
                {
                    observations.Add((Application.loadedLevel, Application.loadedLevelName, Application.isLoadingLevel));
                    Application.LoadLevel("level1");
                };
                return Scene("level0", probe);
            }));

            loop.Step();
            Assert.Equal((1, "level0", true), Assert.Single(observations));
            Assert.Equal(1, Application.loadedLevel);
            Assert.True(Application.isLoadingLevel);

            loop.Step();
            Assert.Equal(2, Application.loadedLevel);
            Assert.Equal("level1", Application.loadedLevelName);
            Assert.False(Application.isLoadingLevel);
            Assert.Equal(new[] { 0, 1, 2 }, loop.Report().LevelChanges.Select(change => change.Frame));
        }

        [Fact]
        public void Boot_RejectsOutOfRangeLevel()
        {
            Isolate();
            var loop = new PlayerLoop();
            var loader = new FakeSceneLoader(1, _ => Scene("level0"));
            Assert.Throws<PlayerBootException>(() => loop.Boot(loader, 5));
        }

        [Fact]
        public void OnGUI_ExitGUI_IsControlFlowAndIsNotRecordedAsAnException()
        {
            Isolate();
            PlayerProbes.GuiExitProbe probe = Place<PlayerProbes.GuiExitProbe>("ExitGui");
            var loop = new PlayerLoop();
            loop.Boot(new FakeSceneLoader(1, _ => Scene("level0", probe)), 0);

            loop.Step();

            PlayerReport report = loop.Report();
            Assert.Equal(0, report.ExceptionTotal);
            Assert.Empty(report.Exceptions);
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

        [Fact]
        public void LoadLevel_Name_resolves_bundle_file_names_mainData_and_levelN()
        {
            // Legacy web bundles carry no build scene names; the accepted names are the bundle's own
            // ('mainData' is level 0, file levelN holds level N+1).
            Isolate();
            var loaded = new System.Collections.Generic.List<int>();
            var loop = new PlayerLoop();
            loop.Boot(new FakeSceneLoader(4, index => { loaded.Add(index); return Scene("level" + index); }), 0);
            Assert.Equal(new[] { 0 }, loaded); // boot loads level 0

            Application.LoadLevel("level0");
            loop.Step();
            Assert.Equal(new[] { 0, 1 }, loaded); // the scene stored in the file level0

            Application.LoadLevel("mainData");
            loop.Step();
            Assert.Equal(new[] { 0, 1, 0 }, loaded);

            Application.LoadLevel("no-such-scene");
            loop.Step();
            Assert.Equal(new[] { 0, 1, 0 }, loaded); // unknown name: request refused, level unchanged
            Assert.Equal(0, loop.Report().CurrentLevel);
        }

        [Fact]
        public void MousePicking_InStep_OnMouseCallbacksRunBeforeUpdateEachFrame()
        {
            Isolate();
            Log.Events.Clear();
            MousePicking.Reset();

            Camera cam = PlaceCamera(new Vector3(0f, 0f, -10f));
            PlayerProbes.MouseProbe target = PlaceMouseTarget(Vector3.zero);

            var loop = new PlayerLoop();
            loop.Boot(new FakeSceneLoader(1, _ => Scene("level0", target)), 0);
            Assert.Equal(cam, Camera.main);

            // Boot installs the headless source (no pointer); swap in the synthetic pointer for the run.
            var pointer = new ScriptedPointer { X = 480f, Y = 300f }; // screen centre, top-left origin
            try
            {
                Input.SetSource(pointer);
                Log.Events.Clear();

                loop.Step(); // pointer over the target, button up
                pointer.Down = true;
                loop.Step(); // press
                loop.Step(); // held
                pointer.Down = false;
                loop.Step(); // release over the target
                pointer.X = 0f;
                pointer.Y = 0f;
                loop.Step(); // pointer moved to the corner, off the target

                // Each frame: picking callbacks first, then that frame's Update (Start ran in frame 1 before picking).
                Assert.Equal(
                    new[]
                    {
                        "Enter", "Over", "Update",
                        "Over", "Down", "Update",
                        "Over", "Drag", "Update",
                        "Over", "Up", "UpAsButton", "Update",
                        "Exit", "Update",
                    },
                    Log.Events);
                Assert.Equal(0, loop.Report().ExceptionTotal);
            }
            finally
            {
                Input.SetSource(null);
                Input.ClearState();
                MousePicking.Reset();
            }
        }

        [Fact]
        public void MousePicking_InStep_NoCameraMain_PicksNothingAndLoopStillRuns()
        {
            Isolate();
            Log.Events.Clear();
            MousePicking.Reset();

            PlayerProbes.MouseProbe target = PlaceMouseTarget(Vector3.zero);
            var loop = new PlayerLoop();
            loop.Boot(new FakeSceneLoader(1, _ => Scene("level0", target)), 0);
            Assert.Null(Camera.main);

            try
            {
                Input.SetSource(new ScriptedPointer { X = 480f, Y = 300f, Down = true });
                loop.Run(3);
                Assert.Equal(new[] { "Update", "Update", "Update" }, Log.Events);
                Assert.Equal(0, loop.Report().ExceptionTotal);
            }
            finally
            {
                Input.SetSource(null);
                Input.ClearState();
                MousePicking.Reset();
            }
        }

        [Fact]
        public void MousePicking_InStep_CameraDisappearsMidPress_FiresExitAndClearsPressState()
        {
            Isolate();
            Log.Events.Clear();
            MousePicking.Reset();

            Camera cam = PlaceCamera(new Vector3(0f, 0f, -10f));
            PlayerProbes.MouseProbe target = PlaceMouseTarget(Vector3.zero);

            var loop = new PlayerLoop();
            loop.Boot(new FakeSceneLoader(1, _ => Scene("level0", target)), 0);

            var pointer = new ScriptedPointer { X = 480f, Y = 300f, Down = true };
            try
            {
                Input.SetSource(pointer);
                Log.Events.Clear();

                loop.Step(); // hover + press over target

                cam.enabled = false;
                Assert.Null(Camera.main);
                loop.Step(); // camera gone while button held: OnMouseExit fires, drag continues on pressed collider

                pointer.Down = false;
                loop.Step(); // button released while camera still gone: OnMouseUp fires and press state clears

                cam.enabled = true;
                pointer.Down = true;
                loop.Step(); // camera returns + fresh press: fires Enter/Over/Down rather than stale Drag or delayed Up

                Assert.Equal(
                    new[]
                    {
                        "Enter", "Over", "Down", "Update",
                        "Exit", "Drag", "Update",
                        "Up", "Update",
                        "Enter", "Over", "Down", "Update",
                    },
                    Log.Events);
                Assert.Equal(0, loop.Report().ExceptionTotal);
            }
            finally
            {
                Input.SetSource(null);
                Input.ClearState();
                MousePicking.Reset();
            }
        }

        [Fact]
        public void MousePicking_InStep_InactiveMainCameraDoesNotHijackActiveCamera()
        {
            Isolate();
            Log.Events.Clear();
            MousePicking.Reset();

            var inactiveGo = new GameObject("InactiveMainCamera") { tag = "MainCamera" };
            Camera inactiveCam = inactiveGo.AddComponent<Camera>();
            inactiveGo.SetActive(false);

            Camera activeCam = PlaceCamera(new Vector3(0f, 0f, -10f));
            PlayerProbes.MouseProbe target = PlaceMouseTarget(Vector3.zero);

            Assert.True(inactiveCam.enabled);
            Assert.False(inactiveCam.isActiveAndEnabled);
            Assert.Equal(activeCam, Camera.main);
            Assert.Equal(new[] { activeCam }, Camera.allCameras);

            var loop = new PlayerLoop();
            loop.Boot(new FakeSceneLoader(1, _ => Scene("level0", target)), 0);

            try
            {
                Input.SetSource(new ScriptedPointer { X = 480f, Y = 300f });
                Log.Events.Clear();

                loop.Step();
                Assert.Equal(new[] { "Enter", "Over", "Update" }, Log.Events);
                Assert.Equal(0, loop.Report().ExceptionTotal);
            }
            finally
            {
                Input.SetSource(null);
                Input.ClearState();
                MousePicking.Reset();
            }
        }

        [Fact]
        public void MousePicking_Boot_ClearsStalePickingStateWithoutManualReset()
        {
            Isolate();
            Log.Events.Clear();

            var loop = new PlayerLoop();
            var pointer = new ScriptedPointer { X = 480f, Y = 300f, Down = true };
            try
            {
                // Run 1: leave hover, press, and _wasMouseDown active in MousePicking.
                loop.Boot(new FakeSceneLoader(1, _ =>
                {
                    PlaceCamera(new Vector3(0f, 0f, -10f));
                    return Scene("level0", PlaceMouseTarget(Vector3.zero));
                }), 0);
                Input.SetSource(pointer);
                loop.Step();

                // Run 2: Boot (via ResetShim) must clear MousePicking without a manual MousePicking.Reset().
                loop.Boot(new FakeSceneLoader(1, _ =>
                {
                    PlaceCamera(new Vector3(0f, 0f, -10f));
                    return Scene("level0", PlaceMouseTarget(Vector3.zero));
                }), 0);
                Input.SetSource(pointer);
                Log.Events.Clear();

                loop.Step();
                // If _wasMouseDown had stayed true from Run 1, OnMouseDown would not fire on this fresh press.
                Assert.Equal(new[] { "Enter", "Over", "Down", "Update" }, Log.Events);
                Assert.Equal(0, loop.Report().ExceptionTotal);
            }
            finally
            {
                Input.SetSource(null);
                Input.ClearState();
                MousePicking.Reset();
            }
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

        // Issue #38: BOXGAME is the M4 first-playable target. It boots its splash scene, runs Update and OnGUI
        // every frame, and raises no exceptions. zero is the bound because the count is zero today; a regression
        // that starts throwing in the splash loop must fail here rather than pass on a "completed N frames" check.
        [SkippableFact]
        public void RunHeadless_M4Target_BoxgameBootsSplashWithoutExceptions()
        {
            string path = TestBundles.Require("www.kongregate.com__boxgame.unity3d");

            var stdout = new StringWriter();
            var stderr = new StringWriter();
            int exit = CliApp.Run(new[] { "run-headless", path, "--frames", "120" }, stdout, stderr);

            Assert.True(exit == 0, "stderr: " + stderr);
            string text = stdout.ToString();
            Assert.Contains("120/120 completed", text);
            Assert.Contains("'mainData'", text);
            Assert.Contains("OnGUI", text);

            string exceptions = text.Split('\n')
                .Single(line => line.StartsWith("Exceptions:", StringComparison.Ordinal));
            Assert.Equal("0", exceptions.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]);
        }

        // Issue #30: lego's GUI screens threw NullReferenceException from GUIEd_Screen.Update every frame
        // (GUIObjectImageData.CreateImageGameObject: `mesh = new Mesh()` then
        // `sharedMesh.RecalculateBounds()` read back null). The bound is zero so a regression that starts
        // throwing in the splash loop fails here rather than passing on a completed-frames check.
        [SkippableFact]
        public void RunHeadless_LegoScreensUpdateWithoutExceptions()
        {
            string path = TestBundles.Require("lego-star-wars-yoda-chronicles.unity3d");

            var stdout = new StringWriter();
            var stderr = new StringWriter();
            int exit = CliApp.Run(new[] { "run-headless", path, "--frames", "300" }, stdout, stderr);

            Assert.True(exit == 0, "stderr: " + stderr);
            string text = stdout.ToString();
            Assert.Contains("300/300 completed", text);

            string exceptions = text.Split('\n')
                .Single(line => line.StartsWith("Exceptions:", StringComparison.Ordinal));
            Assert.Equal("0", exceptions.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]);
        }
    }
}
