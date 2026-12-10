using System.Linq;
using Uwp.Backend.SilkGL;
using Uwp.Formats.Assets;
using Uwp.Formats.Bundle;
using Uwp.Runtime.Player;
using Uwp.Runtime.Player.Hydration;
using UE = UnityEngine;
using Xunit;

namespace Uwp.Formats.Tests;

[Collection("PlayerLoop")]
public sealed class SpriteBundleTests
{
    private const string Doves = "cdn.nitrome.com__jam__games__collection__8bitdoves__8bitdoves-game.unity3d";

    [SkippableFact]
    public void RealSpriteAndRendererResolveThroughLoader()
    {
        using BundleFile bundle = BundleReader.Open(TestBundles.Require(Doves));
        var loader = new SceneLoader(bundle, alc: null, new MonoBehaviourHydrator(), log: null);
        var file = loader.Files.Single(f => f.Name == "sharedassets0.assets");
        var entry = file.Objects.First(o => o.ClassId == 213);
        var sprite = Assert.IsType<UE.Sprite>(loader.Resolve(file, new(0, entry.PathId)));
        Assert.Equal("transition8", sprite.name);
        Assert.Equal(new UE.Rect(0, 0, 16, 16), sprite.textureRect);
        Assert.Equal(new UE.Vector2(8, 8), sprite.pivot);
        Assert.Equal(100f, sprite.pixelsPerUnit);
        Assert.NotNull(sprite.texture);
        Assert.Equal(new[] { 0, 1, 2, 2, 1, 3 }, sprite.RenderIndices);
        var renderer = file.Objects.First(o => o.ClassId == ClassId.SpriteRenderer);
        var hydrated = Assert.IsType<UE.SpriteRenderer>(loader.Resolve(file, new(0, renderer.PathId)));
        Assert.Equal("Sprites-Default", hydrated.sharedMaterial.name);
    }

    [SkippableTheory]
    [InlineData(Doves, 119)]
    [InlineData("cdn.nitrome.com__jam__games__collection__nitenite__assets__nitenite-game.unity3d", 26)]
    [InlineData("cdn.nitrome.com__jam__games__collection__rockitty9lives__assets__rockitty9lives-game.unity3d", 19)]
    [InlineData("uploads.ungrounded.net__alternate__791000__791693_alternate_13998_r15.zip__ADanceofFireAndIce.unity3d", 20)]
    [InlineData("www.kongregate.com__soccerphysics.unity3d", 0)]
    [InlineData("www.miniclip.com__games__age-of-speed-underworld__en__aos3.unity3d", 885)]
    public void BundleSpriteInventoryAndDrawability(string name, int expectedSerialized)
    {
        using BundleFile bundle = BundleReader.Open(TestBundles.Require(name));
        var loader = new SceneLoader(bundle, alc: null, new MonoBehaviourHydrator(), log: null);
        var all = loader.Files.SelectMany(f => f.Objects.Where(o => o.ClassId == ClassId.SpriteRenderer).Select(o => (File: f, Object: o))).ToArray();
        Assert.Equal(expectedSerialized, all.Length);
        if (expectedSerialized == 0)
        {
            // Soccer Physics is the negative control: it ships 2D bodies, not sprites.
            Assert.Contains(loader.Files.SelectMany(f => f.Objects), o => o.ClassId == ClassId.Rigidbody2D);
            return;
        }

        var candidate = all.Select(p => loader.Resolve(p.File, new(0, p.Object.PathId)))
            .OfType<UE.SpriteRenderer>().FirstOrDefault(r => r.sprite?.texture != null);
        Assert.NotNull(candidate);
        // A sprite-bearing prefab may not be activated at boot. Draw its actual loaded sprite on a
        // controlled camera so a game script/level dependency cannot turn the geometry assertion into a skip.
        var go = new UE.GameObject("real-bundle-sprite");
        var cameraGo = new UE.GameObject("real-bundle-camera");
        try
        {
            var renderer = go.AddComponent<UE.SpriteRenderer>();
            renderer.sprite = candidate.sprite;
            renderer.color = candidate.color;
            renderer.sharedMaterial = candidate.sharedMaterial;
            var camera = cameraGo.AddComponent<UE.Camera>();
            using var scene = new GlSceneRenderer();
            var item = Assert.Single(scene.CollectSpriteDraws(camera, SceneMath.FromShim(camera.worldToCameraMatrix)), i => i.Renderer == renderer);
            Assert.Same(candidate.sprite.texture, item.Texture);
            Assert.True(item.VertexCount >= 3);
            Assert.All(scene.SpriteVertices.Skip(item.FirstVertex * 9).Take(item.VertexCount * 9), v => Assert.True(float.IsFinite(v)));
        }
        finally
        {
            UE.Object.DestroyImmediate(go);
            UE.Object.DestroyImmediate(cameraGo);
        }
    }

    [SkippableTheory]
    [InlineData(50, "Rigidbody2D")]
    [InlineData(58, "CircleCollider2D")]
    [InlineData(60, "PolygonCollider2D")]
    [InlineData(61, "BoxCollider2D")]
    public void RealPhysicsComponentIsStored(int classId, string expectedType)
    {
        using BundleFile bundle = BundleReader.Open(TestBundles.Require(Doves));
        var loader = new SceneLoader(bundle, alc: null, new MonoBehaviourHydrator(), log: null);
        var file = loader.Files.Single(f => f.Name == "sharedassets1.assets");
        var entry = file.Objects.First(o => o.ClassId == classId);
        var component = Assert.IsAssignableFrom<UE.Component>(loader.Resolve(file, new(0, entry.PathId)));
        Assert.Equal(expectedType, component.GetType().Name);
        Assert.Contains(component, component.gameObject.GetComponents(component.GetType()));
        switch (component)
        {
            case UE.Rigidbody2D body:
                Assert.Equal(0.01f, body.mass);
                Assert.Equal(0f, body.gravityScale);
                Assert.True(body.fixedAngle);
                Assert.Same(body, body.gameObject.rigidbody2D);
                break;
            case UE.CircleCollider2D circle:
                Assert.Equal(0.08f, circle.radius);
                break;
            case UE.PolygonCollider2D polygon:
                Assert.Equal(new[] { new UE.Vector2(0, -.16f), new UE.Vector2(.16f, -.16f), new UE.Vector2(.16f, 0) }, polygon.points);
                break;
            case UE.BoxCollider2D box:
                Assert.True(box.enabled);
                Assert.Equal(new UE.Vector2(.16f, .16f), box.size);
                Assert.Equal(new UE.Vector2(.08f, -.08f), box.center);
                break;
        }
    }

    [SkippableFact]
    public void RealPhysicsMaterialAndSortingLayerManagerRetainSerializedValues()
    {
        using BundleFile bundle = BundleReader.Open(TestBundles.Require(Doves));
        var loader = new SceneLoader(bundle, alc: null, new MonoBehaviourHydrator(), log: null);
        var file = loader.Files.Single(f => f.Name == "sharedassets1.assets");
        var entry = file.Objects.Single(o => o.ClassId == ClassId.PhysicsMaterial2D);
        var material = Assert.IsType<UE.PhysicsMaterial2D>(loader.Resolve(file, new(0, entry.PathId)));
        Assert.Equal("Player Material", material.name);
        Assert.Equal(.78f, material.bounciness);
        loader.ApplyGlobalManagers();
        try
        {
            int background = unchecked((int)3952356333u);
            Assert.Equal("Background", UE.SortingLayers.Name(background));
            Assert.True(UE.SortingLayers.Rank(background) < UE.SortingLayers.Rank(0));
        }
        finally { UE.SortingLayers.Clear(); }
    }
}
