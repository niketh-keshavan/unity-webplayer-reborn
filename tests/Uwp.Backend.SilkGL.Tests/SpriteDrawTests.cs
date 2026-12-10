using System.Linq;
using UnityEngine;
using Xunit;
using Object = UnityEngine.Object;

namespace Uwp.Backend.SilkGL.Tests;

public sealed class SpriteDrawTests
{
    [Fact]
    public void DrawListUsesSubrectPivotScaleTintAndSortPriority()
    {
        var go = new GameObject("sprite draw test");
        var cameraGo = new GameObject("sprite camera");
        var back = new GameObject("back sprite");
        var far = new GameObject("far sprite");
        var tex = new Texture2D(32, 32);
        var sprite = Sprite.Create(tex, new Rect(8, 4, 8, 12), new Vector2(0.25f, 0.5f), 4);
        try
        {
            var cam = cameraGo.AddComponent<Camera>();
            cam.orthographic = true;
            var front = go.AddComponent<SpriteRenderer>();
            front.sprite = sprite;
            front.color = new Color(.25f, .5f, .75f, .5f);
            front.sortingOrder = 2;
            var lowerLayer = back.AddComponent<SpriteRenderer>();
            lowerLayer.sprite = sprite;
            lowerLayer.sortingLayerID = 125;
            lowerLayer.sortingOrder = 500;
            SortingLayers.Register(125, "Below", -1);
            var further = far.AddComponent<SpriteRenderer>();
            further.sprite = sprite;
            further.sortingOrder = 2;
            far.transform.position = new Vector3(0, 0, 8);
            using var scene = new GlSceneRenderer();
            var list = GlSceneRenderer.SortTransparentDraws(
                    scene.CollectSpriteDraws(cam, SceneMath.FromShim(cam.worldToCameraMatrix))
                         .Select(i => new GlSceneRenderer.DrawItem(i)).ToList(), hasSprites: true)
                .Select(i => i.Sprite.GetValueOrDefault()).ToList();
            Assert.Equal(new[] { lowerLayer, further, front }, list.Select(i => i.Renderer));
            Assert.Equal(6, list[2].VertexCount);
            Assert.Equal(new[] { -.5f, -1.5f, 0, .25f, .125f, .25f, .5f, .75f, .5f },
                scene.SpriteVertices.Skip(list[2].FirstVertex * 9).Take(9));
        }
        finally
        {
            SortingLayers.Clear();
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(cameraGo);
            Object.DestroyImmediate(back);
            Object.DestroyImmediate(far);
            Object.DestroyImmediate(sprite);
            Object.DestroyImmediate(tex);
        }
    }
}
