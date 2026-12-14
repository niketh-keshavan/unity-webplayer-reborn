using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using Uwp.Runtime.Player;
using UE = UnityEngine;

namespace Uwp.Formats.Tests;

/// <summary>
/// Issue #42 smoke check: BOXGAME from launch through title, gameplay and restart, driven by scripted keys.
/// <para>
/// Flow, from the game's own IL (Assembly-CSharp):
/// <list type="bullet">
/// <item>Level 0 (splash) <c>SplashScript.FixedUpdate</c> fades in, waits, fades out, then calls
/// <c>Application.LoadLevel("scene_Main")</c>. This is the only LoadLevel call in the game, so it is the only
/// level transition the player reports (boot 0, then LoadLevel 1).</item>
/// <item>Title (level 1): <c>MasterScript.OnGUI</c> draws the "Play" button while <c>topMenu</c> is true.
/// <c>LevelManagerScript.FixedUpdate</c> reads the "Jump"/"Enter" buttons: while <c>masterScript.playing</c> is false
/// and <c>topMenu</c> is true, pressing them sets <c>topMenu</c> to false (leaves the title).</item>
/// <item>Start a level: with <c>topMenu</c> false, pressing "Jump"/"Enter" again selects the level and sets
/// <c>masterScript.playing</c> to true (<c>LevelManagerScript.FixedUpdate</c>, tail of the method).</item>
/// <item>Restart: "Escape" in <c>MasterScript.FixedUpdate</c> sets <c>playing</c> to false and
/// <c>PlayerScript.dying</c> to true, and leaves <c>topMenu</c> false. The restart therefore lands on level 1's
/// level select, not on the title screen. The level itself is not reloaded.</item>
/// </list>
/// The test drives those inputs through <see cref="ScriptedKeys"/>, one held set per frame.
/// </para>
/// </summary>
[Collection("PlayerLoop")]
public class BoxgameSmokeTests
{
    private const string Bundle = "www.kongregate.com__boxgame.unity3d";
    private const int MaxSplashFrames = 1200;
    private const int PressFrames = 6;
    private const int GameplayFrames = 300;
    private const int MaxEscapeFrames = 120;

    /// <summary>Input source the test edits between Steps; keys listed in <see cref="Held"/> are held for the frame.</summary>
    private sealed class ScriptedKeys : IInputSource
    {
        public readonly HashSet<KeyCode> Held = new();

        public bool IsKeyHeld(KeyCode key) => Held.Contains(key);
        public float MouseX { get; set; }
        public float MouseY { get; set; }
        public float MouseDeltaX => 0f;
        public float MouseDeltaY => 0f;
        public float ScrollDelta => 0f;
        public string InputString => string.Empty;
        public Touch[] Touches => Array.Empty<Touch>();
        public Vector3 Acceleration => default;
        public float JoystickAxis(int joystick, int axis) => 0f;
    }

    private sealed class Driver
    {
        private readonly PlayerLoop _loop;
        private readonly ScriptedKeys _keys;

        public Driver(PlayerLoop loop, ScriptedKeys keys)
        {
            _loop = loop;
            _keys = keys;
        }

        /// <summary>Frames this driver has stepped, summed over every Run call. Must equal the loop's FramesCompleted.</summary>
        public int Stepped { get; private set; }

        private void Run(int frames)
        {
            Stepped += _loop.Run(frames);
        }

        /// <summary>Holds <paramref name="key"/> for <paramref name="frames"/> frames, then releases it for the same count.</summary>
        public void Press(KeyCode key, int frames)
        {
            _keys.Held.Clear();
            _keys.Held.Add(key);
            Run(frames);
            _keys.Held.Clear();
            Run(frames);
        }

        /// <summary>
        /// Holds <paramref name="key"/>, stepping one frame at a time, until <paramref name="done"/> returns true
        /// or <paramref name="max"/> frames pass, then releases it. <paramref name="done"/> is checked after each
        /// frame, so callers read state on the frame that satisfied it.
        /// </summary>
        public bool HoldUntil(KeyCode key, Func<bool> done, int max)
        {
            _keys.Held.Clear();
            _keys.Held.Add(key);
            try
            {
                for (int i = 0; i < max; i++)
                {
                    int n = _loop.Run(1);
                    Stepped += n;
                    if (done()) return true;
                    if (n == 0) return false;
                }

                return done();
            }
            finally
            {
                _keys.Held.Clear();
            }
        }

        public void Idle(int frames)
        {
            _keys.Held.Clear();
            Run(frames);
        }

        /// <summary>Steps until <paramref name="done"/> returns true or <paramref name="max"/> frames pass.</summary>
        public bool StepUntil(Func<bool> done, int max)
        {
            _keys.Held.Clear();
            for (int i = 0; i < max; i++)
            {
                if (done()) return true;
                int n = _loop.Run(1);
                Stepped += n;
                if (n == 0) return false;
            }

            return done();
        }
    }

    /// <summary>The live instance of the named game behaviour, or null while none is active.</summary>
    private static UE.MonoBehaviour? Live(string typeName) =>
        UE.Object.FindObjectsOfType<UE.MonoBehaviour>()
            .FirstOrDefault(b => !b.m_IsDestroyed && b.GetType().Name == typeName);

    /// <summary>The live MasterScript instance, or null while none is active.</summary>
    private static UE.MonoBehaviour? Master() => Live("MasterScript");

    private static bool Flag(UE.MonoBehaviour? mb, string field)
    {
        if (mb is null) throw new InvalidOperationException($"no live behaviour to read '{field}' from");
        FieldInfo f = mb.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"{mb.GetType().Name} has no field '{field}'");
        return Convert.ToBoolean(f.GetValue(mb));
    }

    private static string State(PlayerLoop loop)
    {
        UE.MonoBehaviour? m = Master();
        string master = m is null ? "no MasterScript" : $"topMenu={Flag(m, "topMenu")} playing={Flag(m, "playing")}";
        return $"frame={loop.FrameCount} level={loop.CurrentLevel} {master}";
    }

    [SkippableFact]
    public void Boxgame_ClickPlayLeavesTitleOnRelease()
    {
        string path = TestBundles.Require(Bundle);
        var loop = new PlayerLoop(new PlayerOptions { ScreenWidth = 960, ScreenHeight = 600 });
        var keys = new ScriptedKeys();
        try
        {
            loop.Boot(TestBundles.NewLoader(path, new MonoBehaviourHydrator(), log: null), 0);
            Input.SetSource(keys);
            loop.Run(500);
            Assert.True(Flag(Master(), "topMenu"));
            loop.DeferImguiToRenderer();
            // Centre of Play in the 960x600 title screen, in window coordinates.
            keys.MouseX = 240;
            keys.MouseY = 555;
            keys.Held.Add(KeyCode.Mouse0);
            loop.Run(1);
            loop.DrawOnGui();
            keys.MouseY = 400;
            keys.Held.Clear();
            loop.Run(1);
            loop.DrawOnGui();
            Assert.True(Flag(Master(), "topMenu"), "Release outside Play activated it");

            keys.MouseY = 555;
            keys.Held.Add(KeyCode.Mouse0);
            loop.Run(1);
            loop.DrawOnGui();
            Assert.True(Input.GetMouseButtonDown(0));
            Assert.True(Flag(Master(), "topMenu"));
            keys.Held.Clear();
            loop.Run(1);
            loop.DrawOnGui();
            Assert.True(Input.GetMouseButtonUp(0));
            Assert.False(Flag(Master(), "topMenu"), "Play click did not leave the title");
            Assert.Equal(0, loop.Report().ExceptionTotal);
        }
        finally
        {
            Input.SetSource(null);
            Input.ClearState();
        }
    }

    [SkippableFact]
    public void Boxgame_TitleStartGameplayRestart_TransitionsAndNoExceptions()
    {
        string path = TestBundles.Require(Bundle);
        var loop = new PlayerLoop(new PlayerOptions());
        var keys = new ScriptedKeys();
        var driver = new Driver(loop, keys);
        try
        {
            // Boot at level 0 (the splash). Boot installs the headless input source; the test swaps in its own
            // before the first Step, as PlayerLoopTests does.
            loop.Boot(TestBundles.NewLoader(path, new MonoBehaviourHydrator(), log: null), 0);
            Input.SetSource(keys);

            // 1. Splash fades out and loads scene_Main by name (level 1).
            bool onTitle = driver.StepUntil(() => loop.CurrentLevel == 1, MaxSplashFrames);
            Assert.True(onTitle, $"splash never loaded scene_Main within {MaxSplashFrames} frames: {State(loop)}");

            // 2. Title: MasterScript is live and shows the Play button (topMenu).
            driver.Idle(2);
            Assert.True(Flag(Master(), "topMenu"), $"title screen not shown after the splash: {State(loop)}");
            Assert.False(Flag(Master(), "playing"), $"game already playing on the title screen: {State(loop)}");

            // 3. Enter on the title leaves the title menu (LevelManagerScript: Jump or Enter with topMenu set).
            driver.Press(KeyCode.Return, PressFrames);
            Assert.False(Flag(Master(), "topMenu"), $"Enter did not leave the title menu: {State(loop)}");
            Assert.False(Flag(Master(), "playing"), $"Enter on the title started play too early: {State(loop)}");

            // 4. Enter again selects the level: playing becomes true.
            driver.Press(KeyCode.Return, PressFrames);
            Assert.True(Flag(Master(), "playing"), $"Enter at level select did not start the level: {State(loop)}");

            // 5. Gameplay for a fixed number of frames. Nothing may throw, and the level must stay active.
            driver.Idle(GameplayFrames);
            Assert.True(Flag(Master(), "playing"), $"gameplay ended without input: {State(loop)}");
            Assert.Equal(1, loop.CurrentLevel);

            // 6. Restart. Escape is held one frame at a time until MasterScript reports playing=false, and the
            // state is read on that frame, before the held key can run the death path. That frame must set
            // PlayerScript.dying=true and must not reopen the title (topMenu stays false).
            bool ended = driver.HoldUntil(KeyCode.Escape, () => !Flag(Master(), "playing"), MaxEscapeFrames);
            Assert.True(ended, $"Escape did not end play within {MaxEscapeFrames} frames: {State(loop)}");
            UE.MonoBehaviour? player = Live("PlayerScript");
            Assert.True(player is not null, $"no live PlayerScript on the frame Escape ended play: {State(loop)}");
            Assert.True(Flag(player, "dying"), $"Escape did not set PlayerScript.dying: {State(loop)}");
            Assert.False(Flag(Master(), "topMenu"), $"Escape reopened the title menu instead of level select: {State(loop)}");
            Assert.Equal(1, loop.CurrentLevel);
            driver.Idle(PressFrames);
            Assert.False(Flag(Master(), "topMenu"), $"title menu reopened after the restart settled: {State(loop)}");

            // 7. Start again from level select; the restarted level plays. Enter is pressed on its own, after the
            // Escape leg has fully released, so the single held key cannot both leave a menu and start play.
            driver.Press(KeyCode.Return, PressFrames);
            Assert.True(Flag(Master(), "playing"), $"restart did not start play again: {State(loop)}");
            driver.Idle(GameplayFrames / 3);

            PlayerReport report = loop.Report();

            // Level transitions: the boot level, then exactly one LoadLevel into scene_Main. Restart does not reload.
            Assert.Equal(
                new[] { "boot:0", "LoadLevel:1" },
                report.LevelChanges.Select(c => $"{c.Reason}:{c.LevelIndex}").ToArray());
            Assert.Equal(1, report.CurrentLevel);
            Assert.Equal(0, report.ExceptionTotal);
            Assert.False(report.QuitRequested, "the game quit during the smoke run");
            Assert.True(
                report.FramesCompleted == driver.Stepped,
                $"frame count mismatch: loop completed {report.FramesCompleted}, driver stepped {driver.Stepped}");
        }
        finally
        {
            Input.SetSource(null);
            Input.ClearState();
        }
    }

    /// <summary>Frames each arrow key is held for in the movement check.</summary>
    private const int MoveFrames = 60;

    private static float Dot(UE.Vector3 a, UE.Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;

    /// <summary>
    /// Issue #167: with two InputManager entries named "Horizontal" (key axis plus joystick axis), the key must still
    /// drive <c>Input.GetAxis("Horizontal")</c>, and the Player must move. PlayerScript.FixedUpdate moves the player
    /// along <c>TransformDirection(moveDirection)</c> with <c>moveDirection.x = GetAxis("Horizontal") * speed</c>, so the
    /// displacement is checked along the player's own right vector.
    /// </summary>
    [SkippableFact]
    public void Boxgame_RightArrowMovesPlayerRightAndLeftArrowMovesItBack()
    {
        string path = TestBundles.Require(Bundle);
        var loop = new PlayerLoop(new PlayerOptions());
        var keys = new ScriptedKeys();
        var driver = new Driver(loop, keys);
        try
        {
            loop.Boot(TestBundles.NewLoader(path, new MonoBehaviourHydrator(), log: null), 0);
            Input.SetSource(keys);

            // Same flow as the smoke test: splash, title (Enter), level select (Enter), then play.
            bool onTitle = driver.StepUntil(() => loop.CurrentLevel == 1, MaxSplashFrames);
            Assert.True(onTitle, $"splash never loaded scene_Main within {MaxSplashFrames} frames: {State(loop)}");
            driver.Idle(2);
            driver.Press(KeyCode.Return, PressFrames);
            driver.Press(KeyCode.Return, PressFrames);
            Assert.True(Flag(Master(), "playing"), $"Enter at level select did not start the level: {State(loop)}");

            // Let the player settle onto the ground before measuring.
            driver.Idle(GameplayFrames / 3);

            UE.GameObject? player = UE.GameObject.Find("Player");
            Assert.True(player is not null, $"no GameObject named 'Player' in the level: {State(loop)}");
            UE.Vector3 start = player!.transform.position;
            UE.Vector3 right = player.transform.TransformDirection(UE.Vector3.right);

            // RightArrow: sample the axis every frame while the key is held.
            float peakAxis = 0f;
            driver.HoldUntil(KeyCode.RightArrow, () => { peakAxis = Math.Max(peakAxis, Input.GetAxis("Horizontal")); return false; }, MoveFrames);
            UE.Vector3 afterRight = player.transform.position;
            float movedRight = Dot(afterRight - start, right);
            Assert.True(peakAxis > 0f, $"GetAxis(\"Horizontal\") never went positive with RightArrow held (peak {peakAxis}): {State(loop)}");
            Assert.True(movedRight > 0.05f,
                $"Player did not move along its right vector with RightArrow: start={start} end={afterRight} along-right={movedRight}");

            // LeftArrow: the player moves back.
            float troughAxis = 0f;
            driver.HoldUntil(KeyCode.LeftArrow, () => { troughAxis = Math.Min(troughAxis, Input.GetAxis("Horizontal")); return false; }, MoveFrames);
            UE.Vector3 afterLeft = player.transform.position;
            float movedBack = Dot(afterLeft - afterRight, right);
            Assert.True(troughAxis < 0f, $"GetAxis(\"Horizontal\") never went negative with LeftArrow held (trough {troughAxis}): {State(loop)}");
            Assert.True(movedBack < -0.05f,
                $"Player did not move back with LeftArrow: afterRight={afterRight} afterLeft={afterLeft} along-right={movedBack}");

            PlayerReport report = loop.Report();
            Assert.Equal(0, report.ExceptionTotal);
        }
        finally
        {
            Input.SetSource(null);
            Input.ClearState();
        }
    }

    /// <summary>
    /// Issue #219: CamScript.FixedUpdate (default branch) places the camera on the player, aims it with
    /// <c>LookAt(target, player.up)</c>, then backs it off with <c>Translate(0, 0, -10)</c>. That Translate has no
    /// Space argument, so it is relative to the camera's own axes and the player stays on the camera's view axis:
    /// centred on screen once the camera's smoothing settles, and close to centre while running either way. With the
    /// offset applied in world space instead, the player sat high on screen and slid sideways as the camera yawed.
    /// </summary>
    [SkippableFact]
    public void Boxgame_CameraKeepsPlayerNearScreenCentreAcrossLeftRightReversal()
    {
        string path = TestBundles.Require(Bundle);
        var loop = new PlayerLoop(new PlayerOptions());
        var keys = new ScriptedKeys();
        var driver = new Driver(loop, keys);
        try
        {
            loop.Boot(TestBundles.NewLoader(path, new MonoBehaviourHydrator(), log: null), 0);
            Input.SetSource(keys);
            bool onTitle = driver.StepUntil(() => loop.CurrentLevel == 1, MaxSplashFrames);
            Assert.True(onTitle, $"splash never loaded scene_Main within {MaxSplashFrames} frames: {State(loop)}");
            driver.Idle(2);
            driver.Press(KeyCode.Return, PressFrames);
            driver.Press(KeyCode.Return, PressFrames);
            Assert.True(Flag(Master(), "playing"), $"Enter at level select did not start the level: {State(loop)}");
            driver.Idle(GameplayFrames / 3);

            UE.GameObject? player = UE.GameObject.Find("Player");
            Assert.True(player is not null, $"no GameObject named 'Player' in the level: {State(loop)}");
            UE.Camera? cam = UE.GameObject.Find("Main Camera")?.GetComponent<UE.Camera>();
            Assert.True(cam is not null, $"no Camera on 'Main Camera': {State(loop)}");

            UE.Vector3 Viewport() => cam!.WorldToViewportPoint(player!.transform.position);
            string Describe(UE.Vector3 vp) =>
                $"viewport={vp} player={player!.transform.position} camera={cam!.transform.position} " +
                $"cameraEuler={cam.transform.eulerAngles}: {State(loop)}";

            // At rest the camera has converged: the player is on the view axis.
            UE.Vector3 rest = Viewport();
            Assert.True(Math.Abs(rest.x - 0.5f) < 0.01f && Math.Abs(rest.y - 0.5f) < 0.01f,
                $"player not centred on screen at rest: {Describe(rest)}");
            Assert.True(Math.Abs(rest.z - 10f) < 0.1f, $"camera not 10 units in front of the player at rest: {Describe(rest)}");

            // Run right, reverse to run left, reverse again. The smoothing lags, but the player stays near centre.
            float worst = 0f;
            UE.Vector3 worstVp = rest;
            foreach (KeyCode key in new[] { KeyCode.RightArrow, KeyCode.LeftArrow, KeyCode.RightArrow })
            {
                driver.HoldUntil(key, () =>
                {
                    UE.Vector3 vp = Viewport();
                    float off = Math.Max(Math.Abs(vp.x - 0.5f), Math.Abs(vp.y - 0.5f));
                    if (off > worst) { worst = off; worstVp = vp; }
                    return false;
                }, MoveFrames);
            }

            Assert.True(worst < 0.1f, $"player drifted off screen centre while running (max offset {worst}): {Describe(worstVp)}");
            Assert.Equal(0, loop.Report().ExceptionTotal);
        }
        finally
        {
            Input.SetSource(null);
            Input.ClearState();
        }
    }

    /// <summary>
    /// Issue #191: the player's SkinnedMeshRenderer hydrates its bones, bind poses and bone weights, and the draw mesh
    /// is deformed by the current bone transforms. Idle and running frames must therefore produce different vertices,
    /// and both must differ from the rest pose stored in the shared mesh.
    /// </summary>
    [SkippableFact]
    public void Boxgame_PlayerSkinIsHydratedAndPosesDifferBetweenIdleAndRunning()
    {
        string path = TestBundles.Require(Bundle);
        foreach (UE.Object o in UnityEngine.Internal.ObjectRegistry.Snapshot())
        {
            if (!o.m_IsDestroyed) UnityEngine.Internal.ObjectLifetime.DestroyNow(o);
        }

        var loop = new PlayerLoop(new PlayerOptions());
        var keys = new ScriptedKeys();
        var driver = new Driver(loop, keys);
        try
        {
            loop.Boot(TestBundles.NewLoader(path, new MonoBehaviourHydrator(), log: null), 0);
            Input.SetSource(keys);
            bool onTitle = driver.StepUntil(() => loop.CurrentLevel == 1, MaxSplashFrames);
            Assert.True(onTitle, $"splash never loaded scene_Main within {MaxSplashFrames} frames: {State(loop)}");
            driver.Idle(2);
            driver.Press(KeyCode.Return, PressFrames);
            driver.Press(KeyCode.Return, PressFrames);
            Assert.True(Flag(Master(), "playing"), $"Enter at level select did not start the level: {State(loop)}");
            driver.Idle(GameplayFrames / 3);

            UE.SkinnedMeshRenderer? player = UnityEngine.Internal.ObjectRegistry
                .OfType<UE.SkinnedMeshRenderer>()
                .FirstOrDefault(r => !r.m_IsDestroyed && r.enabled && r.gameObject.activeInHierarchy
                                     && r.sharedMesh != null && r.sharedMesh.vertexCount == 487);
            Assert.True(player is not null, $"no active 487-vertex SkinnedMeshRenderer on the player: {State(loop)}");
            UE.Mesh mesh = player!.sharedMesh;

            Assert.True(player.bones.Length > 0, "player SkinnedMeshRenderer hydrated no bones");
            Assert.All(player.bones, b => Assert.NotNull(b));
            Assert.Equal(mesh.vertexCount, mesh.boneWeights.Length);
            Assert.Equal(player.bones.Length, mesh.bindposes.Length);
            Assert.NotEmpty(mesh.bindposes);

            var scratch = new UE.SkinnedMeshRenderer.SkinScratch();
            UE.Mesh idle = player.DeformForDraw(scratch)!;
            Assert.True(idle is not null, "the player mesh did not skin");
            Assert.NotSame(mesh, idle);
            Assert.True(MaxDelta(idle.vertices, mesh.vertices) > 1e-3f,
                "skinning left every vertex at its rest position: bones did not pose the mesh");

            var idleVertices = (UE.Vector3[])idle.vertices.Clone();
            float poseDelta = 0f;
            driver.HoldUntil(KeyCode.RightArrow, () =>
            {
                UE.Mesh run = player.DeformForDraw(scratch)!;
                poseDelta = Math.Max(poseDelta, MaxDelta(run.vertices, idleVertices));
                return false;
            }, MoveFrames);
            Assert.True(poseDelta > 1e-3f,
                $"skinned vertices did not change between idle and running poses (max delta {poseDelta}): {State(loop)}");

            Assert.Equal(0, loop.Report().ExceptionTotal);
        }
        finally
        {
            Input.SetSource(null);
            Input.ClearState();
        }
    }

    private static float MaxDelta(UE.Vector3[] a, UE.Vector3[] b)
    {
        Assert.Equal(a.Length, b.Length);
        float max = 0f;
        for (int i = 0; i < a.Length; i++)
        {
            max = Math.Max(max, Math.Abs(a[i].x - b[i].x));
            max = Math.Max(max, Math.Abs(a[i].y - b[i].y));
            max = Math.Max(max, Math.Abs(a[i].z - b[i].z));
        }

        return max;
    }

    /// <summary>Frames the jump key is held for, and frames allowed for the player to land again.</summary>
    private const int JumpHoldFrames = 10;
    private const int LandFrames = 90;

    private static int IntField(UE.MonoBehaviour? mb, string field)
    {
        if (mb is null) throw new InvalidOperationException($"no live behaviour to read '{field}' from");
        FieldInfo f = mb.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"{mb.GetType().Name} has no field '{field}'");
        return Convert.ToInt32(f.GetValue(mb));
    }

    /// <summary>
    /// Issue #171: BOXGAME's Jump binds up and W as the negative and alt negative buttons, so holding either must make
    /// <c>Input.GetButton("Jump")</c> true and raise the player. The player's <c>grounded</c> flag is cleared by
    /// the game's side checks in the same step (game logic), so the grounded proxy is: y is stable at rest and
    /// <c>PlayerScript.fallTicker</c> is 0 (it only counts up while falling).
    /// </summary>
    [SkippableFact]
    public void Boxgame_UpArrowAndWJumpRaisesPlayerAndLandsBack()
    {
        string path = TestBundles.Require(Bundle);
        var loop = new PlayerLoop(new PlayerOptions());
        var keys = new ScriptedKeys();
        var driver = new Driver(loop, keys);
        try
        {
            loop.Boot(TestBundles.NewLoader(path, new MonoBehaviourHydrator(), log: null), 0);
            Input.SetSource(keys);

            bool onTitle = driver.StepUntil(() => loop.CurrentLevel == 1, MaxSplashFrames);
            Assert.True(onTitle, $"splash never loaded scene_Main within {MaxSplashFrames} frames: {State(loop)}");
            driver.Idle(2);
            driver.Press(KeyCode.Return, PressFrames);
            driver.Press(KeyCode.Return, PressFrames);
            Assert.True(Flag(Master(), "playing"), $"Enter at level select did not start the level: {State(loop)}");

            // Settle onto the floor, then check the grounded proxy at rest.
            driver.Idle(GameplayFrames / 3);
            UE.GameObject? player = UE.GameObject.Find("Player");
            Assert.True(player is not null, $"no GameObject named 'Player' in the level: {State(loop)}");
            UE.MonoBehaviour? ps = Live("PlayerScript");
            Assert.True(ps is not null, $"no live PlayerScript: {State(loop)}");

            driver.Idle(30);
            float restY = player!.transform.position.y;
            driver.Idle(10);
            Assert.True(Math.Abs(player.transform.position.y - restY) < 0.01f,
                $"player not at rest before the jump: y={player.transform.position.y} rest={restY}: {State(loop)}");
            Assert.Equal(0, IntField(ps, "fallTicker"));

            foreach (KeyCode key in new[] { KeyCode.UpArrow, KeyCode.W })
            {
                bool sawJump = false;
                float peakY = restY;
                driver.HoldUntil(key, () =>
                {
                    sawJump |= Input.GetButton("Jump");
                    peakY = Math.Max(peakY, player.transform.position.y);
                    return false;
                }, JumpHoldFrames);
                Assert.True(sawJump, $"GetButton(\"Jump\") was never true with {key} held: {State(loop)}");
                Assert.True(peakY > restY + 0.5f,
                    $"player did not rise with {key} held: rest={restY} peak={peakY}: {State(loop)}");

                driver.Idle(LandFrames);
                float landedY = player.transform.position.y;
                Assert.True(Math.Abs(landedY - restY) < 0.05f,
                    $"player did not return to rest after {key}: rest={restY} landed={landedY}: {State(loop)}");
                Assert.Equal(0, IntField(ps, "fallTicker"));
            }

            Assert.Equal(0, loop.Report().ExceptionTotal);
        }
        finally
        {
            Input.SetSource(null);
            Input.ClearState();
        }
    }
}
