using System.Globalization;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Uwp.Formats.Bundle;
using Uwp.Formats.Managed;

namespace Uwp.ApiGen;

internal sealed record RuntimeApi(string Version, long Rank, Dictionary<string, ApiType> Types)
{
    internal static RuntimeApi Read(string path, string root)
    {
        var types = AssemblyMetadata.Read(path, out var assemblyVersion);
        string? version = null;
        string? directory = Path.GetDirectoryName(path);
        while (directory is not null)
        {
            string plist = Path.Combine(directory, "info.plist");
            if (File.Exists(plist))
            {
                var values = XDocument.Load(plist).Root?.Element("dict")?.Elements().ToList();
                version = values?.FirstOrDefault(e => e.Name.LocalName == "key" && e.Value == "CFBundleVersion")
                    ?.ElementsAfterSelf().FirstOrDefault()?.Value;
                if (version is not null) break;
            }
            if (directory == root) break;
            directory = Path.GetDirectoryName(directory);
        }
        version ??= assemblyVersion.ToString();
        return new RuntimeApi(version, VersionRank(version), types);
    }

    internal static long VersionRank(string value)
    {
        var m = Regex.Match(value, @"(\d+)\.(\d+)\.(\d+)(?:([abfp])(\d+))?");
        if (!m.Success) return 0;
        long Number(int group) => long.TryParse(m.Groups[group].Value, CultureInfo.InvariantCulture, out long n) ? n : 0;
        int stage = m.Groups[4].Value switch { "a" => 1, "b" => 2, "p" => 4, _ => 3 };
        return ((((Number(1) * 1000) + Number(2)) * 1000 + Number(3)) * 10 + stage) * 1000 + Number(5);
    }
}

internal sealed class References
{
    internal SortedSet<string> Types { get; } = new(StringComparer.Ordinal);
    internal Dictionary<(string Type, bool Field, string Key), long> Members { get; } = new();
    internal SortedSet<string> Skipped { get; } = new(StringComparer.Ordinal);
    internal int Bundles { get; private set; }

    internal static References ReadBundles(string directory)
    {
        var result = new References();
        foreach (string path in Directory.EnumerateFiles(directory, "*.unity3d", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            result.Bundles++;
            string name = Path.GetFileName(path);
            try
            {
                using var bundle = BundleReader.Open(path);
                long rank = RuntimeApi.VersionRank(bundle.Header.UnityRevision);
                foreach (var entry in bundle.Entries.Where(e => IsGameDll(e.Path)))
                {
                    try
                    {
                        using var stream = entry.OpenStream();
                        result.ReadAssembly(stream, rank);
                    }
                    catch (BadImageFormatException)
                    {
                        result.Skipped.Add($"{name}: {entry.Path} is not a valid managed image");
                    }
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or EndOfStreamException)
            {
                result.Skipped.Add($"{name}: {ex.GetType().Name}: {ex.Message}");
            }
        }
        return result;
    }

    private static bool IsGameDll(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path.Replace('\\', '/'));
        return path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
            !name.StartsWith("UnityEngine", StringComparison.OrdinalIgnoreCase) &&
            !name.Equals("mscorlib", StringComparison.OrdinalIgnoreCase) &&
            !name.Equals("System", StringComparison.OrdinalIgnoreCase) &&
            !name.StartsWith("System.", StringComparison.OrdinalIgnoreCase);
    }

    internal void ReadAssembly(Stream stream, long rank)
    {
        using var pe = new PEReader(stream, PEStreamOptions.LeaveOpen);
        if (!pe.HasMetadata) throw new BadImageFormatException("No CLI metadata");
        var md = pe.GetMetadataReader();
        var allTypes = ApiAuditor.UnityTypeReferences(md)
            .Where(t => t.Assembly != "UnityEngine.UI")
            .ToDictionary(t => t.Handle, t => t.FullName);
        Types.UnionWith(allTypes.Values);
        foreach (var handle in md.MemberReferences)
        {
            var member = md.GetMemberReference(handle);
            var parent = member.Parent;
            if (parent.Kind == HandleKind.TypeSpecification)
            {
                var spec = md.GetBlobReader(md.GetTypeSpecification((TypeSpecificationHandle)parent).Signature);
                if (spec.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance) continue;
                _ = spec.ReadSignatureTypeCode();
                parent = spec.ReadTypeHandle();
            }
            if (parent.Kind != HandleKind.TypeReference || !allTypes.TryGetValue((TypeReferenceHandle)parent, out var type)) continue;
            string name = md.GetString(member.Name);
            bool field = member.GetKind() == MemberReferenceKind.Field;
            string key;
            if (field)
            {
                key = $"{member.DecodeFieldSignature(Signatures.Instance, null)} {name}";
            }
            else
            {
                var sig = member.DecodeMethodSignature(Signatures.Instance, null);
                key = $"{(sig.Header.IsInstance ? "instance" : "static")} {sig.ReturnType} {name}`{sig.GenericParameterCount}({string.Join(",", sig.ParameterTypes)})";
            }
            var id = (type, field, key);
            Members[id] = Math.Max(Members.GetValueOrDefault(id), rank);
        }
    }
}
