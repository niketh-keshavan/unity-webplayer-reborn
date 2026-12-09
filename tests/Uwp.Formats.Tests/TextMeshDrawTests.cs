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
/// Issue #113: BOXGAME level 1's TextMesh objects produce drawable glyph geometry. The seven objects are children of
/// an inactive "menuItemPrefab" root, so they are not drawn at load (as in Unity); once active they produce items.
/// </summary>
// Loads a level into the static object registry; serialize with the other headless-load classes.
[Collection("PlayerLoop")]
public class TextMeshDrawTests
{
    [SkippableFact]
    public void BoxGame_Level1_TextMeshesProduceDrawItemsWithGeometry()
    {
        string path = TestBundles.Require("www.kongregate.com__boxgame.unity3d");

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

        UE.TextMesh[] meshes = UE.Resources.FindObjectsOfTypeAll(typeof(UE.TextMesh))
            .OfType<UE.TextMesh>()
            .ToArray();
        Assert.Equal(7, meshes.Length);

        var fonts = new FontAtlasCache(Uwp.Backend.SilkGL.Assets.DefaultAssets.RegularFontBytes,
                                       Uwp.Backend.SilkGL.Assets.DefaultAssets.BoldFontBytes);

        // At load the objects are inactive (children of "menuItemPrefab"), so nothing is drawn.
        Assert.All(meshes, m => Assert.False(m.gameObject.activeInHierarchy));
        Assert.Empty(TextMeshDrawList.Build(meshes, fonts, null, null));

        // Once active (as the game makes menu items active), each TextMesh yields one item with glyph quads.
        // The objects sit under the inactive "menuItemPrefab" root, so the whole ancestor chain must be active.
        foreach (UE.TextMesh m in meshes)
            for (UE.Transform? t = m.transform; t != null; t = t.parent)
                t.gameObject.SetActive(true);
        List<TextMeshDrawItem> items = TextMeshDrawList.Build(meshes, fonts, null, null);

        Assert.Equal(7, items.Count);
        Assert.All(items, item => Assert.True(item.QuadCount > 0, "TextMesh draw item has no glyph quads"));
        Assert.All(items, item => Assert.All(item.Geometry.Vertices, v => Assert.True(float.IsFinite(v))));
    }

    /// <summary>
    /// The renderer's collection seam (GlSceneRenderer.CollectTextDraws, called by DrawCamera before the TextMesh
    /// draw): the seven labels come back sorted back to front, and a second frame reuses their cached geometry.
    /// </summary>
    [SkippableFact]
    public void BoxGame_Level1_SceneRendererCollectsAllSevenLabelsBackToFront()
    {
        string path = TestBundles.Require("www.kongregate.com__boxgame.unity3d");

        // Other tests in this collection leave their loaded objects registered, so take only the TextMeshes this
        // load adds, and destroy them afterwards so the count of the other test in this class stays at seven.
        UE.TextMesh[] before = UE.Resources.FindObjectsOfTypeAll(typeof(UE.TextMesh)).OfType<UE.TextMesh>().ToArray();
        UE.TextMesh[] meshes = Array.Empty<UE.TextMesh>();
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

            meshes = UE.Resources.FindObjectsOfTypeAll(typeof(UE.TextMesh))
                .OfType<UE.TextMesh>()
                .Except(before)
                .ToArray();
            Assert.Equal(7, meshes.Length);
            foreach (UE.TextMesh m in meshes)
                for (UE.Transform? t = m.transform; t != null; t = t.parent)
                    t.gameObject.SetActive(true);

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
            foreach (UE.TextMesh m in meshes)
                if (m != null) UE.Object.DestroyImmediate(m.gameObject);
        }
    }
}
