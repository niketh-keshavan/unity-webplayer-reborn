#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Text;

namespace Uwp.Runtime.Hosting;

/// <summary>What the load context decided for one assembly request or bundle entry.</summary>
public enum AssemblyResolutionDecision
{
    /// <summary>UnityEngine / UnityEngine.* resolved to the UnityEngine shim (default context).</summary>
    ShimAlias,

    /// <summary>mscorlib / System* / netstandard resolved to the host framework (version ignored).</summary>
    HostBcl,

    /// <summary>A host-framework name was requested but the host has no such assembly.</summary>
    HostBclMissing,

    /// <summary>A bundle-provided assembly was loaded into this context from its bytes.</summary>
    BundleLoaded,

    /// <summary>A bundle-provided assembly matched but failed to load (bad image, I/O).</summary>
    BundleLoadFailed,

    /// <summary>A bundle entry sits on the denylist and was never loaded from the bundle.</summary>
    BundleDenied,

    /// <summary>
    /// A bundle assembly was rewritten by <see cref="BindingRewriter"/> to replace delegate async members, AppDomainSetup
    /// accessors or <c>__Internal</c> P/Invokes. The reason field lists the changes.
    /// </summary>
    BindingRewritten,

    /// <summary>A bundle assembly could not be rewritten and was loaded unchanged.</summary>
    BindingRewriteSkipped,

    /// <summary>The <c>Uwp.Runtime</c> assembly name was bound to the BCL compat helpers.</summary>
    CompatAlias,

    /// <summary>
    /// <c>Boo.Lang</c> or <c>UnityScript.Lang</c> was requested and the bundle ships no usable copy, so the
    /// stand-in from <see cref="LangStubs"/> was bound.
    /// </summary>
    StubAlias,

    /// <summary>A bundle entry is not a CLI (managed) image and was ignored.</summary>
    SkippedNotManaged,

    /// <summary>
    /// The request matched a bundle file name or a normalized name, but the runtime requires the returned
    /// assembly's simple name to equal the request exactly, so the request was refused.
    /// </summary>
    NameMismatch,

    /// <summary>No bundle entry, shim alias, or host assembly matched the request.</summary>
    NotFound,
}

/// <summary>One entry in the resolution log.</summary>
/// <param name="Requested">Assembly name requested (or bundle entry path for bundle-side decisions).</param>
/// <param name="Decision">What happened.</param>
/// <param name="Resolved">Full name of the assembly that was bound, or null.</param>
/// <param name="Reason">Human-readable justification.</param>
public sealed record AssemblyResolution(string Requested, AssemblyResolutionDecision Decision, string? Resolved, string Reason);

/// <summary>A bundle-provided managed assembly image.</summary>
public sealed record BundleAssemblyImage(string EntryPath, string AssemblyName, byte[] Data);

/// <summary>
/// Collectible context that loads a bundle's game DLLs from memory and binds them to the
/// UnityEngine shim.
/// <para>Resolution policy (first match wins):</para>
/// <list type="number">
/// <item><c>UnityEngine</c> and <c>UnityEngine.*</c> (any version) &#8594; the shim assembly, shared from the default context.</item>
/// <item><c>mscorlib</c>, <c>System</c>, <c>System.*</c>, <c>netstandard</c>, <c>Mono.*</c> &#8594; host framework via the default
/// context, matched by simple name (version ignored). Those names are never loaded from the bundle.</item>
/// <item>Any other simple name with a matching bundle entry (matched by the assembly's internal name or by file name,
/// with spaces, hyphens and underscores ignored) &#8594; loaded from bundle bytes into this context.</item>
/// <item><c>Boo.Lang</c> and <c>UnityScript.Lang</c> with no exact bundle entry &#8594; the stubs
/// (<see cref="LangStubs"/>), shared from the default context.</item>
/// <item>Otherwise &#8594; null (not found).</item>
/// </list>
/// Bundle entries whose file name is UnityEngine*, mscorlib, System*, Mono* or netstandard* are denied before
/// their bytes are parsed.
/// </summary>
public sealed class GameAssemblyLoadContext : AssemblyLoadContext
{
    private readonly object _gate = new();
    private readonly List<BundleAssemblyImage> _images = new();
    private readonly Dictionary<string, BundleAssemblyImage> _imageByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BundleAssemblyImage> _stemByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Assembly> _loadedByKey = new(StringComparer.Ordinal);
    private readonly List<BundleAssemblyImage> _loadedImages = new();
    private readonly List<AssemblyResolution> _log = new();
    private readonly HashSet<string> _observedHostRefs = new(StringComparer.Ordinal);
    private List<Assembly>? _gameAssemblies;

    /// <summary>The UnityEngine shim, shared with the default context.</summary>
    public static Assembly ShimAssembly { get; } = typeof(UnityEngine.Object).Assembly;

    /// <summary>Simple name of the uGUI shim assembly.</summary>
    public const string UiAssemblyName = "UnityEngine.UI";

    /// <summary>The uGUI shim (<c>UnityEngine.UI</c>), shared with the default context.</summary>
    public static Assembly UiShimAssembly { get; } = typeof(UnityEngine.UI.Graphic).Assembly;

    /// <summary>The assembly that holds <see cref="BclCompat"/>; rewritten game code references it by name.</summary>
    public static Assembly CompatAssembly { get; } = typeof(BclCompat).Assembly;

    /// <summary>
    /// Creates a context over the given bundle entries. Entries whose file name is denied are never parsed;
    /// pass <see cref="Array.Empty{T}"/> bytes for them if the caller has not read them.
    /// </summary>
    /// <param name="entries">Bundle entry paths and their bytes.</param>
    public GameAssemblyLoadContext(IEnumerable<(string Name, byte[] Data)> entries)
        : base("uwp-game-" + Guid.NewGuid().ToString("N"), isCollectible: true)
    {
        ArgumentNullException.ThrowIfNull(entries);

        foreach ((string name, byte[] data) in entries)
        {
            string stem = EntryStem(name);
            if (IsDeniedName(stem))
            {
                Record(name, AssemblyResolutionDecision.BundleDenied, null, $"file name '{stem}' is on the bundle denylist");
                continue;
            }

            string? internalName = ReadManagedAssemblyName(data);
            if (internalName is null)
            {
                Record(name, AssemblyResolutionDecision.SkippedNotManaged, null, "not a CLI assembly");
                continue;
            }

            if (IsDeniedName(internalName))
            {
                Record(name, AssemblyResolutionDecision.BundleDenied, null, $"assembly name '{internalName}' is on the bundle denylist");
                continue;
            }

            _images.Add(new BundleAssemblyImage(name, internalName, data));
        }

        RewriteBindings();
    }

    /// <summary>
    /// Rewrites every accepted bundle assembly once, before any of them is loaded, and indexes the rewritten images.
    /// Images the rewriter cannot parse are kept unchanged and logged.
    /// </summary>
    private void RewriteBindings()
    {
        if (_images.Count > 0)
        {
            BindingTypeIndex index = BindingTypeIndex.FromImages(_images.Select(i => i.Data));
            for (int i = 0; i < _images.Count; i++)
            {
                BundleAssemblyImage image = _images[i];
                try
                {
                    byte[] bytes = BindingRewriter.Rewrite(image.Data, index, out BindingRewriteReport report);
                    if (report.Changed)
                    {
                        Record(image.EntryPath, AssemblyResolutionDecision.BindingRewritten, null, report.Summary);
                    }

                    _images[i] = new BundleAssemblyImage(image.EntryPath, image.AssemblyName, bytes);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Record(image.EntryPath, AssemblyResolutionDecision.BindingRewriteSkipped, null,
                        $"{ex.GetType().Name}: {ex.Message}; loaded unchanged");
                }

                // Same per-image guard as the rewriter: a damaged image must stay a per-assembly diagnostic,
                // never abort the load context constructor (which would turn it into a boot failure).
                try
                {
                    ClearRequires32Bit(i);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Record(image.EntryPath, AssemblyResolutionDecision.BindingRewriteSkipped, null,
                        $"{ex.GetType().Name} while clearing the 32-bit CLI flag; loaded unchanged");
                }
            }
        }

        foreach (BundleAssemblyImage image in _images)
        {
            _imageByKey.TryAdd(Normalize(image.AssemblyName), image);
            _stemByKey.TryAdd(Normalize(EntryStem(image.EntryPath)), image);
        }
    }

    /// <summary>
    /// Clears the "requires 32-bit" CLI header flag of an IL-only image. Mono ignored it, so era plugins built for x86
    /// (Library.dll in labr virtual battle trainer, XInputDotNetPure.dll in Starwhal) ran in the web player, but a 64-bit
    /// .NET process refuses to load them and every script they define was dropped.
    /// </summary>
    private void ClearRequires32Bit(int index)
    {
        BundleAssemblyImage image = _images[index];
        byte[]? patched = PeImageFlags.ClearRequires32Bit(image.Data);
        if (patched is not null)
        {
            _images[index] = image with { Data = patched };
            Record(image.EntryPath, AssemblyResolutionDecision.BindingRewritten, null,
                "cleared the 32-bit-required CLI flag of an IL-only image so a 64-bit host can load it");
        }
    }

    /// <summary>
    /// Why the bundle assembly named <paramref name="assemblyName"/> failed to load, or null when it loaded or was
    /// never attempted. Matches the simple name with <see cref="Normalize"/>.
    /// </summary>
    public string? LoadFailure(string assemblyName)
    {
        string key = Normalize(assemblyName);
        lock (_gate)
        {
            if (_loadedByKey.ContainsKey(key))
            {
                return null;
            }

            for (int i = _log.Count - 1; i >= 0; i--)
            {
                AssemblyResolution r = _log[i];
                if (r.Decision == AssemblyResolutionDecision.BundleLoadFailed
                    && Normalize(r.Requested.Split(',')[0]) == key)
                {
                    return r.Reason;
                }
            }

            return null;
        }
    }

    /// <summary>Every resolution decision made so far, in order.</summary>
    public IReadOnlyList<AssemblyResolution> ResolutionLog
    {
        get
        {
            lock (_gate)
            {
                return _log.ToArray();
            }
        }
    }

    /// <summary>Every bundle assembly accepted by the denylist and parsed as a CLI image (rewritten), whether or not loaded.</summary>
    public IReadOnlyList<BundleAssemblyImage> AcceptedBundleImages
    {
        get
        {
            lock (_gate)
            {
                return _images.ToArray();
            }
        }
    }

    /// <summary>Bundle assemblies that were actually loaded into this context.</summary>
    public IReadOnlyList<BundleAssemblyImage> LoadedBundleImages
    {
        get
        {
            lock (_gate)
            {
                return _loadedImages.ToArray();
            }
        }
    }

    /// <summary>
    /// The game assemblies loaded from the bundle, dependencies first. Loads every allowed bundle assembly on first access.
    /// </summary>
    public IReadOnlyList<Assembly> GameAssemblies
    {
        get
        {
            lock (_gate)
            {
                EnsureGameAssembliesLocked();
                return _gameAssemblies!.ToArray();
            }
        }
    }

    /// <summary>
    /// Returns every MonoBehaviour-derived type (by base chain, through <c>UnityEngine.MonoBehaviour</c> from the shim)
    /// across <see cref="GameAssemblies"/>, ordered by full name. Types that cannot be reflected are skipped.
    /// </summary>
    public IReadOnlyList<Type> FindMonoBehaviourTypes()
    {
        var found = new List<Type>();
        foreach (Assembly asm in GameAssemblies)
        {
            foreach (Type type in AssemblyTypes.GetTypesSafe(asm, new List<string>()))
            {
                if (type.IsInterface || type.FullName == "UnityEngine.MonoBehaviour")
                {
                    continue;
                }

                if (DerivesFromMonoBehaviour(type))
                {
                    found.Add(type);
                }
            }
        }

        return found.OrderBy(t => t.FullName, StringComparer.Ordinal).ToList();
    }

    /// <summary>True if a bundle entry path would be denied before its bytes are parsed.</summary>
    public static bool IsDeniedEntryPath(string entryPath) => IsDeniedName(EntryStem(entryPath));

    /// <summary>Simple name denylist: never loaded from the bundle.</summary>
    internal static bool IsDeniedName(string simpleName) =>
        IsShimName(simpleName) || IsHostName(simpleName);

    /// <summary>True for <c>UnityEngine</c> and <c>UnityEngine.*</c>.</summary>
    internal static bool IsShimName(string simpleName) =>
        simpleName == "UnityEngine" || simpleName.StartsWith("UnityEngine.", StringComparison.Ordinal);

    /// <summary>True for host-framework names that are resolved through the default context.</summary>
    internal static bool IsHostName(string simpleName) =>
        simpleName == "mscorlib" ||
        simpleName == "System" || simpleName.StartsWith("System.", StringComparison.Ordinal) ||
        simpleName == "netstandard" || simpleName.StartsWith("netstandard.", StringComparison.Ordinal) ||
        simpleName.StartsWith("Mono.", StringComparison.Ordinal);

    /// <summary>
    /// Compares names ignoring case, spaces, hyphens and underscores, so <c>Assembly - CSharp - first pass</c>
    /// matches <c>Assembly-CSharp-firstpass</c>.
    /// </summary>
    internal static string Normalize(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (char c in name)
        {
            if (char.IsLetterOrDigit(c) || c == '.')
            {
                sb.Append(char.ToLowerInvariant(c));
            }
        }

        return sb.ToString();
    }

    /// <inheritdoc />
    protected override Assembly? Load(AssemblyName assemblyName)
    {
        ArgumentNullException.ThrowIfNull(assemblyName);

        string simple = assemblyName.Name ?? string.Empty;
        string requested = assemblyName.FullName;

        if (simple == "UnityEngine")
        {
            Record(requested, AssemblyResolutionDecision.ShimAlias, ShimAssembly.FullName, "UnityEngine shim");
            return ShimAssembly;
        }

        if (simple == "UnityEngine.UI")
        {
            Record(requested, AssemblyResolutionDecision.ShimAlias, UiShimAssembly.FullName, "UnityEngine.UI shim (uGUI)");
            return UiShimAssembly;
        }

        if (IsShimName(simple))
        {
            // Other UnityEngine.* assemblies (e.g. UnityEngine.Cloud.Analytics) have no shim and are not shipped by the bundle.
            Record(requested, AssemblyResolutionDecision.NotFound, null, "no shim assembly for this UnityEngine.* name");
            return null;
        }

        if (simple == CompatAssembly.GetName().Name)
        {
            Record(requested, AssemblyResolutionDecision.CompatAlias, CompatAssembly.FullName, "BCL compat helpers");
            return CompatAssembly;
        }

        if (IsHostName(simple))
        {
            return ResolveHost(requested, simple);
        }

        lock (_gate)
        {
            string key = Normalize(simple);
            if (_imageByKey.TryGetValue(key, out BundleAssemblyImage? image))
            {
                if (image.AssemblyName != simple)
                {
                    Record(requested, AssemblyResolutionDecision.NameMismatch, null,
                        $"bundle declares assembly '{image.AssemblyName}' (entry {image.EntryPath}); the runtime requires the exact name");
                    return null;
                }

                return LoadImageLocked(image, requested, $"bundle entry {image.EntryPath}");
            }

            // Unity ships these two runtimes beside the player, so bundles often reference them without including them.
            // A bundle's own copy (checked above) always wins; the stub is only used when there is none.
            Assembly? stub = LangStubs.Find(simple);
            if (stub is not null)
            {
                Record(requested, AssemblyResolutionDecision.StubAlias, stub.FullName,
                    "bundle ships no exact copy; stub bound");
                return stub;
            }

            if (_stemByKey.TryGetValue(key, out BundleAssemblyImage? stemImage))
            {
                Record(requested, AssemblyResolutionDecision.NameMismatch, null,
                    $"matches file name of {stemImage.EntryPath}, which declares assembly '{stemImage.AssemblyName}'");
                return null;
            }

            Record(requested, AssemblyResolutionDecision.NotFound, null, "no bundle entry, shim alias, or host assembly");
            return null;
        }
    }

    private Assembly? ResolveHost(string requested, string simpleName)
    {
        try
        {
            Assembly host = AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName(simpleName));
            Record(requested, AssemblyResolutionDecision.HostBcl, host.FullName, "host framework (version ignored)");
            return host;
        }
        catch (Exception ex) when (ex is FileNotFoundException or FileLoadException or BadImageFormatException)
        {
            Record(requested, AssemblyResolutionDecision.HostBclMissing, null, $"{ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    private Assembly? LoadImageLocked(BundleAssemblyImage image, string requested, string reason)
    {
        string key = Normalize(image.AssemblyName);
        if (_loadedByKey.TryGetValue(key, out Assembly? existing))
        {
            return existing;
        }

        try
        {
            using var stream = new MemoryStream(image.Data, writable: false);
            Assembly asm = LoadFromStream(stream);
            _loadedByKey[key] = asm;
            _loadedImages.Add(image);
            Record(requested, AssemblyResolutionDecision.BundleLoaded, asm.FullName, reason);
            return asm;
        }
        catch (Exception ex) when (ex is BadImageFormatException or FileLoadException or IOException)
        {
            Record(requested, AssemblyResolutionDecision.BundleLoadFailed, null, $"{ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    private void EnsureGameAssembliesLocked()
    {
        if (_gameAssemblies is not null)
        {
            return;
        }

        foreach (BundleAssemblyImage image in _images)
        {
            LoadImageLocked(image, image.AssemblyName, $"bundle entry {image.EntryPath} (eager)");
        }

        // Host-framework references (mscorlib, System, ...) are bound by the runtime from the default context's
        // trusted list without calling Load(), so they are observed here and logged for inspection.
        foreach (Assembly asm in _loadedByKey.Values.ToArray())
        {
            foreach (AssemblyName dep in asm.GetReferencedAssemblies())
            {
                if (IsHostName(dep.Name ?? string.Empty) && _observedHostRefs.Add(dep.FullName))
                {
                    Record(dep.FullName, AssemblyResolutionDecision.HostBcl, null,
                        $"referenced by {asm.GetName().Name}; bound by the runtime to the host framework (Load not invoked)");
                }
            }
        }

        var byKey = new Dictionary<string, Assembly>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (BundleAssemblyImage image in _loadedImages)
        {
            string key = Normalize(image.AssemblyName);
            if (_loadedByKey.TryGetValue(key, out Assembly? asm) && byKey.TryAdd(key, asm))
            {
                order.Add(key);
            }
        }

        var visited = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<Assembly>(order.Count);

        void Visit(string key)
        {
            if (!visited.Add(key))
            {
                return;
            }

            Assembly asm = byKey[key];
            foreach (AssemblyName dep in asm.GetReferencedAssemblies())
            {
                string depKey = Normalize(dep.Name ?? string.Empty);
                if (byKey.ContainsKey(depKey))
                {
                    Visit(depKey);
                }
            }

            result.Add(asm);
        }

        foreach (string key in order)
        {
            Visit(key);
        }

        _gameAssemblies = result;
    }

    private static bool DerivesFromMonoBehaviour(Type type)
    {
        for (Type? current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (current.FullName == "UnityEngine.MonoBehaviour" && current.Assembly == ShimAssembly)
            {
                return true;
            }
        }

        return false;
    }

    private void Record(string requested, AssemblyResolutionDecision decision, string? resolved, string reason)
    {
        lock (_gate)
        {
            _log.Add(new AssemblyResolution(requested, decision, resolved, reason));
        }
    }

    private static string EntryStem(string entryPath)
    {
        string leaf = entryPath.Split('/', '\\')[^1];
        return Path.GetFileNameWithoutExtension(leaf);
    }

    /// <summary>True when the bytes parse as a CLI assembly image; a native plugin DLL does not.</summary>
    internal static bool IsManagedImage(byte[] data) => ReadManagedAssemblyName(data) is not null;

    private static string? ReadManagedAssemblyName(byte[] data)
    {
        if (data is null || data.Length < 64)
        {
            return null;
        }

        try
        {
            using var stream = new MemoryStream(data, writable: false);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata)
            {
                return null;
            }

            MetadataReader reader = pe.GetMetadataReader();
            if (!reader.IsAssembly)
            {
                return null;
            }

            return reader.GetString(reader.GetAssemblyDefinition().Name);
        }
        catch (BadImageFormatException)
        {
            return null;
        }
    }
}

/// <summary>Type enumeration that tolerates partially loadable assemblies.</summary>
internal static class AssemblyTypes
{
    /// <summary>Returns all types, or the loadable subset with loader errors appended to <paramref name="errors"/>.</summary>
    internal static IReadOnlyList<Type> GetTypesSafe(Assembly assembly, List<string> errors)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            foreach (Exception? inner in ex.LoaderExceptions.Where(e => e is not null).Distinct())
            {
                errors.Add($"{inner!.GetType().Name}: {inner.Message}");
            }

            return ex.Types.Where(t => t is not null).Select(t => t!).ToList();
        }
        catch (TypeLoadException ex)
        {
            errors.Add($"{ex.GetType().Name}: {ex.Message}");
            return Array.Empty<Type>();
        }
    }
}
