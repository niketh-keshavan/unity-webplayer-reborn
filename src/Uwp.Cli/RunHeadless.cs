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
/// Implements <c>uwp run-headless &lt;bundle.unity3d&gt; [--frames N] [--level N] [--json] [--host <player.unity3d>] [--verbose]</c>:
/// boots a bundle's level 0 (or --level) on the headless player loop, runs N frames and reports the outcome.
/// Exit code 0 when the boot succeeded and frames ran (game exceptions do not fail the run); 1 on boot failure.
/// </summary>
public static class RunHeadlessCommand
{
    public const string Usage = "uwp run-headless <bundle.unity3d> [--frames N] [--level N] [--json] [--physics bepu|kinematic] [--press KEY@FRAME[:HOLD]]... [--host <player.unity3d>] [--verbose]";

    private const int DefaultFrames = 60;
    private const int MaxLogLinesShown = 50;
    private const int MaxExceptionsShown = 20;

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        if (!PlayerArgs.TryParse(args, Usage, PlayerArgOptions.Press | PlayerArgOptions.Json, out PlayerArgs parsed, stderr))
        {
            return 1;
        }

        string bundlePath = parsed.BundlePath;
        int frames = parsed.Frames ?? DefaultFrames;
        int level = parsed.Level;
        bool json = parsed.Json;
        bool verbose = parsed.Verbose;
        string physics = parsed.Physics;
        List<ScriptedKeyPress> presses = parsed.KeyPresses;
        PlayerArgs.WarnPressesPastFrames(presses, frames, stderr);

        if (!File.Exists(bundlePath))
        {
            stderr.WriteLine($"Error: bundle not found: {bundlePath}");
            return 1;
        }

        using var stubHits = UnityEngine.StubHits.Begin();
        using var audio = AudioSession.Start(null, stderr);

        Action<string>? loaderLog = verbose ? message => stderr.WriteLine($"[loader] {message}") : null;
        using OpenedBundle opened = OpenedBundle.Open(bundlePath, loaderLog, parsed.HostBundlePath);
        GameAssemblyLoadContext alc = opened.Alc;
        IReadOnlyList<Assembly> gameAssemblies = alc.GameAssemblies;
        SceneLoader sceneLoader = opened.Loader;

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
            HostBundle: opened.HostPath is null ? null : Path.GetFileName(opened.HostPath),
            AssembliesLoaded: alc.LoadedBundleImages.Select(i => i.AssemblyName).ToArray(),
            FramesRequested: frames,
            FramesRun: ran,
            Level: level,
            LevelCount: sceneLoader.LevelCount,
            Report: report,
            StubHits: stubHits.Counts());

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
        if (s.HostBundle is not null)
        {
            w.WriteLine($"Host bundle:   {s.HostBundle}");
        }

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

        w.WriteLine($"Stub hits:     {s.StubHits.Count} members (sites shown for the top 20)");
        foreach (var (member, count) in s.StubHits.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).Take(20))
            w.WriteLine($"  x{count} {member}");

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

        if (r.UnresolvedScripts.Count > 0)
        {
            w.WriteLine($"Unresolved scripts: {r.UnresolvedScripts.Count} " +
                        $"({r.UnresolvedScripts.Sum(u => u.Behaviours)} behaviours skipped)");
            foreach (UnresolvedScript u in r.UnresolvedScripts.OrderByDescending(u => u.Behaviours).Take(MaxExceptionsShown))
            {
                w.WriteLine($"  x{u.Behaviours} {u.Describe()}: {u.Reason}: {Truncate(u.Detail, 200)}");
            }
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
        string? HostBundle,
        IReadOnlyList<string> AssembliesLoaded,
        int FramesRequested,
        int FramesRun,
        int Level,
        int LevelCount,
        PlayerReport Report,
        [property: JsonPropertyName("stubHits")] IReadOnlyDictionary<string, int> StubHits);
}
