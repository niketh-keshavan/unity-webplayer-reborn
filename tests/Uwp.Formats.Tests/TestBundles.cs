using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Uwp.Formats.Bundle;
using Uwp.Runtime.Player;
using Uwp.Runtime.Player.Hydration;

namespace Uwp.Formats.Tests;

/// <summary>
/// Immutable, decompressed snapshot of a real bundle: every directory entry's bytes plus the header level count.
/// Shared process-wide, so it must never be mutated and must never hold parsed objects (SerializedFile, scenes,
/// GameObjects, assemblies). Each test re-parses from these bytes to get fresh mutable state.
/// </summary>
internal sealed record CachedBundle(IReadOnlyList<(string Name, byte[] Data)> Entries, int LevelCount)
{
    public (string Name, byte[] Data)? Find(string name)
    {
        foreach ((string Name, byte[] Data) entry in Entries)
        {
            if (string.Equals(entry.Name, name, StringComparison.Ordinal))
            {
                return entry;
            }
        }

        return null;
    }
}

internal static class TestBundles
{
    // Keyed by absolute path. Lazy ensures each bundle is decompressed once even if a caller races.
    private static readonly ConcurrentDictionary<string, Lazy<CachedBundle>> s_cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Optional extra directory searched after testdata/, for companion bundles that are not in the shared corpus yet
    /// (for example a streamed scene's host player bundle). Unset in CI.
    /// </summary>
    public const string ExtraDirVariable = "UWP_EXTRA_TESTDATA";

    public static string? Find(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "testdata", name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        string? extra = Environment.GetEnvironmentVariable(ExtraDirVariable);
        if (!string.IsNullOrEmpty(extra) && File.Exists(Path.Combine(extra, name)))
        {
            return Path.Combine(extra, name);
        }

        return null;
    }

    public static string Require(string name)
    {
        string? path = Find(name);
        if (path is null)
        {
            throw new SkipException($"Missing real bundle: testdata/{name}");
        }

        return path;
    }

    /// <summary>Returns the memoised decompressed bundle for <paramref name="path"/>, decoding it on first use.</summary>
    public static CachedBundle Cached(string path)
    {
        string key = Path.GetFullPath(path);
        return s_cache.GetOrAdd(key, k => new Lazy<CachedBundle>(() => Decode(k))).Value;
    }

    /// <summary>A fresh SceneLoader over the cached bytes. Loader state is per-instance; only the input bytes are shared.</summary>
    public static SceneLoader NewLoader(string path, IFieldHydrator hydrator, Action<string>? log)
    {
        CachedBundle cached = Cached(path);
        return new SceneLoader(cached.Entries, alc: null, hydrator, log, cached.LevelCount);
    }

    private static CachedBundle Decode(string path)
    {
        using BundleFile bundle = BundleReader.Open(path);
        var entries = bundle.Entries.Select(e => (Name: e.Path, Data: e.ReadAllBytes())).ToList();
        return new CachedBundle(entries, bundle.Header.LevelCount);
    }
}
