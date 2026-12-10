#nullable enable

using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;

namespace Uwp.Runtime.Hosting;

/// <summary>Aggregate counts from the metadata scan. A "UnityEngine" reference is a TypeRef whose root scope is UnityEngine*.</summary>
/// <param name="ScannedAssemblies">Game assemblies whose metadata was scanned.</param>
/// <param name="UnityTypeRefs">TypeRef rows rooted at UnityEngine, summed across assemblies.</param>
/// <param name="MissingTypeRefs">TypeRef rows that the shim does not define.</param>
/// <param name="UnityMemberRefs">MemberRef rows whose parent is a UnityEngine TypeRef.</param>
/// <param name="ResolvedMemberRefs">Those that bind to a matching shim member (name, static/instance, arity, parameter and return types).</param>
/// <param name="MissingMemberRefs">Those that do not bind (includes members of missing types).</param>
/// <param name="GenericInstantiationMemberRefs">MemberRefs on UnityEngine generic instantiations (TypeSpec parents); counted, not checked.</param>
public sealed record ShimBindingCounts(
    int ScannedAssemblies,
    int UnityTypeRefs,
    int MissingTypeRefs,
    int UnityMemberRefs,
    int ResolvedMemberRefs,
    int MissingMemberRefs,
    int GenericInstantiationMemberRefs,
    int StubbedMemberRefs);

/// <summary>A UnityEngine type referenced by game code that the shim does not define.</summary>
public sealed record MissingTypeFinding(string TypeName, int References, IReadOnlyList<string> UsedBy);

/// <summary>A UnityEngine member referenced by game code that does not bind against the shim.</summary>
/// <param name="TypeName">Declaring type as referenced (nested types use '+').</param>
/// <param name="Kind">'method' (includes .ctor/.cctor) or 'field'.</param>
/// <param name="Name">Member name.</param>
/// <param name="Signature">Decoded signature from the game's MemberRef blob.</param>
/// <param name="Reason">Why it failed to bind.</param>
/// <param name="References">Number of MemberRef rows with this shape.</param>
/// <param name="UsedBy">Game assemblies that reference it.</param>
public sealed record MissingMemberFinding(
    string TypeName,
    string Kind,
    string Name,
    string Signature,
    string Reason,
    int References,
    IReadOnlyList<string> UsedBy);

/// <summary>Static metadata comparison of game TypeRefs/MemberRefs against the shim.</summary>
public sealed record ShimBindingReport(
    ShimBindingCounts Counts,
    IReadOnlyList<MissingTypeFinding> MissingTypes,
    IReadOnlyList<MissingMemberFinding> MissingMembers,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> StubbedMembers);

/// <summary>A game method that <see cref="RuntimeHelpers.PrepareMethod(RuntimeMethodHandle)"/> could not prepare.</summary>
/// <param name="Category">shim-missing | missing-non-shim | native-import | platform-unsupported | other.</param>
public sealed record PrepareFailure(string Assembly, string TypeName, string Member, string ExceptionType, string Message, string Category);

/// <summary>Result of forcing JIT/binding on every game method.</summary>
public sealed record PrepareReport(
    int MethodsPrepared,
    int MethodsFailed,
    int TypesSkipped,
    IReadOnlyList<PrepareFailure> Failures,
    IReadOnlyList<string> TypeLoadErrors);

/// <summary>Everything <c>uwp shim-check</c> reports for one bundle.</summary>
public sealed record ShimCheckResult(
    IReadOnlyList<AssemblyResolution> ResolutionLog,
    IReadOnlyList<string> LoadedAssemblies,
    ShimBindingReport Binding,
    PrepareReport Prepare);

/// <summary>
/// Checks a bundle's game assemblies against the UnityEngine shim, in two ways: a static metadata comparison
/// (every UnityEngine TypeRef and MemberRef, matched by reflection on the shim with exact signatures) and a
/// runtime ground-truth pass (<see cref="RuntimeHelpers.PrepareMethod(RuntimeMethodHandle)"/> on every game method).
/// </summary>
public static class ShimBindingChecker
{
    private const BindingFlags AllMembers =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    /// <summary>Loads the bundle's game assemblies in a <see cref="GameAssemblyLoadContext"/> and runs both checks.</summary>
    public static ShimCheckResult Run(IEnumerable<(string Name, byte[] Data)> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        var context = new GameAssemblyLoadContext(entries);

        // The metadata scan reads bytes, so it runs even when a game assembly cannot load (e.g. a missing non-shipped Unity assembly).
        ShimBindingReport binding = CheckMetadata(context.AcceptedBundleImages.Select(i => (i.EntryPath, i.Data)));

        IReadOnlyList<Assembly> assemblies;
        PrepareReport prepare;
        try
        {
            assemblies = context.GameAssemblies;
            prepare = CheckPrepared(assemblies);
        }
        catch (Exception ex) when (ex is FileLoadException or FileNotFoundException or BadImageFormatException or TypeLoadException)
        {
            assemblies = Array.Empty<Assembly>();
            prepare = new PrepareReport(0, 0, 0, Array.Empty<PrepareFailure>(),
                new[] { $"game assemblies did not load: {ex.GetType().Name}: {ex.Message}" });
        }

        return new ShimCheckResult(
            context.ResolutionLog,
            assemblies.Select(a => a.GetName().Name ?? string.Empty).ToList(),
            binding,
            prepare);
    }

    /// <summary>
    /// Scans each managed image's TypeRefs and MemberRefs whose root is UnityEngine and resolves them against
    /// <paramref name="shim"/> (default: the shim assembly) with exact signature matching.
    /// Images that are not valid CLI assemblies are reported in <see cref="ShimBindingReport.Errors"/>.
    /// </summary>
    public static ShimBindingReport CheckMetadata(IEnumerable<(string Name, byte[] Data)> images, Assembly? shim = null, Assembly? uiShim = null)
    {
        ArgumentNullException.ThrowIfNull(images);
        shim ??= GameAssemblyLoadContext.ShimAssembly;
        uiShim ??= GameAssemblyLoadContext.UiShimAssembly;

        var acc = new MetadataAccumulator();
        var errors = new List<string>();
        foreach ((string name, byte[] data) in images)
        {
            try
            {
                ScanAssembly(name, data, shim, uiShim, acc);
            }
            catch (Exception ex) when (ex is BadImageFormatException or InvalidDataException or IOException)
            {
                errors.Add($"{name}: {ex.GetType().Name}: {ex.Message}");
            }
        }

        return acc.ToReport(errors);
    }

    /// <summary>
    /// Calls <see cref="RuntimeHelpers.PrepareMethod(RuntimeMethodHandle)"/> on every non-generic, non-abstract method and
    /// constructor declared by each type. Failures are recorded with the method and the exception; nothing is executed.
    /// </summary>
    public static PrepareReport CheckPrepared(IEnumerable<Assembly> assemblies)
    {
        ArgumentNullException.ThrowIfNull(assemblies);

        int prepared = 0;
        int skipped = 0;
        var failures = new List<PrepareFailure>();
        var typeErrors = new List<string>();

        foreach (Assembly asm in assemblies)
        {
            string asmName = asm.GetName().Name ?? "?";
            var loadErrors = new List<string>();
            foreach (Type type in AssemblyTypes.GetTypesSafe(asm, loadErrors))
            {
                if (type.ContainsGenericParameters)
                {
                    skipped++;
                    continue;
                }

                MethodBase[] members;
                try
                {
                    members = type.GetConstructors(AllMembers | BindingFlags.Static)
                        .Cast<MethodBase>()
                        .Concat(type.GetMethods(AllMembers))
                        .ToArray();
                }
                catch (Exception ex)
                {
                    typeErrors.Add($"{asmName}: {type.FullName}: reflection failed: {ex.GetType().Name}: {ex.Message}");
                    continue;
                }

                foreach (MethodBase member in members)
                {
                    if (member.ContainsGenericParameters || member.IsAbstract)
                    {
                        continue;
                    }

                    try
                    {
                        RuntimeHelpers.PrepareMethod(member.MethodHandle);
                        prepared++;
                    }
                    catch (Exception ex)
                    {
                        failures.Add(new PrepareFailure(
                            asmName, type.FullName ?? type.Name, Describe(member),
                            ex.GetType().Name, ex.Message, Classify(ex)));
                    }
                }
            }

            typeErrors.AddRange(loadErrors.Select(e => $"{asmName}: {e}"));
        }

        return new PrepareReport(prepared, failures.Count, skipped, failures, typeErrors);
    }

    // ---------------------------------------------------------------------
    // Metadata scan
    // ---------------------------------------------------------------------

    private sealed class MetadataAccumulator
    {
        public int Scanned;
        public int UnityTypeRefs;
        public int MissingTypeRefs;
        public int UnityMemberRefs;
        public int ResolvedMemberRefs;
        public int MissingMemberRefs;
        public int GenericInstantiationMemberRefs;
        public int StubbedMemberRefs;
        public readonly SortedSet<string> StubbedMembers = new(StringComparer.Ordinal);

        public readonly Dictionary<string, (int Refs, SortedSet<string> Users)> MissingTypes = new(StringComparer.Ordinal);
        public readonly Dictionary<(string Type, string Kind, string Name, string Sig), (string Reason, int Refs, SortedSet<string> Users)> MissingMembers = new();

        public void AddMissingType(string typeName, string assembly)
        {
            if (!MissingTypes.TryGetValue(typeName, out var entry))
            {
                entry = (0, new SortedSet<string>(StringComparer.Ordinal));
            }

            MissingTypes[typeName] = (entry.Refs + 1, entry.Users);
            entry.Users.Add(assembly);
        }

        public void AddMissingMember(string type, string kind, string name, string sig, string reason, string assembly)
        {
            var key = (type, kind, name, sig);
            if (!MissingMembers.TryGetValue(key, out var entry))
            {
                entry = (reason, 0, new SortedSet<string>(StringComparer.Ordinal));
            }

            MissingMembers[key] = (entry.Reason, entry.Refs + 1, entry.Users);
            entry.Users.Add(assembly);
            MissingMemberRefs++;
        }

        public ShimBindingReport ToReport(List<string> errors)
        {
            var counts = new ShimBindingCounts(
                Scanned, UnityTypeRefs, MissingTypeRefs, UnityMemberRefs,
                ResolvedMemberRefs, MissingMemberRefs, GenericInstantiationMemberRefs, StubbedMemberRefs);

            var types = MissingTypes
                .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => new MissingTypeFinding(kv.Key, kv.Value.Refs, kv.Value.Users.ToList()))
                .ToList();

            var members = MissingMembers
                .OrderBy(kv => kv.Key.Type, StringComparer.Ordinal)
                .ThenBy(kv => kv.Key.Kind, StringComparer.Ordinal)
                .ThenBy(kv => kv.Key.Name, StringComparer.Ordinal)
                .ThenBy(kv => kv.Key.Sig, StringComparer.Ordinal)
                .Select(kv => new MissingMemberFinding(
                    kv.Key.Type, kv.Key.Kind, kv.Key.Name, kv.Key.Sig,
                    kv.Value.Reason, kv.Value.Refs, kv.Value.Users.ToList()))
                .ToList();

            return new ShimBindingReport(counts, types, members, errors, StubbedMembers.ToArray());
        }
    }

    private static void ScanAssembly(string entryName, byte[] data, Assembly shim, Assembly uiShim, MetadataAccumulator acc)
    {
        using var stream = new MemoryStream(data, writable: false);
        using var pe = new PEReader(stream);
        if (!pe.HasMetadata)
        {
            throw new InvalidDataException("no CLI metadata");
        }

        MetadataReader md = pe.GetMetadataReader();
        string asmName = md.IsAssembly ? md.GetString(md.GetAssemblyDefinition().Name) : entryName;
        acc.Scanned++;

        var provider = new SignatureNames();
        var typeTargets = new Dictionary<TypeReferenceHandle, (string FullName, Type? Target)>();

        foreach (TypeReferenceHandle handle in md.TypeReferences)
        {
            TypeReference tr = md.GetTypeReference(handle);
            string? root = RootAssemblyName(md, tr.ResolutionScope);
            if (root is null || !IsUnityName(root))
            {
                continue;
            }

            string full = MdNames.FullTypeName(md, handle);
            Type? target = ResolveShimType(root == GameAssemblyLoadContext.UiAssemblyName ? uiShim : shim, full);
            acc.UnityTypeRefs++;
            if (target is null)
            {
                acc.MissingTypeRefs++;
                acc.AddMissingType(full, asmName);
            }

            typeTargets[handle] = (full, target);
        }

        foreach (MemberReferenceHandle handle in md.MemberReferences)
        {
            MemberReference mr = md.GetMemberReference(handle);
            if (mr.Parent.Kind == HandleKind.TypeSpecification)
            {
                // Members of UnityEngine generic instantiations need generic-argument substitution; counted, not checked.
                if (IsUnityGenericInstantiation(md, (TypeSpecificationHandle)mr.Parent))
                {
                    acc.GenericInstantiationMemberRefs++;
                }

                continue;
            }

            if (mr.Parent.Kind != HandleKind.TypeReference)
            {
                continue;
            }

            var parent = (TypeReferenceHandle)mr.Parent;
            if (!typeTargets.TryGetValue(parent, out var target))
            {
                continue; // parent is not a UnityEngine type
            }

            acc.UnityMemberRefs++;
            string member = md.GetString(mr.Name);
            if (mr.GetKind() == MemberReferenceKind.Method)
            {
                MethodSig sig = DecodeMethod(mr, provider);
                MemberMatch match = MatchMethod(target.Target, target.FullName, member, sig);
                Record(acc, match, target.FullName, "method", member, DescribeGameMethod(target.FullName, member, sig), asmName);
            }
            else
            {
                string fieldType = mr.DecodeFieldSignature(provider, null);
                MemberMatch match = MatchField(target.Target, target.FullName, member, fieldType);
                Record(acc, match, target.FullName, "field", member, $"{fieldType} {target.FullName}::{member}", asmName);
            }
        }
    }

    /// <summary>True if a TypeSpec is <c>UnityEngine.X&lt;...&gt;</c> (a GENERICINST whose generic type is a UnityEngine TypeRef).</summary>
    private static bool IsUnityGenericInstantiation(MetadataReader md, TypeSpecificationHandle handle)
    {
        try
        {
            BlobReader blob = md.GetBlobReader(md.GetTypeSpecification(handle).Signature);
            if (blob.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance)
            {
                return false;
            }

            blob.ReadSignatureTypeCode(); // CLASS or VALUETYPE
            EntityHandle generic = blob.ReadTypeHandle();
            if (generic.Kind == HandleKind.TypeReference)
            {
                string? root = RootAssemblyName(md, md.GetTypeReference((TypeReferenceHandle)generic).ResolutionScope);
                return root is not null && IsUnityName(root);
            }

            return false;
        }
        catch (BadImageFormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// Buckets a PrepareMethod failure: <c>shim-missing</c> (the message names a UnityEngine member or type),
    /// <c>missing-non-shim</c> (other missing member/type, e.g. a host BCL API absent on .NET 10),
    /// <c>native-import</c> (P/Invoke target not found), <c>platform-unsupported</c>, or <c>other</c>.
    /// </summary>
    private static string Classify(Exception ex) => ex switch
    {
        // EntryPointNotFoundException derives from TypeLoadException, so it must be matched first.
        DllNotFoundException or EntryPointNotFoundException => "native-import",
        MissingMethodException or MissingFieldException or TypeLoadException or MissingMemberException =>
            ex.Message.Contains("UnityEngine", StringComparison.Ordinal) ? "shim-missing" : "missing-non-shim",
        PlatformNotSupportedException => "platform-unsupported",
        _ => "other",
    };

    private static void Record(MetadataAccumulator acc, MemberMatch match, string typeName, string kind, string member, string sig, string asmName)
    {
        if (match.Resolved)
        {
            acc.ResolvedMemberRefs++;
            if (match.Stubbed)
            {
                acc.StubbedMemberRefs++;
                acc.StubbedMembers.Add(sig);
            }
        }
        else
        {
            acc.AddMissingMember(typeName, kind, member, sig, match.Reason, asmName);
        }
    }

    private readonly record struct MemberMatch(bool Resolved, string Reason, bool Stubbed = false)
    {
        public static MemberMatch Bound(MemberInfo member) =>
            new(true, "bound", member.IsDefined(typeof(UnityEngine.ApiStubAttribute), inherit: false));
    }

    private static MemberMatch MatchMethod(Type? target, string typeName, string name, MethodSig sig)
    {
        if (target is null)
        {
            return new MemberMatch(false, "type missing from shim");
        }

        try
        {
            bool isCtor = name is ".ctor" or ".cctor";
            var sameName = new List<MethodBase>();
            for (Type? cur = target; cur is not null; cur = isCtor ? null : cur.BaseType)
            {
                if (isCtor)
                {
                    sameName.AddRange(cur.GetConstructors(AllMembers | BindingFlags.Static).Where(c => c.IsStatic == (name == ".cctor")));
                }
                else
                {
                    sameName.AddRange(cur.GetMethods(AllMembers).Where(m => m.Name == name));
                }
            }

            foreach (MethodBase candidate in sameName)
            {
                if (SafeSignatureMatches(candidate, sig))
                {
                    return IsAccessible(candidate)
                        ? MemberMatch.Bound(candidate)
                        : new MemberMatch(false, "found in shim but not accessible: " + ShimMethodSig(candidate));
                }
            }

            if (sameName.Count == 0)
            {
                return new MemberMatch(false, $"no method named '{name}' on {typeName} or its base classes");
            }

            return new MemberMatch(false, "signature mismatch; shim has: " +
                string.Join(" | ", sameName.Take(3).Select(ShimMethodSig)));
        }
        catch (Exception ex) when (ex is TypeLoadException or MissingMemberException or BadImageFormatException or FileNotFoundException)
        {
            return new MemberMatch(false, $"shim type could not be reflected: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// A shim signature can mention a type the shim does not define (e.g. a Unity 2.x-era member on a stub type);
    /// reflecting its parameter or return types then throws. Such candidates simply do not match.
    /// </summary>
    private static bool SafeSignatureMatches(MethodBase candidate, MethodSig sig)
    {
        try
        {
            return SignatureMatches(candidate, sig);
        }
        catch (TypeLoadException)
        {
            return false;
        }
    }

    private static MemberMatch MatchField(Type? target, string typeName, string name, string fieldType)
    {
        if (target is null)
        {
            return new MemberMatch(false, "type missing from shim");
        }

        try
        {
            var sameName = new List<FieldInfo>();
            for (Type? cur = target; cur is not null; cur = cur.BaseType)
            {
                sameName.AddRange(cur.GetFields(AllMembers).Where(f => f.Name == name));
            }

            foreach (FieldInfo candidate in sameName)
            {
                if (SafeFieldTypeIs(candidate, fieldType))
                {
                    return IsAccessible(candidate)
                        ? MemberMatch.Bound(candidate)
                        : new MemberMatch(false, "found in shim but not accessible");
                }
            }

            if (sameName.Count == 0)
            {
                return new MemberMatch(false, $"no field named '{name}' on {typeName} or its base classes");
            }

            return new MemberMatch(false, "type mismatch; shim has: " +
                string.Join(" | ", sameName.Take(3).Select(f => Canon(f.FieldType))));
        }
        catch (Exception ex) when (ex is TypeLoadException or MissingMemberException or BadImageFormatException or FileNotFoundException)
        {
            return new MemberMatch(false, $"shim type could not be reflected: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static bool SafeFieldTypeIs(FieldInfo candidate, string fieldType)
    {
        try
        {
            return Canon(candidate.FieldType) == fieldType;
        }
        catch (TypeLoadException)
        {
            return false;
        }
    }

    private static bool SignatureMatches(MethodBase candidate, MethodSig sig)
    {
        if ((!candidate.IsStatic) != sig.Instance)
        {
            return false;
        }

        int arity = candidate.IsGenericMethodDefinition ? candidate.GetGenericArguments().Length : 0;
        if (arity != sig.Arity)
        {
            return false;
        }

        ParameterInfo[] parameters = candidate.GetParameters();
        if (parameters.Length != sig.Parameters.Count)
        {
            return false;
        }

        for (int i = 0; i < parameters.Length; i++)
        {
            if (Canon(parameters[i].ParameterType) != sig.Parameters[i])
            {
                return false;
            }
        }

        return ReturnTypeOf(candidate) == sig.Return;
    }

    private static string ReturnTypeOf(MethodBase m) =>
        m is MethodInfo mi ? Canon(mi.ReturnType) : "System.Void";

    private static bool IsAccessible(MemberInfo m) => m switch
    {
        MethodBase mb => mb.IsPublic || mb.IsFamily || mb.IsFamilyOrAssembly,
        FieldInfo f => f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly,
        _ => true,
    };

    private static string ShimMethodSig(MethodBase m)
    {
        try
        {
            int arity = m.IsGenericMethodDefinition ? m.GetGenericArguments().Length : 0;
            return FormatSig(!m.IsStatic, ReturnTypeOf(m), m.GetParameters().Select(p => Canon(p.ParameterType)).ToList(), arity, m.DeclaringType?.FullName ?? "?", m.Name);
        }
        catch (TypeLoadException)
        {
            return $"{(m.IsStatic ? "static" : "instance")} {m.DeclaringType?.FullName ?? "?"}::{m.Name}(<signature names a type the shim lacks>)";
        }
    }

    private static string DescribeGameMethod(string typeName, string name, MethodSig sig) =>
        FormatSig(sig.Instance, sig.Return, sig.Parameters, sig.Arity, typeName, name);

    private static string FormatSig(bool instance, string ret, IEnumerable<string> parameters, int arity, string typeName, string name)
    {
        string gen = arity > 0 ? $"<{arity}>" : string.Empty;
        return $"{(instance ? "instance " : "static ")}{ret} {typeName}::{name}{gen}({string.Join(", ", parameters)})";
    }

    private static string Describe(MethodBase m) => ShimMethodSig(m);

    private static Type? ResolveShimType(Assembly shim, string fullName)
    {
        try
        {
            return shim.GetType(fullName, throwOnError: false, ignoreCase: false);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static bool IsUnityName(string name) =>
        name == "UnityEngine" || name.StartsWith("UnityEngine.", StringComparison.Ordinal);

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

    private static MethodSig DecodeMethod(MemberReference mr, SignatureNames provider)
    {
        MethodSignature<string> sig = mr.DecodeMethodSignature(provider, null);
        return new MethodSig(
            sig.Header.IsInstance,
            sig.GenericParameterCount,
            sig.ReturnType,
            sig.ParameterTypes.ToList());
    }

    private sealed record MethodSig(bool Instance, int Arity, string Return, IReadOnlyList<string> Parameters);

    /// <summary>
    /// Canonical type spelling shared by the metadata side and the reflection side:
    /// <c>System.String</c>, <c>X[]</c>, <c>X&amp;</c>, <c>X*</c>, <c>!n</c> (type param), <c>!!n</c> (method param),
    /// <c>Def`n&lt;A,B&gt;</c> (instantiation), nested types with '+'.
    /// </summary>
    internal static string Canon(Type t)
    {
        if (t.IsByRef)
        {
            return Canon(t.GetElementType()!) + "&";
        }

        if (t.IsPointer)
        {
            return Canon(t.GetElementType()!) + "*";
        }

        if (t.IsArray)
        {
            int rank = t.GetArrayRank();
            return Canon(t.GetElementType()!) + (rank == 1 ? "[]" : "[" + new string(',', rank - 1) + "]");
        }

        if (t.IsGenericParameter)
        {
            return (t.DeclaringMethod is not null ? "!!" : "!") + t.GenericParameterPosition;
        }

        if (t.IsGenericType && !t.IsGenericTypeDefinition)
        {
            return Canon(t.GetGenericTypeDefinition()) + "<" + string.Join(",", t.GetGenericArguments().Select(Canon)) + ">";
        }

        return t.FullName ?? t.Name;
    }

    /// <summary>Decodes ECMA-335 signature blobs into the canonical spelling used by <see cref="Canon"/>.</summary>
    private sealed class SignatureNames : ISignatureTypeProvider<string, object?>
    {
        public string GetArrayType(string elementType, ArrayShape shape) =>
            elementType + (shape.Rank == 1 ? "[]" : "[" + new string(',', shape.Rank - 1) + "]");

        public string GetByReferenceType(string elementType) => elementType + "&";

        public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) =>
            genericType + "<" + string.Join(",", typeArguments) + ">";

        public string GetGenericMethodParameter(object? genericContext, int index) => "!!" + index;

        public string GetGenericTypeParameter(object? genericContext, int index) => "!" + index;

        public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;

        public string GetPinnedType(string elementType) => elementType;

        public string GetPointerType(string elementType) => elementType + "*";

        public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr";

        public string GetSZArrayType(string elementType) => elementType + "[]";

        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) =>
            MdNames.FullTypeName(reader, handle);

        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) =>
            MdNames.FullTypeName(reader, handle);

        public string GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind) =>
            reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);

        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode switch
        {
            PrimitiveTypeCode.Boolean => "System.Boolean",
            PrimitiveTypeCode.Char => "System.Char",
            PrimitiveTypeCode.SByte => "System.SByte",
            PrimitiveTypeCode.Byte => "System.Byte",
            PrimitiveTypeCode.Int16 => "System.Int16",
            PrimitiveTypeCode.UInt16 => "System.UInt16",
            PrimitiveTypeCode.Int32 => "System.Int32",
            PrimitiveTypeCode.UInt32 => "System.UInt32",
            PrimitiveTypeCode.Int64 => "System.Int64",
            PrimitiveTypeCode.UInt64 => "System.UInt64",
            PrimitiveTypeCode.Single => "System.Single",
            PrimitiveTypeCode.Double => "System.Double",
            PrimitiveTypeCode.String => "System.String",
            PrimitiveTypeCode.Object => "System.Object",
            PrimitiveTypeCode.IntPtr => "System.IntPtr",
            PrimitiveTypeCode.UIntPtr => "System.UIntPtr",
            PrimitiveTypeCode.TypedReference => "System.TypedReference",
            PrimitiveTypeCode.Void => "System.Void",
            _ => typeCode.ToString(),
        };
    }

    /// <summary>Metadata type-name helpers (nested types joined with '+').</summary>
    private static class MdNames
    {
        public static string FullTypeName(MetadataReader reader, TypeReferenceHandle handle)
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

        public static string FullTypeName(MetadataReader reader, TypeDefinitionHandle handle)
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
    }
}
