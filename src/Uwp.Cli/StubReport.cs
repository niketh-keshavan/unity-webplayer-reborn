#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Uwp.Cli;

/// <summary>
/// Implements <c>uwp stub-report &lt;bundle-dir&gt; [--frames N] [--markdown &lt;path&gt;] [--jobs N] [--timeout N]</c>:
/// runs every bundle in a directory (recursively) through <c>run-headless --json</c> and ranks the recorded
/// API stubs by the number of bundles that hit them.
/// </summary>
public static class StubReportCommand
{
    public const string Usage = "uwp stub-report <bundle-dir> [--frames N] [--markdown <path>] [--jobs N] [--timeout N]";

    private const int DefaultFrames = 300;
    private const int DefaultJobs = 2;
    private const int DefaultTimeoutSeconds = 180;

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        string? directory = null;
        string? markdownPath = null;
        int frames = DefaultFrames;
        int jobs = DefaultJobs;
        int timeoutSeconds = DefaultTimeoutSeconds;

        for (int i = 1; i < args.Length; i++)
        {
            string arg = args[i];
            switch (arg)
            {
                case "--frames":
                    if (!TryReadInt(args, ref i, stderr, arg, out frames)) return 1;
                    break;
                case "--jobs":
                    if (!TryReadInt(args, ref i, stderr, arg, out jobs)) return 1;
                    break;
                case "--timeout":
                    if (!TryReadInt(args, ref i, stderr, arg, out timeoutSeconds)) return 1;
                    break;
                case "--markdown":
                    if (i + 1 >= args.Length)
                    {
                        stderr.WriteLine("Error: missing value for --markdown.");
                        stderr.WriteLine($"Usage: {Usage}");
                        return 1;
                    }

                    markdownPath = args[++i];
                    break;
                default:
                    if (arg.StartsWith('-'))
                    {
                        stderr.WriteLine($"Error: unknown option '{arg}'.");
                        stderr.WriteLine($"Usage: {Usage}");
                        return 1;
                    }

                    if (directory is not null)
                    {
                        stderr.WriteLine($"Error: unexpected argument '{arg}'.");
                        stderr.WriteLine($"Usage: {Usage}");
                        return 1;
                    }

                    directory = arg;
                    break;
            }
        }

        if (directory is null)
        {
            stderr.WriteLine("Error: stub-report requires a <bundle-dir> argument.");
            stderr.WriteLine($"Usage: {Usage}");
            return 1;
        }

        if (!Directory.Exists(directory))
        {
            stderr.WriteLine($"Error: directory not found: {directory}");
            return 1;
        }

        string[] bundles = Directory.EnumerateFiles(directory, "*.unity3d", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .ToArray();
        if (bundles.Length == 0)
        {
            stderr.WriteLine($"Error: no .unity3d bundles found under {directory}");
            return 1;
        }

        var ranks = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        var failures = new ConcurrentBag<string>();
        Parallel.ForEach(bundles, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, jobs) }, bundle =>
        {
            if (RunBundle(bundle, frames, timeoutSeconds, out IReadOnlyDictionary<string, int> hits, out string? error))
            {
                foreach (string member in hits.Keys)
                    ranks.AddOrUpdate(member, 1, (_, count) => count + 1);
            }
            else
            {
                failures.Add($"- {Path.GetFileName(bundle)}: {error}");
            }
        });

        var ranked = ranks.OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => (pair.Key, pair.Value))
            .ToArray();

        string report = BuildReport(bundles.Length, frames, ranked, failures.Order(StringComparer.Ordinal).ToArray());
        if (markdownPath is not null)
        {
            string? parent = Path.GetDirectoryName(Path.GetFullPath(markdownPath));
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
            File.WriteAllText(markdownPath, report);
            stderr.WriteLine($"Wrote stub report for {bundles.Length} bundles to {markdownPath}");
        }
        else
        {
            stdout.Write(report);
        }

        return 0;
    }

    private static bool TryReadInt(string[] args, ref int index, TextWriter stderr, string option, out int value)
    {
        value = 0;
        if (index + 1 >= args.Length)
        {
            stderr.WriteLine($"Error: missing value for {option}.");
            stderr.WriteLine($"Usage: {Usage}");
            return false;
        }

        if (!int.TryParse(args[++index], out value) || value < 0)
        {
            stderr.WriteLine($"Error: invalid value for {option}.");
            stderr.WriteLine($"Usage: {Usage}");
            return false;
        }

        return true;
    }

    private static bool RunBundle(string bundle, int frames, int timeoutSeconds,
        out IReadOnlyDictionary<string, int> hits, out string? error)
    {
        hits = new Dictionary<string, int>(StringComparer.Ordinal);
        try
        {
            using var process = Process.Start(CreateStartInfo(bundle, frames))!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(TimeSpan.FromSeconds(timeoutSeconds)))
            {
                process.Kill(entireProcessTree: true);
                error = $"timeout after {timeoutSeconds}s";
                return false;
            }

            string text = stdout.GetAwaiter().GetResult();
            string diagnostics = stderr.GetAwaiter().GetResult();
            if (process.ExitCode != 0 || text.Length == 0)
            {
                error = $"exit {process.ExitCode}: {LastLines(diagnostics + text)}";
                return false;
            }

            // Game code can write to stdout before the JSON document (Debug.Log from a boot script);
            // the report itself is pretty-printed, so its first line is a lone opening brace.
            int jsonStart = text.IndexOf("\n{", StringComparison.Ordinal);
            text = (jsonStart >= 0 ? text[(jsonStart + 1)..] : text).TrimStart();

            using JsonDocument document = JsonDocument.Parse(text);
            if (!document.RootElement.TryGetProperty("stubHits", out JsonElement stubHits) ||
                stubHits.ValueKind != JsonValueKind.Object)
            {
                error = "run-headless JSON has no stubHits object";
                return false;
            }

            var parsed = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (JsonProperty property in stubHits.EnumerateObject())
                parsed[property.Name] = property.Value.GetInt32();
            hits = parsed;
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or JsonException or System.ComponentModel.Win32Exception)
        {
            error = ex.Message;
            return false;
        }
    }

    private static ProcessStartInfo CreateStartInfo(string bundle, int frames)
    {
        string host = Environment.ProcessPath ?? "dotnet";
        var start = new ProcessStartInfo(host)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        // Environment.ProcessPath is the dotnet host for a framework-dependent build; the CLI assembly
        // has to be passed explicitly in that case.
        string hostName = Path.GetFileNameWithoutExtension(host);
        if (hostName.Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            string assembly = Assembly.GetEntryAssembly()?.Location
                ?? throw new InvalidOperationException("Cannot locate the uwp assembly to re-launch.");
            start.ArgumentList.Add(assembly);
        }

        start.ArgumentList.Add("run-headless");
        start.ArgumentList.Add(Path.GetFullPath(bundle));
        start.ArgumentList.Add("--frames");
        start.ArgumentList.Add(frames.ToString(System.Globalization.CultureInfo.InvariantCulture));
        start.ArgumentList.Add("--json");
        return start;
    }

    private static string LastLines(string text)
    {
        string trimmed = text.Trim();
        if (trimmed.Length == 0) return "(no output)";
        int start = Math.Max(0, trimmed.Length - 400);
        return trimmed[start..].Replace('\r', ' ').Replace('\n', ' ');
    }

    private static string BuildReport(int bundles, int frames, (string Member, int Bundles)[] ranked, string[] failures)
    {
        var text = new StringBuilder();
        text.AppendLine($"## Stub hits ({bundles - failures.Length}/{bundles} bundles, {frames} frames)");
        text.AppendLine();
        text.AppendLine("| Member | Bundles |");
        text.AppendLine("| --- | ---: |");
        foreach (var (member, count) in ranked)
            text.AppendLine($"| `{member}` | {count} |");

        if (failures.Length > 0)
        {
            text.AppendLine();
            text.AppendLine("Runs without a valid report:");
            foreach (string failure in failures)
                text.AppendLine(failure);
        }

        return text.ToString();
    }
}
