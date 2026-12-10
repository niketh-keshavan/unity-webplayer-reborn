using System.Collections.Concurrent;
using System.Text.Json;
using Uwp.Formats.Bundle;
using Uwp.Formats.Serialized;
using Uwp.Runtime.Player;

namespace Uwp.Tools.BuiltinResources;

/// <summary>One external PPtr from a bundle object into an engine built-in file.</summary>
public sealed record Reference(string Bundle, string Version, string Source, long PathId, int OwnerClass, string Field, string Type);

/// <summary>Generated table plus the dev-time inventory that explains it.</summary>
public sealed record ExtractionResult(string Code, string Summary, string ReferencesJson, string InventoryJson);

/// <summary>Scans the bundle corpus for built-in references and resolves them against reference built-in files.</summary>
public static class Extractor
{
    public static ExtractionResult Run(string referenceFolder, string bundleFolder, TextWriter log)
    {
        string[] files = Directory.GetFiles(bundleFolder, "*.unity3d", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal).ToArray();
        var perBundle = new ConcurrentDictionary<string, (List<Reference> Refs, List<((string, int), TypeTree)> Layouts)>();
        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) },
            path => perBundle[path] = Scan(bundleFolder, path, log));

        // Merge in file order so the first layout seen per (version, class) and the reference order are deterministic.
        var references = new List<Reference>();
        var layouts = new Dictionary<(string Version, int ClassId), TypeTree>();
        foreach (string path in files)
        {
            var (refs, trees) = perBundle[path];
            references.AddRange(refs);
            foreach (var (key, tree) in trees) layouts.TryAdd(key, tree);
        }

        var catalog = new ResourceCatalog(layouts, log);
        string inventory = catalog.Read(referenceFolder);
        string code = catalog.Generate(references);
        string summary = catalog.Summarize(references, files.Length);
        return new ExtractionResult(code, summary, JsonSerializer.Serialize(references), inventory);
    }

    private static (List<Reference>, List<((string, int), TypeTree)>) Scan(string root, string path, TextWriter log)
    {
        var references = new List<Reference>();
        var layouts = new List<((string, int), TypeTree)>();
        string name = Path.GetRelativePath(root, path).Replace('\\', '/');
        try
        {
            using var bundle = BundleReader.Open(path);
            foreach (var entry in bundle.Entries)
            {
                string extension = Path.GetExtension(entry.Path).ToLowerInvariant();
                if (extension is not ("" or ".asset" or ".assets")) continue;
                SerializedFile file;
                try { file = SerializedFile.Parse(entry.ReadAllBytes(), entry.Path); }
                catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException)
                {
                    continue; // not a serialized file (resources, assemblies)
                }

                string version = file.UnityVersion.Length == 0 ? bundle.Header.UnityRevision : file.UnityVersion;
                foreach (var t in file.Types)
                    if (t.Tree is { } tree) layouts.Add(((version, t.ClassId), tree));
                string?[] sources = file.Externals.Select(e => Source(e.PathName) ?? Source(e.AssetPath)).ToArray();
                foreach (var e in file.Externals.Where(e => (LooksBuiltin(e.PathName) || LooksBuiltin(e.AssetPath))
                    && Source(e.PathName) is null && Source(e.AssetPath) is null))
                    lock (log) log.WriteLine($"{name}/{entry.Path}: external '{e.PathName}' is not an engine built-in path; skipped");
                if (!sources.Any(s => s != null)) continue;
                foreach (var info in file.Objects.Where(o => o.Type?.Tree is not null))
                {
                    try
                    {
                        Visit(file.ReadObject(info), (ptr, field, type) =>
                        {
                            if (ptr.PathId != 0 && ptr.FileId > 0 && ptr.FileId <= sources.Length && sources[ptr.FileId - 1] is { } source)
                                references.Add(new(name, version, source, ptr.PathId, info.ClassId, field, type));
                        });
                    }
                    catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException or OverflowException or ArgumentException)
                    {
                        lock (log) log.WriteLine($"{name}/{entry.Path} class {info.ClassId} #{info.PathId}: {ex.Message}");
                    }
                }
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException)
        {
            lock (log) log.WriteLine($"{name}: {ex.Message}");
        }

        return (references, layouts);
    }

    /// <summary>Same rule as the player (<see cref="BuiltinShaders.Classify"/>), so the table covers exactly what resolves.</summary>
    internal static string? Source(string? path) => BuiltinShaders.Classify(path) switch
    {
        BuiltinShaders.Source.DefaultResources => "DefaultResources",
        BuiltinShaders.Source.BuiltinExtra => "BuiltinExtra",
        _ => null,
    };

    /// <summary>A path whose file name looks built-in but which the player's rule rejects; reported, never resolved.</summary>
    internal static bool LooksBuiltin(string? path) =>
        path?.Replace('\\', '/').Split('/')[^1].ToLowerInvariant() is "unity default resources" or "unity_builtin_extra";

    private static void Visit(object? value, Action<PPtr, string, string> found, string field = "", string type = "")
    {
        switch (value)
        {
            case PPtr ptr:
                found(ptr, field, type);
                break;
            case TypeTreeObject obj:
                if (obj.ContainsKey("m_FileID") && obj.ContainsKey("m_PathID"))
                    found(TypeTreeDeserializer.ToPPtr(obj), field, obj.TypeName);
                else
                    foreach (var (key, child) in obj) Visit(child, found, key, obj.TypeName);
                break;
            case List<object?> list:
                foreach (var child in list) Visit(child, found, field, type);
                break;
            case List<KeyValuePair<object?, object?>> map:
                foreach (var (key, child) in map) Visit(child, found, key as string ?? field, type);
                break;
        }
    }
}
