#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Uwp.Formats.Bundle;
using Uwp.Formats.Managed;

namespace Uwp.Cli;

/// <summary>
/// Implements <c>uwp api-audit &lt;bundle.unity3d&gt; [--json] [--markdown &lt;path&gt;]</c>.
/// </summary>
public static class ApiAuditCommand
{
    public const string Usage = "uwp api-audit <bundle.unity3d> [--json] [--markdown <path>]";

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        string? bundlePath = null;
        string? markdownPath = null;
        bool json = false;

        for (int i = 1; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg == "--json")
            {
                json = true;
            }
            else if (arg == "--markdown")
            {
                if (i + 1 >= args.Length)
                {
                    stderr.WriteLine("Error: missing value for --markdown.");
                    stderr.WriteLine($"Usage: {Usage}");
                    return 1;
                }

                markdownPath = args[++i];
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
            stderr.WriteLine("Error: api-audit requires a <bundle.unity3d> argument.");
            stderr.WriteLine($"Usage: {Usage}");
            return 1;
        }

        var dlls = new List<(string name, byte[] data)>();
        using (BundleFile bundle = BundleReader.Open(bundlePath))
        {
            foreach (BundleEntry entry in bundle.Entries)
            {
                if (entry.Path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                {
                    dlls.Add((entry.Path, entry.ReadAllBytes()));
                }
            }
        }

        ApiAuditReport report = ApiAuditor.Audit(dlls);
        string bundleName = Path.GetFileName(bundlePath);

        if (json)
        {
            var options = new JsonSerializerOptions { WriteIndented = true };
            stdout.WriteLine(JsonSerializer.Serialize(report, options));
        }
        else
        {
            WriteText(stdout, bundleName, report);
        }

        if (markdownPath is not null)
        {
            try
            {
                string shaPrefix = ComputeSha256Prefix(bundlePath);
                UpsertMarkdownSection(markdownPath, bundleName, shaPrefix, report);
                stderr.WriteLine($"Updated API coverage section for {bundleName} in {markdownPath}");
            }
            catch (InvalidDataException ex)
            {
                stderr.WriteLine($"Error: {ex.Message}");
                return 1;
            }
        }

        return 0;
    }

    private static void WriteText(TextWriter writer, string bundleName, ApiAuditReport report)
    {
        writer.WriteLine($"API audit: {bundleName}");
        writer.WriteLine($"Audited assemblies: {report.AuditedAssemblies.Count}");
        foreach (string name in report.AuditedAssemblies)
        {
            writer.WriteLine($"  {name}");
        }

        if (report.SkippedAssemblies.Count > 0)
        {
            writer.WriteLine($"Skipped entries: {report.SkippedAssemblies.Count}");
            foreach (string skipped in report.SkippedAssemblies)
            {
                writer.WriteLine($"  {skipped}");
            }
        }

        if (report.AuditedAssemblies.Count == 0)
        {
            writer.WriteLine("No managed .dll entries found in this bundle.");
            return;
        }

        writer.WriteLine();
        writer.WriteLine($"UnityEngine types ({report.UnityEngineTypes.Count}):");
        foreach (ApiTypeUsage type in report.UnityEngineTypes)
        {
            writer.WriteLine($"  {type.FullName}  [{type.Assembly}]");
            foreach (ApiMemberUsage member in type.Members)
            {
                string label = member.Kind == "method"
                    ? $"{member.Name}/{member.Arity}"
                    : member.Name;
                writer.WriteLine($"    {member.Kind,-6} {label}  used by: {string.Join(", ", member.UsedBy)}");
            }
        }

        writer.WriteLine();
        writer.WriteLine($"MonoBehaviour-derived game types ({report.MonoBehaviourTypes.Count}):");
        foreach (string type in report.MonoBehaviourTypes)
        {
            writer.WriteLine($"  {type}");
        }

        writer.WriteLine();
        writer.WriteLine($"Referenced assemblies ({report.ReferencedAssemblies.Count}):");
        foreach (AssemblyReferenceInfo asm in report.ReferencedAssemblies)
        {
            writer.WriteLine($"  {asm.Name} {asm.Version}  used by: {string.Join(", ", asm.UsedBy)}");
        }
    }

    private static string ComputeSha256Prefix(string bundlePath)
    {
        using var stream = File.OpenRead(bundlePath);
        byte[] hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash, 0, 6).ToLowerInvariant();
    }

    private static string BeginMarker(string bundleName, string shaPrefix) =>
        $"<!-- uwp-api-audit:begin file=\"{bundleName}\" sha256=\"{shaPrefix}\" -->";

    private static string EndMarker(string bundleName) =>
        $"<!-- uwp-api-audit:end file=\"{bundleName}\" -->";

    /// <summary>
    /// Writes the bundle's section between stable begin/end markers. An existing section for the same
    /// bundle file name is replaced in place; otherwise the section is appended.
    /// </summary>
    private static void UpsertMarkdownSection(string markdownPath, string bundleName, string shaPrefix, ApiAuditReport report)
    {
        // Work on LF-normalized text so markers match regardless of line endings, then restore the
        // file's original style (CRLF if it already used CRLF).
        string section = NormalizeNewlines(BuildMarkdownSection(bundleName, shaPrefix, report));

        string? directory = Path.GetDirectoryName(Path.GetFullPath(markdownPath));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string raw = File.Exists(markdownPath) ? File.ReadAllText(markdownPath) : string.Empty;
        bool useCrlf = raw.Contains("\r\n", StringComparison.Ordinal);
        string existing = NormalizeNewlines(raw);
        string beginPrefix = $"<!-- uwp-api-audit:begin file=\"{bundleName}\"";
        string endMarker = EndMarker(bundleName);

        string result;
        int start = existing.IndexOf(beginPrefix, StringComparison.Ordinal);
        if (start < 0)
        {
            // Separate the new section from existing content with a blank line, even when the
            // existing content does not end with a newline.
            if (existing.Length == 0)
            {
                result = section;
            }
            else
            {
                string separator = existing.EndsWith('\n') ? "\n" : "\n\n";
                result = existing + separator + section;
            }
        }
        else
        {
            int endStart = existing.IndexOf(endMarker, start, StringComparison.Ordinal);
            if (endStart < 0)
            {
                throw new InvalidDataException(
                    $"'{markdownPath}' has a begin marker for {bundleName} without a matching end marker.");
            }

            // Consume the end marker's line ending (LF after normalization) so reruns do not accumulate blank lines.
            int end = endStart + endMarker.Length;
            if (end < existing.Length && existing[end] == '\n')
            {
                end++;
            }

            result = existing[..start] + section + existing[end..];
        }

        File.WriteAllText(markdownPath, useCrlf ? result.Replace("\n", "\r\n", StringComparison.Ordinal) : result);
    }

    private static string NormalizeNewlines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string BuildMarkdownSection(string bundleName, string shaPrefix, ApiAuditReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine(BeginMarker(bundleName, shaPrefix));
        sb.AppendLine($"## {EscapeCell(bundleName)} ({DateTime.UtcNow:yyyy-MM-dd})");
        sb.AppendLine();
        sb.AppendLine($"Generated by `uwp api-audit`. Audited assemblies: {report.AuditedAssemblies.Count}.");
        sb.AppendLine();
        sb.AppendLine("| Type | Member | Used by bundles | Shim status |");
        sb.AppendLine("|------|--------|-----------------|-------------|");

        foreach (ApiTypeUsage type in report.UnityEngineTypes)
        {
            if (type.Members.Count == 0)
            {
                sb.AppendLine($"| {EscapeCell(type.FullName)} | _(type only)_ | {EscapeCell(bundleName)} | unreviewed |");
                continue;
            }

            foreach (ApiMemberUsage member in type.Members)
            {
                string label = member.Kind == "method"
                    ? $"{member.Name}/{member.Arity}"
                    : member.Name;
                string users = string.Join(", ", member.UsedBy.Select(u => $"{bundleName}:{u}"));
                sb.AppendLine($"| {EscapeCell(type.FullName)} | {EscapeCell(label)} | {EscapeCell(users)} | unreviewed |");
            }
        }

        sb.AppendLine(EndMarker(bundleName));
        return sb.ToString();
    }

    private static string EscapeCell(string value) => value.Replace("|", "\\|");
}
