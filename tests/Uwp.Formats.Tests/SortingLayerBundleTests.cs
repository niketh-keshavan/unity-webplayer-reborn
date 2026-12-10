using System.Collections.Generic;
using System.Linq;
using Uwp.Backend.SilkGL;
using Uwp.Formats.Assets;
using Uwp.Formats.Serialized;
using Uwp.Runtime.Player;
using Uwp.Runtime.Player.Hydration;
using UE = UnityEngine;
using Xunit;

namespace Uwp.Formats.Tests;

public sealed class SortingLayerBundleTests
{
    [SkippableFact]
    public void NiteniteHydratesSortingLayerAndDrawsInTagManagerOrder() => Verify(
        "cdn.nitrome.com__jam__games__collection__nitenite__assets__nitenite-game.unity3d",
        ("black bg", 3765960459u));

    [SkippableFact]
    public void RockittyHydratesSortingLayersAndDrawsInTagManagerOrder() => Verify(
        "cdn.nitrome.com__jam__games__collection__rockitty9lives__assets__rockitty9lives-game.unity3d",
        ("mine", 3294894825u), ("rocket", 3294894825u));

    [SkippableFact]
    public void DanceOfFireAndIceHydratesSortingLayersAndDrawsInTagManagerOrder() => Verify(
        "uploads.ungrounded.net__alternate__791000__791693_alternate_13998_r15.zip__ADanceofFireAndIce.unity3d",
        ("Ring", 2236660977u), ("Floor", 2973111929u));

    private static void Verify(string bundle, params (string Name, uint Id)[] expected)
    {
        var loader = TestBundles.NewLoader(TestBundles.Require(bundle), new MonoBehaviourHydrator(), log: null);
        var manager = loader.Files.SelectMany(f => f.Objects.Where(o => o.ClassId == 78)
            .Select(o => f.ReadObject(o))).OfType<TypeTreeObject>().First();
        var ranks = TreeValues.Items(TreeValues.Get(manager, "m_SortingLayers"))
            .Cast<TypeTreeObject>().Select((layer, rank) => ((uint)TreeValues.Get(layer, "uniqueID")!, rank))
            .ToDictionary(layer => layer.Item1, layer => layer.rank);
        var found = new HashSet<string>();
        var hydrated = new Dictionary<string, int>();
        var wanted = expected.ToDictionary(pair => pair.Name, pair => pair.Id);
        var hosts = new List<UE.GameObject>();
        var loadedHosts = new HashSet<UE.GameObject>();
        var cameraHost = new UE.GameObject("sorting layer test camera");
        var texture = new UE.Texture2D(8, 8);
        var sprite = UE.Sprite.Create(texture, new UE.Rect(0, 0, 8, 8), new UE.Vector2(.5f, .5f));
        try
        {
            loader.ApplyGlobalManagers();
            foreach (var file in loader.Files)
            {
                var gameObjects = file.Objects.Where(o => o.ClassId == ClassId.GameObject).ToDictionary(o => o.PathId);
                foreach (var entry in file.Objects.Where(o => o.ClassId == ClassId.SpriteRenderer))
                {
                    var raw = Assert.IsType<TypeTreeObject>(file.ReadObject(entry));
                    if (!TreeValues.TryPPtr(TreeValues.Get(raw, "m_GameObject"), out var owner) || owner.FileId != 0 ||
                        !gameObjects.TryGetValue(owner.PathId, out var ownerEntry)) continue;
                    var rawOwner = Assert.IsType<TypeTreeObject>(file.ReadObject(ownerEntry));
                    var name = TreeValues.Str(TreeValues.Get(rawOwner, "m_Name"));
                    if (!wanted.TryGetValue(name, out uint id)) continue;
                    var renderer = Assert.IsType<UE.SpriteRenderer>(loader.Resolve(file, new(0, entry.PathId)));
                    if (renderer.gameObject != null) loadedHosts.Add(renderer.gameObject);
                    Assert.Equal(id, Assert.IsType<uint>(TreeValues.Get(raw, "m_SortingLayerID")));
                    Assert.Equal(id, unchecked((uint)renderer.sortingLayerID));
                    hydrated[name] = renderer.sortingLayerID;
                    found.Add(name);
                }
            }
            Assert.Equal(wanted.Keys.Order(), found.Order());

            // Some fixtures are inactive prefabs. Draw isolated stand-ins with the hydrated IDs so
            // the real sprite queue and production sort can be tested without boot timing or culling.
            var drawRanks = new Dictionary<UE.SpriteRenderer, int>();
            foreach (var pair in hydrated.Append(new KeyValuePair<string, int>("Default control", 0)))
            {
                var host = new UE.GameObject(pair.Key);
                hosts.Add(host);
                var renderer = host.AddComponent<UE.SpriteRenderer>();
                renderer.sprite = sprite;
                renderer.sortingLayerID = pair.Value;
                int rank = ranks[unchecked((uint)pair.Value)];
                renderer.sortingOrder = -rank; // Higher rank deliberately has a lower sorting order.
                drawRanks.Add(renderer, rank);
            }
            var camera = cameraHost.AddComponent<UE.Camera>();
            var items = new SpriteDrawList().Build(drawRanks.Keys.OrderByDescending(r => drawRanks[r]), camera,
                SceneMath.FromShim(camera.worldToCameraMatrix));
            Assert.Equal(drawRanks.Count, items.Count);
            Assert.True(drawRanks.Values.Distinct().Count() > 1);
            var sorted = GlSceneRenderer.SortTransparentDraws(items.Select(i => new GlSceneRenderer.DrawItem(i)).ToList(),
                hasSprites: true);
            Assert.Equal(drawRanks.Values.Order(), sorted.Select(i => drawRanks[i.Sprite.GetValueOrDefault().Renderer]));
        }
        finally
        {
            foreach (var host in hosts.Concat(loadedHosts)) UE.Object.DestroyImmediate(host);
            UE.Object.DestroyImmediate(cameraHost);
            UE.Object.DestroyImmediate(sprite);
            UE.Object.DestroyImmediate(texture);
            UE.SortingLayers.Clear();
        }
    }
}
