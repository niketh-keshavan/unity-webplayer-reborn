#nullable enable

using System;
using System.Collections.Generic;
using Uwp.Formats.Serialized;

namespace Uwp.Runtime.Player;

/// <summary>
/// Shared wave-2 contract between the scene loader, the MonoBehaviour field hydrator and the player loop.
/// Owners: SceneLoader.cs implements <see cref="ISceneLoader"/>/<see cref="IObjectResolver"/>;
/// MonoBehaviourHydrator.cs implements <see cref="IFieldHydrator"/>; PlayerLoop.cs consumes both.
/// </summary>
public interface IObjectResolver
{
    /// <summary>
    /// Resolves a PPtr that appears inside <paramref name="from"/> (FileID indexes from.Externals, 1-based;
    /// 0 = same file) to a live shim object, creating/hydrating it lazily. Null PPtr or unresolvable => null.
    /// </summary>
    UnityEngine.Object? Resolve(SerializedFile from, PPtr pptr);
}

public interface IFieldHydrator
{
    /// <summary>
    /// Populates the serialized fields of <paramref name="target"/> (a MonoBehaviour or ScriptableObject of a game type)
    /// from its deserialized TypeTree data, using Unity 2.x–4.x serialization rules. PPtr fields are bound via
    /// <paramref name="resolver"/>. Must not run Awake/OnEnable. Unknown/mismatched fields are skipped and reported.
    /// </summary>
    void Populate(UnityEngine.Object target, TypeTreeObject data, SerializedFile file, IObjectResolver resolver, IList<string> warnings);
}

/// <summary>Result of loading one level (or mainData globals + scene).</summary>
public sealed record LoadedScene(
    string FileName,
    IReadOnlyList<UnityEngine.GameObject> RootObjects,
    IReadOnlyList<UnityEngine.MonoBehaviour> Behaviours,
    IReadOnlyList<string> Warnings);

public interface ISceneLoader
{
    /// <summary>Number of loadable levels (web player: mainData holds level 0, then "level1".."levelN").</summary>
    int LevelCount { get; }

    /// <summary>
    /// Instantiates every GameObject/component of the level as shim objects, hydrates built-in components and
    /// MonoBehaviour fields, and returns the behaviours in file order WITHOUT having called Awake/OnEnable/Start
    /// (the player loop owns lifecycle ordering).
    /// </summary>
    LoadedScene LoadLevel(int index);
}

/// <summary>
/// Optional companion to <see cref="ISceneLoader"/>: explains how the bundle stores its levels. The player loop
/// uses it to report why a bundle cannot boot when <see cref="ISceneLoader.LevelCount"/> is zero.
/// </summary>
public interface ISceneLoaderLevelInfo
{
    /// <summary>How many levels the bundle holds, by file name, or why it has none.</summary>
    string LevelLayout { get; }
}
