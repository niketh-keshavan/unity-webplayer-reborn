#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using Uwp.Formats.Bundle;
using Uwp.Runtime.Hosting;

namespace Uwp.Cli;

/// <summary>
/// Implements <c>uwp shim-check &lt;bundle.unity3d&gt; [--json]</c>: loads the bundle's game DLLs through
/// <see cref="GameAssemblyLoadContext"/> and reports how they bind against the UnityEngine shim.
/// </summary>
public static class ShimCheckCommand
{
    public const string Usage = "uwp shim-check <bundle.unity3d> [--json]";

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        string? bundlePath = null;
        bool json = false;

        for (int i = 1; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg == "--json")
            {
                json = true;
            }
            else if (arg.StartsWith('-'))
            {
                stderr.WriteLine($"Error: unknown option '{arg}'.");
                stderr.WriteLine($"Usage: {Usage}");
                return 1;
            }
            else if (bundlePath is null)
            {
                bundlePath = arg;
            }
            else
            {
                stderr.WriteLine($"Error: unexpected argument '{arg}'.");
                stderr.WriteLine($"Usage: {Usage}");
                return 1;
            }
        }

        if (bundlePath is null)
        {
            stderr.WriteLine("Error: shim-check requires a <bundle.unity3d> argument.");
            stderr.WriteLine($"Usage: {Usage}");
            return 1;
        }

        var entries = new List<(string Name, byte[] Data)>();
        using (BundleFile bundle = BundleReader.Open(bundlePath))
        {
            foreach (BundleEntry entry in bundle.Entries)
            {
                if (!entry.Path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // Denied entries (UnityEngine*, mscorlib, System*) are logged but their bytes are never read.
                byte[] data = GameAssemblyLoadContext.IsDeniedEntryPath(entry.Path)
                    ? Array.Empty<byte>()
                    : entry.ReadAllBytes();
                entries.Add((entry.Path, data));
            }
        }

        ShimCheckResult result = ShimBindingChecker.Run(entries);
        string bundleName = Path.GetFileName(bundlePath);

        if (json)
        {
            var options = new JsonSerializerOptions
            {
                WriteIndented = true,
                Converters = { new JsonStringEnumConverter() },
            };
            stdout.WriteLine(JsonSerializer.Serialize(result, options));
        }
        else
        {
            WriteText(stdout, bundleName, result);
        }

        return 0;
    }

    private static void WriteText(TextWriter w, string bundleName, ShimCheckResult r)
    {
        w.WriteLine($"Shim check: {bundleName}");
        w.WriteLine();

        w.WriteLine($"Resolution log ({r.ResolutionLog.Count}):");
        foreach (AssemblyResolution a in r.ResolutionLog)
        {
            string resolved = a.Resolved is null ? string.Empty : $" -> {a.Resolved}";
            w.WriteLine($"  [{a.Decision}] {a.Requested}{resolved}");
            w.WriteLine($"      {a.Reason}");
        }

        w.WriteLine();
        w.WriteLine($"Game assemblies loaded ({r.LoadedAssemblies.Count}): {string.Join(", ", r.LoadedAssemblies)}");

        ShimBindingReport b = r.Binding;
        ShimBindingCounts c = b.Counts;
        w.WriteLine();
        w.WriteLine("Metadata binding (UnityEngine refs vs shim):");
        w.WriteLine($"  Assemblies scanned:   {c.ScannedAssemblies}");
        w.WriteLine($"  TypeRefs:             {c.UnityTypeRefs} (missing: {c.MissingTypeRefs})");
        w.WriteLine($"  MemberRefs:           {c.UnityMemberRefs} (resolved: {c.ResolvedMemberRefs}, missing: {c.MissingMemberRefs})");
        w.WriteLine($"  Stubbed:              {c.StubbedMemberRefs} refs, {b.StubbedMembers.Count} distinct signatures");
        foreach (string signature in b.StubbedMembers)
            w.WriteLine($"    {signature}");
        w.WriteLine($"  Skipped (generic instantiation parents): {c.GenericInstantiationMemberRefs}");

        w.WriteLine();
        w.WriteLine($"Missing types ({b.MissingTypes.Count}):");
        foreach (MissingTypeFinding t in b.MissingTypes)
        {
            w.WriteLine($"  {t.TypeName}  x{t.References}  used by: {string.Join(", ", t.UsedBy)}");
        }

        var membersByType = b.MissingMembers
            .GroupBy(m => m.TypeName, StringComparer.Ordinal)
            .OrderByDescending(g => g.Sum(m => m.References))
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .ToList();
        w.WriteLine();
        w.WriteLine($"Missing members: {b.MissingMembers.Count} signatures across {membersByType.Count} types");
        foreach (var group in membersByType)
        {
            w.WriteLine($"  {group.Key}  ({group.Sum(m => m.References)} refs)");
            foreach (MissingMemberFinding m in group)
            {
                w.WriteLine($"    {m.Kind,-6} {m.Name}  x{m.References}");
                w.WriteLine($"           sig:    {m.Signature}");
                w.WriteLine($"           reason: {m.Reason}");
            }
        }

        if (b.Errors.Count > 0)
        {
            w.WriteLine();
            w.WriteLine($"Metadata errors ({b.Errors.Count}):");
            foreach (string e in b.Errors)
            {
                w.WriteLine($"  {e}");
            }
        }

        PrepareReport p = r.Prepare;
        w.WriteLine();
        w.WriteLine("Runtime binding (RuntimeHelpers.PrepareMethod on every game method):");
        w.WriteLine($"  Prepared: {p.MethodsPrepared}   Failed: {p.MethodsFailed}   Types skipped (open generics): {p.TypesSkipped}   Type-load errors: {p.TypeLoadErrors.Count}");
        foreach (var byCategory in p.Failures.GroupBy(f => f.Category, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            w.WriteLine($"  {byCategory.Key}: {byCategory.Count()}");
            foreach (var byException in byCategory.GroupBy(f => f.ExceptionType, StringComparer.Ordinal).OrderByDescending(g => g.Count()))
            {
                w.WriteLine($"    {byException.Key}: {byException.Count()}");
            }
        }

        // Shim gaps first, then everything else.
        var ordered = p.Failures
            .OrderBy(f => f.Category == "shim-missing" ? 0 : 1)
            .ThenBy(f => f.Assembly, StringComparer.Ordinal)
            .ThenBy(f => f.TypeName, StringComparer.Ordinal)
            .ToList();
        foreach (PrepareFailure f in ordered.Take(25))
        {
            w.WriteLine($"    [{f.Category}] {f.Assembly}  {f.Member}");
            w.WriteLine($"        {f.ExceptionType}: {Truncate(f.Message)}");
        }

        if (ordered.Count > 25)
        {
            w.WriteLine($"    ... {ordered.Count - 25} more (use --json for the full list)");
        }

        if (p.TypeLoadErrors.Count > 0)
        {
            w.WriteLine("  Type-load errors:");
            foreach (string e in p.TypeLoadErrors.Take(10))
            {
                w.WriteLine($"    {Truncate(e)}");
            }
        }
    }

    private static string Truncate(string s)
    {
        string oneLine = s.Replace('\r', ' ').Replace('\n', ' ');
        return oneLine.Length <= 200 ? oneLine : oneLine[..200] + "...";
    }
}
