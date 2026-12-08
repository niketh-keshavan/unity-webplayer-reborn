using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
/// Scene loader checks against the real bundles in testdata/. Every case is a no-op when its bundle is absent.
/// </summary>
public class SceneLoaderTests
{
    private static string? FindBundle(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "testdata", name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static SceneLoader Open(string path, StubHydrator hydrator, out BundleFile bundle)
    {
        bundle = BundleReader.Open(path);
        return new SceneLoader(bundle, alc: null, hydrator, log: null);
    }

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

    [Fact]
    public void SlenderLevel0_BuildsHierarchyAndBuiltins()
    {
        string? path = FindBundle("slender-eight-pages.unity3d");
        if (path is null)
        {
            return;
        }

        var hydrator = new StubHydrator();
        SceneLoader loader = Open(path, hydrator, out BundleFile bundle);
        using (bundle)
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

    [Fact]
    public void AngryBotsLevel1_LineRendererComponentsAreCreated()
    {
        // Regression (#29): class 120 (LineRenderer) was skipped, so LaserScope.Update dereferenced a null renderer.
        string? path = FindBundle("angry-bots.unity3d");
        if (path is null)
        {
            return;
        }

        var hydrator = new StubHydrator();
        SceneLoader loader = Open(path, hydrator, out BundleFile bundle);
        using (bundle)
        {
            LoadedScene scene = loader.LoadLevel(1);
            int lineRenderers = scene.RootObjects.Sum(g => g.GetComponentsInChildren<UE.LineRenderer>(true).Length);
            Assert.True(lineRenderers > 0, "level1 has LineRenderer components (LaserScope)");
            Assert.DoesNotContain(loader.Warnings, w => w.Contains("class 120"));
        }
    }

    [Fact]
    public void AngryBotsMainData_RootsAndScripts()
    {
        string? path = FindBundle("angry-bots.unity3d");
        if (path is null)
        {
            return;
        }

        var hydrator = new StubHydrator();
        SceneLoader loader = Open(path, hydrator, out BundleFile bundle);
        using (bundle)
        {
            // mainData (level 0), level1, level2; the bundle's own level0 file is not used by the web convention.
            Assert.Equal(3, loader.LevelCount);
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

    [Theory]
    [InlineData("tropical-skiing.unity3d")]
    [InlineData("angry-bots.unity3d")]
    [InlineData("lego-star-wars-yoda-chronicles.unity3d")]
    [InlineData("slender-eight-pages.unity3d")]
    public void EveryLevel_LoadsWithoutThrowing(string bundleName)
    {
        string? path = FindBundle(bundleName);
        if (path is null)
        {
            return;
        }

        var hydrator = new StubHydrator();
        SceneLoader loader = Open(path, hydrator, out BundleFile bundle);
        using (bundle)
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
}
