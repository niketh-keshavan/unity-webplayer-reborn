#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Uwp.Formats.Managed;

/// <summary>
/// One UnityEngine member referenced by the game's assemblies.
/// </summary>
/// <param name="Name">Member name (e.g. <c>Log</c>, <c>get_transform</c>, or a field name).</param>
/// <param name="Kind">Either <c>method</c> or <c>field</c>.</param>
/// <param name="Arity">Parameter count for methods; <c>null</c> for fields.</param>
/// <param name="UsedBy">Names of game assemblies that reference this member, sorted.</param>
public sealed record ApiMemberUsage(string Name, string Kind, int? Arity, IReadOnlyList<string> UsedBy);

/// <summary>
/// A UnityEngine type referenced by the game's assemblies, with the members used on it.
/// </summary>
/// <param name="FullName">Fully qualified type name (nested types use '+').</param>
/// <param name="Assembly">Assembly the type is referenced from (e.g. <c>UnityEngine.CoreModule</c>).</param>
/// <param name="Members">Referenced members, sorted by kind then name.</param>
public sealed record ApiTypeUsage(string FullName, string Assembly, IReadOnlyList<ApiMemberUsage> Members);

/// <summary>
/// An assembly referenced by one of the audited assemblies.
/// </summary>
public sealed record AssemblyReferenceInfo(string Name, string Version, IReadOnlyList<string> UsedBy);

/// <summary>
/// Result of auditing a set of managed assemblies for UnityEngine API usage.
/// </summary>
public sealed record ApiAuditReport(
    IReadOnlyList<string> AuditedAssemblies,
    IReadOnlyList<string> SkippedAssemblies,
    IReadOnlyList<ApiTypeUsage> UnityEngineTypes,
    IReadOnlyList<AssemblyReferenceInfo> ReferencedAssemblies,
    IReadOnlyList<string> MonoBehaviourTypes);

/// <summary>
/// Scans managed (.NET) assemblies with System.Reflection.Metadata and reports which
/// UnityEngine types and members they reference. Nothing is executed or loaded.
/// </summary>
public static class ApiAuditor
{
    private const string MonoBehaviourFullName = "UnityEngine.MonoBehaviour";

    private sealed class AssemblySummary
    {
        public required string Name { get; init; }
        public List<(string Type, string Assembly)> UnityTypes { get; } = new();
        public List<(string Type, string Member, string Kind, int? Arity)> UnityMembers { get; } = new();
        public List<(string Name, string Version)> AssemblyRefs { get; } = new();

        /// <summary>Game type full name -> base type full name (TypeRef/TypeDef base, or null if unresolvable).</summary>
        public List<(string Type, string? BaseType)> TypeBases { get; } = new();
    }

    /// <summary>
    /// Audits the given assemblies. Entries that are not valid PE/CLI images are reported in
    /// <see cref="ApiAuditReport.SkippedAssemblies"/> rather than causing an exception.
    /// </summary>
    public static ApiAuditReport Audit(IEnumerable<(string name, byte[] data)> assemblies)
    {
        ArgumentNullException.ThrowIfNull(assemblies);

        var audited = new List<string>();
        var skipped = new List<string>();
        var summaries = new List<AssemblySummary>();

        foreach (var (name, data) in assemblies)
        {
            AssemblySummary? summary = TrySummarize(name, data, out string? skipReason);
            if (summary is null)
            {
                skipped.Add($"{name} ({skipReason})");
                continue;
            }

            audited.Add(name);
            summaries.Add(summary);
        }

        // Aggregate UnityEngine types and members.
        var typeMap = new SortedDictionary<string, (string Assembly, SortedDictionary<(string Kind, string Name, int? Arity), SortedSet<string>> Members)>(StringComparer.Ordinal);
        foreach (AssemblySummary s in summaries)
        {
            foreach (var (type, asm) in s.UnityTypes)
            {
                if (!typeMap.TryGetValue(type, out var entry))
                {
                    entry = (asm, new SortedDictionary<(string, string, int?), SortedSet<string>>(
                        Comparer<(string Kind, string Name, int? Arity)>.Create(CompareMember)));
                    typeMap[type] = entry;
                }
            }

            foreach (var (type, member, kind, arity) in s.UnityMembers)
            {
                if (!typeMap.TryGetValue(type, out var entry))
                {
                    entry = ("UnknownUnityEngine", new SortedDictionary<(string, string, int?), SortedSet<string>>(
                        Comparer<(string Kind, string Name, int? Arity)>.Create(CompareMember)));
                    typeMap[type] = entry;
                }

                var key = (kind, member, arity);
                if (!entry.Members.TryGetValue(key, out var users))
                {
                    users = new SortedSet<string>(StringComparer.Ordinal);
                    entry.Members[key] = users;
                }

                users.Add(s.Name);
            }
        }

        var unityTypes = typeMap
            .Select(kv => new ApiTypeUsage(
                kv.Key,
                kv.Value.Assembly,
                kv.Value.Members
                    .Select(m => new ApiMemberUsage(m.Key.Name, m.Key.Kind, m.Key.Arity, m.Value.ToList()))
                    .ToList()))
            .ToList();

        // Referenced assemblies with versions.
        var refMap = new SortedDictionary<string, (string Version, SortedSet<string> Users)>(StringComparer.Ordinal);
        foreach (AssemblySummary s in summaries)
        {
            foreach (var (name, version) in s.AssemblyRefs)
            {
                string key = $"{name} {version}";
                if (!refMap.TryGetValue(key, out var r))
                {
                    r = (version, new SortedSet<string>(StringComparer.Ordinal));
                    refMap[key] = r;
                }

                r.Users.Add(s.Name);
            }
        }

        var referenced = refMap
            .Select(kv => new AssemblyReferenceInfo(
                kv.Key[..kv.Key.LastIndexOf(' ')],
                kv.Value.Version,
                kv.Value.Users.ToList()))
            .ToList();

        // MonoBehaviour-derived game types: resolve base chains across all audited assemblies by name.
        var baseOf = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (AssemblySummary s in summaries)
        {
            foreach (var (type, baseType) in s.TypeBases)
            {
                baseOf.TryAdd(type, baseType);
            }
        }

        var monoBehaviours = new SortedSet<string>(StringComparer.Ordinal);
        foreach (AssemblySummary s in summaries)
        {
            foreach (var (type, _) in s.TypeBases)
            {
                if (DerivesFromMonoBehaviour(type, baseOf))
                {
                    monoBehaviours.Add(type);
                }
            }
        }

        return new ApiAuditReport(
            audited,
            skipped,
            unityTypes,
            referenced,
            monoBehaviours.ToList());
    }

    private static bool DerivesFromMonoBehaviour(string type, Dictionary<string, string?> baseOf)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        string? current = type;
        while (current is not null && visited.Add(current))
        {
            if (current == MonoBehaviourFullName)
            {
                return type != MonoBehaviourFullName;
            }

            current = baseOf.TryGetValue(current, out string? next) ? next : null;
        }

        return false;
    }

    private static int CompareMember((string Kind, string Name, int? Arity) a, (string Kind, string Name, int? Arity) b)
    {
        int c = string.CompareOrdinal(a.Kind, b.Kind);
        if (c != 0) return c;
        c = string.CompareOrdinal(a.Name, b.Name);
        if (c != 0) return c;
        return Nullable.Compare(a.Arity, b.Arity);
    }

    private static AssemblySummary? TrySummarize(string name, byte[] data, out string? skipReason)
    {
        skipReason = null;
        if (data is null || data.Length < 64)
        {
            skipReason = "too small to be a PE image";
            return null;
        }

        try
        {
            using var stream = new MemoryStream(data, writable: false);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata)
            {
                skipReason = "no CLI metadata";
                return null;
            }

            MetadataReader reader = pe.GetMetadataReader();
            return Summarize(name, reader);
        }
        catch (BadImageFormatException ex)
        {
            skipReason = $"invalid image: {ex.Message}";
            return null;
        }
    }

    /// <summary>Finds TypeRefs rooted at the UnityEngine assembly family, including nested types.</summary>
    public static IEnumerable<(TypeReferenceHandle Handle, string FullName, string Assembly)> UnityTypeReferences(MetadataReader reader)
    {
        foreach (TypeReferenceHandle handle in reader.TypeReferences)
        {
            TypeReference tr = reader.GetTypeReference(handle);
            string? root = RootAssemblyName(reader, tr.ResolutionScope);
            if (root is not null && IsUnityEngineAssembly(root))
                yield return (handle, FullTypeName(reader, handle), root);
        }
    }

    private static AssemblySummary Summarize(string name, MetadataReader reader)
    {
        var summary = new AssemblySummary { Name = name };

        foreach (AssemblyReferenceHandle handle in reader.AssemblyReferences)
        {
            AssemblyReference asm = reader.GetAssemblyReference(handle);
            summary.AssemblyRefs.Add((reader.GetString(asm.Name), asm.Version.ToString()));
        }

        foreach (var (_, fullName, assembly) in UnityTypeReferences(reader))
            summary.UnityTypes.Add((fullName, assembly));

        foreach (MemberReferenceHandle handle in reader.MemberReferences)
        {
            MemberReference mr = reader.GetMemberReference(handle);
            if (mr.Parent.Kind != HandleKind.TypeReference)
            {
                continue;
            }

            var parent = (TypeReferenceHandle)mr.Parent;
            TypeReference tr = reader.GetTypeReference(parent);
            string? root = RootAssemblyName(reader, tr.ResolutionScope);
            if (root is null || !IsUnityEngineAssembly(root))
            {
                continue;
            }

            string member = reader.GetString(mr.Name);
            if (mr.GetKind() == MemberReferenceKind.Method)
            {
                int? arity = MethodArity(reader, mr.Signature);
                summary.UnityMembers.Add((FullTypeName(reader, parent), member, "method", arity));
            }
            else
            {
                summary.UnityMembers.Add((FullTypeName(reader, parent), member, "field", null));
            }
        }

        foreach (TypeDefinitionHandle handle in reader.TypeDefinitions)
        {
            TypeDefinition td = reader.GetTypeDefinition(handle);
            string fullName = FullTypeName(reader, handle);
            summary.TypeBases.Add((fullName, BaseTypeName(reader, td.BaseType)));
        }

        return summary;
    }

    private static string? BaseTypeName(MetadataReader reader, EntityHandle baseType)
    {
        if (baseType.IsNil)
        {
            return null;
        }

        switch (baseType.Kind)
        {
            case HandleKind.TypeDefinition:
                return FullTypeName(reader, (TypeDefinitionHandle)baseType);
            case HandleKind.TypeReference:
                return FullTypeName(reader, (TypeReferenceHandle)baseType);
            default:
                // Generic instantiations (TypeSpec) are not resolved.
                return null;
        }
    }

    /// <summary>
    /// Returns the root assembly name for a resolution scope, or null if it cannot be determined.
    /// </summary>
    private static string? RootAssemblyName(MetadataReader reader, EntityHandle scope)
    {
        for (int depth = 0; depth < 64 && !scope.IsNil; depth++)
        {
            switch (scope.Kind)
            {
                case HandleKind.AssemblyReference:
                    return reader.GetString(reader.GetAssemblyReference((AssemblyReferenceHandle)scope).Name);
                case HandleKind.TypeReference:
                    scope = reader.GetTypeReference((TypeReferenceHandle)scope).ResolutionScope;
                    break;
                default:
                    return null;
            }
        }

        return null;
    }

    private static bool IsUnityEngineAssembly(string name) =>
        string.Equals(name, "UnityEngine", StringComparison.Ordinal) ||
        name.StartsWith("UnityEngine.", StringComparison.Ordinal);

    private static string FullTypeName(MetadataReader reader, TypeReferenceHandle handle)
    {
        TypeReference tr = reader.GetTypeReference(handle);
        string name = reader.GetString(tr.Name);
        if (tr.ResolutionScope.Kind == HandleKind.TypeReference)
        {
            return FullTypeName(reader, (TypeReferenceHandle)tr.ResolutionScope) + "+" + name;
        }

        string ns = reader.GetString(tr.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    private static string FullTypeName(MetadataReader reader, TypeDefinitionHandle handle)
    {
        TypeDefinition td = reader.GetTypeDefinition(handle);
        string name = reader.GetString(td.Name);
        TypeDefinitionHandle declaring = td.GetDeclaringType();
        if (!declaring.IsNil)
        {
            return FullTypeName(reader, declaring) + "+" + name;
        }

        string ns = reader.GetString(td.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }

    /// <summary>
    /// Reads the parameter count from a method signature blob, or null if the blob is malformed.
    /// </summary>
    private static int? MethodArity(MetadataReader reader, BlobHandle signature)
    {
        try
        {
            BlobReader blob = reader.GetBlobReader(signature);
            byte header = blob.ReadByte();
            const byte GenericFlag = 0x10;
            if ((header & GenericFlag) != 0)
            {
                blob.ReadCompressedInteger(); // generic parameter count
            }

            return blob.ReadCompressedInteger();
        }
        catch (BadImageFormatException)
        {
            return null;
        }
    }
}
