using System.Linq;
using UnityEngine;
using Xunit;
using Object = UnityEngine.Object;

namespace Uwp.Backend.SilkGL.Tests;

public sealed class TrimmedSpriteQuadTests
{
    [Fact]
    public void QuadFallbackPlacesTrimRelativeToOriginalPivotAndSamplesAtlasRect()
    {
        var go = new GameObject("trimmed sprite");
        var cameraGo = new GameObject("camera");
        var texture = new Texture2D(64, 32);
        var sprite = Sprite.Create(texture, new Rect(0, 0, 20, 16), new Vector2(.35f, .625f), 4);
        try
        {
            sprite.RenderIndices = System.Array.Empty<int>();
            sprite.textureRect = new Rect(28, 12, 8, 6);
            sprite.textureRectOffset = new Vector2(3, 5);
            var renderer = go.AddComponent<SpriteRenderer>();
            renderer.sprite = sprite;
            var camera = cameraGo.AddComponent<Camera>();
            var draws = new SpriteDrawList();
            Assert.Single(draws.Build(new[] { renderer }, camera, SceneMath.FromShim(camera.worldToCameraMatrix)));

            // The first vertex is the lower-left; the fifth is the upper-right in the triangle stream.
            Assert.Equal(new[] { -1f, -1.25f, 0, .4375f, .375f }, draws.Vertices.Take(5));
            Assert.Equal(new[] { 1f, .25f, 0, .5625f, .5625f },
                draws.Vertices.Skip(4 * ParticleDrawList.FloatsPerVertex).Take(5));
        }
        finally
        {
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(cameraGo);
            Object.DestroyImmediate(sprite);
            Object.DestroyImmediate(texture);
        }
    }
}
