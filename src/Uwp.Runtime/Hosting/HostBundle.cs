#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Uwp.Formats.Bundle;

namespace Uwp.Runtime.Hosting;

/// <summary>
/// Finds and reads the player bundle that hosts a streamed scene or asset bundle.
/// <para>
/// A web game can split its levels into separate <c>.unity3d</c> files that ship only SerializedFiles (Dragons: Wild
/// Skies keeps <c>assets/village.unity3d</c> next to the player's <c>main.unity3d</c>). Their MonoScripts name
/// <c>Assembly-CSharp.dll</c> and friends, but the code ships only in the player bundle, which the web player had
/// already loaded when the game streamed the level in. Booting such a bundle on its own therefore needs the host's
/// assemblies.
/// </para>
/// </summary>
public static class HostBundle
{
    /// <summary>How many directory levels above the bundle are searched for its host.</summary>
    public const int MaxLevelsUp = 2;

    private const string Separator = "__";

    /// <summary>
    /// True when any entry of the bundle is a managed CLI assembly. The check is by content, not name: a native
    /// plugin DLL is not a CLI image and does not count, so a bundle that ships only native libraries is not a host
    /// candidate and does not stop <see cref="WithHostAssemblies"/> from looking for a host.
    /// </summary>
    public static bool ShipsAssemblies(IEnumerable<(string Name, byte[] Data)> entries) =>
        entries.Any(e => e.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                         && GameAssemblyLoadContext.IsManagedImage(e.Data));

    /// <summary>
    /// Locates the host of <paramref name="bundlePath"/>: the nearest bundle one or two directory levels up that ships
    /// assemblies. Two layouts are recognised, the site's own folders (<c>wild-skies/main.unity3d</c> above
    /// <c>wild-skies/assets/village.unity3d</c>) and the corpus' flattened names, where <c>__</c> separates path segments
    /// (<c>..__wild-skies__main.unity3d</c> beside <c>..__wild-skies__assets__village.unity3d</c>). The flattened layout
    /// is matched by the shared <c>site__game</c> prefix; the folder layout is matched by location only, so an unrelated
    /// neighbour can be adopted when it is the only candidate at a level that ships assemblies. Specify the intended host with
    /// <c>--host</c> to rule that out. Returns null when no
    /// level has exactly one candidate that ships assemblies; <paramref name="ambiguous"/> then lists the candidates of
    /// the first level that had several.
    /// </summary>
    /// <param name="shipsAssemblies">Seam for tests; production opens the candidate and checks its entry names.</param>
    public static string? Locate(string bundlePath, Func<string, bool>? shipsAssemblies, out IReadOnlyList<string> ambiguous)
    {
        ArgumentNullException.ThrowIfNull(bundlePath);
        shipsAssemblies ??= CandidateShipsAssemblies;
        ambiguous = Array.Empty<string>();

        string full = Path.GetFullPath(bundlePath);
        string? dir = Path.GetDirectoryName(full);
        if (dir is null)
        {
            return null;
        }

        string[] segments = Path.GetFileNameWithoutExtension(full).Split(Separator);
        for (int up = 1; up <= MaxLevelsUp; up++)
        {
            var candidates = new List<string>();

            // Flattened names: a sibling file whose "directory" segments are an ancestor of this bundle's.
            int ancestorLength = segments.Length - 1 - up;
            if (ancestorLength >= 1)
            {
                string[] ancestor = segments[..ancestorLength];
                foreach (string file in SafeBundles(dir))
                {
                    string[] other = Path.GetFileNameWithoutExtension(file).Split(Separator);
                    if (other.Length == ancestorLength + 1 && other[..ancestorLength].SequenceEqual(ancestor, StringComparer.OrdinalIgnoreCase))
                    {
                        candidates.Add(file);
                    }
                }
            }

            // Real folders: bundles in the directory 'up' levels above.
            string? ancestorDir = dir;
            for (int i = 0; i < up && ancestorDir is not null; i++)
            {
                ancestorDir = Path.GetDirectoryName(ancestorDir);
            }

            if (ancestorDir is not null)
            {
                candidates.AddRange(SafeBundles(ancestorDir));
            }

            List<string> hosts = candidates
                .Where(c => !string.Equals(Path.GetFullPath(c), full, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(shipsAssemblies)
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (hosts.Count == 1)
            {
                return hosts[0];
            }

            if (hosts.Count > 1)
            {
                ambiguous = hosts;
                return null;
            }
        }

        return null;
    }

    /// <summary>
    /// The entries a bundle's <see cref="GameAssemblyLoadContext"/> should be built from: <paramref name="entries"/>, plus
    /// the assemblies of <paramref name="hostPath"/> when given, or of the host <see cref="Locate"/> finds when the
    /// bundle ships no assemblies of its own. The bundle's own assemblies come first, so they win a name clash.
    /// </summary>
    /// <param name="host">The host bundle whose assemblies were added, or null.</param>
    public static List<(string Name, byte[] Data)> WithHostAssemblies(IReadOnlyList<(string Name, byte[] Data)> entries,
        string bundlePath, string? hostPath, Action<string>? log, out string? host)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var result = new List<(string Name, byte[] Data)>(entries);
        host = hostPath;
        if (host is null && !ShipsAssemblies(entries))
        {
            host = Locate(bundlePath, null, out IReadOnlyList<string> ambiguous);
            if (host is null && ambiguous.Count > 0)
            {
                log?.Invoke($"bundle ships no assemblies and several host bundles qualify " +
                            $"({string.Join(", ", ambiguous.Select(Path.GetFileName))}); pass --host");
            }
        }

        if (host is not null)
        {
            log?.Invoke($"adding the assemblies of host bundle '{Path.GetFileName(host)}'");
            result.AddRange(ReadAssemblyEntries(host));
        }

        return result;
    }

    /// <summary>The managed assembly entries (name, bytes) of a host bundle; denied names get empty bytes.</summary>
    public static List<(string Name, byte[] Data)> ReadAssemblyEntries(string hostPath)
    {
        using BundleFile host = BundleReader.Open(hostPath);
        return host.Entries
            .Where(e => e.Path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            .Select(e => (Name: e.Path, Data: GameAssemblyLoadContext.IsDeniedEntryPath(e.Path) ? Array.Empty<byte>() : e.ReadAllBytes()))
            .ToList();
    }

    private static bool CandidateShipsAssemblies(string path)
    {
        try
        {
            using BundleFile bundle = BundleReader.Open(path);
            return ShipsAssemblies(bundle.Entries
                .Where(e => e.Path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                .Select(e => (Name: e.Path, Data: e.ReadAllBytes())));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException
                                       or FormatException or ArgumentException or InvalidOperationException or EndOfStreamException)
        {
            return false;
        }
    }

    private static IEnumerable<string> SafeBundles(string dir)
    {
        try
        {
            return Directory.GetFiles(dir, "*.unity3d");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }
}
