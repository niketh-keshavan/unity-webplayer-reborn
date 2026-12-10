using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Threading.Tasks;
using UnityEngine.Internal;
using Uwp.Formats.Bundle;
using Uwp.Formats.Serialized;
using Uwp.Runtime.Player;
using UE = UnityEngine;

namespace Uwp.Formats.Tests;

/// <summary>Hydrator stub: records calls and writes nothing, so loader behaviour is tested in isolation.</summary>
internal sealed class StubHydrator : IFieldHydrator
{
    public int Calls { get; private set; }

    public void Populate(UE.Object target, TypeTreeObject data, SerializedFile file, IObjectResolver resolver, IList<string> warnings)
    {
        Calls++;
    }
}

/// <summary>
/// Scene loader checks against the real bundles in testdata/. Real-bundle cases are skipped when their bundle is absent.
/// </summary>
public class SceneLoaderTests
{
    private static SceneLoader Open(string path, StubHydrator hydrator) => TestBundles.NewLoader(path, hydrator, log: null);

    private static UE.GameObject? FindRoot(LoadedScene scene, string name) =>
        scene.RootObjects.FirstOrDefault(g => g.name == name);

    private static void AssertNoLifecycle(LoadedScene scene)
    {
        foreach (UE.MonoBehaviour mb in scene.Behaviours)
        {
            Assert.False(mb.m_Awake, $"{mb.GetType().FullName} received Awake during load");
            Assert.False(mb.m_OnEnableCalled, $"{mb.GetType().FullName} received OnEnable during load");
        }
    }

    [Theory]
    [InlineData("unity default resources", true)]
    [InlineData("library/unity default resources", true)]
    [InlineData("archive:/library/unity default resources", true)]
    [InlineData("assets/external/unity default resources", true)]
    [InlineData("assets/external/cube.fbx", false)]
    [InlineData("unity default resources extra", false)]
    public void DefaultResourcesKey_MatchesLastSegmentLikeFileFor(string rawKey, bool expected)
    {
        Assert.Equal(expected, SceneLoader.IsDefaultResourcesKey(SceneLoader.NormalizeKey(rawKey)));
    }

    [SkippableFact]
    public void BuiltinMeshCache_ReplacesDestroyedMesh()
    {
        string path = TestBundles.Require("slender-eight-pages.unity3d");

        SceneLoader loader = Open(path, new StubHydrator());
        {
            UE.Mesh first = loader.GetBuiltinMesh(UE.PrimitiveType.Cube);
            Assert.Same(first, loader.GetBuiltinMesh(UE.PrimitiveType.Cube));

            ObjectLifetime.DestroyNow(first);
            UE.Mesh second = loader.GetBuiltinMesh(UE.PrimitiveType.Cube);

            Assert.False(second.m_IsDestroyed, "a destroyed cached primitive must not be returned");
            Assert.NotSame(first, second);
        }
    }

    [SkippableFact]
    public void SlenderLevel0_BuildsHierarchyAndBuiltins()
    {
        string path = TestBundles.Require("slender-eight-pages.unity3d");

        var hydrator = new StubHydrator();
        SceneLoader loader = Open(path, hydrator);
        {
            Assert.Equal(1, loader.LevelCount);
            LoadedScene scene = loader.LoadLevel(0);

            UE.GameObject background = Assert.Single(scene.RootObjects, g => g.name == "Background");
            UE.GameObject camera = Assert.Single(scene.RootObjects, g => g.name == "Main Camera");
            Assert.NotNull(camera.GetComponent<UE.Camera>());
            Assert.NotNull(Assert.Single(scene.RootObjects, g => g.name == "Directional light").GetComponent<UE.Light>());

            // Hierarchy: Background has the 26 children dump-scene lists, parent/child links are consistent.
            Assert.Equal(26, background.transform.GetChildCount());
            var childNames = Enumerable.Range(0, background.transform.GetChildCount())
                .Select(i => background.transform.GetChild(i).gameObject.name).ToList();
            Assert.Contains("Armleft", childNames);
            Assert.Contains("Body", childNames);
            foreach (UE.Transform child in background.transform.m_Children)
            {
                Assert.True(ReferenceEquals(child.m_Parent, background.transform));
            }

            // Components: every child has a MeshFilter and a MeshRenderer with the root-level Transform first.
            UE.GameObject body = background.transform.Find("Body").gameObject;
            Assert.NotNull(body.GetComponent<UE.MeshFilter>());
            Assert.NotNull(body.GetComponent<UE.MeshRenderer>());
            Assert.True(ReferenceEquals(body.m_Components[0], body.transform));

            AssertNoLifecycle(scene);
            Assert.Equal(scene.Behaviours.Count, hydrator.Calls);
        }
    }

    [SkippableFact]
    public void AngryBotsLevel1_LineRendererComponentsAreCreated()
    {
        // Regression (#29): class 120 (LineRenderer) was skipped, so LaserScope.Update dereferenced a null renderer.
        // The LaserScope scene ships in the file level1, which is level index 2 (mainData is 0, level0 is 1).
        string path = TestBundles.Require("angry-bots.unity3d");

        var hydrator = new StubHydrator();
        SceneLoader loader = Open(path, hydrator);
        {
            LoadedScene scene = loader.LoadLevel(2);
            int lineRenderers = scene.RootObjects.Sum(g => g.GetComponentsInChildren<UE.LineRenderer>(true).Length);
            Assert.True(lineRenderers > 0, "level1 has LineRenderer components (LaserScope)");
            Assert.DoesNotContain(loader.Warnings, w => w.Contains("class 120"));
        }
    }

    [SkippableFact]
    public void AngryBotsMainData_RootsAndScripts()
    {
        string path = TestBundles.Require("angry-bots.unity3d");

        var hydrator = new StubHydrator();
        SceneLoader loader = Open(path, hydrator);
        {
            // Level 0 is the scene inside mainData; levels 1 to 3 are the files level0, level1, level2.
            Assert.Equal(4, loader.LevelCount);
            LoadedScene scene = loader.LoadLevel(0);

            UE.GameObject demo = Assert.Single(scene.RootObjects, g => g.name == "DemoControl");
            UE.GameObject mainCamera = Assert.Single(scene.RootObjects, g => g.name == "Main Camera");
            Assert.NotNull(mainCamera.GetComponent<UE.Camera>());
            Assert.Equal("MainCamera", mainCamera.tag);

            GlobalManagers globals = loader.GetGlobalManagers();
            Assert.Equal("Default", globals.Layers[0]);
            Assert.Equal("Player", globals.Layers[8]);
            Assert.NotEmpty(globals.InputAxes);
            // Every MonoBehaviour component on DemoControl that the loader created is listed in the level's behaviours.
            int demoBehaviours = demo.m_Components.OfType<UE.MonoBehaviour>().Count();
            Assert.Equal(demoBehaviours, scene.Behaviours.Count(b => ReferenceEquals(b.gameObject, demo)));
            Assert.Equal(scene.Behaviours.Count, hydrator.Calls);
            AssertNoLifecycle(scene);
        }
    }

    [SkippableTheory]
    [InlineData("tropical-skiing.unity3d")]
    [InlineData("angry-bots.unity3d")]
    [InlineData("lego-star-wars-yoda-chronicles.unity3d")]
    [InlineData("slender-eight-pages.unity3d")]
    public void EveryLevel_LoadsWithoutThrowing(string bundleName)
    {
        string path = TestBundles.Require(bundleName);

        var hydrator = new StubHydrator();
        SceneLoader loader = Open(path, hydrator);
        {
            for (int i = 0; i < loader.LevelCount; i++)
            {
                LoadedScene scene = loader.LoadLevel(i);
                AssertNoLifecycle(scene);
            }

            Assert.NotEmpty(loader.Files);
        }
    }

    [Fact]
    public void ResolvesExternalsByNormalizedName()
    {
        Assert.Equal("unity default resources", SceneLoader.NormalizeKey("library/unity default resources"));
        Assert.Equal("unity_builtin_extra", SceneLoader.NormalizeKey("resources/unity_builtin_extra"));
        Assert.Equal("sharedassets0.assets", SceneLoader.NormalizeKey("SharedAssets0.assets"));
        Assert.Equal("sharedassets0.assets", SceneLoader.NormalizeKey(@"Library\SharedAssets0.assets"));
    }

    [Fact]
    public void ResourcesLoad_PrefabIsAsset_SkipsFindAndLifecycle_AndPopulatesSharedMesh()
    {
        var entries = ResourcesFixture.BuildBundleEntries();
        try
        {
            var loader = new SceneLoader(entries, alc: null, new StubHydrator(), log: null);
            loader.LoadLevel(0);

            UE.GameObject? prefab = UE.Resources.Load<UE.GameObject>("prefabs/hero");
            Assert.NotNull(prefab);
            Assert.True(prefab!.m_IsAsset);
            Assert.True(prefab.transform.m_IsAsset);
            Assert.False(prefab.activeInHierarchy);

            UE.Transform? childT = prefab.transform.Find("HeroChild");
            Assert.NotNull(childT);
            UE.GameObject child = childT!.gameObject;
            Assert.True(child.m_IsAsset);
            Assert.False(child.activeInHierarchy);

            UE.MonoBehaviour rootMb = Assert.Single(prefab.m_Components.OfType<UE.MonoBehaviour>());
            UE.MonoBehaviour childMb = Assert.Single(child.m_Components.OfType<UE.MonoBehaviour>());
            Type probeType = rootMb.GetType();
            Assert.True(rootMb.m_IsAsset);
            Assert.True(childMb.m_IsAsset);

            UE.Object[] foundBefore = UE.Object.FindObjectsOfType(probeType);
            Assert.DoesNotContain(rootMb, foundBefore);
            Assert.DoesNotContain(childMb, foundBefore);

            UE.Internal.Lifecycle.Wake(rootMb);
            UE.Internal.Lifecycle.Wake(childMb);
            FieldInfo awakeField = probeType.GetField("AwakeCalled")!;
            Assert.False((bool)awakeField.GetValue(rootMb)!);
            Assert.False((bool)awakeField.GetValue(childMb)!);

            UE.MeshFilter? filter = prefab.GetComponent<UE.MeshFilter>();
            Assert.NotNull(filter);
            Assert.True(filter!.m_IsAsset);
            Assert.NotNull(filter.sharedMesh);
            Assert.Equal("BoxMesh", filter.sharedMesh.name);
            Assert.True(filter.sharedMesh.m_IsAsset);
            Assert.DoesNotContain(filter.sharedMesh, UE.Object.FindSceneObjectsOfType(typeof(UE.Mesh)));

            var copy = (UE.GameObject)UE.Object.Instantiate(prefab);
            Assert.False(copy.m_IsAsset);
            Assert.True(copy.activeInHierarchy);
            UE.MonoBehaviour copyRootMb = Assert.Single(copy.m_Components.OfType<UE.MonoBehaviour>());
            UE.MonoBehaviour copyChildMb = Assert.Single(copy.transform.Find("HeroChild")!.gameObject.m_Components.OfType<UE.MonoBehaviour>());
            Assert.False(copyRootMb.m_IsAsset);
            Assert.False(copyChildMb.m_IsAsset);
            Assert.True((bool)awakeField.GetValue(copyRootMb)!);
            Assert.True((bool)awakeField.GetValue(copyChildMb)!);
            UE.Object[] foundAfter = UE.Object.FindObjectsOfType(probeType);
            Assert.Contains(copyRootMb, foundAfter);
            Assert.Contains(copyChildMb, foundAfter);
        }
        finally
        {
            UE.Resources.LoadHook = null;
            UE.Resources.LoadAllHook = null;
            UE.Resources.UnloadUnusedAssets();
        }
    }

    [Fact]
    public void ResourcesLoad_AlreadyCachedPrefab_MarksEntireGraphAsAsset()
    {
        var entries = ResourcesFixture.BuildBundleEntries();
        try
        {
            var loader = new SceneLoader(entries, alc: null, new StubHydrator(), log: null);
            loader.LoadLevel(0);

            // A prefab in an asset file reached first through a plain (scene-side) Resolve, as a spawner's prefab
            // field would reach it, is already an asset: its whole graph never joins the scene (#150 review).
            SerializedFile shared = Assert.Single(loader.Files, f => f.Name == "sharedassets0.assets");
            var preCached = loader.Resolve(shared, new PPtr(0, 10)) as UE.GameObject;
            Assert.NotNull(preCached);
            Assert.True(preCached!.m_IsAsset);

            // Resolving the same prefab through Resources.Load returns the cached graph, still marked as assets.
            UE.GameObject? loaded = UE.Resources.Load<UE.GameObject>("prefabs/hero");
            Assert.Same(preCached, loaded);
            Assert.True(loaded!.m_IsAsset);
            Assert.True(loaded.transform.m_IsAsset);
            Assert.False(loaded.activeInHierarchy);

            UE.GameObject child = loaded.transform.Find("HeroChild")!.gameObject;
            Assert.True(child.m_IsAsset);
            Assert.True(child.transform.m_IsAsset);
            Assert.False(child.activeInHierarchy);

            UE.MonoBehaviour rootMb = Assert.Single(loaded.m_Components.OfType<UE.MonoBehaviour>());
            UE.MonoBehaviour childMb = Assert.Single(child.m_Components.OfType<UE.MonoBehaviour>());
            Assert.True(rootMb.m_IsAsset);
            Assert.True(childMb.m_IsAsset);
            Assert.DoesNotContain(rootMb, UE.Object.FindObjectsOfType(rootMb.GetType()));
            Assert.DoesNotContain(childMb, UE.Object.FindObjectsOfType(childMb.GetType()));

            UE.Internal.Lifecycle.Wake(rootMb);
            UE.Internal.Lifecycle.Wake(childMb);
            FieldInfo awakeField = rootMb.GetType().GetField("AwakeCalled")!;
            Assert.False((bool)awakeField.GetValue(rootMb)!);
            Assert.False((bool)awakeField.GetValue(childMb)!);
        }
        finally
        {
            UE.Resources.LoadHook = null;
            UE.Resources.LoadAllHook = null;
            UE.Resources.UnloadUnusedAssets();
        }
    }

    [Fact]
    public async Task ConcurrentResourcesLoadAndSceneLoad_DoNotMisclassifySceneObjects()
    {
        var entries = ResourcesFixture.BuildBundleEntries();
        try
        {
            for (int i = 0; i < 10; i++)
            {
                UE.Resources.UnloadUnusedAssets();
                var loader = new SceneLoader(entries, alc: null, new StubHydrator(), log: null);
                loader.LoadLevel(0);

                Task<UE.GameObject> assetTask = Task.Run(() => UE.Resources.Load<UE.GameObject>("prefabs/hero"));
                Task<LoadedScene> sceneTask = Task.Run(() => loader.LoadLevel(1));
                await Task.WhenAll(assetTask, sceneTask);

                UE.GameObject? prefab = await assetTask;
                LoadedScene level1 = await sceneTask;

                Assert.NotNull(prefab);
                Assert.True(prefab!.m_IsAsset);
                UE.GameObject sceneRoot = Assert.Single(level1.RootObjects, g => g.name == "Level1Root");
                Assert.False(sceneRoot.m_IsAsset);
                Assert.False(sceneRoot.transform.m_IsAsset);
                Assert.True(sceneRoot.activeInHierarchy);
            }
        }
        finally
        {
            UE.Resources.LoadHook = null;
            UE.Resources.LoadAllHook = null;
            UE.Resources.UnloadUnusedAssets();
        }
    }
}

/// <summary>
/// Builds a minimal synthetic bundle (Game.dll + mainData + level0 + sharedassets0.assets) with a ResourceManager
/// pointing at a prefab GameObject (with child, MonoBehaviour and MeshFilter -> Mesh) for SceneLoader/Resources tests.
/// Like a real web bundle, the second scene (level index 1) lives in the file level0.
/// </summary>
internal static class ResourcesFixture
{
    private const int HeaderSize = 20;
    private const uint Version = 17;
    private const int ClassGameObject = 1;
    private const int ClassTransform = 4;
    private const int ClassMeshFilter = 33;
    private const int ClassMesh = 43;
    private const int ClassMonoBehaviour = 114;
    private const int ClassMonoScript = 115;
    private const int ClassResourceManager = 147;
    private const int ClassInputManager = 13;

    private static readonly ImmutableArray<byte> MscorlibPublicKeyToken =
        ImmutableArray.Create<byte>(0xB7, 0x7A, 0x5C, 0x56, 0x19, 0x34, 0xE0, 0x89);

    private const int AlignFlag = 0x4000;

    private sealed record TreeNode(string Type, string Name, int Level, int ByteSize = -1, int TypeFlags = 0, int MetaFlag = 0);
    private sealed record TypeDef(int ClassId, IReadOnlyList<TreeNode> Tree);
    private sealed record ObjDef(long PathId, int TypeIndex, byte[] Data);

    private static readonly IReadOnlyList<TreeNode> GameObjectTree = new TreeNode[]
    {
        new("GameObject", "Base", 0),
        new("vector", "m_Component", 1),
        new("Array", "Array", 2, -1, 1),
        new("int", "size", 3, 4),
        new("ComponentPair", "data", 3),
        new("PPtr<Component>", "component", 4),
        new("int", "m_FileID", 5, 4),
        new("SInt64", "m_PathID", 5, 8),
        new("int", "m_Layer", 1, 4),
        new("string", "m_Name", 1),
        new("Array", "Array", 2, -1, 1, AlignFlag),
        new("int", "size", 3, 4),
        new("char", "data", 3, 1),
        new("int", "m_Tag", 1, 4),
        new("bool", "m_IsActive", 1, 1),
    };

    private static readonly IReadOnlyList<TreeNode> TransformTree = new TreeNode[]
    {
        new("Transform", "Base", 0),
        new("PPtr<GameObject>", "m_GameObject", 1),
        new("int", "m_FileID", 2, 4),
        new("SInt64", "m_PathID", 2, 8),
        new("vector", "m_Children", 1),
        new("Array", "Array", 2, -1, 1),
        new("int", "size", 3, 4),
        new("PPtr<Transform>", "data", 3),
        new("int", "m_FileID", 4, 4),
        new("SInt64", "m_PathID", 4, 8),
        new("PPtr<Transform>", "m_Father", 1),
        new("int", "m_FileID", 2, 4),
        new("SInt64", "m_PathID", 2, 8),
    };

    private static readonly IReadOnlyList<TreeNode> MeshFilterTree = new TreeNode[]
    {
        new("MeshFilter", "Base", 0),
        new("PPtr<GameObject>", "m_GameObject", 1),
        new("int", "m_FileID", 2, 4),
        new("SInt64", "m_PathID", 2, 8),
        new("PPtr<Mesh>", "m_Mesh", 1),
        new("int", "m_FileID", 2, 4),
        new("SInt64", "m_PathID", 2, 8),
    };

    private static readonly IReadOnlyList<TreeNode> MeshTree = new TreeNode[]
    {
        new("Mesh", "Base", 0),
        new("string", "m_Name", 1),
        new("Array", "Array", 2, -1, 1, AlignFlag),
        new("int", "size", 3, 4),
        new("char", "data", 3, 1),
    };

    private static readonly IReadOnlyList<TreeNode> MonoBehaviourTree = new TreeNode[]
    {
        new("MonoBehaviour", "Base", 0),
        new("PPtr<GameObject>", "m_GameObject", 1),
        new("int", "m_FileID", 2, 4),
        new("SInt64", "m_PathID", 2, 8),
        new("UInt8", "m_Enabled", 1, 1),
        new("PPtr<MonoScript>", "m_Script", 1),
        new("int", "m_FileID", 2, 4),
        new("SInt64", "m_PathID", 2, 8),
        new("string", "m_Name", 1),
        new("Array", "Array", 2, -1, 1, AlignFlag),
        new("int", "size", 3, 4),
        new("char", "data", 3, 1),
    };

    private static readonly IReadOnlyList<TreeNode> MonoScriptTree = new TreeNode[]
    {
        new("MonoScript", "Base", 0),
        new("string", "m_Name", 1),
        new("Array", "Array", 2, -1, 1, AlignFlag),
        new("int", "size", 3, 4),
        new("char", "data", 3, 1),
        new("string", "m_ClassName", 1),
        new("Array", "Array", 2, -1, 1, AlignFlag),
        new("int", "size", 3, 4),
        new("char", "data", 3, 1),
        new("string", "m_Namespace", 1),
        new("Array", "Array", 2, -1, 1, AlignFlag),
        new("int", "size", 3, 4),
        new("char", "data", 3, 1),
        new("string", "m_AssemblyName", 1),
        new("Array", "Array", 2, -1, 1, AlignFlag),
        new("int", "size", 3, 4),
        new("char", "data", 3, 1),
    };

    private static readonly IReadOnlyList<TreeNode> ResourceManagerTree = new TreeNode[]
    {
        new("ResourceManager", "Base", 0),
        new("map", "m_Container", 1),
        new("Array", "Array", 2, -1, 1),
        new("int", "size", 3, 4),
        new("pair", "data", 3),
        new("string", "first", 4),
        new("Array", "Array", 5, -1, 1, AlignFlag),
        new("int", "size", 6, 4),
        new("char", "data", 6, 1),
        new("PPtr<Object>", "second", 4),
        new("int", "m_FileID", 5, 4),
        new("SInt64", "m_PathID", 5, 8),
    };

    public static IReadOnlyList<(string name, byte[] data)> BuildBundleEntries() =>
        new (string, byte[])[]
        {
            ("Game.dll", BuildProbeAssembly()),
            ("mainData", BuildMainData()),
            ("level0", BuildLevel0()),
            ("sharedassets0.assets", BuildSharedAssets()),
        };

    /// <summary>
    /// One-scene bundle (mainData only) whose root has a MonoBehaviour scripted by UnityEngine.UI's <c>Text</c>
    /// (MonoScript namespace UnityEngine.UI, assembly UnityEngine.UI.dll). The MonoBehaviour carries the
    /// script field <c>m_Text</c> after its base fields, as a uGUI Text component does in Unity 4.6.
    /// </summary>
    public static IReadOnlyList<(string name, byte[] data)> BuildUiSceneEntries() =>
        new (string, byte[])[]
        {
            ("mainData", BuildUiSceneMainData()),
        };

    private static readonly IReadOnlyList<TreeNode> MonoBehaviourWithTextTree = new List<TreeNode>(MonoBehaviourTree)
    {
        new("string", "m_Text", 1),
        new("Array", "Array", 2, -1, 1, AlignFlag),
        new("int", "size", 3, 4),
        new("char", "data", 3, 1),
    };

    private static byte[] BuildUiSceneMainData()
    {
        var types = new List<TypeDef>
        {
            new(ClassGameObject, GameObjectTree),
            new(ClassTransform, TransformTree),
            new(ClassMonoBehaviour, MonoBehaviourWithTextTree),
            new(ClassMonoScript, MonoScriptTree),
        };
        var objects = new List<ObjDef>
        {
            new(10, 0, GameObjectData("UiLabel", (0, 11), (0, 12))),
            new(11, 1, TransformData(10, Array.Empty<long>(), 0)),
            new(12, 2, MonoBehaviourWithTextData(10, 13, "Hello uGUI")),
            new(13, 3, MonoScriptData("Text", "UnityEngine.UI", "UnityEngine.UI.dll")),
        };
        return Serialize(types, objects, Array.Empty<string>());
    }

    /// <summary>
    /// One-scene bundle for script resolution (#182). mainData's root "Scripted" carries one MonoBehaviour per case:
    /// <c>Game.PrefabProbe</c> from <c>Game.dll</c> (resolves when Game.dll is shipped), <c>Game.Absent</c> from
    /// <c>Game.dll</c> (type missing), <c>Plugins.Gone</c> from <c>Plugins.dll</c> (assembly missing), a null m_Script,
    /// and an engine Terrain (m_Script = unity default resources 12000, with m_TerrainData and m_TreeDistance).
    /// </summary>
    /// <param name="gameFlags">CLI header flags of Game.dll; <see cref="CorFlags.Requires32Bit"/> models an x86-only plugin.</param>
    /// <param name="shipGame">False drops Game.dll, so the bundle ships no assemblies (a streamed scene bundle).</param>
    public static IReadOnlyList<(string name, byte[] data)> BuildScriptResolutionEntries(
        CorFlags gameFlags = CorFlags.ILOnly, bool shipGame = true)
    {
        var entries = new List<(string, byte[])>();
        if (shipGame)
        {
            entries.Add(("Game.dll", BuildProbeAssembly(gameFlags)));
        }

        entries.Add(("mainData", BuildScriptResolutionMainData()));
        return entries;
    }

    /// <summary>Game.dll alone (Game.PrefabProbe), as a host player bundle would ship it.</summary>
    public static byte[] BuildGameAssembly(CorFlags flags = CorFlags.ILOnly) => BuildProbeAssembly(flags);

    private static readonly IReadOnlyList<TreeNode> TerrainBehaviourTree = new List<TreeNode>(MonoBehaviourTree)
    {
        new("PPtr<TerrainData>", "m_TerrainData", 1),
        new("int", "m_FileID", 2, 4),
        new("SInt64", "m_PathID", 2, 8),
        new("float", "m_TreeDistance", 1, 4),
    };

    private static byte[] BuildScriptResolutionMainData()
    {
        var types = new List<TypeDef>
        {
            new(ClassGameObject, GameObjectTree),
            new(ClassTransform, TransformTree),
            new(ClassMonoBehaviour, MonoBehaviourTree),
            new(ClassMonoScript, MonoScriptTree),
            new(ClassMonoBehaviour, TerrainBehaviourTree),
        };
        var objects = new List<ObjDef>
        {
            new(10, 0, GameObjectData("Scripted", (0, 11), (0, 12), (0, 13), (0, 14), (0, 15), (0, 16))),
            new(11, 1, TransformData(10, Array.Empty<long>(), 0)),
            new(12, 2, MonoBehaviourData(10, 30)),
            new(13, 2, MonoBehaviourData(10, 31)),
            new(14, 2, MonoBehaviourData(10, 32)),
            new(15, 2, MonoBehaviourData(10, 0)),
            new(16, 4, TerrainBehaviourData(10, scriptFileId: 1, scriptPathId: 12000)),
            new(30, 3, MonoScriptData("PrefabProbe", "Game", "Game.dll")),
            new(31, 3, MonoScriptData("Absent", "Game", "Game.dll")),
            new(32, 3, MonoScriptData("Gone", "Plugins", "Plugins.dll")),
        };
        return Serialize(types, objects, new[] { "library/unity default resources" });
    }

    private static byte[] TerrainBehaviourData(long gameObject, int scriptFileId, long scriptPathId)
    {
        var s = new ByteSink(0);
        s.I32(0); s.I64(gameObject);
        s.U8(1);
        s.I32(scriptFileId); s.I64(scriptPathId);
        s.Str(string.Empty);
        s.I32(0); s.I64(0); // m_TerrainData: not decoded yet
        s.F32(2000f);       // m_TreeDistance
        return s.ToArray();
    }

    private static byte[] MonoBehaviourWithTextData(long gameObject, long script, string text)
    {
        var s = new ByteSink(0);
        s.I32(0); s.I64(gameObject);
        s.U8(1);
        s.I32(0); s.I64(script);
        s.Str(string.Empty); // m_Name
        s.Str(text);         // m_Text
        return s.ToArray();
    }

    /// <summary>
    /// Boot-managers bundle (#116): mainData holds the InputManager (axes "CameraToggle" and "Gather Coins") and a
    /// scene root "MainRoot"; level0 and level1 are plain scenes ("Level1Root", "Level2Root") with no managers.
    /// Level index 1 is file level0, index 2 is file level1.
    /// </summary>
    public static IReadOnlyList<(string name, byte[] data)> BuildManagerBootEntries() =>
        new (string, byte[])[]
        {
            ("mainData", BuildManagerMainData()),
            ("level0", BuildPlainScene("Level1Root", 100)),
            ("level1", BuildPlainScene("Level2Root", 300)),
        };

    /// <summary>InputManager type tree: m_Axes is an array of AxisDefinition records (fields as the real class lays them out).</summary>
    private static readonly IReadOnlyList<TreeNode> InputManagerTree = BuildInputManagerTree();

    private static IReadOnlyList<TreeNode> BuildInputManagerTree()
    {
        var nodes = new List<TreeNode>
        {
            new("InputManager", "Base", 0),
            new("vector", "m_Axes", 1),
            new("Array", "Array", 2, -1, 1),
            new("int", "size", 3, 4),
            new("AxisDefinition", "data", 3),
        };
        foreach (string field in new[] { "m_Name", "descriptiveName", "negativeButton", "positiveButton", "altNegativeButton", "altPositiveButton" })
        {
            nodes.Add(new("string", field, 4));
            nodes.Add(new("Array", "Array", 5, -1, 1, AlignFlag));
            nodes.Add(new("int", "size", 6, 4));
            nodes.Add(new("char", "data", 6, 1));
        }

        nodes.Add(new("float", "gravity", 4, 4));
        nodes.Add(new("float", "dead", 4, 4));
        nodes.Add(new("float", "sensitivity", 4, 4));
        nodes.Add(new("int", "type", 4, 4));
        nodes.Add(new("int", "axis", 4, 4));
        nodes.Add(new("int", "joyNum", 4, 4));
        return nodes;
    }

    private static byte[] InputManagerData(params string[] axisNames)
    {
        var s = new ByteSink(0);
        s.I32(axisNames.Length);
        foreach (string name in axisNames)
        {
            s.Str(name);
            s.Str(string.Empty); // descriptiveName
            s.Str(string.Empty); // negativeButton
            s.Str(string.Empty); // positiveButton
            s.Str(string.Empty); // altNegativeButton
            s.Str(string.Empty); // altPositiveButton
            s.F32(3f);           // gravity
            s.F32(0.001f);       // dead
            s.F32(3f);           // sensitivity
            s.I32(0);            // type: KeyOrMouseButton
            s.I32(1);            // axis
            s.I32(0);            // joyNum
        }

        return s.ToArray();
    }

    private static byte[] BuildManagerMainData()
    {
        var types = new List<TypeDef>
        {
            new(ClassInputManager, InputManagerTree),
            new(ClassGameObject, GameObjectTree),
            new(ClassTransform, TransformTree),
        };
        var objects = new List<ObjDef>
        {
            new(1, 0, InputManagerData("CameraToggle", "Gather Coins")),
            new(200, 1, GameObjectData("MainRoot", (0, 201))),
            new(201, 2, TransformData(200, Array.Empty<long>(), 0)),
        };
        return Serialize(types, objects, Array.Empty<string>());
    }

    private static byte[] BuildPlainScene(string rootName, long rootId)
    {
        var types = new List<TypeDef>
        {
            new(ClassGameObject, GameObjectTree),
            new(ClassTransform, TransformTree),
        };
        var objects = new List<ObjDef>
        {
            new(rootId, 0, GameObjectData(rootName, (0, rootId + 1))),
            new(rootId + 1, 1, TransformData(rootId, Array.Empty<long>(), 0)),
        };
        return Serialize(types, objects, Array.Empty<string>());
    }

    private static byte[] BuildMainData()
    {
        var types = new List<TypeDef> { new(ClassResourceManager, ResourceManagerTree) };
        var objects = new List<ObjDef>
        {
            new(1, 0, ResourceManagerData(("prefabs/hero", 1, 10), ("meshes/box", 1, 40))),
        };
        return Serialize(types, objects, new[] { "sharedassets0.assets" });
    }

    private static byte[] BuildLevel0()
    {
        var types = new List<TypeDef>
        {
            new(ClassGameObject, GameObjectTree),
            new(ClassTransform, TransformTree),
        };
        var objects = new List<ObjDef>
        {
            new(100, 0, GameObjectData("Level1Root", (0, 101))),
            new(101, 1, TransformData(100, Array.Empty<long>(), 0)),
        };
        return Serialize(types, objects, Array.Empty<string>());
    }

    private static byte[] BuildSharedAssets()
    {
        var types = new List<TypeDef>
        {
            new(ClassGameObject, GameObjectTree),
            new(ClassTransform, TransformTree),
            new(ClassMonoBehaviour, MonoBehaviourTree),
            new(ClassMeshFilter, MeshFilterTree),
            new(ClassMonoScript, MonoScriptTree),
            new(ClassMesh, MeshTree),
        };
        var objects = new List<ObjDef>
        {
            new(10, 0, GameObjectData("HeroRoot", (0, 11), (0, 12), (0, 13))),
            new(11, 1, TransformData(10, new long[] { 21 }, 0)),
            new(12, 2, MonoBehaviourData(10, 30)),
            new(13, 3, MeshFilterData(10, 40)),
            new(20, 0, GameObjectData("HeroChild", (0, 21), (0, 22))),
            new(21, 1, TransformData(20, Array.Empty<long>(), 11)),
            new(22, 2, MonoBehaviourData(20, 30)),
            new(30, 4, MonoScriptData("PrefabProbe", "Game", "Game.dll")),
            new(40, 5, MeshData("BoxMesh")),
        };
        return Serialize(types, objects, Array.Empty<string>());
    }

    private static byte[] BuildProbeAssembly(CorFlags flags = CorFlags.ILOnly)
    {
        var mb = new MetadataBuilder();
        mb.AddModule(0, mb.GetOrAddString("Game.dll"), mb.GetOrAddGuid(Guid.NewGuid()), default, default);
        mb.AddAssembly(mb.GetOrAddString("Game"), new Version(1, 0, 0, 0), default, default, default, AssemblyHashAlgorithm.None);

        AssemblyReferenceHandle mscorlib = mb.AddAssemblyReference(
            mb.GetOrAddString("mscorlib"), new Version(2, 0, 0, 0), default,
            mb.GetOrAddBlob(MscorlibPublicKeyToken), default, default);
        AssemblyReferenceHandle unity = mb.AddAssemblyReference(
            mb.GetOrAddString("UnityEngine"), new Version(0, 0, 0, 0), default, default, default, default);

        TypeReferenceHandle monoBehaviour = mb.AddTypeReference(unity, mb.GetOrAddString("UnityEngine"), mb.GetOrAddString("MonoBehaviour"));

        var voidSigBlob = new BlobBuilder();
        new BlobEncoder(voidSigBlob).MethodSignature(isInstanceMethod: true).Parameters(0, r => r.Void(), p => { });
        BlobHandle voidSig = mb.GetOrAddBlob(voidSigBlob);

        var boolFieldBlob = new BlobBuilder();
        new BlobEncoder(boolFieldBlob).FieldSignature().Boolean();
        BlobHandle boolFieldSig = mb.GetOrAddBlob(boolFieldBlob);

        MemberReferenceHandle baseCtor = mb.AddMemberReference(monoBehaviour, mb.GetOrAddString(".ctor"), voidSig);
        FieldDefinitionHandle awakeField = mb.AddFieldDefinition(FieldAttributes.Public, mb.GetOrAddString("AwakeCalled"), boolFieldSig);

        var ilStream = new BlobBuilder();
        var bodies = new MethodBodyStreamEncoder(ilStream);

        var ctorIl = new InstructionEncoder(new BlobBuilder());
        ctorIl.OpCode(ILOpCode.Ldarg_0);
        ctorIl.Call(baseCtor);
        ctorIl.OpCode(ILOpCode.Ret);
        int ctorBody = bodies.AddMethodBody(ctorIl);

        var awakeIl = new InstructionEncoder(new BlobBuilder());
        awakeIl.OpCode(ILOpCode.Ldarg_0);
        awakeIl.OpCode(ILOpCode.Ldc_i4_1);
        awakeIl.OpCode(ILOpCode.Stfld);
        awakeIl.Token(awakeField);
        awakeIl.OpCode(ILOpCode.Ret);
        int awakeBody = bodies.AddMethodBody(awakeIl);

        mb.AddTypeDefinition(default, default, mb.GetOrAddString("<Module>"), default,
            MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));
        mb.AddTypeDefinition(TypeAttributes.Public | TypeAttributes.Class, mb.GetOrAddString("Game"), mb.GetOrAddString("PrefabProbe"),
            monoBehaviour, MetadataTokens.FieldDefinitionHandle(1), MetadataTokens.MethodDefinitionHandle(1));

        mb.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName,
            MethodImplAttributes.IL, mb.GetOrAddString(".ctor"), voidSig, ctorBody, MetadataTokens.ParameterHandle(1));
        mb.AddMethodDefinition(MethodAttributes.Public | MethodAttributes.HideBySig,
            MethodImplAttributes.IL, mb.GetOrAddString("Awake"), voidSig, awakeBody, MetadataTokens.ParameterHandle(1));

        var pe = new ManagedPEBuilder(new PEHeaderBuilder(imageCharacteristics: Characteristics.Dll), new MetadataRootBuilder(mb), ilStream,
            flags: flags);
        var output = new BlobBuilder();
        pe.Serialize(output);
        return output.ToArray();
    }

    private static byte[] GameObjectData(string name, params (int File, long Path)[] components)
    {
        var s = new ByteSink(0);
        s.I32(components.Length);
        foreach (var (file, path) in components) { s.I32(file); s.I64(path); }
        s.I32(0);
        s.Str(name);
        s.I32(0);
        s.U8(1);
        return s.ToArray();
    }

    private static byte[] TransformData(long gameObject, long[] children, long father)
    {
        var s = new ByteSink(0);
        s.I32(0); s.I64(gameObject);
        s.I32(children.Length);
        foreach (long c in children) { s.I32(0); s.I64(c); }
        s.I32(0); s.I64(father);
        return s.ToArray();
    }

    private static byte[] MeshFilterData(long gameObject, long mesh)
    {
        var s = new ByteSink(0);
        s.I32(0); s.I64(gameObject);
        s.I32(0); s.I64(mesh);
        return s.ToArray();
    }

    private static byte[] MeshData(string name)
    {
        var s = new ByteSink(0);
        s.Str(name);
        return s.ToArray();
    }

    private static byte[] MonoBehaviourData(long gameObject, long script)
    {
        var s = new ByteSink(0);
        s.I32(0); s.I64(gameObject);
        s.U8(1);
        s.I32(0); s.I64(script);
        s.Str(string.Empty);
        return s.ToArray();
    }

    private static byte[] MonoScriptData(string className, string ns, string assemblyName)
    {
        var s = new ByteSink(0);
        s.Str(className);
        s.Str(className);
        s.Str(ns);
        s.Str(assemblyName);
        return s.ToArray();
    }

    private static byte[] ResourceManagerData(params (string Path, int FileId, long PathId)[] entries)
    {
        var s = new ByteSink(0);
        s.I32(entries.Length);
        foreach (var (path, fileId, pathId) in entries)
        {
            s.Str(path);
            s.I32(fileId);
            s.I64(pathId);
        }
        return s.ToArray();
    }

    private static byte[] Serialize(List<TypeDef> types, List<ObjDef> objects, string[] externals)
    {
        var m = new ByteSink(HeaderSize);
        m.CString("2020.3.0f1");
        m.I32(19);
        m.U8(1);
        m.I32(types.Count);
        foreach (TypeDef t in types)
        {
            m.I32(t.ClassId);
            m.U8(0);
            m.I16(-1);
            if (t.ClassId < 0 || t.ClassId == ClassMonoBehaviour) m.Bytes(Hash16(0xA0 + t.ClassId));
            m.Bytes(Hash16(0xB0 + t.ClassId));
            WriteBlob(m, t.Tree);
        }

        m.I32(objects.Count);
        var starts = new long[objects.Count];
        long running = 0;
        for (int i = 0; i < objects.Count; i++) { starts[i] = running; running += objects[i].Data.Length; }
        for (int i = 0; i < objects.Count; i++)
        {
            m.Align(4);
            m.I64(objects[i].PathId);
            m.U32((uint)starts[i]);
            m.U32((uint)objects[i].Data.Length);
            m.I32(objects[i].TypeIndex);
        }

        m.I32(0); // script types
        m.I32(externals.Length);
        foreach (string ext in externals)
        {
            m.CString(string.Empty);
            m.Bytes(new byte[16]);
            m.I32(0);
            m.CString(ext);
        }

        m.CString(string.Empty); // user info
        byte[] meta = m.ToArray();
        uint dataOffset = (uint)((HeaderSize + meta.Length + 15) & ~15);
        int fileSize = (int)dataOffset + (int)running;
        byte[] file = new byte[fileSize];

        WriteBE32(file, 0, (uint)meta.Length);
        WriteBE32(file, 4, (uint)fileSize);
        WriteBE32(file, 8, Version);
        WriteBE32(file, 12, dataOffset);
        file[16] = 0;
        Buffer.BlockCopy(meta, 0, file, HeaderSize, meta.Length);
        for (int i = 0; i < objects.Count; i++)
        {
            Buffer.BlockCopy(objects[i].Data, 0, file, (int)dataOffset + (int)starts[i], objects[i].Data.Length);
        }

        return file;
    }

    private static void WriteBlob(ByteSink s, IReadOnlyList<TreeNode> nodes)
    {
        var strings = new List<byte>();
        var offsets = new Dictionary<string, uint>(StringComparer.Ordinal);
        uint Intern(string text)
        {
            if (offsets.TryGetValue(text, out uint off)) return off;
            uint pos = (uint)strings.Count;
            strings.AddRange(Encoding.UTF8.GetBytes(text));
            strings.Add(0);
            offsets[text] = pos;
            return pos;
        }

        var entries = new List<(TreeNode Node, uint TypeOff, uint NameOff)>(nodes.Count);
        foreach (TreeNode n in nodes) entries.Add((n, Intern(n.Type), Intern(n.Name)));

        s.I32(entries.Count);
        s.I32(strings.Count);
        for (int i = 0; i < entries.Count; i++)
        {
            var (n, typeOff, nameOff) = entries[i];
            s.I16(1);
            s.U8((byte)n.Level);
            s.U8((byte)n.TypeFlags);
            s.U32(typeOff);
            s.U32(nameOff);
            s.I32(n.ByteSize);
            s.I32(i);
            s.I32(n.MetaFlag);
        }
        s.Bytes(strings.ToArray());
    }

    private static byte[] Hash16(int seed)
    {
        var b = new byte[16];
        for (int i = 0; i < 16; i++) b[i] = (byte)(seed + i);
        return b;
    }

    private static void WriteBE32(byte[] buf, int off, uint v)
    {
        buf[off] = (byte)(v >> 24);
        buf[off + 1] = (byte)(v >> 16);
        buf[off + 2] = (byte)(v >> 8);
        buf[off + 3] = (byte)v;
    }

    private sealed class ByteSink
    {
        private readonly MemoryStream _ms = new();
        private readonly int _baseOffset;

        public ByteSink(int baseOffset) => _baseOffset = baseOffset;
        public void U8(byte v) => _ms.WriteByte(v);
        public void I16(short v) { U8((byte)v); U8((byte)(v >> 8)); }
        public void I32(int v) => U32((uint)v);
        public void U32(uint v) { U8((byte)v); U8((byte)(v >> 8)); U8((byte)(v >> 16)); U8((byte)(v >> 24)); }
        public void I64(long v) { U32((uint)v); U32((uint)(v >> 32)); }
        public void F32(float v) => U32(BitConverter.SingleToUInt32Bits(v));
        public void Bytes(byte[] data) => _ms.Write(data, 0, data.Length);
        public void CString(string text) { Bytes(Encoding.UTF8.GetBytes(text)); U8(0); }
        public void Align(int n) { while (((_baseOffset + (int)_ms.Length) & (n - 1)) != 0) U8(0); }
        public void Str(string text) { byte[] b = Encoding.UTF8.GetBytes(text); I32(b.Length); Bytes(b); Align(4); }
        public byte[] ToArray() => _ms.ToArray();
    }
}
