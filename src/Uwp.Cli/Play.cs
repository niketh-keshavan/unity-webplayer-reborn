#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Uwp.Backend.Bepu;
using Uwp.Backend.SilkGL.Window;
using Uwp.Formats.Bundle;
using Uwp.Runtime.Hosting;
using Uwp.Runtime.Player;
using UnityEngine;

namespace Uwp.Cli;

/// <summary>
/// Implements <c>uwp play &lt;bundle.unity3d&gt; [--level N] [--width W] [--height H] [--fps N] [--frames N] [--mute] [--host <player.unity3d>] [--verbose]</c>:
/// opens a window (OpenGL 3.3 core) and runs the level at a fixed 60 Hz until the window closes or the game quits.
/// <para>
/// Security note: managed game assemblies from the bundle execute in-process with the caller's privileges
/// (<see cref="GameAssemblyLoadContext"/> provides assembly isolation, not an OS sandbox). Only run trusted bundles.
/// </para>
/// </summary>
public static class PlayCommand
{
    public const string Usage = "uwp play <bundle.unity3d> [--level N] [--width W] [--height H] [--fps N] [--frames N] [--mute] [--host <player.unity3d>] [--verbose]";

    internal static void HandleCancelKeyPress(PlayerLoop loop, ConsoleCancelEventArgs eventArgs)
    {
        eventArgs.Cancel = true;
        loop.RequestQuitFromHost();
    }

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr) =>
        Run(args, stdout, stderr, AudioSession.OpenAL);

    internal static int Run(string[] args, TextWriter stdout, TextWriter stderr, Func<Action<string>?, IAudioBackend?> openAudio)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        if (args.Any(arg => arg is "--help" or "-h"))
        {
            stdout.WriteLine($"Usage: {Usage}");
            stdout.WriteLine("  --mute     Do not open an audio device.");
            stdout.WriteLine("  --verbose  Include per-frame OpenAL voice activity when audio is active.");
            return 0;
        }

        if (!PlayerArgs.TryParse(args, Usage, PlayerArgOptions.Display | PlayerArgOptions.Mute, out PlayerArgs parsed, stderr))
        {
            return 1;
        }

        return Execute(parsed, stdout, stderr, offscreen: false, out _, openAudio);
    }

    /// <summary>Shared by <c>play</c> and <c>screenshot</c>.</summary>
    internal static int Execute(PlayerArgs a, TextWriter stdout, TextWriter stderr, bool offscreen, out GlRunResult? runResult,
        Func<Action<string>?, IAudioBackend?>? openAudio = null)
    {
        runResult = null;
        if (!File.Exists(a.BundlePath))
        {
            stderr.WriteLine($"Error: bundle not found: {a.BundlePath}");
            return 1;
        }

        // BepuPhysics v2 is the default physics backend; "--physics kinematic" keeps the shim's built-in queries.
        if (a.Physics == "bepu") BepuPhysicsInstaller.Install();

        using OpenedBundle opened = OpenedBundle.Open(a.BundlePath, a.Verbose ? m => stderr.WriteLine($"[loader] {m}") : null, a.HostBundlePath);

        var loop = new PlayerLoop(new PlayerOptions
        {
            ScreenWidth = a.Width,
            ScreenHeight = a.Height,
            FrameDeltaSeconds = 1f / a.Fps,
            Echo = a.Verbose ? line => stdout.WriteLine($"  {line}") : null,
            KeyPresses = a.KeyPresses,
        });

        var host = new GlWindowHost(loop, new GlWindowOptions
        {
            Width = a.Width,
            Height = a.Height,
            Title = $"{Path.GetFileName(a.BundlePath)} - Unity Web Player",
            Offscreen = offscreen,
            TargetFps = a.Fps,
            Frames = a.Frames,
            ScreenshotPath = a.Output,
            TraceDraws = offscreen && a.TraceDrawsPath is not null,
        });

        Func<IAudioBackend?>? factory = offscreen || a.Mute || openAudio is null ? null
            : () => openAudio(a.Verbose ? line => stderr.WriteLine($"[audio] {line}") : null);
        GlRunResult result;
        ConsoleCancelEventHandler? cancelHandler = null;
        if (!offscreen)
        {
            cancelHandler = (_, eventArgs) => HandleCancelKeyPress(loop, eventArgs);
            Console.CancelKeyPress += cancelHandler;
        }
        try
        {
            result = host.Run(opened.Loader, a.Level, () => AudioSession.Start(factory, stderr));
        }
        catch (PlayerBootException ex)
        {
            stderr.WriteLine($"Error: boot failed: {ex.Message}");
            return 1;
        }
        catch (GlHostException ex)
        {
            stderr.WriteLine($"Error: {ex.Message}");
            return 1;
        }
        finally
        {
            if (cancelHandler is not null) Console.CancelKeyPress -= cancelHandler;
        }

        runResult = result;
        if (!offscreen)
        {
            stdout.WriteLine($"Played {result.FramesRun} frame(s)" + (result.QuitRequested ? " (game quit)" : string.Empty));
        }

        return 0;
    }
}

/// <summary>Opens a bundle and builds the scene loader exactly as <c>run-headless</c> does.</summary>
internal sealed class OpenedBundle : IDisposable
{
    private bool _disposed;

    private OpenedBundle(BundleFile bundle, GameAssemblyLoadContext alc, SceneLoader loader, string? hostPath)
    {
        Bundle = bundle;
        Alc = alc;
        Loader = loader;
        HostPath = hostPath;
    }

    public BundleFile Bundle { get; }
    public GameAssemblyLoadContext Alc { get; }
    public SceneLoader Loader { get; }

    /// <summary>The player bundle whose assemblies were added for this bundle's scripts, or null.</summary>
    public string? HostPath { get; }

    /// <summary>
    /// Opens <paramref name="path"/>. A bundle that ships no assemblies (a streamed scene or asset bundle) gets the
    /// assemblies of <paramref name="hostPath"/>, or of the host <see cref="HostBundle.Locate"/> finds next to it.
    /// An explicit host is always added; the bundle's own assemblies win on a name clash.
    /// </summary>
    public static OpenedBundle Open(string path, Action<string>? log, string? hostPath = null)
    {
        BundleFile bundle = BundleReader.Open(path);
        GameAssemblyLoadContext? alc = null;
        try
        {
            // Denied entries (UnityEngine*, mscorlib, System*) are never read from the bundle.
            var entries = bundle.Entries
                .Select(e => (Name: e.Path, Data: GameAssemblyLoadContext.IsDeniedEntryPath(e.Path)
                    ? Array.Empty<byte>()
                    : e.ReadAllBytes()))
                .ToList();

            alc = new GameAssemblyLoadContext(HostBundle.WithHostAssemblies(entries, path, hostPath, log, out string? host));
            var loader = new SceneLoader(bundle, alc, new MonoBehaviourHydrator(), log);
            return new OpenedBundle(bundle, alc, loader, host);
        }
        catch
        {
            alc?.Unload();
            bundle.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Bundle.Dispose();
        Alc.Unload();
    }
}

/// <summary>Which optional options a command accepts on top of the common ones (bundle, --level, --frames, --physics, --verbose).</summary>
[Flags]
internal enum PlayerArgOptions
{
    None = 0,
    /// <summary>--width, --height, --fps (window size and rate).</summary>
    Display = 1,
    /// <summary>-o, --output.</summary>
    Output = 2,
    /// <summary>--press KEY@FRAME[:HOLD].</summary>
    Press = 4,
    /// <summary>--json.</summary>
    Json = 8,
    /// <summary>--mute (windowed play only).</summary>
    Mute = 16,
    /// <summary>--trace-draws PATH (screenshot only).</summary>
    TraceDraws = 32,
}

/// <summary>Option parsing shared by <c>play</c>, <c>screenshot</c> and <c>run-headless</c>.</summary>
internal sealed class PlayerArgs
{
    public string BundlePath { get; set; } = string.Empty;
    public int Level { get; set; }
    public int Width { get; set; } = 960;
    public int Height { get; set; } = 600;
    public int Fps { get; set; } = 60;
    public int? Frames { get; set; }
    public string? Output { get; set; }
    public bool Verbose { get; set; }
    public bool Json { get; set; }
    public bool Mute { get; set; }
    public string Physics { get; set; } = "bepu";

    /// <summary>
    /// <c>--host &lt;bundle&gt;</c>: the player bundle whose assemblies a streamed scene or asset bundle's scripts live in.
    /// Without it, a bundle that ships no assemblies looks for its host one or two levels up (<see cref="HostBundle"/>).
    /// </summary>
    public string? HostBundlePath { get; set; }

    /// <summary>screenshot --trace-draws: where to write the captured frame's draw trace (JSON).</summary>
    public string? TraceDrawsPath { get; set; }

    /// <summary>Scripted key presses from repeated <c>--press KEY@FRAME[:HOLD]</c> (screenshot and run-headless).</summary>
    public List<ScriptedKeyPress> KeyPresses { get; } = new();

    /// <summary>
    /// Writes one stderr line when some presses fall after the last step of a <paramref name="frames"/>-step run.
    /// Such a press can never fire, so without this a mistyped FRAME runs to completion with no sign of it.
    /// </summary>
    public static void WarnPressesPastFrames(IReadOnlyList<ScriptedKeyPress> presses, int frames, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(presses);
        ArgumentNullException.ThrowIfNull(stderr);
        List<ScriptedKeyPress> late = presses.Where(p => p.Frame > frames).ToList();
        if (late.Count == 0) return;
        stderr.WriteLine($"Warning: {late.Count} --press frame(s) are past --frames {frames} and will never fire; " +
                         $"first is {late[0].Key}@{late[0].Frame}.");
    }

    public static bool TryParse(string[] args, string usage, PlayerArgOptions options, out PlayerArgs parsed, TextWriter stderr)
    {
        parsed = new PlayerArgs();
        string? bundle = null;
        bool allowDisplay = options.HasFlag(PlayerArgOptions.Display);
        bool allowOutput = options.HasFlag(PlayerArgOptions.Output);
        bool allowPress = options.HasFlag(PlayerArgOptions.Press);
        bool allowJson = options.HasFlag(PlayerArgOptions.Json);

        bool Fail(string message)
        {
            stderr.WriteLine($"Error: {message}");
            stderr.WriteLine($"Usage: {usage}");
            return false;
        }

        for (int i = 1; i < args.Length; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "--verbose":
                    parsed.Verbose = true;
                    break;
                case "--mute":
                    if (!options.HasFlag(PlayerArgOptions.Mute)) return Fail("unknown option '--mute'.");
                    parsed.Mute = true;
                    break;
                case "--json":
                    if (!allowJson) return Fail("unknown option '--json'.");
                    parsed.Json = true;
                    break;
                case "--host":
                    if (i + 1 >= args.Length) return Fail("--host needs a <player bundle.unity3d> value.");
                    parsed.HostBundlePath = args[++i];
                    if (!File.Exists(parsed.HostBundlePath)) return Fail($"host bundle not found: {parsed.HostBundlePath}");
                    break;
                case "--physics":
                    if (i + 1 >= args.Length) return Fail("--physics needs a value.");
                    string mode = args[++i];
                    if (mode is not ("bepu" or "kinematic")) return Fail($"--physics must be 'bepu' or 'kinematic', not '{mode}'.");
                    parsed.Physics = mode;
                    break;
                case "--trace-draws":
                    if (!options.HasFlag(PlayerArgOptions.TraceDraws)) return Fail("unknown option '--trace-draws'.");
                    if (i + 1 >= args.Length) return Fail("--trace-draws needs an output path, for example trace.json.");
                    parsed.TraceDrawsPath = args[++i];
                    break;
                case "--press":
                    if (!allowPress) return Fail("unknown option '--press'.");
                    if (i + 1 >= args.Length) return Fail("--press needs a value, for example Return@400:6.");
                    if (!ScriptedKeyPress.TryParse(args[++i], out ScriptedKeyPress? keyPress, out string? pressError))
                        return Fail($"--press {pressError}");
                    parsed.KeyPresses.Add(keyPress!);
                    break;
                case "--level" or "--width" or "--height" or "--fps" or "--frames" or "-o" or "--output":
                    if (arg is "-o" or "--output" && !allowOutput)
                        return Fail($"unknown option '{arg}'.");
                    if ((arg is "--width" or "--height" or "--fps") && !allowDisplay)
                        return Fail($"unknown option '{arg}'.");
                    if (i + 1 >= args.Length)
                        return Fail($"{arg} needs a value.");
                    string value = args[++i];
                    if (arg is "-o" or "--output")
                    {
                        parsed.Output = value;
                        break;
                    }

                    if (!int.TryParse(value, out int n))
                        return Fail($"{arg} needs an integer value.");
                    switch (arg)
                    {
                        case "--level" when n >= 0: parsed.Level = n; break;
                        case "--width" when n > 0 && n <= GlWindowHost.MaxDimension: parsed.Width = n; break;
                        case "--height" when n > 0 && n <= GlWindowHost.MaxDimension: parsed.Height = n; break;
                        case "--fps" when n > 0 && n <= 240: parsed.Fps = n; break;
                        case "--frames" when n >= 0: parsed.Frames = n; break;
                        default: return Fail($"{arg} value {n} is out of range.");
                    }

                    break;
                default:
                    if (arg.StartsWith('-')) return Fail($"unknown option '{arg}'.");
                    if (bundle is not null) return Fail($"unexpected argument '{arg}'.");
                    bundle = arg;
                    break;
            }
        }

        if (bundle is null) return Fail("a <bundle.unity3d> argument is required.");
        parsed.BundlePath = bundle;
        return true;
    }
}
