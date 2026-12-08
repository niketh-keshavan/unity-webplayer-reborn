#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Uwp.Formats.Assets;
using Uwp.Formats.Bundle;
using Uwp.Formats.Serialized;

namespace Uwp.Cli;

/// <summary>
/// Implements <c>uwp dump-scene &lt;bundle.unity3d&gt; [--json] [--file &lt;entryName&gt;]</c>.
/// </summary>
public static class DumpSceneCommand
{
    public const string Usage = "uwp dump-scene <bundle.unity3d> [--json] [--file <entryName>]";

    private const int RectTransformClassId = 224;
    private const int MaxHierarchyDepth = 512;

    // System.Text.Json defaults to MaxDepth 64, which a nested hierarchy node
    // (one object plus one children array per transform level) exceeds long
    // before the hierarchy cap above. Budget two JSON levels per transform level
    // plus the report envelope.
    private const int JsonMaxDepth = (MaxHierarchyDepth * 2) + 32;

    private static readonly IReadOnlyDictionary<int, string> KnownClassNames = BuildKnownClassNames();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        MaxDepth = JsonMaxDepth,
    };

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        string? bundlePath = null;
        string? fileFilter = null;
        bool json = false;

        for (int i = 1; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg == "--json")
            {
                json = true;
            }
            else if (arg == "--file")
            {
                if (i + 1 >= args.Length)
                {
                    stderr.WriteLine("Error: missing value for --file.");
                    stderr.WriteLine($"Usage: {Usage}");
                    return 1;
                }

                fileFilter = args[++i];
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
            stderr.WriteLine("Error: dump-scene requires a <bundle.unity3d> argument.");
            stderr.WriteLine($"Usage: {Usage}");
            return 1;
        }

        var files = new List<SerializedFileReport>();
        var skipped = new List<SkippedEntry>();
        int matched = 0;

        using (BundleFile bundle = BundleReader.Open(bundlePath))
        {
            foreach (BundleEntry entry in bundle.Entries)
            {
                if (fileFilter is not null && !string.Equals(entry.Path, fileFilter, StringComparison.Ordinal))
                {
                    continue;
                }

                matched++;
                SerializedFile parsed;
                byte[] bytes = entry.ReadAllBytes();
                if (bytes.Length >= 2 && bytes[0] == (byte)'M' && bytes[1] == (byte)'Z')
                {
                    skipped.Add(new SkippedEntry(entry.Path, "PE assembly (see api-audit)"));
                    continue;
                }

                try
                {
                    parsed = SerializedFile.Parse(bytes, entry.Path);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    skipped.Add(new SkippedEntry(entry.Path, ex.Message));
                    continue;
                }

                files.Add(SceneAnalyzer.Analyze(parsed));
            }
        }

        if (fileFilter is not null)
        {
            if (matched == 0)
            {
                stderr.WriteLine($"Error: bundle has no entry named '{fileFilter}'.");
                return 1;
            }

            if (files.Count == 0)
            {
                stderr.WriteLine($"Error: '{fileFilter}' is not a SerializedFile: {skipped[0].Reason}");
                return 1;
            }
        }

        var report = new DumpSceneReport(bundlePath, files, skipped);
        if (json)
        {
            stdout.WriteLine(JsonSerializer.Serialize(report, JsonOptions));
        }
        else
        {
            WriteText(stdout, report);
        }

        return 0;
    }

    /// <summary>Maps the public int constants of <see cref="ClassId"/> to their names.</summary>
    internal static string ClassNameOf(int classId) =>
        KnownClassNames.TryGetValue(classId, out string? name) ? name : $"class {classId}";

    /// <summary>Like <see cref="ClassNameOf(int)"/>, falling back to the type tree root name.</summary>
    internal static string ClassNameOf(int classId, SerializedType? type)
    {
        if (KnownClassNames.TryGetValue(classId, out string? name))
        {
            return name;
        }

        string? root = type?.Tree?.Nodes.Count > 0 ? type.Tree.Nodes[0].Type : null;
        return string.IsNullOrEmpty(root) ? $"class {classId}" : root;
    }

    private static IReadOnlyDictionary<int, string> BuildKnownClassNames()
    {
        var map = new Dictionary<int, string>();
        foreach (FieldInfo field in typeof(ClassId).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.IsLiteral && field.FieldType == typeof(int) && field.GetRawConstantValue() is int value)
            {
                map.TryAdd(value, field.Name);
            }
        }

        return map;
    }

    private static void WriteText(TextWriter w, DumpSceneReport report)
    {
        w.WriteLine($"Bundle: {report.Bundle}");
        w.WriteLine($"Serialized files: {report.SerializedFiles.Count}, skipped entries: {report.Skipped.Count}");

        foreach (SerializedFileReport f in report.SerializedFiles)
        {
            w.WriteLine();
            w.WriteLine($"== {f.Name} ==");
            WriteField(w, "Format version", f.FormatVersion.ToString());
            WriteField(w, "Unity version", f.UnityVersion.Length == 0 ? "(none)" : f.UnityVersion);
            WriteField(w, "Target platform", f.TargetPlatform.ToString());
            WriteField(w, "Type trees", f.HasTypeTrees ? "yes" : "no");
            WriteField(w, "Objects", f.ObjectCount.ToString());
            WriteField(w, "Externals", f.Externals.Count.ToString());
            foreach (ExternalRef ext in f.Externals)
            {
                w.WriteLine($"  [{ext.Index}] {ext.PathName}");
            }

            w.WriteLine();
            w.WriteLine("Class histogram:");
            int labelWidth = f.Histogram.Count == 0 ? 0 : f.Histogram.Max(h => Label(h).Length);
            foreach (HistogramRow row in f.Histogram)
            {
                w.WriteLine($"  {Label(row).PadRight(labelWidth)}  {row.Count,6}");
            }

            w.WriteLine();
            w.WriteLine("Hierarchy:");
            if (!f.HasTypeTrees)
            {
                w.WriteLine("  (unavailable: this file has no type trees)");
            }
            else if (f.Hierarchy.Count == 0)
            {
                w.WriteLine("  (no root transforms)");
            }
            else
            {
                foreach (HierarchyNode root in f.Hierarchy)
                {
                    WriteNode(w, root, 1);
                }
            }

            if (f.UnreachableTransforms > 0)
            {
                w.WriteLine($"  ({f.UnreachableTransforms} transform(s) not reachable from a root)");
            }

            if (f.Notes.Count > 0)
            {
                w.WriteLine();
                w.WriteLine("Notes:");
                foreach (string note in f.Notes)
                {
                    w.WriteLine($"  - {note}");
                }
            }

            if (f.Errors.Count > 0)
            {
                w.WriteLine();
                w.WriteLine($"Decode errors ({f.Errors.Count}):");
                foreach (string error in f.Errors)
                {
                    w.WriteLine($"  - {error}");
                }
            }
        }

        if (report.Skipped.Count > 0)
        {
            w.WriteLine();
            w.WriteLine($"Skipped entries (not a SerializedFile): {report.Skipped.Count}");
            foreach (SkippedEntry s in report.Skipped)
            {
                w.WriteLine($"  {s.Name}: {s.Reason}");
            }
        }
    }

    private static string Label(HistogramRow row) => $"{row.ClassName} ({row.ClassId})";

    private static void WriteField(TextWriter w, string label, string value) =>
        w.WriteLine($"{label + ":",-18}{value}");

    private static void WriteNode(TextWriter w, HierarchyNode node, int depth)
    {
        string indent = new(' ', depth * 2);
        string components = node.Components.Count == 0
            ? string.Empty
            : " [" + string.Join(", ", node.Components.Select(c => c.Text)) + "]";
        string error = node.Error is null ? string.Empty : $"  !! {node.Error}";
        w.WriteLine($"{indent}{node.Name}{components}{error}");

        foreach (HierarchyNode child in node.Children)
        {
            WriteNode(w, child, depth + 1);
        }
    }

    /// <summary>Builds the per-file report: header, histogram, and scene hierarchy.</summary>
    private static class SceneAnalyzer
    {
        public static SerializedFileReport Analyze(SerializedFile file)
        {
            var notes = new List<string>();
            var errors = new List<string>();

            var histogram = file.Objects
                .GroupBy(o => o.ClassId)
                .Select(g => new HistogramRow(g.Key, ClassNameOf(g.Key, g.First().Type), g.Count()))
                .OrderByDescending(r => r.Count)
                .ThenBy(r => r.ClassId)
                .ToList();

            var externals = file.Externals
                .Select((e, i) => new ExternalRef(i, e.PathName, e.Guid.ToString()))
                .ToList();

            IReadOnlyList<HierarchyNode> roots = Array.Empty<HierarchyNode>();
            int unreachable = 0;
            if (file.HasTypeTrees)
            {
                try
                {
                    roots = BuildHierarchy(file, errors, out unreachable);
                }
                catch (Exception ex)
                {
                    errors.Add($"hierarchy: {ex.Message}");
                }
            }
            else
            {
                notes.Add("No type trees: hierarchy and component details are unavailable. " +
                          "The histogram comes from the object table only.");
            }

            return new SerializedFileReport(
                Name: file.Name,
                FormatVersion: file.FormatVersion,
                UnityVersion: file.UnityVersion,
                TargetPlatform: file.TargetPlatform,
                HasTypeTrees: file.HasTypeTrees,
                ObjectCount: file.Objects.Count,
                Externals: externals,
                Histogram: histogram,
                Hierarchy: roots,
                UnreachableTransforms: unreachable,
                Notes: notes,
                Errors: errors);
        }

        private static IReadOnlyList<HierarchyNode> BuildHierarchy(
            SerializedFile file, List<string> errors, out int unreachable)
        {
            var transforms = new Dictionary<long, Transform>();
            var transformOrder = new List<long>();
            var gameObjects = new Dictionary<long, GameObject>();

            foreach (ObjectInfo obj in file.Objects)
            {
                if (obj.ClassId is ClassId.Transform or RectTransformClassId)
                {
                    try
                    {
                        Transform t = Transform.Decode(DecodeTree(file, obj));
                        if (transforms.TryAdd(obj.PathId, t))
                        {
                            transformOrder.Add(obj.PathId);
                        }
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"Transform {obj.PathId}: {ex.Message}");
                    }
                }
                else if (obj.ClassId == ClassId.GameObject)
                {
                    try
                    {
                        gameObjects.TryAdd(obj.PathId, GameObject.Decode(DecodeTree(file, obj)));
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"GameObject {obj.PathId}: {ex.Message}");
                    }
                }
            }

            var visited = new HashSet<long>();
            var roots = new List<HierarchyNode>();
            foreach (long pathId in transformOrder)
            {
                if (transforms[pathId].Father.IsNull && visited.Add(pathId))
                {
                    roots.Add(BuildNode(file, pathId, transforms, gameObjects, visited, errors, depth: 0));
                }
            }

            unreachable = transformOrder.Count(pathId => !visited.Contains(pathId));
            return roots.AsReadOnly();
        }

        /// <summary>Builds one node. The caller must already have added <paramref name="pathId"/> to <paramref name="visited"/>.</summary>
        private static HierarchyNode BuildNode(
            SerializedFile file,
            long pathId,
            Dictionary<long, Transform> transforms,
            Dictionary<long, GameObject> gameObjects,
            HashSet<long> visited,
            List<string> errors,
            int depth)
        {
            Transform t = transforms[pathId];
            string name;
            var components = new List<ComponentEntry>();
            string? error = null;

            if (t.GameObjectRef.FileId != 0)
            {
                name = "<external GameObject>";
                error = $"external GameObject fileID={t.GameObjectRef.FileId} pathID={t.GameObjectRef.PathId}";
            }
            else if (gameObjects.TryGetValue(t.GameObjectRef.PathId, out GameObject? go))
            {
                name = string.IsNullOrEmpty(go.Name) ? "(unnamed)" : go.Name;
                foreach (ComponentRef c in go.Components)
                {
                    ComponentEntry? entry = ResolveComponent(file, c.Component);
                    if (entry is not null)
                    {
                        components.Add(entry);
                    }
                }
            }
            else
            {
                name = "<missing GameObject>";
                error = $"GameObject pathID={t.GameObjectRef.PathId} not found or failed to decode";
            }

            var children = new List<HierarchyNode>();
            if (depth >= MaxHierarchyDepth)
            {
                if (t.Children.Count > 0)
                {
                    error ??= $"hierarchy depth limit ({MaxHierarchyDepth}) reached";
                }
            }
            else
            {
                foreach (PPtr child in t.Children)
                {
                    children.Add(BuildChild(file, child, transforms, gameObjects, visited, errors, depth + 1));
                }
            }

            return new HierarchyNode(name, pathId, components.AsReadOnly(), children.AsReadOnly(), error);
        }

        private static HierarchyNode BuildChild(
            SerializedFile file,
            PPtr child,
            Dictionary<long, Transform> transforms,
            Dictionary<long, GameObject> gameObjects,
            HashSet<long> visited,
            List<string> errors,
            int depth)
        {
            if (child.FileId != 0)
            {
                return new HierarchyNode(
                    "<external Transform>", child.PathId, Array.Empty<ComponentEntry>(), Array.Empty<HierarchyNode>(),
                    $"external reference fileID={child.FileId} pathID={child.PathId}");
            }

            if (!transforms.ContainsKey(child.PathId))
            {
                return new HierarchyNode(
                    "<missing Transform>", child.PathId, Array.Empty<ComponentEntry>(), Array.Empty<HierarchyNode>(),
                    $"Transform pathID={child.PathId} not found or failed to decode");
            }

            if (!visited.Add(child.PathId))
            {
                return new HierarchyNode(
                    "<already visited>", child.PathId, Array.Empty<ComponentEntry>(), Array.Empty<HierarchyNode>(),
                    $"Transform pathID={child.PathId} is referenced more than once (cycle or shared child)");
            }

            return BuildNode(file, child.PathId, transforms, gameObjects, visited, errors, depth);
        }

        private static ComponentEntry? ResolveComponent(SerializedFile file, PPtr pptr)
        {
            if (pptr.IsNull)
            {
                return null;
            }

            if (pptr.FileId != 0)
            {
                return new ComponentEntry($"external(fileID={pptr.FileId}, pathID={pptr.PathId})", pptr.FileId, pptr.PathId);
            }

            ObjectInfo? target = file.GetObject(pptr.PathId);
            if (target is null)
            {
                return new ComponentEntry($"missing(pathID={pptr.PathId})", 0, pptr.PathId);
            }

            return new ComponentEntry(ClassNameOf(target.ClassId, target.Type), 0, pptr.PathId);
        }

        private static TypeTreeObject DecodeTree(SerializedFile file, ObjectInfo obj) =>
            file.ReadObject(obj) as TypeTreeObject
            ?? throw new InvalidDataException($"object {obj.PathId} did not decode to a TypeTree object.");
    }
}

public sealed record DumpSceneReport(
    string Bundle,
    IReadOnlyList<SerializedFileReport> SerializedFiles,
    IReadOnlyList<SkippedEntry> Skipped);

public sealed record SkippedEntry(string Name, string Reason);

public sealed record ExternalRef(int Index, string PathName, string Guid);

public sealed record HistogramRow(int ClassId, string ClassName, int Count);

/// <summary>One component of a GameObject. <see cref="Text"/> is the display form; FileId/PathId identify the target.</summary>
public sealed record ComponentEntry(string Text, int FileId, long PathId);

public sealed record HierarchyNode(
    string Name,
    long PathId,
    IReadOnlyList<ComponentEntry> Components,
    IReadOnlyList<HierarchyNode> Children,
    string? Error);

public sealed record SerializedFileReport(
    string Name,
    int FormatVersion,
    string UnityVersion,
    int TargetPlatform,
    bool HasTypeTrees,
    int ObjectCount,
    IReadOnlyList<ExternalRef> Externals,
    IReadOnlyList<HistogramRow> Histogram,
    IReadOnlyList<HierarchyNode> Hierarchy,
    int UnreachableTransforms,
    IReadOnlyList<string> Notes,
    IReadOnlyList<string> Errors);
