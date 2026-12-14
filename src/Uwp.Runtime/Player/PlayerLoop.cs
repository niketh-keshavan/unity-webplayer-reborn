#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Threading;
using UnityEngine;
using UnityEngine.Internal;
using Uwp.Runtime.Hosting;
using Uwp.Runtime.Player.Headless;

namespace Uwp.Runtime.Player;

/// <summary>Thrown by <see cref="PlayerLoop.Boot"/> when the level cannot be loaded.</summary>
public sealed class PlayerBootException : Exception
{
    public PlayerBootException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>Headless player configuration. All values have deterministic defaults.</summary>
public sealed record PlayerOptions
{
    public int ScreenWidth { get; init; } = 960;
    public int ScreenHeight { get; init; } = 600;

    /// <summary>Simulated seconds per <see cref="PlayerLoop.Step"/>. Fixed so runs are reproducible.</summary>
    public float FrameDeltaSeconds { get; init; } = 1f / 60f;

    public int RandomSeed { get; init; } = 12345;
    public string GameId { get; init; } = "headless";

    /// <summary>PlayerPrefs / persistentDataPath directory. Null = a fresh temp directory per boot.</summary>
    public string? StorageDirectory { get; init; }

    public string AbsoluteUrl { get; init; } = "file:///headless/index.html";

    /// <summary>Keys reported as held for every frame.</summary>
    public IReadOnlyList<KeyCode> HeldKeys { get; init; } = Array.Empty<KeyCode>();

    /// <summary>Keys held only on their scripted steps (see <see cref="ScriptedKeyPress"/>), counted from Boot.</summary>
    public IReadOnlyList<ScriptedKeyPress> KeyPresses { get; init; } = Array.Empty<ScriptedKeyPress>();

    /// <summary>Upper bound on stored log records (the total count is always kept).</summary>
    public int MaxLogRecords { get; init; } = 2000;

    /// <summary>Upper bound on FixedUpdate steps per frame; excess accumulated time is dropped.</summary>
    public int MaxFixedStepsPerFrame { get; init; } = 8;

    /// <summary>Optional live echo of every log line (used by --verbose).</summary>
    public Action<string>? Echo { get; init; }

    /// <summary>
    /// When true (default), <see cref="PlayerLoop.Step"/> runs the OnGUI pass. A window host that drives
    /// IMGUI from its render pass calls <see cref="PlayerLoop.DeferImguiToRenderer"/>, which clears this so
    /// OnGUI runs once per frame, inside the render pass, through <see cref="PlayerLoop.DrawOnGui"/>.
    /// </summary>
    public bool RunImguiInStep { get; init; } = true;
}

public sealed record LogRecord(int Frame, string Type, string Message, string? BehaviourType);

/// <summary>One de-duplicated user exception. Key: type + message + game frame + behaviour type.</summary>
/// <param name="GameFrame">Top stack frame outside the engine/runtime, or "(engine) ..." if none exists.</param>
/// <param name="Origin">Loop phase during which it was first raised (Update, Start, OnGUI, loop:&lt;phase&gt; ...).</param>
public sealed record ExceptionRecord(
    string ExceptionType,
    string Message,
    string? GameFrame,
    string? BehaviourType,
    string Origin,
    int FirstFrame,
    int LastFrame,
    int Count);

public sealed record LevelChange(int Frame, int LevelIndex, string LevelName, bool Additive, string Reason);

public sealed record PlayerReport(
    int FramesCompleted,
    long FixedSteps,
    float TimeSeconds,
    bool QuitRequested,
    int CurrentLevel,
    string CurrentLevelName,
    int SceneRootObjects,
    int SceneBehaviours,
    IReadOnlyList<LevelChange> LevelChanges,
    int LiveObjects,
    int LiveBehaviours,
    IReadOnlyDictionary<string, long> LifecycleCalls,
    int LogTotal,
    IReadOnlyDictionary<string, int> LogCounts,
    IReadOnlyList<LogRecord> Logs,
    int ExceptionTotal,
    IReadOnlyList<ExceptionRecord> Exceptions,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> HostEvents,
    double PhysicsMilliseconds,
    long PhysicsCallbacks)
{
    /// <summary>
    /// Scripts the loader could not bind, one entry per script and cause, with the number of MonoBehaviours skipped.
    /// Empty when every script resolved or the loader does not report script diagnostics.
    /// </summary>
    public IReadOnlyList<UnresolvedScript> UnresolvedScripts { get; init; } = Array.Empty<UnresolvedScript>();
}

/// <summary>
/// Deterministic headless frame loop over the UnityEngine shim.
/// <para>
/// The shim keeps static state, so only one <see cref="PlayerLoop"/> may run per process at a time;
/// <see cref="Boot"/> resets that state.
/// </para>
/// <para>
/// Frame order (each <see cref="Step"/>): Time.BeginFrame, Input.BeginFrame, MonoBehaviour Start for newly
/// enabled behaviours, then for each accumulated fixed step: Time.BeginFixedStep, FixedUpdate, physics;
/// then OnMouse* picking (MousePicking, using the input captured above), Update, coroutines, LateUpdate,
/// end-of-frame and Destroy queue (Scheduler.Tick); then animation,
/// audio and navigation ticks; then OnGUI (IMGUI pass); finally any level load requested this frame.
/// </para>
/// </summary>
public sealed class PlayerLoop
{
    /// <summary>Instance ids of every object seen alive by a run since the last reset (see ResetShim).</summary>
    private static readonly HashSet<int> s_RunInstanceIds = new();

    private readonly PlayerOptions _options;
    private DiagnosticsRecorder _diag;
    private readonly List<LevelChange> _levelChanges = new();
    private readonly Dictionary<string, long> _calls = new(StringComparer.Ordinal);
    private readonly List<string> _warnings = new();
    private readonly List<string> _hostEvents = new();
    private readonly List<(LevelLoadRequest Request, AsyncOperation? Op)> _pending = new();
    private ISceneLoader? _loader;
    private LoadedScene? _lastScene;
    private double _accumulator;
    private long _fixedSteps;
    private double _physicsMilliseconds;
    private int _frame;
    private int _lastGuiMouseFrame;
    private int _currentLevel = -1;
    private string _currentLevelName = string.Empty;
    private bool _booted;
    private bool _loadingLevel;
    private int _hostQuitRequested;

    public PlayerLoop(PlayerOptions? options = null)
    {
        _options = options ?? new PlayerOptions();
        RunImguiInStep = _options.RunImguiInStep;
        _diag = new DiagnosticsRecorder(_options.MaxLogRecords, _options.Echo);
    }

    /// <summary>Frames completed since the last <see cref="Boot"/>.</summary>
    public int FrameCount => _frame;

    public bool IsBooted => _booted;

    /// <summary>True once game code has called Application.Quit.</summary>
    public bool QuitRequested => Application.quitRequested;

    /// <summary>Requests a main-thread quit; repeated requests coalesce until the host loop polls.</summary>
    public void RequestQuitFromHost() => Interlocked.Exchange(ref _hostQuitRequested, 1);

    /// <summary>Processes a host quit request on the player-loop thread.</summary>
    public void PollHostQuitRequest()
    {
        if (Interlocked.Exchange(ref _hostQuitRequested, 0) != 0 && !Application.quitRequested)
            Application.Quit();
    }

    internal int CurrentLevel => _currentLevel;
    internal string CurrentLevelName => _currentLevelName;
    internal int LevelCount => _loader?.LevelCount ?? 0;
    internal bool IsLoadingLevel => _loadingLevel || _pending.Count > 0;

    /// <summary>
    /// Resets the shim, installs headless hosts and loads <paramref name="level"/>. Behaviours are woken
    /// (Awake, then OnEnable for every active behaviour, in file order) and OnLevelWasLoaded is sent.
    /// Start runs on the first <see cref="Step"/>.
    /// </summary>
    /// <exception cref="PlayerBootException">The level index is invalid or the loader failed.</exception>
    public void Boot(ISceneLoader loader, int level = 0)
    {
        ArgumentNullException.ThrowIfNull(loader);

        ResetShim();
        _diag = new DiagnosticsRecorder(_options.MaxLogRecords, _options.Echo);
        _levelChanges.Clear();
        _calls.Clear();
        _warnings.Clear();
        _hostEvents.Clear();
        _pending.Clear();
        _accumulator = 0;
        _fixedSteps = 0;
        _frame = 0;
        _lastGuiMouseFrame = 0;
        _currentLevel = -1;
        _currentLevelName = string.Empty;
        _lastScene = null;
        _booted = false;
        _loader = loader;
        QuarantineOtherGames();
        InstallHeadlessHosts();

        int count = loader.LevelCount;
        if (level < 0 || level >= count)
        {
            if (count == 0)
            {
                string detail = loader is ISceneLoaderLevelInfo info ? ": " + info.LevelLayout : ".";
                throw new PlayerBootException($"bundle has no levels{detail}");
            }

            throw new PlayerBootException($"level {level} is out of range (LevelCount={count})");
        }

        _loadingLevel = true;
        try
        {
            LoadedScene scene = loader.LoadLevel(level)
                ?? throw new PlayerBootException($"loader returned no scene for level {level}");
            ActivateScene(scene, level, additive: false, reason: "boot");
            _booted = true;
        }
        catch (PlayerBootException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new PlayerBootException($"loading level {level} failed: {ex.GetType().Name}: {ex.Message}", ex);
        }
        finally
        {
            _loadingLevel = false;
            if (!_booted)
            {
                foreach (var (_, op) in _pending) op?.Complete();
                _pending.Clear();
            }
        }

        RecordRunInstances();
    }

    /// <summary>Runs one frame. No-op once the game has quit.</summary>
    public void Step()
    {
        if (!_booted || _loader is null)
        {
            throw new InvalidOperationException("PlayerLoop.Step called before Boot.");
        }

        if (Application.quitRequested)
        {
            return;
        }

        _frame++;
        _diag.Frame = _frame;
        float dt = _options.FrameDeltaSeconds;

        Guard("BeginFrame", () =>
        {
            Time.BeginFrame(dt);
            Input.BeginFrame();
        });

        // Unity runs Start before the first FixedUpdate. Scheduler.Tick would run Start only after
        // FixedUpdate, so the same pass is done here first; Scheduler then sees m_Started and skips.
        Guard("Start", StartPending);

        float fixedDt = Time.fixedDeltaTime > 0f ? Time.fixedDeltaTime : 0.02f;
        _accumulator += dt;
        int steps = 0;
        while (_accumulator + 1e-9 >= fixedDt && steps < _options.MaxFixedStepsPerFrame)
        {
            _accumulator -= fixedDt;
            steps++;
            _fixedSteps++;
            CountEligible("FixedUpdate");
            Guard("FixedUpdate", () =>
            {
                Time.BeginFixedStep();
                Scheduler.FixedTick();
            });
            // Wall-clock cost of the physics step (simulation plus collision/trigger dispatch),
            // reported so bundle runs can be compared for per-tick cost.
            long physicsStart = System.Diagnostics.Stopwatch.GetTimestamp();
            Guard("Physics", () => PhysicsRuntime.Tick(fixedDt));
            _physicsMilliseconds += System.Diagnostics.Stopwatch.GetElapsedTime(physicsStart).TotalMilliseconds;
        }

        if (steps == _options.MaxFixedStepsPerFrame)
        {
            _accumulator = 0;
        }

        // Picking runs after FixedUpdate and physics so it sees this frame's transforms, and before Update, so
        // OnMouse* callbacks precede Update as in Unity. Unknown here: whether OnMouse* fire while the button is
        // held over UI (no UI picking is modelled) and any ordering relative to FixedUpdate. See MousePicking.
        Guard("MousePicking", PickMouse);

        CountEligible("Update");
        CountEligible("LateUpdate");
        Guard("Update", () => Scheduler.Tick(dt));

        Guard("Subsystems", () =>
        {
            AnimationRuntime.Tick(dt);
            AudioRuntime.Tick(dt);
            ParticleRuntime.Tick(dt);
            NavigationRuntime.Tick(dt);
        });

        if (RunImguiInStep)
        {
            RunImguiFrame();
        }

        Guard("LevelLoad", ProcessPendingLevels);
        RecordRunInstances();
    }

    private static void RecordRunInstances()
    {
        foreach (UnityEngine.Object o in ObjectRegistry.Snapshot())
        {
            s_RunInstanceIds.Add(o.m_InstanceID);
        }
    }

    /// <summary>Steps up to <paramref name="frames"/> frames, stopping early if the game quits.</summary>
    /// <returns>Frames actually stepped by this call.</returns>
    public int Run(int frames)
    {
        int done = 0;
        for (int i = 0; i < frames; i++)
        {
            if (Application.quitRequested)
            {
                break;
            }

            Step();
            done++;
        }

        return done;
    }

    /// <summary>Snapshot of everything observed since the last <see cref="Boot"/>.</summary>
    public PlayerReport Report()
    {
        var live = ObjectRegistry.Snapshot();
        int liveObjects = live.Count(o => !o.m_IsDestroyed);
        int liveBehaviours = live.OfType<MonoBehaviour>().Count(mb => !mb.m_IsDestroyed);

        return new PlayerReport(
            FramesCompleted: _frame,
            FixedSteps: _fixedSteps,
            TimeSeconds: Time.time,
            QuitRequested: Application.quitRequested,
            CurrentLevel: _currentLevel,
            CurrentLevelName: _currentLevelName,
            SceneRootObjects: _lastScene?.RootObjects.Count ?? 0,
            SceneBehaviours: _lastScene?.Behaviours.Count ?? 0,
            LevelChanges: _levelChanges.ToArray(),
            LiveObjects: liveObjects,
            LiveBehaviours: liveBehaviours,
            LifecycleCalls: new Dictionary<string, long>(_calls, StringComparer.Ordinal),
            LogTotal: _diag.LogTotal,
            LogCounts: _diag.LogCounts(),
            Logs: _diag.Logs(),
            ExceptionTotal: _diag.ExceptionTotal,
            Exceptions: _diag.Exceptions(),
            Warnings: _warnings.ToArray(),
            HostEvents: _hostEvents.ToArray(),
            PhysicsMilliseconds: _physicsMilliseconds,
            PhysicsCallbacks: UnityEngine.PhysicsMessages.HandlerInvocations)
        {
            UnresolvedScripts = (_loader as ISceneLoaderScriptDiagnostics)?.UnresolvedScripts ?? Array.Empty<UnresolvedScript>(),
        };
    }

    /// <summary>Called by the headless host when game code triggers host bridge calls.</summary>
    internal void NoteHostEvent(string text)
    {
        if (_hostEvents.Count < 200)
        {
            _hostEvents.Add($"frame {_frame}: {text}");
        }
    }

    /// <summary>Queues a Unity-semantics level load for the end of the current frame.</summary>
    internal void RequestLevel(LevelLoadRequest request, AsyncOperation? op)
    {
        // The host is already installed while the first scene is materialized and awakened.
        // Its requests join the first frame's queue rather than loading a scene recursively.
        if (!_booted && !_loadingLevel)
        {
            _diag.Error("Application.LoadLevel called before the player booted; request ignored.");
            op?.Complete();
            return;
        }

        _pending.Add((request, op));
    }

    // ----- boot helpers -----

    private void ResetShim()
    {
        // The shim is static, so objects from a previous run (possibly another PlayerLoop instance) are
        // torn down here. Only objects this run has seen are destroyed; caller-created objects are left alone.
        foreach (int id in s_RunInstanceIds.ToArray())
        {
            if (ObjectRegistry.TryGet(id, out UnityEngine.Object o) && !o.m_IsDestroyed)
            {
                ObjectLifetime.DestroyNow(o);
            }
        }

        s_RunInstanceIds.Clear();
        Scheduler.Reset();
        ParticleRuntime.Reset();
        MousePicking.Reset();
        UnityEngine.PhysicsRuntime.ResetState();
        Time.Reset();
        UnityEngine.Random.SetSeed(_options.RandomSeed);
        Application.ResetQuitRequest();
        Application.SetPlaying(true);
        Application.Configure(_options.AbsoluteUrl, null, null, null);
        Application.SetPersistentDataPath(StorageDirectory());
        Screen.SetSize(_options.ScreenWidth, _options.ScreenHeight);
        PlayerPrefs.Configure(_options.GameId, StorageDirectory());
    }

    private string StorageDirectory()
    {
        return _options.StorageDirectory
            ?? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "uwp-headless", "storage");
    }

    private void InstallHeadlessHosts()
    {
        Application.SetHost(new HeadlessApplicationHost(this));
        Application.SetLevelLoader(new HeadlessLevelLoader(this));
        Input.SetSource(new HeadlessInputSource(_options.HeldKeys, _options.KeyPresses, () => _frame));
        Debug.Sink = new HeadlessDebugSink(_diag);
    }

    /// <summary>Makes a scene live: Awake for all, OnEnable for all, then OnLevelWasLoaded on every live behaviour.</summary>
    private void ActivateScene(LoadedScene scene, int index, bool additive, string reason)
    {
        _diag.Phase = "LevelLoad";
        _lastScene = scene;
        _currentLevel = index;
        _currentLevelName = scene.FileName;
        foreach (string w in scene.Warnings)
        {
            _warnings.Add($"[level {index}] {w}");
        }

        _levelChanges.Add(new LevelChange(_frame, index, scene.FileName, additive, reason));
        Time.OnLevelLoaded();

        var behaviours = scene.Behaviours.Where(b => b is not null).ToArray();

        // Awake for every active behaviour before any OnEnable (Unity: all Awake calls precede Start).
        foreach (MonoBehaviour mb in behaviours)
        {
            if (mb.m_IsDestroyed || mb.m_Awake || !mb.IsActiveInHierarchy) continue;
            mb.m_Awake = true;
            if (Messaging.CallLifecycle(mb, "Awake")) Count("Awake");
        }

        foreach (MonoBehaviour mb in behaviours)
        {
            if (mb.m_IsDestroyed || !mb.m_Awake || mb.m_OnEnableCalled) continue;
            if (!mb.m_Enabled || !mb.IsActiveInHierarchy) continue;
            mb.m_OnEnableCalled = true;
            if (Messaging.CallLifecycle(mb, "OnEnable")) Count("OnEnable");
        }

        foreach (MonoBehaviour mb in ObjectRegistry.OfType<MonoBehaviour>())
        {
            if (!IsLive(mb)) continue;
            int invoked = Messaging.CallByName(mb, "OnLevelWasLoaded", true, index, false, out _);
            if (invoked > 0) Count("OnLevelWasLoaded", invoked);
        }
    }

    // ----- per-frame helpers -----

    private void StartPending()
    {
        // A Start may instantiate objects (BOXGAME's LevelManagerScript.Start clones the level prefab and its Player);
        // their Start must also run before this frame's first FixedUpdate. Repeat until a pass starts nothing.
        for (int pass = 0; pass < MaxStartPasses; pass++)
        {
            bool startedAny = false;
            foreach (MonoBehaviour mb in ObjectRegistry.OfType<MonoBehaviour>())
            {
                if (mb.m_IsDestroyed || mb.m_Started || !mb.m_Enabled || !mb.IsActiveInHierarchy) continue;
                mb.m_Started = true;
                startedAny = true;
                if (Messaging.CallLifecycle(mb, "Start")) Count("Start");
            }

            if (!startedAny)
            {
                return;
            }
        }
    }

    /// <summary>Bound on Start passes per frame, so a Start that instantiates on every call cannot loop forever.</summary>
    private const int MaxStartPasses = 16;

    /// <summary>
    /// True while <see cref="Step"/> runs OnGUI. Becomes false after <see cref="DeferImguiToRenderer"/>.
    /// </summary>
    public bool RunImguiInStep { get; private set; }

    /// <summary>
    /// Moves OnGUI out of <see cref="Step"/>: the caller's render pass must call <see cref="DrawOnGui"/>
    /// once per frame. Window hosts call this before the loop starts. Irreversible for the loop's lifetime.
    /// </summary>
    public void DeferImguiToRenderer()
    {
        RunImguiInStep = false;
    }

    /// <summary>
    /// Runs one guarded IMGUI frame. The headless step and windowed renderer both use this entry point so ExitGUI
    /// is handled inside GuiPass before the loop guard can record it as a fault.
    /// </summary>
    public void DrawOnGui()
    {
        if (!_booted || Application.quitRequested) return;
        RunImguiFrame();
    }

    private void RunImguiFrame()
    {
        // A renderer can repaint the same simulation frame more than once. Deliver each edge once.
        if (_lastGuiMouseFrame != _frame)
        {
            _lastGuiMouseFrame = _frame;
            Vector3 mouse = Input.mousePosition;
            var position = new Vector2(mouse.x, Screen.height - mouse.y); // IMGUI uses a top-left origin.
            for (int button = 0; button <= 6; button++)
            {
                if (Input.GetMouseButtonDown(button)) GuiPass.InjectMouse(EventType.MouseDown, position, button);
                if (Input.GetMouseButtonUp(button)) GuiPass.InjectMouse(EventType.MouseUp, position, button);
            }
        }
        Guard("OnGUI", () => GuiPass.Run(DrawAll));
        // OnGUI may create objects; record them here so the next Boot tears them down.
        RecordRunInstances();
    }

    /// <summary>
    /// Runs OnMouse* picking for this frame: <c>Camera.main</c> under <c>Input.mousePosition</c>, with
    /// <c>GetMouseButton(0)</c> as the press state. Called unconditionally even when <c>Camera.main</c>
    /// is null so stale hover/press state is cleared if the camera disappears.
    /// </summary>
    private static void PickMouse()
    {
        MousePicking.Update(Camera.main, Input.mousePosition, Input.GetMouseButton(0));
    }

    private void DrawAll()
    {
        foreach (MonoBehaviour mb in ObjectRegistry.OfType<MonoBehaviour>())
        {
            if (!IsLive(mb) || !mb.m_Started || !HasZeroArgMethod(mb, "OnGUI")) continue;
            GuiState.BeginOnGui();
            if (Messaging.CallLifecycle(mb, "OnGUI")) Count("OnGUI");
        }
    }

    /// <summary>Counts how many live behaviours will receive <paramref name="message"/> in the phase that follows.</summary>
    private void CountEligible(string message)
    {
        int n = 0;
        foreach (MonoBehaviour mb in ObjectRegistry.OfType<MonoBehaviour>())
        {
            if (IsLive(mb) && mb.m_Started && HasZeroArgMethod(mb, message)) n++;
        }

        if (n > 0) Count(message, n);
    }

    private void ProcessPendingLevels()
    {
        if (_pending.Count == 0) return;

        // Detach this frame's batch before invoking scene code. Requests made during
        // materialization or Awake are left pending for the next frame.
        var requests = _pending.ToArray();
        _pending.Clear();
        _loadingLevel = true;
        try
        {
            // Unity applies the last LoadLevel of a frame.
            PerformLevelLoad(requests[^1].Request);
        }
        catch (Exception ex)
        {
            _diag.RecordLoopFault(ex, "LoadLevel");
        }
        finally
        {
            _loadingLevel = false;
            foreach (var (_, op) in requests)
            {
                op?.Complete();
            }
        }
    }

    private void PerformLevelLoad(LevelLoadRequest req)
    {
        int index;
        if (req.Name is not null)
        {
            if (!ResolveLevelName(req.Name, out index))
            {
                _diag.Error($"LoadLevel: no level named '{req.Name}' (not in the bundle's build scenes; use an index, " +
                            "'mainData', or 'levelN' for the scene in the file of that name)");
                return;
            }
        }
        else
        {
            index = req.Index;
        }

        ISceneLoader loader = _loader!;
        int count = loader.LevelCount;
        if (index < 0 || index >= count)
        {
            _diag.Error($"LoadLevel: level index {index} out of range (levelCount {count})");
            return;
        }

        if (!req.Additive)
        {
            ObjectLifetime.DestroyNonPersistent();
        }

        LoadedScene scene = loader.LoadLevel(index)
            ?? throw new InvalidOperationException($"loader returned no scene for level {index}");
        ActivateScene(scene, index, req.Additive, req.Additive ? "LoadLevelAdditive" : "LoadLevel");
    }

    /// <summary>
    /// Resolves a LoadLevel(string) argument: first the BuildSettings scene names when the loader has them, then the
    /// bundle's own file names: 'mainData' (level 0) and 'levelN' (the scene stored in the file of that name, level N+1).
    /// </summary>
    private bool ResolveLevelName(string name, out int index)
    {
        if (_loader is ISceneLoaderBuildNames names && names.TryFindBuildScene(name, out index))
        {
            return true;
        }

        return TryParseLevelName(name, out index);
    }

    /// <summary>File-name form of a level name: 'mainData' or 'levelN'.</summary>
    private static bool TryParseLevelName(string name, out int index)
    {
        string s = name.Trim();
        if (string.Equals(s, "mainData", StringComparison.OrdinalIgnoreCase))
        {
            index = 0;
            return true;
        }

        if (s.StartsWith("level", StringComparison.OrdinalIgnoreCase)
            && int.TryParse(s.Substring(5), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out int file))
        {
            index = file + 1;
            return true;
        }

        index = 0;
        return false;
    }

    /// <summary>Runs one loop phase; anything that escapes (a fault in the shim or loop itself) is recorded, never rethrown.</summary>
    private void Guard(string phase, Action action)
    {
        _diag.Phase = phase;
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _diag.RecordLoopFault(ex, phase);
        }
    }

    private void Count(string name, int n = 1)
    {
        _calls.TryGetValue(name, out long current);
        _calls[name] = current + n;
    }

    /// <summary>
    /// True when <paramref name="mb"/>'s script lives in a different game assembly load context than the one this
    /// loop's loader binds. Conservative: a behaviour whose script is not in a game load context (host or test code),
    /// or a loader that is not a <see cref="SceneLoader"/>, counts as this game's, so delivery is unchanged.
    /// </summary>
    private bool IsFromOtherGame(MonoBehaviour mb)
    {
        if (AssemblyLoadContext.GetLoadContext(mb.GetType().Assembly) is not GameAssemblyLoadContext owner)
        {
            return false;
        }

        return _loader is SceneLoader loader && !ReferenceEquals(owner, loader.GameLoadContext);
    }

    /// <summary>
    /// The shim is process-wide, so behaviours left by an earlier loader (another bundle in the same test process)
    /// stay registered. A player never runs one game's scripts from another game's boot: every live behaviour from
    /// another game is quarantined, and Messaging then delivers it nothing (Start, Update, OnGUI, OnLevelWasLoaded,
    /// OnDestroy, SendMessage). Calling into such leftovers crashed the Windows test host with an access violation
    /// (#149). Recomputed on every boot, so a game booted again un-quarantines its own objects.
    /// </summary>
    private void QuarantineOtherGames()
    {
        foreach (UnityEngine.Object o in ObjectRegistry.Snapshot())
        {
            if (o is MonoBehaviour mb && !mb.m_IsDestroyed)
            {
                mb.m_Quarantined = IsFromOtherGame(mb);
            }
        }
    }

    private static bool IsLive(MonoBehaviour mb) =>
        !mb.m_IsDestroyed && !mb.m_Quarantined && mb.m_Enabled && mb.IsActiveInHierarchy;

    private static bool HasZeroArgMethod(MonoBehaviour mb, string name)
    {
        foreach (MethodInfo m in Messaging.Candidates(mb.GetType(), name))
        {
            if (m.GetParameters().Length == 0) return true;
        }

        return false;
    }
}
