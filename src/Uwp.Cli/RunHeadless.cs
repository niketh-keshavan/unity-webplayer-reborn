#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Uwp.Backend.Bepu;
using Uwp.Formats.Bundle;
using Uwp.Runtime.Hosting;
using Uwp.Runtime.Player;

namespace Uwp.Cli;

/// <summary>
/// Implements <c>uwp run-headless &lt;bundle.unity3d&gt; [--frames N] [--level N] [--json] [--verbose]</c>:
/// boots a bundle's level 0 (or --level) on the headless player loop, runs N frames and reports the outcome.
/// Exit code 0 when the boot succeeded and frames ran (game exceptions do not fail the run); 1 on boot failure.
/// </summary>
public static class RunHeadlessCommand
{
    public const string Usage = "uwp run-headless <bundle.unity3d> [--frames N] [--level N] [--json] [--physics bepu|kinematic] [--press KEY@FRAME[:HOLD]]... [--verbose]";

    private const int DefaultFrames = 60;
    private const int MaxLogLinesShown = 50;
    private const int MaxExceptionsShown = 20;

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        string? bundlePath = null;
        int frames = DefaultFrames;
        int level = 0;
        bool json = false;
        bool verbose = false;
        string physics = "bepu";
        var presses = new List<ScriptedKeyPress>();

        for (int i = 1; i < args.Length; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "--json":
                    json = true;
                    break;
                case "--verbose":
                    verbose = true;
                    break;
                case "--physics" when i + 1 < args.Length && args[i + 1] is "bepu" or "kinematic":
                    physics = args[++i];
                    break;
                case "--physics":
                    stderr.WriteLine("Error: --physics needs a value: bepu or kinematic.");
                    stderr.WriteLine($"Usage: {Usage}");
                    return 1;
                case "--press" when i + 1 < args.Length:
                    if (!ScriptedKeyPress.TryParse(args[++i], out ScriptedKeyPress? keyPress, out string? pressError))
                    {
                        stderr.WriteLine($"Error: --press {pressError}");
                        stderr.WriteLine($"Usage: {Usage}");
                        return 1;
                    }

                    presses.Add(keyPress!);
                    break;
                case "--press":
                    stderr.WriteLine("Error: --press needs a value, for example Return@400:6.");
                    stderr.WriteLine($"Usage: {Usage}");
                    return 1;
                case "--frames" when i + 1 < args.Length && int.TryParse(args[i + 1], out frames) && frames >= 0:
                    i++;
                    break;
                case "--level" when i + 1 < args.Length && int.TryParse(args[i + 1], out level) && level >= 0:
                    i++;
                    break;
                case "--frames" or "--level":
                    stderr.WriteLine($"Error: {arg} needs a non-negative integer value.");
                    stderr.WriteLine($"Usage: {Usage}");
                    return 1;
                default:
                    if (arg.StartsWith('-'))
                    {
                        stderr.WriteLine($"Error: unknown option '{arg}'.");
                        stderr.WriteLine($"Usage: {Usage}");
                        return 1;
                    }

                    if (bundlePath is not null)
                    {
                        stderr.WriteLine($"Error: unexpected argument '{arg}'.");
                        stderr.WriteLine($"Usage: {Usage}");
                        return 1;
                    }

                    bundlePath = arg;
                    break;
            }
        }

        if (bundlePath is null)
        {
            stderr.WriteLine("Error: run-headless requires a <bundle.unity3d> argument.");
            stderr.WriteLine($"Usage: {Usage}");
            return 1;
        }

        if (!File.Exists(bundlePath))
        {
            stderr.WriteLine($"Error: bundle not found: {bundlePath}");
            return 1;
        }

        using BundleFile bundle = BundleReader.Open(bundlePath);

        // Denied entries (UnityEngine*, mscorlib, System*) are never read from the bundle.
        var entries = bundle.Entries
            .Select(e => (Name: e.Path, Data: GameAssemblyLoadContext.IsDeniedEntryPath(e.Path)
                ? Array.Empty<byte>()
                : e.ReadAllBytes()))
            .ToList();

        var alc = new GameAssemblyLoadContext(entries);
        IReadOnlyList<Assembly> gameAssemblies = alc.GameAssemblies;

        Action<string>? loaderLog = verbose ? message => stderr.WriteLine($"[loader] {message}") : null;
        var sceneLoader = new SceneLoader(bundle, alc, new MonoBehaviourHydrator(), loaderLog);

        // BepuPhysics v2 is the default physics backend; "--physics kinematic" keeps the shim's built-in queries.
        if (physics == "bepu") BepuPhysicsInstaller.Install();

        var loop = new PlayerLoop(new PlayerOptions
        {
            Echo = verbose ? line => stdout.WriteLine($"  {line}") : null,
            KeyPresses = presses,
        });

        try
        {
            loop.Boot(sceneLoader, level);
        }
        catch (PlayerBootException ex)
        {
            stderr.WriteLine($"Error: boot failed: {ex.Message}");
            return 1;
        }

        int ran = loop.Run(frames);
        PlayerReport report = loop.Report();

        var summary = new HeadlessRunSummary(
            Bundle: Path.GetFileName(bundlePath),
            AssembliesLoaded: alc.LoadedBundleImages.Select(i => i.AssemblyName).ToArray(),
            FramesRequested: frames,
            FramesRun: ran,
            Level: level,
            LevelCount: sceneLoader.LevelCount,
            Report: report);

        if (json)
        {
            stdout.WriteLine(JsonSerializer.Serialize(summary, JsonOptions));
        }
        else
        {
            WriteText(stdout, summary);
        }

        return 0;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private static void WriteText(TextWriter w, HeadlessRunSummary s)
    {
        PlayerReport r = s.Report;
        w.WriteLine($"Bundle:        {s.Bundle}");
        w.WriteLine($"Assemblies:    {s.AssembliesLoaded.Count} loaded" +
                    (s.AssembliesLoaded.Count == 0 ? string.Empty : $" ({string.Join(", ", s.AssembliesLoaded)})"));
        w.WriteLine($"Level:         {r.CurrentLevel} '{r.CurrentLevelName}' of {s.LevelCount} " +
                    $"(roots={r.SceneRootObjects}, behaviours={r.SceneBehaviours})");
        w.WriteLine($"Live:          {r.LiveObjects} objects, {r.LiveBehaviours} behaviours");
        w.WriteLine($"Frames:        {s.FramesRun}/{s.FramesRequested} completed, t={r.TimeSeconds:0.###}s, fixed steps={r.FixedSteps}" +
                    (r.QuitRequested ? " (game quit)" : string.Empty));

        w.WriteLine("Lifecycle:");
        foreach (string key in new[] { "Awake", "OnEnable", "Start", "FixedUpdate", "Update", "LateUpdate", "OnGUI", "OnLevelWasLoaded" })
        {
            r.LifecycleCalls.TryGetValue(key, out long n);
            w.WriteLine($"  {key,-18}{n}");
        }

        w.WriteLine($"Physics:       {r.PhysicsMilliseconds:0.##} ms total, {r.PhysicsCallbacks} callbacks dispatched");
        w.WriteLine($"Level changes: {r.LevelChanges.Count}");
        foreach (LevelChange c in r.LevelChanges)
        {
            w.WriteLine($"  frame {c.Frame}: {c.Reason} -> level {c.LevelIndex} '{c.LevelName}'" + (c.Additive ? " (additive)" : string.Empty));
        }

        int exTotal = r.ExceptionTotal;
        w.WriteLine($"Exceptions:    {exTotal} total, {r.Exceptions.Count} distinct");
        foreach (ExceptionRecord e in r.Exceptions.OrderByDescending(x => x.Count).Take(MaxExceptionsShown))
        {
            string where = e.GameFrame is null ? "(no frame)" : e.GameFrame;
            string behaviour = e.BehaviourType is null ? string.Empty : $" [{e.BehaviourType}]";
            w.WriteLine($"  x{e.Count} {e.ExceptionType}: {Truncate(e.Message, 160)}");
            w.WriteLine($"      at {where}{behaviour} origin={e.Origin} frames {e.FirstFrame}..{e.LastFrame}");
        }

        w.WriteLine($"Logs:          {r.LogTotal} total " +
                    string.Join(", ", r.LogCounts.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => $"{k.Key}={k.Value}")));
        foreach (LogRecord log in r.Logs.Take(MaxLogLinesShown))
        {
            w.WriteLine($"  [{log.Type}] f{log.Frame}: {Truncate(FirstLine(log.Message), 200)}");
        }

        if (r.Logs.Count > MaxLogLinesShown)
        {
            w.WriteLine($"  ... {r.Logs.Count - MaxLogLinesShown} more stored");
        }

        if (r.Warnings.Count > 0)
        {
            w.WriteLine($"Loader warnings: {r.Warnings.Count}");
            foreach (string warning in r.Warnings.Take(10))
            {
                w.WriteLine($"  {Truncate(warning, 200)}");
            }
        }

        if (r.HostEvents.Count > 0)
        {
            w.WriteLine($"Host events:   {r.HostEvents.Count}");
            foreach (string ev in r.HostEvents.Take(10))
            {
                w.WriteLine($"  {ev}");
            }
        }
    }

    private static string FirstLine(string text)
    {
        int nl = text.IndexOf('\n');
        return nl < 0 ? text : text.Substring(0, nl);
    }

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text.Substring(0, max) + "...";

    private sealed record HeadlessRunSummary(
        string Bundle,
        IReadOnlyList<string> AssembliesLoaded,
        int FramesRequested,
        int FramesRun,
        int Level,
        int LevelCount,
        PlayerReport Report);
}
