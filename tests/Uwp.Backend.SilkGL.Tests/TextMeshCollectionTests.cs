using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Uwp.Backend.SilkGL.Tests
{
    /// <summary>
    /// The scene-side TextMesh seam (GlSceneRenderer.CollectTextDraws, which DrawCamera draws). No GL context:
    /// collection and geometry are CPU-only.
    /// </summary>
    [Collection("UnityEngineScene")]
    public class TextMeshCollectionTests : IDisposable
    {
        private readonly SceneTestScope _scope = new SceneTestScope();

        public void Dispose()
        {
            _scope.Dispose();
        }

        private TextMesh MakeTextMesh(string name, string text, bool active = true)
        {
            GameObject go = _scope.CreateGameObject(name);
            go.SetActive(active);
            var tm = go.AddComponent<TextMesh>();
            tm.text = text;
            tm.fontSize = 100;
            tm.characterSize = 0.25f;
            return tm;
        }

        // Identity view: camera-space depth of a point is its world z.
        private static float[] IdentityView() => SceneMath.FromShim(Matrix4x4.identity);

        [Fact]
        public void ActiveTextMeshWithTextIsCollectedWithOneQuadPerGlyph()
        {
            var renderer = new GlSceneRenderer();
            Camera cam = _scope.CreateCamera("collect-cam");
            MakeTextMesh("collect-active", "HELLO");

            List<TextMeshDrawItem> items = renderer.CollectTextDraws(cam, IdentityView());

            TextMeshDrawItem item = Assert.Single(items);
            Assert.Equal(5, item.QuadCount); // H E L L O
        }

        [Fact]
        public void InactiveEmptyDisabledAndCulledTextMeshesAreExcluded()
        {
            var renderer = new GlSceneRenderer();
            Camera cam = _scope.CreateCamera("cull-cam");

            MakeTextMesh("inactive", "NO", active: false);
            MakeTextMesh("empty", "");

            TextMesh disabled = MakeTextMesh("disabled-renderer", "OFF");
            MeshRenderer mr = disabled.gameObject.AddComponent<MeshRenderer>();
            mr.enabled = false;

            TextMesh layered = MakeTextMesh("other-layer", "LAYER");
            layered.gameObject.layer = 5;
            cam.cullingMask = ~(1 << 5);

            TextMesh visible = MakeTextMesh("visible", "YES");
            visible.transform.position = new Vector3(0f, 0f, 5f);

            List<TextMeshDrawItem> items = renderer.CollectTextDraws(cam, IdentityView());

            TextMeshDrawItem item = Assert.Single(items);
            Assert.Equal(5f, item.CameraDepth, 3);
        }

        [Fact]
        public void ItemsAreSortedBackToFront()
        {
            var renderer = new GlSceneRenderer();
            Camera cam = _scope.CreateCamera("sort-cam");
            TextMesh near = MakeTextMesh("near", "A");
            near.transform.position = new Vector3(0f, 0f, 2f);
            TextMesh far = MakeTextMesh("far", "B");
            far.transform.position = new Vector3(0f, 0f, 20f);
            TextMesh mid = MakeTextMesh("mid", "C");
            mid.transform.position = new Vector3(0f, 0f, 8f);

            List<TextMeshDrawItem> items = renderer.CollectTextDraws(cam, IdentityView());

            Assert.Equal(new[] { 20f, 8f, 2f }, items.Select(i => i.CameraDepth).ToArray());
        }

        [Fact]
        public void UnchangedTextMeshReusesCachedGeometry()
        {
            var renderer = new GlSceneRenderer();
            Camera cam = _scope.CreateCamera("cache-cam");
            MakeTextMesh("cached", "CACHE");

            TextMeshGeometryResult first = renderer.CollectTextDraws(cam, IdentityView()).Single().Geometry;
            TextMeshGeometryResult second = renderer.CollectTextDraws(cam, IdentityView()).Single().Geometry;
            Assert.Same(first, second);
        }

        [Fact]
        public void ChangedTextRebuildsGeometry()
        {
            var renderer = new GlSceneRenderer();
            Camera cam = _scope.CreateCamera("rebuild-cam");
            TextMesh tm = MakeTextMesh("rebuild", "ONE");

            TextMeshGeometryResult first = renderer.CollectTextDraws(cam, IdentityView()).Single().Geometry;
            tm.text = "TWO";
            TextMeshGeometryResult second = renderer.CollectTextDraws(cam, IdentityView()).Single().Geometry;

            Assert.NotSame(first, second);
            Assert.Equal(first.QuadCount, second.QuadCount);
        }
    }
}
