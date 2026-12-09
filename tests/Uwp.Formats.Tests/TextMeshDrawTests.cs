#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Uwp.Backend.SilkGL;
using Uwp.Backend.SilkGL.Gui;
using Uwp.Formats.Bundle;
using Uwp.Formats.Serialized;
using Uwp.Runtime.Hosting;
using Uwp.Runtime.Player;
using Xunit;
using UE = UnityEngine;

namespace Uwp.Formats.Tests;

/// <summary>
/// Issue #113: BOXGAME level 1's TextMesh objects produce drawable glyph geometry. The seven labels belong to the
/// "menuItemPrefab" prefab asset in sharedassets1, which level 1's scripts reference and instantiate. Asset objects
/// are never drawn (since #150 a prefab reached through a scene reference is an asset); the instantiated clones are.
/// </summary>
// Loads a level into the static object registry; serialize with the other headless-load classes.
[Collection("PlayerLoop")]
public class TextMeshDrawTests
{
    /// <summary>The level's TextMesh prefab assets (registered by the load, excluded from scene queries).</summary>
    private static UE.TextMesh[] AssetTextMeshes() =>
        UnityEngine.Internal.ObjectRegistry.Snapshot().OfType<UE.TextMesh>().Where(m => !m.m_IsDestroyed && m.m_IsAsset).ToArray();

    /// <summary>Instantiates each distinct prefab root once, as the game does, and returns the clones' TextMeshes.</summary>
    private static UE.TextMesh[] InstantiatePrefabs(UE.TextMesh[] assets, List<UE.GameObject> clones)
    {
        foreach (UE.GameObject root in assets.Select(m => m.transform.root.gameObject).Distinct())
        {
            clones.Add((UE.GameObject)UE.Object.Instantiate(root));
        }

        return clones.SelectMany(c => c.GetComponentsInChildren(typeof(UE.TextMesh), true)).OfType<UE.TextMesh>().ToArray();
    }

    /// <summary>
    /// Destroys every shim object earlier tests left registered. BOXGAME boot tests leave the instantiated level
    /// prefabs (about a hundred active TextMeshes) alive, and both tests here count TextMeshes process-wide.
    /// </summary>
    private static void Isolate()
    {
        foreach (UE.Object o in UnityEngine.Internal.ObjectRegistry.Snapshot())
        {
            if (!o.m_IsDestroyed)
            {
                UnityEngine.Internal.ObjectLifetime.DestroyNow(o);
            }
        }
    }

    [SkippableFact]
    public void BoxGame_Level1_TextMeshesProduceDrawItemsWithGeometry()
    {
        string path = TestBundles.Require("www.kongregate.com__boxgame.unity3d");
        Isolate();

        using BundleFile bundle = BundleReader.Open(path);
        // Same entry handling as TextMeshLoadTests / `uwp run-headless`.
        var entries = bundle.Entries
            .Select(e => (Name: e.Path, Data: GameAssemblyLoadContext.IsDeniedEntryPath(e.Path)
                ? Array.Empty<byte>()
                : e.ReadAllBytes()))
            .ToList();
        var alc = new GameAssemblyLoadContext(entries);

        var messages = new List<string>();
        var loader = new SceneLoader(bundle, alc, new MonoBehaviourHydrator(), messages.Add);
        loader.LoadLevel(1);

        UE.TextMesh[] assets = AssetTextMeshes();
        Assert.Equal(7, assets.Length);

        var fonts = new FontAtlasCache(Uwp.Backend.SilkGL.Assets.DefaultAssets.RegularFontBytes,
                                       Uwp.Backend.SilkGL.Assets.DefaultAssets.BoldFontBytes);

        // The prefab assets themselves are never drawn.
        Assert.All(assets, m => Assert.False(m.gameObject.activeInHierarchy));
        Assert.Empty(TextMeshDrawList.Build(assets, fonts, null, null));

        // Instantiated as the game does, each label yields one item with glyph quads.
        var clones = new List<UE.GameObject>();
        try
        {
            UE.TextMesh[] meshes = InstantiatePrefabs(assets, clones);
            Assert.Equal(7, meshes.Length);
            Assert.All(meshes, m => Assert.True(m.gameObject.activeInHierarchy));
            List<TextMeshDrawItem> items = TextMeshDrawList.Build(meshes, fonts, null, null);

            Assert.Equal(7, items.Count);
            Assert.All(items, item => Assert.True(item.QuadCount > 0, "TextMesh draw item has no glyph quads"));
            Assert.All(items, item => Assert.All(item.Geometry.Vertices, v => Assert.True(float.IsFinite(v))));
        }
        finally
        {
            foreach (UE.GameObject c in clones) UE.Object.DestroyImmediate(c);
        }
    }

    /// <summary>
    /// The renderer's collection seam (GlSceneRenderer.CollectTextDraws, called by DrawCamera before the TextMesh
    /// draw): the seven labels come back sorted back to front, and a second frame reuses their cached geometry.
    /// </summary>
    [SkippableFact]
    public void BoxGame_Level1_SceneRendererCollectsAllSevenLabelsBackToFront()
    {
        string path = TestBundles.Require("www.kongregate.com__boxgame.unity3d");

        // Other tests in this collection leave their loaded objects registered and the renderer collects every active
        // TextMesh, so start from an empty registry.
        Isolate();
        var clones = new List<UE.GameObject>();
        UE.GameObject camGo = new UE.GameObject("textmesh-collect-camera");
        try
        {
            using BundleFile bundle = BundleReader.Open(path);
            var entries = bundle.Entries
                .Select(e => (Name: e.Path, Data: GameAssemblyLoadContext.IsDeniedEntryPath(e.Path)
                    ? Array.Empty<byte>()
                    : e.ReadAllBytes()))
                .ToList();
            var alc = new GameAssemblyLoadContext(entries);

            var messages = new List<string>();
            var loader = new SceneLoader(bundle, alc, new MonoBehaviourHydrator(), messages.Add);
            loader.LoadLevel(1);

            UE.TextMesh[] meshes = InstantiatePrefabs(AssetTextMeshes(), clones);
            Assert.Equal(7, meshes.Length);

            UE.Camera cam = camGo.AddComponent<UE.Camera>();
            float[] view = Uwp.Backend.SilkGL.SceneMath.FromShim(cam.worldToCameraMatrix);
            var renderer = new GlSceneRenderer();

            List<TextMeshDrawItem> first = renderer.CollectTextDraws(cam, view);
            Assert.Equal(7, first.Count);
            Assert.All(first, item => Assert.True(item.QuadCount > 0, "TextMesh draw item has no glyph quads"));
            float[] depths = first.Select(i => i.CameraDepth).ToArray();
            Assert.Equal(depths.OrderByDescending(d => d).ToArray(), depths);

            // Next frame, nothing changed: every label reuses its cached geometry.
            List<TextMeshDrawItem> second = renderer.CollectTextDraws(cam, view);
            Assert.Equal(7, second.Count);
            int reused = first.Count(f => second.Any(s => ReferenceEquals(s.Geometry, f.Geometry)));
            Assert.Equal(7, reused);
        }
        finally
        {
            UE.Object.DestroyImmediate(camGo);
            foreach (UE.GameObject c in clones)
                if (c != null) UE.Object.DestroyImmediate(c);
        }
    }
}
