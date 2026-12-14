#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Uwp.Formats.Bundle;
using Uwp.Formats.Serialized;
using Uwp.Runtime.Builtins;
using Uwp.Runtime.Hosting;
using FA = Uwp.Formats.Assets;
using UE = UnityEngine;

namespace Uwp.Runtime.Player;

/// <summary>Global manager data read from the bundle's TagManager and InputManager (mainData).</summary>
public sealed record GlobalManagers(
    IReadOnlyList<string> Tags,
    IReadOnlyList<string> Layers,
    IReadOnlyList<UE.InputAxisDefinition> InputAxes);

/// <summary>
/// Turns a bundle's SerializedFiles into live shim objects. Object creation is lazy and cached per (file, pathId):
/// every object is registered in the cache before its references are bound, so cycles and cross-file PPtrs resolve
/// to the same instance.
/// <para>
/// Lifecycle: nothing here calls Awake/OnEnable/Start. Components are attached by writing the shim's internal
/// <c>m_GameObject</c>/<c>m_Components</c> fields directly (not AddComponent, which would call
/// <c>Lifecycle.Attached</c>), and <c>Behaviour.m_Enabled</c> is written as a field for the same reason. The player
/// loop wakes the returned behaviours.
/// </para>
/// </summary>
public sealed class SceneLoader : ISceneLoader, IObjectResolver, ISceneLoaderLevelInfo, ISceneLoaderBuildNames, ISceneLoaderScriptDiagnostics
{
    private const int ClassBuildSettings = 141;
    private const int ClassGameObject = FA.ClassId.GameObject;
    private const int ClassTransform = FA.ClassId.Transform;
    private const int ClassRectTransform = 224;
    private const int ClassMonoBehaviour = FA.ClassId.MonoBehaviour;
    private const int ClassMonoScript = FA.ClassId.MonoScript;
    private const int ClassTagManager = 78;
    private const int ClassInputManager = 13;

    // Built-in tag table indexed by GameObject.m_Tag. Index 5 = "MainCamera" is confirmed by real bundles (Main Camera
    // carries 5 in angry-bots, lego and tropical-skiing); the slots 4 and 6-7 are inferred and custom tags follow.
    private static readonly string[] s_builtinTags =
        { "Untagged", "Respawn", "Finish", "EditorOnly", "Untagged", "MainCamera", "Player", "GameController" };

    private readonly IFieldHydrator _hydrator;
    private readonly Action<string>? _log;
    private readonly GameAssemblyLoadContext _alc;
    private readonly List<SerializedFile> _files = new();
    private readonly Dictionary<string, SerializedFile> _filesByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SerializedFile> _filesByBase = new(StringComparer.Ordinal);
    private readonly Dictionary<(SerializedFile, long), UE.Object> _objects = new();
    private readonly List<string> _warnings = new();
    private readonly HashSet<string> _warnedKeys = new(StringComparer.Ordinal);
    private readonly List<string> _tags = new();
    private readonly List<string> _buildSceneNames = new();
    private Dictionary<string, List<Type>>? _typeIndex;
    private readonly List<string> _typeLoadErrors = new();
    private readonly Dictionary<string, byte[]> _streamsByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]?> _streamsByBase = new(StringComparer.Ordinal);
    private readonly object _materializeLock = new();
    private readonly int _declaredLevelCount;
    private readonly List<SerializedFile> _unnamedLevels = new();
    private readonly bool _hasUiShimAssembly;
    private readonly Dictionary<string, string> _parseErrors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (UnresolvedScript Script, HashSet<(SerializedFile, long)> Behaviours)> _unresolved = new(StringComparer.Ordinal);
    private readonly List<string> _unresolvedOrder = new();
    private bool _globalsApplied;

    /// <summary>Level payload keys: "level" followed by digits only.</summary>
    private static readonly Regex LevelEntryPattern = new("^level[0-9]+$", RegexOptions.CultureInvariant);

    /// <summary>The load context this loader binds game scripts from.</summary>
    internal GameAssemblyLoadContext GameLoadContext => _alc;

    /// <summary>
    /// MonoBehaviour materializations skipped because their script type was not found in the game assemblies (a
    /// behaviour resolved twice counts twice; <see cref="UnresolvedScripts"/> counts distinct behaviours).
    /// </summary>
    public int ScriptNotFoundCount { get; private set; }

    /// <summary>Every warning emitted so far, in order.</summary>
    public IReadOnlyList<string> Warnings => _warnings;

    /// <summary>Parsed SerializedFiles, in bundle order.</summary>
    public IReadOnlyList<SerializedFile> Files => _files;

    /// <summary>
    /// Number of loadable levels. Level 0 is the scene serialized in mainData; levels 1..N are the scenes in the
    /// contiguous bundle entries level0, level1, ... (the legacy web player layout: the first build scene ships
    /// inside mainData so the game starts as soon as it is downloaded, and each later build scene is one levelN file).
    /// Confirmed on angry-bots (1 + 3 files, header levelCount 4), paper-moon (1 + 10) and tron (1 + 1).
    /// </summary>
    public int LevelCount { get; }

    /// <summary>
    /// Human-readable description of how the bundle stores its levels. Used to explain a boot failure when
    /// <see cref="LevelCount"/> is zero: asset-only bundles, unreadable level payloads, or non-standard level names.
    /// </summary>
    public string LevelLayout { get; }

    /// <summary>Creates a loader over a bundle. A context is created from the bundle entries when <paramref name="alc"/> is null.</summary>
    public SceneLoader(BundleFile bundle, GameAssemblyLoadContext? alc, IFieldHydrator hydrator, Action<string>? log)
        : this(ReadEntries(bundle), alc, hydrator, log, bundle.Header.LevelCount)
    {
        _bundleRevision = bundle.Header.UnityRevision;
    }

    /// <summary>Creates a loader over in-memory bundle entries (name, bytes).</summary>
    /// <param name="declaredLevelCount">
    /// Level count from the bundle header, when known (0 for synthetic entry lists). Only used to recognize a
    /// single-scene build whose scene file does not carry the mainData/levelN names.
    /// </param>
    public SceneLoader(IReadOnlyList<(string name, byte[] data)> entries, GameAssemblyLoadContext? alc,
        IFieldHydrator hydrator, Action<string>? log, int declaredLevelCount = 0)
    {
        ArgumentNullException.ThrowIfNull(entries);
        _hydrator = hydrator ?? throw new ArgumentNullException(nameof(hydrator));
        _log = log;
        _declaredLevelCount = declaredLevelCount;
        _hasUiShimAssembly = alc is null || entries.Any(e => Path.GetFileName(e.name).Equals("UnityEngine.UI.dll", StringComparison.OrdinalIgnoreCase));

        foreach ((string name, byte[] data) in entries)
        {
            if (IsStreamEntry(name))
            {
                string streamKey = NormalizeKey(name);
                _streamsByKey.TryAdd(streamKey, data);
                string baseKey = BaseKey(streamKey);
                if (!_streamsByBase.TryAdd(baseKey, data))
                {
                    // Ambiguous basename across multiple stream entries: only exact normalized paths can resolve them.
                    _streamsByBase[baseKey] = null;
                }

                continue;
            }

            if (data.Length >= 2 && data[0] == (byte)'M' && data[1] == (byte)'Z')
            {
                continue; // managed assembly, not a SerializedFile
            }

            SerializedFile file;
            try
            {
                file = SerializedFile.Parse(data, name);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _log?.Invoke($"skipped bundle entry '{name}': not a SerializedFile ({ex.GetType().Name})");
                _parseErrors[NormalizeKey(name)] = $"{ex.GetType().Name}: {ex.Message}";
                continue;
            }

            _files.Add(file);
            string key = NormalizeKey(name);
            _filesByKey.TryAdd(key, file);
            _filesByBase.TryAdd(BaseKey(key), file);
        }

        _alc = alc ?? new GameAssemblyLoadContext(entries);
        _tags = ReadTagNames();
        ReadBuildSceneNames(_buildSceneNames);

        // mainData is level 0; each contiguous levelN file adds one level (file levelK is level K+1).
        int levels = FindFile("mainData") is null ? 0 : 1;
        while (levels > 0 && FindFile("level" + (levels - 1)) is not null)
        {
            levels++;
        }

        if (levels == 0 && _declaredLevelCount > 0)
        {
            // Unity 3.x single-scene builds ship the scene under the player build name (e.g. "BuildPlayer-village")
            // instead of mainData/levelN. The bundle header still declares the level count; accept the unnamed
            // scene files only when their count matches that declaration.
            var candidates = _files.Where(f => !IsSharedAssetFile(f.Name)).ToList();
            if (candidates.Count == _declaredLevelCount)
            {
                _unnamedLevels.AddRange(candidates);
                levels = candidates.Count;
            }
        }

        LevelCount = levels;
        LevelLayout = DescribeLevelLayout();
    }

    /// <summary>Short description of the level layout, or of why the bundle has none.</summary>
    private string DescribeLevelLayout()
    {
        if (LevelCount > 0)
        {
            var names = new List<string>();
            for (int i = 0; i < LevelCount; i++)
            {
                names.Add(LevelFile(i)?.Name ?? "?");
            }

            return $"{LevelCount} level(s): {string.Join(", ", names)}";
        }

        if (_parseErrors.TryGetValue("maindata", out string? mainError))
        {
            return $"mainData is present but is not a readable SerializedFile ({mainError})";
        }

        // Only level payloads (level0, level1, ...) qualify; a text entry such as "levelnotes" is not one.
        // Ordinal sort keeps the reported entry stable across runs (the dictionary has no defined order).
        foreach (KeyValuePair<string, string> error in _parseErrors
                     .Where(e => LevelEntryPattern.IsMatch(e.Key))
                     .OrderBy(e => e.Key, StringComparer.Ordinal))
        {
            return $"'{error.Key}' is present but is not a readable SerializedFile ({error.Value})";
        }

        var serialized = _files.Where(f => !IsSharedAssetFile(f.Name)).Select(f => f.Name).ToList();
        if (_declaredLevelCount > 0 && serialized.Count > 0)
        {
            return $"no mainData/levelN SerializedFile; the header declares {_declaredLevelCount} level(s) "
                + $"and the bundle contains {string.Join(", ", serialized)}";
        }

        return "no mainData SerializedFile (asset-only bundle)";
    }

    /// <summary>True for shared asset payloads (sharedassets0.assets, *.sharedAssets) rather than level payloads.</summary>
    private static bool IsSharedAssetFile(string name)
    {
        string baseName = BaseKey(NormalizeKey(name));
        return baseName.Contains("sharedassets", StringComparison.Ordinal)
            || baseName.EndsWith(".assets", StringComparison.Ordinal)
            || baseName is "unity_builtin_extra" or "unity default resources"
                or "globalgamemanagers" or "globalgamemanagers.assets";
    }

    /// <summary>
    /// Build scene names from the BuildSettings object (class 141), e.g. <c>Assets/scene_Main.unity</c> becomes
    /// <c>scene_Main</c>. Position in the list is the build index, which is the level index.
    /// </summary>
    public IReadOnlyList<string> BuildSceneNames => _buildSceneNames;

    /// <inheritdoc />
    public bool TryFindBuildScene(string name, out int index)
    {
        string wanted = (name ?? string.Empty).Trim();
        for (int i = 0; i < _buildSceneNames.Count; i++)
        {
            if (string.Equals(_buildSceneNames[i], wanted, StringComparison.OrdinalIgnoreCase))
            {
                index = i;
                return true;
            }
        }

        index = 0;
        return false;
    }

    /// <summary>Scene name of a BuildSettings level path: directory and <c>.unity</c> extension removed.</summary>
    internal static string BuildSceneName(string levelPath)
    {
        string s = levelPath.Replace('\\', '/').Trim();
        int slash = s.LastIndexOf('/');
        if (slash >= 0)
        {
            s = s.Substring(slash + 1);
        }

        const string Extension = ".unity";
        return s.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) ? s.Substring(0, s.Length - Extension.Length) : s;
    }

    private void ReadBuildSceneNames(List<string> names)
    {
        foreach (SerializedFile file in _files)
        {
            foreach (ObjectInfo info in file.Objects)
            {
                if (info.ClassId != ClassBuildSettings)
                {
                    continue;
                }

                TypeTreeObject? raw = ReadRaw(file, info);
                if (raw is null)
                {
                    continue;
                }

                foreach (object? item in TreeValues.Items(TreeValues.Get(raw, "levels")))
                {
                    names.Add(BuildSceneName(TreeValues.Str(item)));
                }

                return;
            }
        }
    }

    /// <summary>The SerializedFile behind level <paramref name="index"/>, or null when it does not exist.</summary>
    private SerializedFile? LevelFile(int index)
    {
        if (index >= 0 && index < _unnamedLevels.Count)
        {
            return _unnamedLevels[index];
        }

        // mainData is level 0; file levelK is level K+1.
        return FindFile(index == 0 ? "mainData" : "level" + (index - 1));
    }

    // ---- ISceneLoader ----------------------------------------------------------------------------------------

    /// <summary>
    /// Loads one level. Index 0 is mainData (global managers apply first and that level's scene is returned); index N
    /// is the file named level(N-1), and it applies mainData's global managers first when it is the first load
    /// (without loading mainData's scene objects). Returned behaviours are in file order and have not received lifecycle calls.
    /// </summary>
    public LoadedScene LoadLevel(int index)
    {
        if (index < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        string name = index == 0 ? "mainData" : "level" + (index - 1);
        SerializedFile? file = LevelFile(index);
        if (file is null)
        {
            Warn($"bundle has no '{name}' SerializedFile");
            return new LoadedScene(name, Array.Empty<UE.GameObject>(), Array.Empty<UE.MonoBehaviour>(),
                Array.Empty<string>());
        }

        name = file.Name;

        lock (_materializeLock)
        {
            // A level unload (LoadLevel away from a scene) destroys its materialized instances. Drop destroyed
            // cache entries so loading a previously visited level re-creates its objects; live entries (shared
            // assets, Resources prefab graphs) stay cached. Loading an already-live scene additively returns the
            // same instances instead of a duplicate copy; Unity's behavior here is unknown [verify].
            List<(SerializedFile, long)>? dead = null;
            foreach (KeyValuePair<(SerializedFile, long), UE.Object> kv in _objects)
            {
                if (kv.Value.m_IsDestroyed)
                {
                    (dead ??= new List<(SerializedFile, long)>()).Add(kv.Key);
                }
            }

            if (dead is not null)
            {
                foreach ((SerializedFile deadFile, long pathId) in dead)
                {
                    _objects.Remove((deadFile, pathId));
                }
            }

            bool previousAssetMode = _materializingAsset;
            _materializingAsset = false;
            try
            {
                int start = _warnings.Count;

                // Global managers (InputManager axes, TagManager layers) load once at startup in Unity, whichever
                // scene boots. Level 0 keeps re-applying them on every load; any other level applies them the first
                // time it loads, so a boot at --level N sees the same managers as a boot at level 0.
                if (index == 0 || !_globalsApplied)
                {
                    ApplyGlobalManagers();
                }

                var roots = new List<UE.GameObject>();
                foreach (ObjectInfo info in file.Objects)
                {
                    if (info.ClassId == ClassGameObject)
                    {
                        if (Materialize(file, info.PathId) is UE.GameObject go && go.m_Transform.m_Parent is null)
                        {
                            roots.Add(go);
                        }
                    }
                    else if (info.ClassId == ClassMonoBehaviour)
                    {
                        Materialize(file, info.PathId);
                    }
                }

                // Apply after object/asset materialization so a non-null skybox PPtr can resolve before activation.
                ApplySceneRenderSettings(file);

                var behaviours = new List<UE.MonoBehaviour>();
                foreach (ObjectInfo info in file.Objects)
                {
                    if (info.ClassId == ClassMonoBehaviour
                        && _objects.TryGetValue((file, info.PathId), out UE.Object? o) && o is UE.MonoBehaviour mb)
                    {
                        behaviours.Add(mb);
                    }
                }

                return new LoadedScene(name, roots, behaviours, _warnings.GetRange(start, _warnings.Count - start));
            }
            finally
            {
                _materializingAsset = previousAssetMode;
            }
        }
    }

    // ---- IObjectResolver -------------------------------------------------------------------------------------

    /// <summary>Resolves a PPtr that appears inside <paramref name="from"/>; creates the target lazily.</summary>
    public UE.Object? Resolve(SerializedFile from, PPtr pptr)
    {
        ArgumentNullException.ThrowIfNull(from);
        if (pptr.IsNull)
        {
            return null;
        }

        lock (_materializeLock)
        {
            SerializedFile? target = FileFor(from, pptr.FileId);
            return target is null ? ResolveBuiltinResource(from, pptr) : Materialize(target, pptr.PathId);
        }
    }

    /// <summary>
    /// Unity's built-in primitive meshes, addressed by file ID inside 'library/unity default resources' (the same
    /// IDs Unity's own scenes use: Cube 10202, Cylinder 10206, Sphere 10207, Capsule 10208, Plane 10209, Quad 10210).
    /// </summary>
    private static readonly IReadOnlyDictionary<long, UE.PrimitiveType> s_builtinMeshIds =
        new Dictionary<long, UE.PrimitiveType>
        {
            [10202] = UE.PrimitiveType.Cube,
            [10206] = UE.PrimitiveType.Cylinder,
            [10207] = UE.PrimitiveType.Sphere,
            [10208] = UE.PrimitiveType.Capsule,
            [10209] = UE.PrimitiveType.Plane,
            [10210] = UE.PrimitiveType.Quad,
        };

    private readonly Dictionary<UE.PrimitiveType, UE.Mesh> _builtinMeshes = new();

    private readonly BuiltinResources _builtinResources = new();
    private readonly string _bundleRevision = string.Empty;
    private UE.Material? _defaultSpriteMaterial;

    /// <summary>Built-in table and historical fallback. Lock: _materializeLock.</summary>
    private UE.Object? ResolveBuiltinResource(SerializedFile from, PPtr pptr)
    {
        if (pptr.FileId <= 0 || pptr.FileId > from.Externals.Count) return null;
        FileIdentifier ext = from.Externals[pptr.FileId - 1];
        var source = BuiltinShaders.Classify(string.IsNullOrEmpty(ext.PathName) ? ext.AssetPath : ext.PathName);
        if (source == BuiltinShaders.Source.Other) return null;
        string version = string.IsNullOrEmpty(from.UnityVersion) ? _bundleRevision : from.UnityVersion;
        if (_builtinResources.Resolve(version, source, pptr.PathId, GetBuiltinMesh) is { } asset) return asset;
        if (source != BuiltinShaders.Source.DefaultResources) return null;
        if (s_builtinMeshIds.TryGetValue(pptr.PathId, out UE.PrimitiveType type)) return GetBuiltinMesh(type);
        // Unity 4.5 SpriteRenderers in the Nitrome and ADOFAI bundles point here.
        if (pptr.PathId != 10754) return null;
        if (_defaultSpriteMaterial == null)
            _defaultSpriteMaterial = new UE.Material(UE.Shader.Find("Sprites/Default")) { name = "Sprites-Default" };
        return _defaultSpriteMaterial;
    }

    /// <summary>
    /// Matches the engine's default-resources container the same way <c>FileFor</c> does: the normalized key or its
    /// last path segment. Keeps 'unity default resources' prefixed by an external path resolving consistently.
    /// </summary>
    internal static bool IsDefaultResourcesKey(string key) =>
        key == "unity default resources" || BaseKey(key) == "unity default resources";

    /// <summary>Shared primitive mesh for <paramref name="type"/>; replaces a cached mesh that has since been destroyed.</summary>
    internal UE.Mesh GetBuiltinMesh(UE.PrimitiveType type)
    {
        if (!_builtinMeshes.TryGetValue(type, out UE.Mesh? mesh) || mesh.m_IsDestroyed)
        {
            mesh = UE.PrimitiveMeshes.Create(type);
            _builtinMeshes[type] = mesh;
        }

        return mesh;
    }

    // ---- global managers ------------------------------------------------------------------------------------

    /// <summary>TagManager tags and layers plus InputManager axes, as stored in the bundle (empty when absent).</summary>
    public GlobalManagers GetGlobalManagers()
    {
        var layers = new List<string>();
        var axes = new List<UE.InputAxisDefinition>();
        foreach (SerializedFile file in _files)
        {
            foreach (ObjectInfo info in file.Objects)
            {
                if (info.ClassId == ClassTagManager && layers.Count == 0)
                {
                    if (ReadRaw(file, info) is { } tm)
                    {
                        layers.AddRange(ReadLayerNames(tm));
                    }
                }
                else if (info.ClassId == ClassInputManager && axes.Count == 0)
                {
                    if (ReadRaw(file, info) is { } im)
                    {
                        foreach (object? item in TreeValues.Items(TreeValues.Get(im, "m_Axes")))
                        {
                            if (item is IDictionary<string, object?> axis)
                            {
                                axes.Add(ReadAxis(axis));
                            }
                        }
                    }
                }
            }
        }

        return new GlobalManagers(_tags.ToArray(), layers.ToArray(), axes.ToArray());
    }

    /// <summary>
    /// Applies TagManager layer names to <see cref="UE.LayerMask"/> and the InputManager axes to <see cref="UE.Input"/>.
    /// Called automatically by <see cref="LoadLevel"/>: on every load of level 0 and, for other levels, on the first load.
    /// </summary>
    public void ApplyGlobalManagers()
    {
        GlobalManagers globals = GetGlobalManagers();
        _globalsApplied = true;
        UE.LayerMask.ClearLayers();
        UE.SortingLayers.Clear();
        foreach (SerializedFile file in _files)
        {
            ObjectInfo? tagInfo = file.Objects.FirstOrDefault(o => o.ClassId == ClassTagManager);
            if (tagInfo is null || ReadRaw(file, tagInfo) is not { } manager) continue;
            var sortingLayers = TreeValues.Items(TreeValues.Get(manager, "m_SortingLayers"));
            for (int i = 0; i < sortingLayers.Count; i++)
            {
                if (sortingLayers[i] is TypeTreeObject layer && TreeValues.Get(layer, "uniqueID") is uint id)
                    UE.SortingLayers.Register(unchecked((int)id), TreeValues.Str(TreeValues.Get(layer, "name")), i);
            }
            break;
        }
        for (int i = 0; i < globals.Layers.Count && i < 32; i++)
        {
            if (!string.IsNullOrEmpty(globals.Layers[i]))
            {
                UE.LayerMask.RegisterLayer(i, globals.Layers[i]);
            }
        }

        if (globals.InputAxes.Count > 0)
        {
            UE.Input.LoadAxes(globals.InputAxes);
        }

        InstallResourcesHooks();
    }

    private const int ClassResourceManager = 147;

    /// <summary>
    /// Backs <c>Resources.Load/LoadAll</c> with the ResourceManager container in mainData: a map of lower-case
    /// asset path (no extension) to a PPtr (Unity 3.x) or an AssetInfo { preloadIndex, preloadSize, asset } (4.x).
    /// </summary>
    private void InstallResourcesHooks()
    {
        var table = new List<(string Path, SerializedFile File, PPtr Ptr)>();
        foreach (SerializedFile file in _files)
        {
            foreach (ObjectInfo info in file.Objects)
            {
                if (info.ClassId != ClassResourceManager || file.ReadObject(info) is not TypeTreeObject rm
                    || !rm.TryGetValue("m_Container", out object? container) || container is not System.Collections.IEnumerable entries)
                {
                    continue;
                }

                foreach (object? entry in entries)
                {
                    object? key = null, value = null;
                    if (entry is KeyValuePair<object?, object?> kv) { key = kv.Key; value = kv.Value; }
                    else if (entry is TypeTreeObject pair) { pair.TryGetValue("first", out key); pair.TryGetValue("second", out value); }

                    if (key is not string path || value is not TypeTreeObject v)
                    {
                        continue;
                    }

                    object? ptrData = v.ContainsKey("m_PathID") ? v : (v.TryGetValue("asset", out object? a) ? a : null);
                    PPtr ptr = TypeTreeDeserializer.ToPPtr(ptrData);
                    if (!ptr.IsNull)
                    {
                        table.Add((path.ToLowerInvariant(), file, ptr));
                    }
                }
            }
        }

        if (table.Count == 0)
        {
            return;
        }

        UE.Object? Load(string path, Type type)
        {
            string key = path.Replace('\\', '/').ToLowerInvariant();
            foreach (var e in table)
            {
                if (e.Path == key && ResolveAsset(e.File, e.Ptr) is { } obj && type.IsInstanceOfType(obj))
                {
                    return obj;
                }
            }

            return null;
        }

        UE.Object[] LoadAll(string path, Type type)
        {
            string prefix = path.Replace('\\', '/').ToLowerInvariant().TrimEnd('/');
            var result = new List<UE.Object>();
            foreach (var e in table)
            {
                if ((prefix.Length == 0 || e.Path == prefix || e.Path.StartsWith(prefix + "/", StringComparison.Ordinal))
                    && ResolveAsset(e.File, e.Ptr) is { } obj && type.IsInstanceOfType(obj))
                {
                    result.Add(obj);
                }
            }

            return result.ToArray();
        }

        UE.Resources.LoadHook = Load;
        UE.Resources.LoadAllHook = LoadAll;
        _log?.Invoke($"Resources: {table.Count} container entries indexed");
    }

    // ---- materialization -------------------------------------------------------------------------------------

    /// <summary>
    /// True while a Resources.Load/LoadAll resolves its object (guarded by <see cref="_materializeLock"/>): everything
    /// materialized in that window (the prefab GameObject, its transforms, components and children) is marked as an
    /// asset, not a scene object. Asset GameObjects and Components are never active in the hierarchy, never run
    /// lifecycle messages, and are excluded from FindObjectsOfType/FindSceneObjectsOfType; non-component assets
    /// (Mesh, Material, Texture2D, ScriptableObject) are excluded from FindSceneObjectsOfType while remaining
    /// discoverable by FindObjectsOfType per Unity semantics. Instantiate copies prefab graphs into the scene.
    /// </summary>
    private bool _materializingAsset;

    private UE.Object? ResolveAsset(SerializedFile file, PPtr pptr)
    {
        lock (_materializeLock)
        {
            bool previous = _materializingAsset;
            _materializingAsset = true;
            try
            {
                UE.Object? obj = Resolve(file, pptr);
                if (obj is not null)
                {
                    MarkAssetGraph(obj);
                }

                return obj;
            }
            finally
            {
                _materializingAsset = previous;
            }
        }
    }

    private static void MarkAssetGraph(UE.Object root)
    {
        if (root is UE.GameObject go)
        {
            MarkGameObjectAsset(go, new HashSet<UE.Object>(ReferenceEqualityComparer.Instance));
            return;
        }

        if (root is UE.Component comp)
        {
            comp.m_IsAsset = true;
            if (comp.m_GameObject is { } owner)
            {
                MarkGameObjectAsset(owner, new HashSet<UE.Object>(ReferenceEqualityComparer.Instance));
            }

            return;
        }

        root.m_IsAsset = true;
    }

    private static void MarkGameObjectAsset(UE.GameObject go, HashSet<UE.Object> visited)
    {
        if (!visited.Add(go))
        {
            return;
        }

        go.m_IsAsset = true;
        go.m_Transform.m_IsAsset = true;
        foreach (UE.Component component in go.m_Components)
        {
            component.m_IsAsset = true;
        }

        foreach (UE.Transform child in go.m_Transform.m_Children)
        {
            if (child.m_GameObject is { } childGo)
            {
                MarkGameObjectAsset(childGo, visited);
            }
        }
    }

    private UE.Object? Materialize(SerializedFile file, long pathId)
    {
        if (_objects.TryGetValue((file, pathId), out UE.Object? cached))
        {
            return cached;
        }

        ObjectInfo? info = file.GetObject(pathId);
        if (info is null)
        {
            WarnOnce($"missing:{file.Name}", $"{file.Name}: PPtr to missing object {pathId} skipped");
            return null;
        }

        if (info.ClassId == ClassGameObject)
        {
            return MaterializeGameObject(file, info);
        }

        if (info.ClassId == ClassTransform || info.ClassId == ClassRectTransform)
        {
            return MaterializeTransform(file, info);
        }

        if (info.ClassId == ClassMonoBehaviour)
        {
            return MaterializeMonoBehaviour(file, info);
        }

        if (info.ClassId == ClassMonoScript)
        {
            return null; // scripts are types, not shim objects
        }

        return MaterializeBuiltin(file, info);
    }

    /// <summary>
    /// True for asset files (sharedassetsN.assets, resources.assets). Their GameObjects and components are prefab assets
    /// however they are first reached: through Resources.Load, or through a scene PPtr such as a spawner's prefab field.
    /// Asset objects never run lifecycle messages; Instantiate copies them into the scene.
    /// </summary>
    internal static bool IsAssetFile(SerializedFile file) =>
        file.Name.EndsWith(".assets", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Unity before 4.0 writes every GameObject in an asset file with m_IsActive = 0, whatever its state in the editor;
    /// scene files keep the real flag. Across the bundle corpus, 3.x and older asset files hold no active GameObject at
    /// all, while 4.x asset files store real values. The stored flag therefore carries no information for those files,
    /// and their prefabs are treated as active so Instantiate clones them active (BOXGAME's Level_1_prefab_flat and its
    /// Player, #141). A missing or unparseable version string counts as pre-4.0: only 2.x and early 3.x files omit it.
    /// </summary>
    internal static bool StoresPrefabsInactive(SerializedFile file)
    {
        if (!IsAssetFile(file))
        {
            return false;
        }

        string version = file.UnityVersion;
        int dot = version.IndexOf('.');
        return version.Length == 0
            || !int.TryParse(dot < 0 ? version : version[..dot], NumberStyles.Integer, CultureInfo.InvariantCulture, out int major)
            || major < 4;
    }

    private readonly Dictionary<SerializedFile, bool> _prefabsStoredInactive = new(ReferenceEqualityComparer.Instance);

    private bool PrefabsStoredInactive(SerializedFile file)
    {
        if (!_prefabsStoredInactive.TryGetValue(file, out bool value))
        {
            value = StoresPrefabsInactive(file);
            _prefabsStoredInactive[file] = value;
        }

        return value;
    }

    private UE.Object? MaterializeGameObject(SerializedFile file, ObjectInfo info)
    {
        TypeTreeObject? raw = ReadRaw(file, info);
        if (raw is null)
        {
            return null;
        }

        FA.GameObject decoded = FA.GameObject.Decode(raw);
        var go = new UE.GameObject(decoded.Name);
        go.m_ActiveSelf = decoded.IsActive || PrefabsStoredInactive(file);
        go.m_Layer = decoded.Layer;
        go.m_Tag = TagName(decoded.Tag);
        bool isAsset = _materializingAsset || IsAssetFile(file);
        go.m_IsAsset = isAsset;
        go.m_Transform.m_IsAsset = isAsset;
        _objects[(file, info.PathId)] = go;

        long? transformId = null;
        foreach (FA.ComponentRef c in decoded.Components)
        {
            if (c.Component.IsNull || c.Component.FileId != 0)
            {
                continue;
            }

            ObjectInfo? ci = file.GetObject(c.Component.PathId);
            if (ci is not null && (ci.ClassId == ClassTransform || ci.ClassId == ClassRectTransform))
            {
                transformId = ci.PathId;
                break;
            }
        }

        if (transformId is long tId)
        {
            _objects[(file, tId)] = go.m_Transform;
            PopulateTransform(file, tId, go.m_Transform);
        }

        foreach (FA.ComponentRef c in decoded.Components)
        {
            if (c.Component.IsNull || c.Component.FileId != 0 || c.Component.PathId == transformId)
            {
                continue;
            }

            Materialize(file, c.Component.PathId);
        }

        // Keep m_Transform first, then the components in the order the GameObject declares them.
        var ordered = new List<UE.Component> { go.m_Transform };
        foreach (FA.ComponentRef c in decoded.Components)
        {
            if (c.Component.IsNull || c.Component.FileId != 0)
            {
                continue;
            }

            if (_objects.TryGetValue((file, c.Component.PathId), out UE.Object? o) && o is UE.Component comp
                && ReferenceEquals(comp.m_GameObject, go) && !Has(ordered, comp))
            {
                ordered.Add(comp);
            }
        }

        foreach (UE.Component comp in go.m_Components.ToArray())
        {
            if (!Has(ordered, comp))
            {
                ordered.Add(comp);
            }
        }

        go.m_Components.Clear();
        go.m_Components.AddRange(ordered);
        return go;
    }

    private UE.Object? MaterializeTransform(SerializedFile file, ObjectInfo info)
    {
        // Transforms are created with their GameObject; materialize the owner and pick up the cache entry.
        TypeTreeObject? raw = ReadRaw(file, info);
        if (raw is null)
        {
            return null;
        }

        PPtr owner = TreeValues.PPtrField(raw, "m_GameObject");
        if (owner.IsNull)
        {
            WarnOnce($"transform:orphan:{file.Name}", $"{file.Name}: transform {info.PathId} has no GameObject; skipped");
            return null;
        }

        Resolve(file, owner);
        return _objects.TryGetValue((file, info.PathId), out UE.Object? t) ? t : null;
    }

    private void PopulateTransform(SerializedFile file, long transformId, UE.Transform t)
    {
        ObjectInfo? info = file.GetObject(transformId);
        TypeTreeObject? raw = info is null ? null : ReadRaw(file, info);
        if (raw is null)
        {
            return;
        }

        if (BinderFor(file).TryConvert(TreeValues.Get(raw, "m_LocalPosition"), typeof(UE.Vector3), out object? p))
        {
            t.m_LocalPosition = (UE.Vector3)p!;
        }

        if (BinderFor(file).TryConvert(TreeValues.Get(raw, "m_LocalRotation"), typeof(UE.Quaternion), out object? r))
        {
            t.m_LocalRotation = (UE.Quaternion)r!;
        }

        if (BinderFor(file).TryConvert(TreeValues.Get(raw, "m_LocalScale"), typeof(UE.Vector3), out object? s))
        {
            t.m_LocalScale = (UE.Vector3)s!;
        }

        // Parent link (the parent's populate also orders its child list; both are idempotent).
        if (Resolve(file, TreeValues.PPtrField(raw, "m_Father")) is UE.Transform parent && !ReferenceEquals(parent, t))
        {
            t.m_Parent = parent;
            if (!Has(parent.m_Children, t))
            {
                parent.m_Children.Add(t);
            }
        }

        // Children, in file order.
        var ordered = new List<UE.Transform>();
        foreach (object? item in TreeValues.Items(TreeValues.Get(raw, "m_Children")))
        {
            if (!TreeValues.TryPPtr(item, out PPtr childRef))
            {
                continue;
            }

            if (Resolve(file, childRef) is UE.Transform child && !ReferenceEquals(child, t))
            {
                if (child.m_Parent is null)
                {
                    child.m_Parent = t;
                }

                if (ReferenceEquals(child.m_Parent, t) && !Has(ordered, child))
                {
                    ordered.Add(child);
                }
            }
        }

        foreach (UE.Transform child in t.m_Children.ToArray())
        {
            if (!Has(ordered, child))
            {
                ordered.Add(child);
            }
        }

        t.m_Children.Clear();
        t.m_Children.AddRange(ordered);
    }

    /// <summary>Applies the file's RenderSettings object (class 104), when it has one, to the static shim settings.</summary>
    private void ApplySceneRenderSettings(SerializedFile file)
    {
        foreach (ObjectInfo info in file.Objects)
        {
            if (info.ClassId != SceneRenderSettings.ClassId)
            {
                continue;
            }

            TypeTreeObject? raw = ReadRaw(file, info);
            if (raw is null)
            {
                continue;
            }

            SceneRenderSettings.Apply(raw, BinderFor(file));
            return;
        }
    }

    private UE.Object? MaterializeBuiltin(SerializedFile file, ObjectInfo info)
    {
        if (!BuiltinComponentFactory.IsKnown(info.ClassId))
        {
            if (BuiltinComponentFactory.IsQuiet(info.ClassId))
            {
                return null; // engine component the player does not simulate; expected in game content
            }

            string typeName = info.Type?.Tree?.Nodes is { Count: > 0 } nodes ? nodes[0].Type : "?";
            WarnOnce($"class:{info.ClassId}", $"built-in class {info.ClassId} ({typeName}) is not supported; skipped");
            return null;
        }

        TypeTreeObject? raw = ReadRaw(file, info);
        if (raw is null)
        {
            return null;
        }

        UE.GameObject? owner = null;
        if (BuiltinComponentFactory.IsComponent(info.ClassId))
        {
            PPtr goRef = TreeValues.PPtrField(raw, "m_GameObject");
            if (goRef.IsNull)
            {
                WarnOnce($"component:orphan:{info.ClassId}", $"{BuiltinComponentFactory.NameOf(info.ClassId)} without a GameObject skipped");
                return null;
            }

            owner = Resolve(file, goRef) as UE.GameObject;
            if (owner is null)
            {
                return null;
            }

            // Materializing the owner may have created this component already (via its m_Components list).
            if (_objects.TryGetValue((file, info.PathId), out UE.Object? existing))
            {
                return existing;
            }
        }

        ValueBinder binder = BinderFor(file);
        UE.Object? shim = BuiltinComponentFactory.CreateShell(info.ClassId, raw, binder);
        if (shim is null)
        {
            return null;
        }

        shim.m_IsAsset = _materializingAsset || IsAssetFile(file) || !BuiltinComponentFactory.IsComponent(info.ClassId);
        if (shim is UE.Component component && owner is not null)
        {
            component.m_GameObject = owner;
            owner.m_Components.Add(component);
        }

        // A Shader asset is named by the ShaderLab source it declares (what Unity reports as Shader.name), not m_Name.
        string name = info.ClassId == FA.ClassId.Shader
            ? BuiltinComponentFactory.ShaderAssetName(raw)
            : TreeValues.Str(TreeValues.Get(raw, "m_Name"));
        if (name.Length > 0)
        {
            shim.name = name;
        }

        _objects[(file, info.PathId)] = shim;
        try
        {
            BuiltinComponentFactory.Populate(shim, info.ClassId, raw, binder);
        }
        catch
        {
            _objects.Remove((file, info.PathId));
            if (shim is UE.Component c && owner is not null)
            {
                owner.m_Components.Remove(c);
            }

            throw;
        }

        return shim;
    }

    private UE.Object? MaterializeMonoBehaviour(SerializedFile file, ObjectInfo info)
    {
        TypeTreeObject? raw = ReadRaw(file, info);
        if (raw is null)
        {
            return null;
        }

        PPtr scriptRef = TreeValues.PPtrField(raw, "m_Script");
        Type? type = ResolveScriptType(file, scriptRef, out UnresolvedScript? failure);
        if (type is null && IsEngineGuiSkin(file, scriptRef, raw))
        {
            return MaterializeGuiSkin(file, info, raw);
        }

        if (type is null && IsEngineTerrain(file, scriptRef, raw))
        {
            return MaterializeEngineTerrain(file, info, raw);
        }

        if (type is null)
        {
            ScriptNotFoundCount++;
            RecordUnresolvedScript(failure!, file, info.PathId);
            return null;
        }

        PPtr goRef = TreeValues.PPtrField(raw, "m_GameObject");
        if (goRef.IsNull)
        {
            return CreateScriptableObject(file, info, raw, type);
        }

        if (Resolve(file, goRef) is not UE.GameObject owner)
        {
            WarnOnce($"mb:orphan:{file.Name}", $"{file.Name}: MonoBehaviour {info.PathId} has no resolvable GameObject; skipped");
            return null;
        }

        if (_objects.TryGetValue((file, info.PathId), out UE.Object? existing))
        {
            return existing;
        }

        if (!typeof(UE.MonoBehaviour).IsAssignableFrom(type))
        {
            WarnOnce($"mb:notmb:{type.FullName}", $"type '{type.FullName}' is not a MonoBehaviour; skipped");
            return null;
        }

        UE.MonoBehaviour mb;
        try
        {
            mb = (UE.MonoBehaviour)Activator.CreateInstance(type, nonPublic: true)!;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            WarnOnce($"mb:ctor:{type.FullName}", $"could not construct '{type.FullName}': {ex.GetType().Name}; skipped");
            return null;
        }

        mb.m_GameObject = owner;
        owner.m_Components.Add(mb);
        string name = TreeValues.Str(TreeValues.Get(raw, "m_Name"));
        if (name.Length > 0)
        {
            mb.name = name;
        }

        mb.m_Enabled = TreeValues.Bool(TreeValues.Get(raw, "m_Enabled"), true);
        mb.m_IsAsset = _materializingAsset || IsAssetFile(file);
        _objects[(file, info.PathId)] = mb;
        Hydrate(mb, raw, file, info);
        return mb;
    }

    /// <summary>GUISkin styles stored in a MonoBehaviour whose script is the engine's own (not in the bundle).</summary>
    private static readonly string[] s_guiSkinStyleFields =
    {
        "m_box", "m_button", "m_label", "m_textField", "m_textArea", "m_toggle", "m_window",
        "m_horizontalSlider", "m_horizontalSliderThumb", "m_verticalSlider", "m_verticalSliderThumb",
    };

    /// <summary>
    /// BOXGAME's GUISkin assets are MonoBehaviours whose m_Script is <c>library/unity default resources</c>, which the
    /// bundle does not ship. Unity's built-in GUISkin is that script, so the object is a skin, not an unknown script.
    /// </summary>
    private bool IsEngineGuiSkin(SerializedFile file, PPtr scriptRef, TypeTreeObject raw)
    {
        if (scriptRef.FileId <= 0 || ExternalPathName(file, scriptRef.FileId) is not { } external
            || !IsDefaultResourcesKey(NormalizeKey(external)))
        {
            return false;
        }

        return TreeValues.Get(raw, "m_box") is not null && TreeValues.Get(raw, "m_button") is not null;
    }

    /// <summary>
    /// Before Unity 5 the Terrain component is a MonoBehaviour whose m_Script is the engine's own script in
    /// <c>library/unity default resources</c> (path 12000 in every 3.x/4.x bundle of the corpus), not a game script.
    /// Recognised by its serialized fields, like the GUISkin case above.
    /// </summary>
    private bool IsEngineTerrain(SerializedFile file, PPtr scriptRef, TypeTreeObject raw)
    {
        if (scriptRef.FileId <= 0 || ExternalPathName(file, scriptRef.FileId) is not { } external
            || !IsDefaultResourcesKey(NormalizeKey(external)))
        {
            return false;
        }

        return TreeValues.Get(raw, "m_TerrainData") is not null && TreeValues.Get(raw, "m_TreeDistance") is not null;
    }

    /// <summary>
    /// Attaches the shim's Terrain component for an engine Terrain MonoBehaviour, so GetComponent&lt;Terrain&gt;() and
    /// FindObjectOfType find it. TerrainData (class 156) is not decoded yet, so terrainData stays null.
    /// </summary>
    private UE.Object? MaterializeEngineTerrain(SerializedFile file, ObjectInfo info, TypeTreeObject raw)
    {
        PPtr goRef = TreeValues.PPtrField(raw, "m_GameObject");
        if (goRef.IsNull || Resolve(file, goRef) is not UE.GameObject owner)
        {
            WarnOnce($"terrain:orphan:{file.Name}", $"{file.Name}: Terrain {info.PathId} has no resolvable GameObject; skipped");
            return null;
        }

        if (_objects.TryGetValue((file, info.PathId), out UE.Object? existing))
        {
            return existing;
        }

        var terrain = (UE.Terrain)Activator.CreateInstance(typeof(UE.Terrain), nonPublic: true)!;
        terrain.m_GameObject = owner;
        owner.m_Components.Add(terrain);
        terrain.m_Enabled = TreeValues.Bool(TreeValues.Get(raw, "m_Enabled"), true);
        terrain.m_IsAsset = _materializingAsset || IsAssetFile(file);
        string name = TreeValues.Str(TreeValues.Get(raw, "m_Name"));
        if (name.Length > 0)
        {
            terrain.name = name;
        }

        _objects[(file, info.PathId)] = terrain;
        return terrain;
    }

    private UE.Object? MaterializeGuiSkin(SerializedFile file, ObjectInfo info, TypeTreeObject raw)
    {
        var skin = UE.ScriptableObject.CreateInstance(typeof(UE.GUISkin)) as UE.GUISkin;
        if (skin is null)
        {
            return null;
        }

        string name = TreeValues.Str(TreeValues.Get(raw, "m_Name"));
        if (name.Length > 0)
        {
            skin.name = name;
        }

        skin.m_IsAsset = true;
        _objects[(file, info.PathId)] = skin;
        foreach (string field in s_guiSkinStyleFields)
        {
            if (TreeValues.Get(raw, field) is not TypeTreeObject styleRaw)
            {
                continue;
            }

            UE.GUIStyle? style = GuiSkinStyle(skin, field);
            if (style is null)
            {
                continue;
            }

            style.alignment = (UE.TextAnchor)TreeValues.Int(TreeValues.Get(styleRaw, "m_Alignment"));
            style.wordWrap = TreeValues.Bool(TreeValues.Get(styleRaw, "m_WordWrap"));
            style.fixedWidth = TreeValues.Float(TreeValues.Get(styleRaw, "m_FixedWidth"));
            style.fixedHeight = TreeValues.Float(TreeValues.Get(styleRaw, "m_FixedHeight"));
            style.stretchWidth = TreeValues.Bool(TreeValues.Get(styleRaw, "m_StretchWidth"));
            style.stretchHeight = TreeValues.Bool(TreeValues.Get(styleRaw, "m_StretchHeight"));
        }

        return skin;
    }

    private static UE.GUIStyle? GuiSkinStyle(UE.GUISkin skin, string field) => field switch
    {
        "m_box" => skin.box,
        "m_button" => skin.button,
        "m_label" => skin.label,
        "m_textField" => skin.textField,
        "m_textArea" => skin.textArea,
        "m_toggle" => skin.toggle,
        "m_window" => skin.window,
        "m_horizontalSlider" => skin.horizontalSlider,
        "m_horizontalSliderThumb" => skin.horizontalSliderThumb,
        "m_verticalSlider" => skin.verticalSlider,
        "m_verticalSliderThumb" => skin.verticalSliderThumb,
        _ => null,
    };

    private UE.Object? CreateScriptableObject(SerializedFile file, ObjectInfo info, TypeTreeObject raw, Type type)
    {
        if (!typeof(UE.ScriptableObject).IsAssignableFrom(type))
        {
            WarnOnce($"mb:noowner:{type.FullName}", $"MonoBehaviour '{type.FullName}' has no GameObject and is not a ScriptableObject; skipped");
            return null;
        }

        UE.ScriptableObject so = UE.ScriptableObject.CreateInstance(type);
        string name = TreeValues.Str(TreeValues.Get(raw, "m_Name"));
        if (name.Length > 0)
        {
            so.name = name;
        }

        _objects[(file, info.PathId)] = so;
        Hydrate(so, raw, file, info);
        return so;
    }

    private void Hydrate(UE.Object target, TypeTreeObject raw, SerializedFile file, ObjectInfo info)
    {
        try
        {
            _hydrator.Populate(target, raw, file, this, _warnings);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Warn($"{file.Name}: hydrating {target.GetType().FullName} (path {info.PathId}) failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // ---- scripts ---------------------------------------------------------------------------------------------

    /// <summary>Every script that could not be bound so far, in the order first seen, with skipped-behaviour counts.</summary>
    public IReadOnlyList<UnresolvedScript> UnresolvedScripts
    {
        get
        {
            var list = new List<UnresolvedScript>(_unresolvedOrder.Count);
            foreach (string key in _unresolvedOrder)
            {
                (UnresolvedScript script, HashSet<(SerializedFile, long)> behaviours) = _unresolved[key];
                list.Add(script with { Behaviours = behaviours.Count });
            }

            return list;
        }
    }

    private void RecordUnresolvedScript(UnresolvedScript script, SerializedFile file, long pathId)
    {
        string key = $"{script.Reason}|{script.Namespace}|{script.ClassName}|{script.AssemblyName}|{script.Detail}";
        if (!_unresolved.TryGetValue(key, out var entry))
        {
            entry = (script, new HashSet<(SerializedFile, long)>());
            _unresolved[key] = entry;
            _unresolvedOrder.Add(key);
            WarnOnce("script:" + key,
                $"script '{script.Describe()}' not resolved ({script.Reason}: {script.Detail}); its MonoBehaviours are skipped");
        }

        entry.Behaviours.Add((file, pathId));
    }

    private Type? ResolveScriptType(SerializedFile from, PPtr scriptRef, out UnresolvedScript? failure)
    {
        failure = null;
        if (scriptRef.IsNull)
        {
            failure = new UnresolvedScript(string.Empty, string.Empty, string.Empty,
                ScriptResolutionFailure.MissingScriptReference,
                "m_Script is null (the script was missing when the game was built; Unity skips these too)", 0);
            return null;
        }

        SerializedFile? scriptFile = FileFor(from, scriptRef.FileId);
        ObjectInfo? info = scriptFile?.GetObject(scriptRef.PathId);
        if (scriptFile is null || info is null || info.ClassId != ClassMonoScript)
        {
            string target = scriptRef.FileId == 0 ? from.Name : ExternalPathName(from, scriptRef.FileId) ?? $"file id {scriptRef.FileId}";
            string why = scriptFile is null
                ? $"'{target}' is not in the bundle"
                : info is null ? $"'{target}' has no object {scriptRef.PathId}" : $"object {scriptRef.PathId} in '{target}' is class {info.ClassId}, not a MonoScript";
            failure = new UnresolvedScript(string.Empty, string.Empty, string.Empty,
                ScriptResolutionFailure.ScriptReferenceUnresolved, $"m_Script {scriptRef.FileId}:{scriptRef.PathId}: {why}", 0);
            return null;
        }

        TypeTreeObject? raw = ReadRaw(scriptFile, info);
        if (raw is null)
        {
            failure = new UnresolvedScript(string.Empty, string.Empty, string.Empty,
                ScriptResolutionFailure.ScriptReferenceUnresolved, $"MonoScript {scriptRef.PathId} in '{scriptFile.Name}' could not be read", 0);
            return null;
        }

        FA.MonoScript script = FA.MonoScript.Decode(raw);
        Type? type = FindType(script);
        if (type is null)
        {
            (ScriptResolutionFailure reason, string detail) = DiagnoseMissingType(script);
            failure = new UnresolvedScript(script.ClassName, script.Namespace, script.AssemblyName, reason, detail, 0);
        }

        return type;
    }

    /// <summary>Explains why <see cref="FindType"/> found no type for <paramref name="script"/>.</summary>
    private (ScriptResolutionFailure Reason, string Detail) DiagnoseMissingType(FA.MonoScript script)
    {
        string fullName = string.IsNullOrEmpty(script.Namespace) ? script.ClassName : script.Namespace + "." + script.ClassName;
        string wanted = GameAssemblyLoadContext.Normalize(StripDll(script.AssemblyName));
        IReadOnlyList<BundleAssemblyImage> images = _alc.AcceptedBundleImages;

        if (_hasUiShimAssembly && wanted == GameAssemblyLoadContext.Normalize(GameAssemblyLoadContext.UiAssemblyName))
        {
            return (ScriptResolutionFailure.TypeNotFound, $"the UnityEngine.UI shim has no type '{fullName}'");
        }

        if (images.Count == 0)
        {
            return (ScriptResolutionFailure.NoGameAssemblies,
                "the bundle ships no managed assemblies (a streamed scene or asset bundle); its scripts live in the player " +
                "bundle that loads it, which was not supplied (use --host <player bundle>)");
        }

        BundleAssemblyImage? image = images.FirstOrDefault(i => GameAssemblyLoadContext.Normalize(i.AssemblyName) == wanted)
            ?? images.FirstOrDefault(i => GameAssemblyLoadContext.Normalize(StripDll(Path.GetFileName(i.EntryPath))) == wanted);
        if (image is null)
        {
            string shipped = string.Join(", ", images.Select(i => i.AssemblyName).OrderBy(n => n, StringComparer.Ordinal));
            return (ScriptResolutionFailure.AssemblyNotInBundle, $"assembly '{script.AssemblyName}' is not in the bundle (ships: {shipped})");
        }

        Assembly? loaded = _alc.GameAssemblies.FirstOrDefault(a =>
            GameAssemblyLoadContext.Normalize(a.GetName().Name ?? string.Empty) == GameAssemblyLoadContext.Normalize(image.AssemblyName));
        if (loaded is null)
        {
            string why = _alc.LoadFailure(image.AssemblyName) ?? "not loaded";
            return (ScriptResolutionFailure.AssemblyLoadFailed, $"assembly '{image.AssemblyName}' failed to load: {why}");
        }

        if (!DefinesType(image.Data, script.Namespace, script.ClassName))
        {
            return (ScriptResolutionFailure.TypeNotFound,
                $"assembly '{image.AssemblyName}' defines no type '{fullName}' (compiled out of the player build)");
        }

        try
        {
            // The type is in the metadata but was dropped from the script index: loading it surfaces the real error.
            Type? type = loaded.GetType(fullName, throwOnError: true);
            _ = type?.BaseType;
            return (ScriptResolutionFailure.TypeLoadFailed, $"type '{fullName}' is defined but could not be indexed");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return (ScriptResolutionFailure.TypeLoadFailed, $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>True when the image's metadata defines a top-level type <paramref name="ns"/>.<paramref name="name"/>.</summary>
    internal static bool DefinesType(byte[] image, string ns, string name)
    {
        try
        {
            using var stream = new MemoryStream(image, writable: false);
            using var pe = new System.Reflection.PortableExecutable.PEReader(stream);
            System.Reflection.Metadata.MetadataReader md = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(pe);
            foreach (System.Reflection.Metadata.TypeDefinitionHandle handle in md.TypeDefinitions)
            {
                System.Reflection.Metadata.TypeDefinition def = md.GetTypeDefinition(handle);
                if (!def.GetDeclaringType().IsNil)
                {
                    continue;
                }

                if (md.StringComparer.Equals(def.Name, name) && md.StringComparer.Equals(def.Namespace, ns ?? string.Empty))
                {
                    return true;
                }
            }
        }
        catch (BadImageFormatException)
        {
        }

        return false;
    }

    private Type? FindType(FA.MonoScript script)
    {
        Dictionary<string, List<Type>> index = TypeIndex();
        string key = string.IsNullOrEmpty(script.Namespace) ? script.ClassName : script.Namespace + "." + script.ClassName;
        if (!index.TryGetValue(key, out List<Type>? candidates) || candidates.Count == 0)
        {
            return null;
        }

        if (candidates.Count == 1)
        {
            return candidates[0];
        }

        string wanted = GameAssemblyLoadContext.Normalize(StripDll(script.AssemblyName));
        foreach (Type candidate in candidates)
        {
            if (GameAssemblyLoadContext.Normalize(candidate.Assembly.GetName().Name ?? string.Empty) == wanted)
            {
                return candidate;
            }
        }

        return candidates[0];
    }

    private static string TypeIndexKey(Type type) =>
        string.IsNullOrEmpty(type.Namespace) ? type.Name : type.Namespace + "." + type.Name;

    /// <summary>
    /// Adds one type to the script-lookup index. Reading the key can throw TypeLoadException: reading Namespace of a
    /// nested type resolves its enclosing type, which fails when a field in that type needs a shim type that does not
    /// exist yet. One unresolvable type must not abort the whole bundle, so the failure is reported and the type skipped.
    /// <paramref name="keyOf"/> is a seam so tests can exercise the skip path without a real broken assembly.
    /// </summary>
    internal static void AddTypeToIndex(Dictionary<string, List<Type>> index, Type type, string assemblyName,
        List<string> typeLoadErrors, Func<Type, string> keyOf)
    {
        string key;
        try
        {
            key = keyOf(type);
        }
        catch (TypeLoadException ex)
        {
            typeLoadErrors.Add($"{assemblyName}: {ex.Message}");
            return;
        }

        if (!index.TryGetValue(key, out List<Type>? list))
        {
            index[key] = list = new List<Type>();
        }

        list.Add(type);
    }

    private Dictionary<string, List<Type>> TypeIndex()
    {
        if (_typeIndex is not null)
        {
            return _typeIndex;
        }

        var index = new Dictionary<string, List<Type>>(StringComparer.Ordinal);

        // Game assemblies first, so a game type wins the fallback when a script names no exact assembly.
        IEnumerable<Assembly> assemblies = _hasUiShimAssembly
            ? _alc.GameAssemblies.Append(GameAssemblyLoadContext.UiShimAssembly)
            : _alc.GameAssemblies;
        foreach (Assembly asm in assemblies)
        {
            foreach (Type type in AssemblyTypes.GetTypesSafe(asm, _typeLoadErrors))
            {
                AddTypeToIndex(index, type, asm.GetName().Name ?? "?", _typeLoadErrors, TypeIndexKey);
            }
        }

        foreach (string error in _typeLoadErrors)
        {
            WarnOnce("typeload:" + error, $"assembly type load: {error}");
        }

        _typeIndex = index;
        return index;
    }

    // ---- file lookup -----------------------------------------------------------------------------------------

    private SerializedFile? FindFile(string name)
    {
        string key = NormalizeKey(name);
        return _files.FirstOrDefault(f => string.Equals(NormalizeKey(f.Name), key, StringComparison.Ordinal));
    }

    private SerializedFile? FileFor(SerializedFile from, int fileId)
    {
        if (fileId == 0)
        {
            return from;
        }

        int index = fileId - 1;
        if (index < 0 || index >= from.Externals.Count)
        {
            WarnOnce($"fileid:{from.Name}:{fileId}", $"{from.Name}: external file id {fileId} is out of range");
            return null;
        }

        FileIdentifier ext = from.Externals[index];
        string path = string.IsNullOrEmpty(ext.PathName) ? ext.AssetPath : ext.PathName;
        string key = NormalizeKey(path);
        if (_filesByKey.TryGetValue(key, out SerializedFile? file) || _filesByBase.TryGetValue(BaseKey(key), out file))
        {
            return file;
        }

        // Engine-owned resources (built-in shaders, default textures and materials) are never shipped in the bundle.
        // References to them resolve to null by design; the renderer substitutes its own defaults.
        if (key is "unity default resources" or "unity_builtin_extra" || BaseKey(key) is "unity default resources" or "unity_builtin_extra")
        {
            return null;
        }

        WarnOnce($"external:{path}", $"external '{path}' is not in the bundle; references to it resolve to null");
        return null;
    }

    /// <summary>
    /// Case-insensitive key with '/' separators and the 'library/' and 'resources/' prefixes removed, so that externals
    /// such as 'library/unity default resources' and 'resources/unity_builtin_extra' compare with bundle entry names.
    /// </summary>
    internal static string NormalizeKey(string name)
    {
        string s = name.Replace('\\', '/').Trim().ToLowerInvariant();
        if (s.StartsWith("archive:/", StringComparison.Ordinal))
        {
            s = s.Substring("archive:/".Length);
        }

        bool stripped = true;
        while (stripped)
        {
            stripped = false;
            foreach (string prefix in new[] { "library/", "resources/" })
            {
                if (s.StartsWith(prefix, StringComparison.Ordinal))
                {
                    s = s.Substring(prefix.Length);
                    stripped = true;
                }
            }
        }

        return s.TrimStart('/');
    }

    private static string BaseKey(string key)
    {
        int slash = key.LastIndexOf('/');
        return slash >= 0 ? key.Substring(slash + 1) : key;
    }

    private static string StripDll(string name) =>
        name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name;

    // ---- helpers ---------------------------------------------------------------------------------------------

    private ValueBinder BinderFor(SerializedFile file) =>
        new ValueBinder(pp => Resolve(file, pp), WarnOnce) { StreamReader = ReadStream, ExternalPathResolver = id => ExternalPathName(file, id) };

    /// <summary>Stored path of the external file at a 1-based FileID (0 is the file itself, so null).</summary>
    private static string? ExternalPathName(SerializedFile from, int fileId)
    {
        int index = fileId - 1;
        if (index < 0 || index >= from.Externals.Count)
        {
            return null;
        }

        FileIdentifier ext = from.Externals[index];
        return string.IsNullOrEmpty(ext.PathName) ? ext.AssetPath : ext.PathName;
    }

    /// <summary>Bytes of a streamed (.resS) payload, sliced from its bundle entry; null when the entry is missing.</summary>
    private byte[]? ReadStream(FA.StreamInfo info)
    {
        string key = NormalizeKey(info.Path);
        if (!_streamsByKey.TryGetValue(key, out byte[]? data)
            && (!_streamsByBase.TryGetValue(BaseKey(key), out data) || data is null))
        {
            return null;
        }

        if (info.Offset < 0 || info.Size < 0 || info.Offset > data.Length || info.Size > data.Length - info.Offset)
        {
            return null;
        }

        return data.AsSpan((int)info.Offset, (int)info.Size).ToArray();
    }

    private static bool IsStreamEntry(string name) =>
        name.EndsWith(".resS", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".resource", StringComparison.OrdinalIgnoreCase);

    private TypeTreeObject? ReadRaw(SerializedFile file, ObjectInfo info)
    {
        try
        {
            return file.ReadObject(info) as TypeTreeObject;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            WarnOnce($"read:{file.Name}:{info.ClassId}", $"{file.Name}: could not read object {info.PathId} (class {info.ClassId}): {ex.GetType().Name}");
            return null;
        }
    }

    private string TagName(int index) => index >= 0 && index < _tags.Count ? _tags[index] : "Untagged";

    private List<string> ReadTagNames()
    {
        var names = new List<string>(s_builtinTags);
        foreach (SerializedFile file in _files)
        {
            foreach (ObjectInfo info in file.Objects)
            {
                if (info.ClassId != ClassTagManager)
                {
                    continue;
                }

                TypeTreeObject? raw = ReadRaw(file, info);
                if (raw is null)
                {
                    continue;
                }

                // Custom tags are stored in the "tags" list (older builds: "m_Tags"); they follow the built-in table.
                List<object?> custom = TreeValues.Items(TreeValues.Get(raw, "tags"));
                if (custom.Count == 0)
                {
                    custom = TreeValues.Items(TreeValues.Get(raw, "m_Tags"));
                }

                names.AddRange(custom.Select(x => TreeValues.Str(x)));
                return names;
            }
        }

        return names;
    }

    /// <summary>Layer names from the TagManager's "Builtin Layer N" / "User Layer N" fields (32 slots; empty = unnamed).</summary>
    private static List<string> ReadLayerNames(TypeTreeObject tagManager)
    {
        var names = new List<string>(32);
        for (int i = 0; i < 32; i++)
        {
            object? value = TreeValues.Get(tagManager, "Builtin Layer " + i) ?? TreeValues.Get(tagManager, "User Layer " + i);
            names.Add(TreeValues.Str(value));
        }

        return names;
    }

    private static UE.InputAxisDefinition ReadAxis(IDictionary<string, object?> axis)
    {
        string S(string a, string b) => TreeValues.Str(TreeValues.Get(axis, a) ?? TreeValues.Get(axis, b));
        var def = new UE.InputAxisDefinition
        {
            name = S("m_Name", "name"),
            descriptiveName = S("descriptiveName", "m_DescriptiveName"),
            positiveButton = S("positiveButton", "m_PositiveButton"),
            negativeButton = S("negativeButton", "m_NegativeButton"),
            altPositiveButton = S("altPositiveButton", "m_AltPositiveButton"),
            altNegativeButton = S("altNegativeButton", "m_AltNegativeButton"),
            gravity = TreeValues.Float(TreeValues.Get(axis, "gravity"), 3f),
            dead = TreeValues.Float(TreeValues.Get(axis, "dead"), 0.001f),
            sensitivity = TreeValues.Float(TreeValues.Get(axis, "sensitivity"), 3f),
            snap = TreeValues.Bool(TreeValues.Get(axis, "snap")),
            invert = TreeValues.Bool(TreeValues.Get(axis, "invert")),
            axis = TreeValues.Int(TreeValues.Get(axis, "axis"), 0),
            joyNum = TreeValues.Int(TreeValues.Get(axis, "joyNum")),
        };
        int type = TreeValues.Int(TreeValues.Get(axis, "type"));
        if (Enum.IsDefined(typeof(UE.InputAxisType), type))
        {
            def.type = (UE.InputAxisType)type;
        }

        return def;
    }

    private static bool Has<T>(List<T> list, T item) where T : class
    {
        foreach (T x in list)
        {
            if (ReferenceEquals(x, item))
            {
                return true;
            }
        }

        return false;
    }

    private void Warn(string message)
    {
        _warnings.Add(message);
        _log?.Invoke(message);
    }

    private void WarnOnce(string key, string message)
    {
        if (_warnedKeys.Add(key))
        {
            Warn(message);
        }
    }

    /// <summary>Reads bundle entries into memory. Stream blobs (.resS/.resource) are kept for StreamData reads.</summary>
    private static IReadOnlyList<(string name, byte[] data)> ReadEntries(BundleFile bundle)
    {
        ArgumentNullException.ThrowIfNull(bundle);
        var entries = new List<(string name, byte[] data)>();
        foreach (BundleEntry entry in bundle.Entries)
        {
            entries.Add((entry.Path, entry.ReadAllBytes()));
        }

        return entries;
    }
}
