using System;
using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Uwp.Backend.SilkGL.Tests
{
    [CollectionDefinition("UnityEngineScene", DisableParallelization = true)]
    public class UnityEngineSceneCollection
    {
    }

    /// <summary>Tracks UnityEngine objects created during a test and destroys them on Dispose so ObjectRegistry stays clean.</summary>
    internal sealed class SceneTestScope : IDisposable
    {
        private readonly List<UnityEngine.Object> _objects = new List<UnityEngine.Object>();
        private readonly List<Camera> _cameras = new List<Camera>();

        public T Track<T>(T obj) where T : UnityEngine.Object
        {
            if (obj != null)
            {
                _objects.Add(obj);
                if (obj is Camera cam) _cameras.Add(cam);
            }
            return obj;
        }

        public GameObject CreateGameObject(string name)
        {
            return Track(new GameObject(name));
        }

        public Camera CreateCamera(string name)
        {
            GameObject go = CreateGameObject(name);
            Camera cam = go.AddComponent<Camera>();
            _cameras.Add(cam);
            return cam;
        }

        public void Dispose()
        {
            foreach (Camera cam in _cameras)
            {
                if (cam != null) cam.enabled = false;
            }
            for (int i = _objects.Count - 1; i >= 0; i--)
            {
                UnityEngine.Object obj = _objects[i];
                if (obj != null) UnityEngine.Object.DestroyImmediate(obj);
            }
            _cameras.Clear();
            _objects.Clear();
        }
    }

    /// <summary>CPU-only checks: no GL context needed.</summary>
    [Collection("UnityEngineScene")]
    public class SceneMathTests : IDisposable
    {
        private readonly SceneTestScope _scope = new SceneTestScope();

        public void Dispose()
        {
            _scope.Dispose();
        }

        private Camera MakeCamera(Vector3 position, Vector3 eulerDeg, bool ortho = false)
        {
            Camera cam = _scope.CreateCamera("test-camera");
            cam.transform.position = position;
            cam.transform.rotation = Quaternion.Euler(eulerDeg.x, eulerDeg.y, eulerDeg.z);
            cam.aspect = 4f / 3f;
            cam.fieldOfView = 60f;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 200f;
            cam.orthographic = ortho;
            cam.orthographicSize = 5f;
            return cam;
        }

        // Maps a world point through the GL view-projection to normalized viewport [0,1] coordinates.
        private static (float x, float y, float z, float w) Clip(Camera cam, Vector3 p)
        {
            float[] vp = SceneMath.ViewProjection(cam);
            SceneMath.TransformPoint(vp, p.x, p.y, p.z, out float x, out float y, out float z, out float w);
            return (x, y, z, w);
        }

        private static void AssertMatchesShim(Camera cam, Vector3 p)
        {
            Vector3 shim = cam.WorldToViewportPoint(p);
            var c = Clip(cam, p);
            float ndcX = c.x / c.w, ndcY = c.y / c.w;
            Assert.Equal(shim.x, (ndcX + 1f) * 0.5f, 3);
            Assert.Equal(shim.y, (ndcY + 1f) * 0.5f, 3);
        }

        [Fact]
        public void Perspective_NdcMatchesShimWorldToViewport_ForIdentityCamera()
        {
            Camera cam = MakeCamera(Vector3.zero, Vector3.zero);
            foreach (Vector3 p in new[] { new Vector3(0, 0, 10), new Vector3(1, 2, 8), new Vector3(-3, 1, 20), new Vector3(2, -1.5f, 5) })
                AssertMatchesShim(cam, p);
        }

        [Fact]
        public void Perspective_NdcMatchesShimWorldToViewport_ForTranslatedRotatedCamera()
        {
            Camera cam = MakeCamera(new Vector3(4, 2, -7), new Vector3(10, 30, 5));
            Vector3 origin = cam.transform.position;
            Vector3 fwd = cam.transform.forward;
            Vector3 right = cam.transform.right;
            Vector3 up = cam.transform.up;
            Vector3[] points =
            {
                origin + fwd * 10f,
                origin + fwd * 15f + right * 2f,
                origin + fwd * 6f - up * 1.5f + right * -1f,
                new Vector3(0, 0, 0),
            };
            foreach (Vector3 p in points)
            {
                // Only in-front points: the shim divides by view z, which is the GL w.
                Assert.True(cam.WorldToViewportPoint(p).z > 0f);
                AssertMatchesShim(cam, p);
            }
        }

        [Fact]
        public void Perspective_ClipWEqualsViewDepth_AndDepthInsideFrustum()
        {
            Camera cam = MakeCamera(new Vector3(0, 1, -3), new Vector3(-5, 15, 0));
            Vector3 p = new Vector3(0.5f, 0.2f, 12f);
            var c = Clip(cam, p);
            Assert.Equal(cam.WorldToViewportPoint(p).z, c.w, 3);
            float ndcZ = c.z / c.w;
            Assert.InRange(ndcZ, -1f, 1f);
            // Points behind the camera have negative w.
            Assert.True(Clip(cam, cam.transform.position - cam.transform.forward * 2f).w < 0f);
        }

        [Fact]
        public void Orthographic_NdcMatchesShimWorldToViewport()
        {
            Camera cam = MakeCamera(new Vector3(1, 0, -4), new Vector3(0, 20, 0), ortho: true);
            Vector3 origin = cam.transform.position;
            Vector3 fwd = cam.transform.forward;
            Vector3 right = cam.transform.right;
            Vector3 up = cam.transform.up;
            foreach (Vector3 p in new[] { origin + fwd * 8f + right * 2f, origin + fwd * 3f - up * 4f })
                AssertMatchesShim(cam, p);
        }

        [Fact]
        public void GlView_IsMirroredOnZRelativeToShimView()
        {
            Camera cam = MakeCamera(new Vector3(0, 0, 0), Vector3.zero);
            float[] shim = SceneMath.FromShim(cam.worldToCameraMatrix);
            float[] gl = SceneMath.GlView(cam);
            // Only row 2 flips; rows 0, 1 and 3 are untouched.
            for (int i = 0; i < 16; i++)
            {
                int row = i / 4;
                float expected = row == 2 ? -shim[i] : shim[i];
                Assert.Equal(expected, gl[i], 5);
            }
        }

        [Fact]
        public void FromShim_ReadsRowColumnAndTranslationIsColumnThree()
        {
            Matrix4x4 m = Matrix4x4.TRS(new Vector3(1, 2, 3), Quaternion.identity, Vector3.one);
            float[] r = SceneMath.FromShim(m);
            Assert.Equal(1f, r[3], 5);
            Assert.Equal(2f, r[7], 5);
            Assert.Equal(3f, r[11], 5);
            SceneMath.TransformPoint(r, 0, 0, 0, out float x, out float y, out float z, out float w);
            Assert.Equal(1f, x, 5);
            Assert.Equal(2f, y, 5);
            Assert.Equal(3f, z, 5);
            Assert.Equal(1f, w, 5);
        }

        [Fact]
        public void GlProjection_UsesCustomProjectionMatrix_GlConvention()
        {
            Camera cam = MakeCamera(Vector3.zero, Vector3.zero);
            Matrix4x4 customPersp = Matrix4x4.Perspective(90f, 2f, 0.5f, 50f);
            cam.projectionMatrix = customPersp;
            float[] glP = SceneMath.GlProjection(cam);
            float[] expected = SceneMath.FromShim(customPersp);
            for (int i = 0; i < 16; i++)
                Assert.Equal(expected[i], glP[i], 5);

            Matrix4x4 customOrtho = Matrix4x4.Ortho(-10f, 10f, -5f, 5f, 0.1f, 100f);
            cam.projectionMatrix = customOrtho;
            float[] glO = SceneMath.GlProjection(cam);
            float[] expectedOrtho = SceneMath.FromShim(customOrtho);
            for (int i = 0; i < 16; i++)
                Assert.Equal(expectedOrtho[i], glO[i], 5);
        }

        [Fact]
        public void GlProjection_UsesCustomProjectionMatrix_ModifiedShimProjection()
        {
            Camera cam = MakeCamera(Vector3.zero, Vector3.zero);
            Matrix4x4 p = cam.projectionMatrix;
            p[0, 0] *= 2.5f;
            p[0, 2] = 0.25f;
            cam.projectionMatrix = p;

            float[] glP = SceneMath.GlProjection(cam);
            Assert.Equal(p[0, 0], glP[0], 5);
            // Column 2 is negated by S = diag(1, 1, -1, 1) to match GlView's Z mirror.
            Assert.Equal(-0.25f, glP[2], 5);
            Assert.Equal(-1f, glP[14], 5);
        }

        [Fact]
        public void Hierarchy_LocalToWorld_IncludesParentTransform()
        {
            GameObject parent = _scope.CreateGameObject("parent");
            parent.transform.position = new Vector3(10, 0, 0);
            parent.transform.localScale = new Vector3(2, 2, 2);
            GameObject child = _scope.CreateGameObject("child");
            child.transform.SetParent(parent.transform);
            child.transform.localPosition = new Vector3(1, 0, 0);

            float[] model = SceneMath.FromShim(child.transform.localToWorldMatrix);
            SceneMath.TransformPoint(model, 0, 0, 0, out float x, out float y, out float z, out _);
            // child local (0,0,0) -> parent space (1,0,0)*2 -> world (12,0,0).
            Assert.Equal(12f, x, 4);
            Assert.Equal(0f, y, 4);
            Assert.Equal(0f, z, 4);
        }

        [Fact]
        public void NormalMatrix_KeepsNormalsPerpendicularUnderNonUniformScale()
        {
            // Model: scale x by 4, then a 30 degree rotation about Z. Surface tangent along the diagonal.
            Matrix4x4 m = Matrix4x4.TRS(Vector3.zero, Quaternion.Euler(0, 0, 30), new Vector3(4, 1, 1));
            float[] model = SceneMath.FromShim(m);
            float[] n3 = SceneMath.NormalMatrix3(model);

            // Tangent (1,-1,0) and its normal (1,1,0) in object space.
            float tx = model[0] * 1 + model[1] * -1, ty = model[4] * 1 + model[5] * -1, tz = model[8] * 1 + model[9] * -1;
            float nx = n3[0] * 1 + n3[1] * 1, ny = n3[3] * 1 + n3[4] * 1, nz = n3[6] * 1 + n3[7] * 1;
            float nLen = (float)Math.Sqrt(nx * nx + ny * ny + nz * nz);
            Assert.True(nLen > 0.1f, $"expected nonzero transformed normal, got length {nLen}");
            float dot = tx * nx + ty * ny + tz * nz;
            Assert.Equal(0f, dot, 4);

            // Analytically: R(30) * S^-1 * (1, 1, 0) = R(30) * (0.25, 1, 0), normalized.
            float rad = 30f * (float)Math.PI / 180f;
            float ex = (float)Math.Cos(rad) * 0.25f - (float)Math.Sin(rad) * 1f;
            float ey = (float)Math.Sin(rad) * 0.25f + (float)Math.Cos(rad) * 1f;
            float eLen = (float)Math.Sqrt(ex * ex + ey * ey);
            Assert.Equal(ex / eLen, nx / nLen, 4);
            Assert.Equal(ey / eLen, ny / nLen, 4);
            Assert.Equal(0f, nz / nLen, 4);
        }

        [Fact]
        public void ColumnMajor_RoundTripsThroughRowMajor()
        {
            float[] rm = SceneMath.FromShim(Matrix4x4.TRS(new Vector3(7, 8, 9), Quaternion.Euler(10, 20, 30), Vector3.one * 2f));
            float[] cm = SceneMath.ToColumnMajor(rm);
            // Column-major translation lives at indices 12..14.
            Assert.Equal(rm[3], cm[12], 5);
            Assert.Equal(rm[7], cm[13], 5);
            Assert.Equal(rm[11], cm[14], 5);
        }

        [Fact]
        public void Sorting_CamerasAscendingByDepth_StableOnTies_SkipsDisabled()
        {
            Camera late = MakeCamera(Vector3.zero, Vector3.zero);
            late.depth = 5f;
            Camera earlyA = MakeCamera(Vector3.zero, Vector3.zero);
            earlyA.depth = -1f;
            Camera earlyB = MakeCamera(Vector3.zero, Vector3.zero);
            earlyB.depth = -1f;
            Camera off = MakeCamera(Vector3.zero, Vector3.zero);
            off.depth = -10f;
            off.enabled = false;

            List<Camera> sorted = SceneSorting.SortCameras(new[] { late, earlyA, off, earlyB });
            Assert.Equal(3, sorted.Count);
            Assert.Same(earlyA, sorted[0]);
            Assert.Same(earlyB, sorted[1]);
            Assert.Same(late, sorted[2]);
        }

        [Fact]
        public void Sorting_Cameras_SkipsInactiveGameObjectAndInactiveParent()
        {
            Camera active = MakeCamera(Vector3.zero, Vector3.zero);
            Camera inactiveSelf = MakeCamera(Vector3.zero, Vector3.zero);
            inactiveSelf.gameObject.SetActive(false);

            GameObject parent = _scope.CreateGameObject("inactive-parent");
            Camera inactiveChild = MakeCamera(Vector3.zero, Vector3.zero);
            inactiveChild.transform.SetParent(parent.transform);
            parent.SetActive(false);

            List<Camera> sorted = SceneSorting.SortCameras(new[] { active, inactiveSelf, inactiveChild });
            Assert.Single(sorted);
            Assert.Same(active, sorted[0]);
        }

        [Fact]
        public void Sorting_OpaqueFrontToBack_TransparentBackToFront()
        {
            var items = new[] { ("a", 3f), ("b", 1f), ("c", 2f) };
            var opaque = SceneSorting.SortOpaque(items, i => i.Item2);
            Assert.Equal(new[] { "b", "c", "a" }, Names(opaque));

            var transparent = SceneSorting.SortTransparent(items, i => i.Item2);
            Assert.Equal(new[] { "a", "c", "b" }, Names(transparent));
        }

        private static string[] Names(IEnumerable<(string, float)> items)
        {
            List<string> r = new List<string>();
            foreach (var i in items) r.Add(i.Item1);
            return r.ToArray();
        }

        [Theory]
        [InlineData("Diffuse", 2000, SceneShaderKind.Lit, SceneBlendMode.Opaque, false)]
        [InlineData("VertexLit", 2000, SceneShaderKind.Lit, SceneBlendMode.Opaque, false)]
        [InlineData("Bumped Diffuse", 2000, SceneShaderKind.Lit, SceneBlendMode.Opaque, false)]
        [InlineData("Some Unknown Shader", 2000, SceneShaderKind.Lit, SceneBlendMode.Opaque, false)]
        [InlineData("", 2000, SceneShaderKind.Lit, SceneBlendMode.Opaque, false)]
        [InlineData("Unlit/Texture", 2000, SceneShaderKind.Unlit, SceneBlendMode.Opaque, false)]
        [InlineData("Unlit/Color", 2000, SceneShaderKind.Unlit, SceneBlendMode.Opaque, false)]
        [InlineData("Unlit/Transparent", 2000, SceneShaderKind.Unlit, SceneBlendMode.Alpha, false)]
        [InlineData("Transparent/Diffuse", 3000, SceneShaderKind.Lit, SceneBlendMode.Alpha, false)]
        [InlineData("Transparent/Cutout/Diffuse", 2450, SceneShaderKind.Lit, SceneBlendMode.Opaque, true)]
        [InlineData("Unlit/Transparent Cutout", 2450, SceneShaderKind.Unlit, SceneBlendMode.Opaque, true)]
        [InlineData("Transparent/Additive", 3000, SceneShaderKind.Lit, SceneBlendMode.Additive, false)]
        [InlineData("Unlit/Additive", 2000, SceneShaderKind.Unlit, SceneBlendMode.Additive, false)]
        [InlineData("Diffuse", 3000, SceneShaderKind.Lit, SceneBlendMode.Alpha, false)]
        [InlineData("Particles/Additive", 3000, SceneShaderKind.Particle, SceneBlendMode.Additive, false)]
        [InlineData("Particles/Alpha Blended", 3000, SceneShaderKind.Particle, SceneBlendMode.Alpha, false)]
        [InlineData("Particles/Cutout", 3000, SceneShaderKind.Particle, SceneBlendMode.Alpha, true)]
        [InlineData("Legacy Shaders/Particles/Additive", 3000, SceneShaderKind.Particle, SceneBlendMode.Additive, false)]
        [InlineData("Self-Illumin/Diffuse", 2000, SceneShaderKind.Lit, SceneBlendMode.Opaque, false)]
        public void ShaderMap_ResolvesBuiltInNames(string name, int queue, SceneShaderKind kind, SceneBlendMode blend, bool cutout)
        {
            SceneShaderInfo info = SceneShaderMap.Classify(name, queue);
            Assert.Equal(kind, info.Kind);
            Assert.Equal(blend, info.Blend);
            Assert.Equal(cutout, info.AlphaTest);
            Assert.Equal(blend != SceneBlendMode.Opaque, info.IsTransparent);
        }

        [Fact]
        public void ShaderMap_SelfIllumin_SetsEmissive()
        {
            Assert.True(SceneShaderMap.Classify("Self-Illumin/Diffuse", 2000).Emissive);
            Assert.False(SceneShaderMap.Classify("Diffuse", 2000).Emissive);
        }

        [Fact]
        public void ShaderMap_NullName_FallsBackToLitOpaque()
        {
            SceneShaderInfo info = SceneShaderMap.Classify(null, 2000);
            Assert.Equal(SceneShaderKind.Lit, info.Kind);
            Assert.Equal(SceneBlendMode.Opaque, info.Blend);
        }

        [Fact]
        public void MeshFingerprint_ChangesOnlyWhenArraysAreReassigned()
        {
            Mesh mesh = _scope.Track(new Mesh());
            mesh.vertices = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0) };
            mesh.SetTriangles(new[] { 0, 1, 2 }, 0);
            object[] before = GlMeshCache.Fingerprint(mesh);

            Assert.True(GlMeshCache.Matches(before, GlMeshCache.Fingerprint(mesh)));

            mesh.vertices = new[] { new Vector3(0, 0, 0), new Vector3(2, 0, 0), new Vector3(0, 1, 0) };
            Assert.False(GlMeshCache.Matches(before, GlMeshCache.Fingerprint(mesh)));
        }

        [Fact]
        public void SmoothNormals_FlatTriangleFacesUp()
        {
            Mesh mesh = _scope.Track(new Mesh());
            Vector3[] v = { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 0, 1) };
            mesh.vertices = v;
            mesh.SetTriangles(new[] { 0, 2, 1 }, 0);
            Vector3[] n = GlMeshCache.ComputeSmoothNormals(mesh, v);
            Assert.Equal(1f, n[0].y, 4);
            Assert.Equal(0f, n[0].x, 4);
            Assert.Equal(0f, n[0].z, 4);
        }

        [Fact]
        public void SceneRenderer_SetPass_ReturnsFalseWhenInvalidOrNoContext()
        {
            using GlSceneRenderer scene = new GlSceneRenderer();
            Material mat = _scope.Track(new Material(UnityEngine.Shader.Find("Diffuse")));
            Assert.False(scene.SetPass(null, 0));
            Assert.False(scene.SetPass(mat, -1));
            Assert.False(scene.SetPass(mat, 1));
            // Context is null, so binding cannot succeed.
            Assert.False(scene.SetPass(mat, 0));
        }

        [Fact]
        public void FrameRenderer_InstallsAndRestoresRenderHooks()
        {
            TrackingTextureCache cache = new TrackingTextureCache();
            GlContext ctx = new GlContext(null, cache);
            using GlSceneRenderer scene = new GlSceneRenderer(ctx);
            Texture2D tex = _scope.Track(new Texture2D(2, 2));

            using (GlFrameRenderer frame = new GlFrameRenderer(scene))
            {
                tex.Apply();
                Assert.Same(tex, cache.LastInvalidated);
            }

            cache.LastInvalidated = null;
            tex.Apply();
            Assert.Null(cache.LastInvalidated);
        }

        private sealed class TrackingTextureCache : IGlTextureCache
        {
            public UnityEngine.Texture LastInvalidated { get; set; }
            public uint White => 0;
            public uint Get(UnityEngine.Texture texture) => 0;
            public void Invalidate(UnityEngine.Texture texture) => LastInvalidated = texture;
            public void Dispose() { }
        }
    }
}
