using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Uwp.Backend.SilkGL.Tests
{
    /// <summary>
    /// CPU-only checks of the legacy particle draw list (issue #112 PR 2): billboard orientation, stretched length,
    /// colour, UV tiles, the maxParticleSize clamp, and item collection. No GL context.
    /// Camera at the origin with identity rotation looks down +z; its view is the identity.
    /// </summary>
    [Collection("UnityEngineScene")]
    public class ParticleDrawListTests : IDisposable
    {
        private const float Tolerance = 1e-3f;

        private readonly SceneTestScope _scope = new SceneTestScope();

        public void Dispose()
        {
            _scope.Dispose();
        }

        private Camera MakeCamera()
        {
            Camera cam = _scope.CreateCamera("particle-cam");
            cam.fieldOfView = 60f;
            return cam;
        }

        private static float[] View(Camera cam) => SceneMath.FromShim(cam.worldToCameraMatrix);

        private Material MakeMaterial(string shader, Color? tint = null)
        {
            Material mat = _scope.Track(new Material(Shader.Find(shader)));
            if (tint.HasValue) mat.color = tint.Value;
            return mat;
        }

        private ParticleRenderer MakeRenderer(string name, Material mat, Particle[] particles,
                                              Action<ParticleRenderer> configure = null)
        {
            GameObject go = _scope.CreateGameObject(name);
            var emitter = go.AddComponent<ParticleEmitter>();
            emitter.particles = particles;
            var renderer = go.AddComponent<ParticleRenderer>();
            renderer.sharedMaterial = mat;
            renderer.maxParticleSize = 0f; // no clamp unless a test sets one
            configure?.Invoke(renderer);
            return renderer;
        }

        private static Particle P(Vector3 pos, float size = 1f, float energy = 1f, float rotation = 0f,
                                  Vector3? velocity = null, Color? color = null)
        {
            return new Particle
            {
                position = pos,
                velocity = velocity ?? Vector3.zero,
                energy = energy,
                startEnergy = energy,
                size = size,
                rotation = rotation,
                color = color ?? Color.white,
            };
        }

        private static List<ParticleDrawItem> Build(Camera cam, params ParticleRenderer[] renderers) =>
            new ParticleDrawList().Build(renderers, cam, View(cam), Vector3.zero);

        // Vertex accessors over the interleaved x y z u v r g b a layout.
        private static float[] Verts(ParticleDrawList list) => list.Vertices;

        private static Vector3 Pos(float[] v, int vertex) =>
            new Vector3(v[vertex * 9], v[vertex * 9 + 1], v[vertex * 9 + 2]);

        private static (float U, float V) Uv(float[] v, int vertex) => (v[vertex * 9 + 3], v[vertex * 9 + 4]);

        private static Color Col(float[] v, int vertex) =>
            new Color(v[vertex * 9 + 5], v[vertex * 9 + 6], v[vertex * 9 + 7], v[vertex * 9 + 8]);

        private static void AssertVec(Vector3 expected, Vector3 actual)
        {
            Assert.True((expected - actual).magnitude < Tolerance, $"expected {expected} got {actual}");
        }

        [Fact]
        public void TrailStripKeysWidthColourAndUAlongItsLength()
        {
            Camera cam = MakeCamera();
            cam.orthographic = true;
            GameObject go = _scope.CreateGameObject("trail-strip");
            var trail = go.AddComponent<TrailRenderer>();
            trail.time = 100f;
            trail.startWidth = 4f;
            trail.endWidth = 0f;
            trail.Colors = new[] { Color.red, Color.yellow, Color.green, Color.cyan, Color.blue };
            // Uneven spacing and timing: the middle point is much closer to the head in time than in distance.
            go.transform.position = new Vector3(0, 0, 10);
            trail.Step(0.1f);
            go.transform.position = new Vector3(1, 0, 10);
            trail.Step(1f);
            go.transform.position = new Vector3(10, 0, 10);
            trail.Step(0.1f);

            var list = new ParticleDrawList();
            var item = Assert.Single(list.Build(Array.Empty<ParticleRenderer>(), cam, View(cam), Vector3.zero, new[] { trail }));
            Assert.Equal(12, item.VertexCount);
            float[] v = Verts(list);

            // Tail (t = 1): zero width and the last colour. Head (t = 0): full width and the first colour.
            AssertVec(new Vector3(0, 0, 10), Pos(v, 0));
            Assert.Equal(1f, Uv(v, 0).U);
            Assert.Equal(Color.blue, Col(v, 0));

            // Middle (t = 0.5): half width, the middle colour and U = 0.5, not what its age would give.
            AssertVec(new Vector3(1, -1, 10), Pos(v, 1));
            AssertVec(new Vector3(1, 1, 10), Pos(v, 2));
            Assert.Equal(0.5f, Uv(v, 1).U);
            Assert.Equal(Color.green, Col(v, 1));

            AssertVec(new Vector3(10, -2, 10), Pos(v, 7));
            Assert.Equal(0f, Uv(v, 7).U);
            Assert.Equal(Color.red, Col(v, 7));

            // Aging the strip without moving it keeps the gradient and the widths; only expiry uses age.
            float[] before = v.Take(12 * 9).ToArray();
            trail.Step(0.4f);
            list.Build(Array.Empty<ParticleRenderer>(), cam, View(cam), Vector3.zero, new[] { trail });
            Assert.Equal(before, Verts(list).Take(12 * 9).ToArray());
        }

        [Fact]
        public void ZeroParticlesProduceNoItems()
        {
            Camera cam = MakeCamera();
            ParticleRenderer empty = MakeRenderer("empty", MakeMaterial("Particles/Additive"), new Particle[0]);

            var list = new ParticleDrawList();
            List<ParticleDrawItem> items = list.Build(new[] { empty }, cam, View(cam), Vector3.zero);

            Assert.Empty(items);
            Assert.Equal(0, list.VertexCount);
        }

        [Fact]
        public void BillboardQuadFacesTheCameraAtTheParticleSize()
        {
            Camera cam = MakeCamera();
            ParticleRenderer r = MakeRenderer("bb", MakeMaterial("Particles/Alpha Blended"),
                new[] { P(new Vector3(0f, 0f, 10f), size: 2f) });

            var list = new ParticleDrawList();
            List<ParticleDrawItem> items = list.Build(new[] { r }, cam, View(cam), Vector3.zero);

            ParticleDrawItem item = Assert.Single(items);
            Assert.Equal(1, item.QuadCount);
            Assert.Equal(6, item.VertexCount);
            float[] v = Verts(list);
            // Size 2 is the full width: the corners sit at +-1 around the particle, in the plane facing the camera.
            AssertVec(new Vector3(-1f, -1f, 10f), Pos(v, 0));
            AssertVec(new Vector3(1f, -1f, 10f), Pos(v, 1));
            AssertVec(new Vector3(1f, 1f, 10f), Pos(v, 2));
            AssertVec(new Vector3(-1f, -1f, 10f), Pos(v, 3));
            AssertVec(new Vector3(1f, 1f, 10f), Pos(v, 4));
            AssertVec(new Vector3(-1f, 1f, 10f), Pos(v, 5));
        }

        [Fact]
        public void BillboardFollowsTheCameraRotation()
        {
            // Camera yawed 90 degrees: it now looks along world x, and its right vector lies along z. The particle sits
            // in front of it on +x, and the quad must span the camera's own right and up vectors.
            Camera cam = MakeCamera();
            cam.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            Vector3 right = cam.transform.right;
            Vector3 up = cam.transform.up;
            Assert.True(Math.Abs(cam.transform.forward.x) > 0.99f, $"camera should look along x, forward {cam.transform.forward}");

            Vector3 center = new Vector3(10f, 0f, 0f);
            ParticleRenderer r = MakeRenderer("bb-yaw", MakeMaterial("Particles/Alpha Blended"),
                new[] { P(center, size: 2f) });

            var list = new ParticleDrawList();
            list.Build(new[] { r }, cam, View(cam), Vector3.zero);
            float[] v = Verts(list);

            // Size 2 is the full width, so each corner is the centre plus or minus one right and one up.
            AssertVec(center - right - up, Pos(v, 0));
            AssertVec(center + right + up, Pos(v, 2));
        }

        [Fact]
        public void BillboardRotationTurnsTheQuadAroundItsCentre()
        {
            Camera cam = MakeCamera();
            ParticleRenderer r = MakeRenderer("bb-rot", MakeMaterial("Particles/Alpha Blended"),
                new[] { P(new Vector3(0f, 0f, 10f), size: 2f, rotation: 90f) });

            var list = new ParticleDrawList();
            list.Build(new[] { r }, cam, View(cam), Vector3.zero);
            float[] v = Verts(list);

            // Turned 90 degrees counter-clockwise: bottom-left (-1, -1) goes to (1, -1), top-right (1, 1) to (-1, 1).
            AssertVec(new Vector3(1f, -1f, 10f), Pos(v, 0));
            AssertVec(new Vector3(-1f, 1f, 10f), Pos(v, 2));
        }

        [Fact]
        public void StretchedQuadLengthIsSizePlusSpeedTimesLengthScale()
        {
            Camera cam = MakeCamera();
            // Velocity 3 along +x; width 0.5; length = 0.5 + 3 * 2 = 6.5. maxParticleSize 1 does not clamp at depth 10.
            ParticleRenderer r = MakeRenderer("stretch", MakeMaterial("Particles/Alpha Blended"),
                new[] { P(new Vector3(0f, 0f, 10f), size: 0.5f, velocity: new Vector3(3f, 0f, 0f)) },
                x =>
                {
                    x.particleRenderMode = ParticleRenderMode.Stretch;
                    x.velocityScale = 1f;
                    x.lengthScale = 2f;
                    x.maxParticleSize = 1f;
                });

            var list = new ParticleDrawList();
            list.Build(new[] { r }, cam, View(cam), Vector3.zero);
            float[] v = Verts(list);

            Vector3 bl = Pos(v, 0), tr = Pos(v, 2);
            Assert.Equal(6.5f, tr.x - bl.x, 3);
            // The side vector is perpendicular to the motion and the view ray, so the width runs along y.
            Assert.Equal(0.5f, Math.Abs(tr.y - bl.y), 3);
            Assert.Equal(10f, bl.z, 3);
        }

        [Fact]
        public void StretchUsesCameraVelocityScaledByCameraVelocityScale()
        {
            Camera cam = MakeCamera();
            // Particle at rest; the camera moves 2 units per second along +x. length = 0.5 + 2 * 1.
            ParticleRenderer r = MakeRenderer("stretch-cam", MakeMaterial("Particles/Alpha Blended"),
                new[] { P(new Vector3(0f, 0f, 10f), size: 0.5f) },
                x =>
                {
                    x.particleRenderMode = ParticleRenderMode.Stretch;
                    x.velocityScale = 0f;
                    x.cameraVelocityScale = 1f;
                    x.lengthScale = 1f;
                    x.maxParticleSize = 1f;
                });

            var list = new ParticleDrawList();
            list.Build(new[] { r }, cam, View(cam), new Vector3(2f, 0f, 0f));
            float[] v = Verts(list);

            Assert.Equal(2.5f, Pos(v, 2).x - Pos(v, 0).x, 3);
        }

        [Fact]
        public void StretchWithNoSpeedFallsBackToABillboard()
        {
            Camera cam = MakeCamera();
            ParticleRenderer r = MakeRenderer("stretch-still", MakeMaterial("Particles/Alpha Blended"),
                new[] { P(new Vector3(0f, 0f, 10f), size: 2f) },
                x => x.particleRenderMode = ParticleRenderMode.Stretch);

            var list = new ParticleDrawList();
            list.Build(new[] { r }, cam, View(cam), Vector3.zero);
            float[] v = Verts(list);

            AssertVec(new Vector3(-1f, -1f, 10f), Pos(v, 0));
            AssertVec(new Vector3(1f, 1f, 10f), Pos(v, 2));
        }

        [Fact]
        public void UnsupportedModesAreDrawnAsBillboards()
        {
            Camera cam = MakeCamera();
            ParticleRenderer r = MakeRenderer("horizontal", MakeMaterial("Particles/Alpha Blended"),
                new[] { P(new Vector3(0f, 0f, 10f), size: 2f, velocity: new Vector3(3f, 0f, 0f)) },
                x => x.particleRenderMode = ParticleRenderMode.HorizontalBillboard);

            var list = new ParticleDrawList();
            list.Build(new[] { r }, cam, View(cam), Vector3.zero);
            float[] v = Verts(list);

            AssertVec(new Vector3(-1f, -1f, 10f), Pos(v, 0));
            AssertVec(new Vector3(1f, 1f, 10f), Pos(v, 2));
        }

        [Fact]
        public void ColourIsVertexColourTimesMaterialColour()
        {
            Camera cam = MakeCamera();
            ParticleRenderer r = MakeRenderer("tint", MakeMaterial("Particles/Additive", new Color(0.5f, 1f, 0.25f, 1f)),
                new[] { P(new Vector3(0f, 0f, 10f), color: new Color(1f, 0.5f, 1f, 0.8f)) });

            var list = new ParticleDrawList();
            list.Build(new[] { r }, cam, View(cam), Vector3.zero);
            float[] v = Verts(list);

            for (int i = 0; i < 6; i++)
            {
                Color c = Col(v, i);
                Assert.Equal(0.5f, c.r, 4);
                Assert.Equal(0.5f, c.g, 4);
                Assert.Equal(0.25f, c.b, 4);
                Assert.Equal(0.8f, c.a, 4);
            }
        }

        [Fact]
        public void UvAnimationSelectsTheTileForTheParticleLifetime()
        {
            Camera cam = MakeCamera();
            // 2 x 2 sheet, one cycle over the lifetime: four tiles. Tile order is left to right, top to bottom.
            Action<ParticleRenderer> sheet = x =>
            {
                x.uvAnimationXTile = 2;
                x.uvAnimationYTile = 2;
                x.uvAnimationCycles = 1f;
            };

            // Life 0 (just born): tile 0, the top-left.
            var born = new Particle { position = new Vector3(0f, 0f, 10f), size = 1f, energy = 1f, startEnergy = 1f, color = Color.white };
            ParticleRenderer r0 = MakeRenderer("uv-born", MakeMaterial("Particles/Alpha Blended"), new[] { born }, sheet);
            var list0 = new ParticleDrawList();
            list0.Build(new[] { r0 }, cam, View(cam), Vector3.zero);
            Assert.Equal((0f, 0.5f), Uv(list0.Vertices, 0));
            Assert.Equal((0.5f, 1f), Uv(list0.Vertices, 2));

            // Life 0.5: index 2 of 4, the bottom-left tile.
            var mid = new Particle { position = new Vector3(0f, 0f, 10f), size = 1f, energy = 0.5f, startEnergy = 1f, color = Color.white };
            ParticleRenderer r1 = MakeRenderer("uv-mid", MakeMaterial("Particles/Alpha Blended"), new[] { mid }, sheet);
            var list1 = new ParticleDrawList();
            list1.Build(new[] { r1 }, cam, View(cam), Vector3.zero);
            Assert.Equal((0f, 0f), Uv(list1.Vertices, 0));
            Assert.Equal((0.5f, 0.5f), Uv(list1.Vertices, 2));

            // Life 0.9: index 3, the bottom-right tile.
            var late = new Particle { position = new Vector3(0f, 0f, 10f), size = 1f, energy = 0.1f, startEnergy = 1f, color = Color.white };
            ParticleRenderer r2 = MakeRenderer("uv-late", MakeMaterial("Particles/Alpha Blended"), new[] { late }, sheet);
            var list2 = new ParticleDrawList();
            list2.Build(new[] { r2 }, cam, View(cam), Vector3.zero);
            Assert.Equal((0.5f, 0f), Uv(list2.Vertices, 0));
            Assert.Equal((1f, 0.5f), Uv(list2.Vertices, 2));
        }

        [Fact]
        public void SingleTileSheetUsesTheWholeTexture()
        {
            Camera cam = MakeCamera();
            ParticleRenderer r = MakeRenderer("uv-off", MakeMaterial("Particles/Alpha Blended"),
                new[] { P(new Vector3(0f, 0f, 10f), energy: 1f) });

            var list = new ParticleDrawList();
            list.Build(new[] { r }, cam, View(cam), Vector3.zero);

            Assert.Equal((0f, 0f), Uv(list.Vertices, 0));
            Assert.Equal((1f, 1f), Uv(list.Vertices, 2));
        }

        [Fact]
        public void MaxParticleSizeClampsToAFractionOfTheScreenHeight()
        {
            Camera cam = MakeCamera();
            // At depth 10 with a 60 degree vertical fov, the screen is 2 * 10 * tan(30) = 11.547 units tall.
            // maxParticleSize 0.25 caps the particle at 2.887 units, so a size-10 particle is 2.887 wide.
            float limit = 0.25f * 2f * 10f * (float)Math.Tan(30.0 * Math.PI / 180.0);
            ParticleRenderer big = MakeRenderer("clamp", MakeMaterial("Particles/Alpha Blended"),
                new[] { P(new Vector3(0f, 0f, 10f), size: 10f) },
                x => x.maxParticleSize = 0.25f);
            ParticleRenderer small = MakeRenderer("no-clamp", MakeMaterial("Particles/Alpha Blended"),
                new[] { P(new Vector3(5f, 0f, 10f), size: 1f) },
                x => x.maxParticleSize = 0.25f);

            var list = new ParticleDrawList();
            List<ParticleDrawItem> items = list.Build(new[] { big, small }, cam, View(cam), Vector3.zero);
            Assert.Equal(2, items.Count);

            float[] v = Verts(list);
            ParticleDrawItem clamped = items[0];
            Vector3 bl = Pos(v, clamped.FirstVertex), tr = Pos(v, clamped.FirstVertex + 2);
            Assert.Equal(limit, tr.x - bl.x, 3);
            Assert.Equal(2.887f, limit, 3);

            // The unclamped particle keeps its size of 1 (a quarter of the screen is far larger than that).
            ParticleDrawItem small0 = items[1];
            Vector3 sbl = Pos(v, small0.FirstVertex), str = Pos(v, small0.FirstVertex + 2);
            Assert.Equal(1f, str.x - sbl.x, 3);
        }

        [Fact]
        public void ParticlesBehindTheCameraAreSkipped()
        {
            Camera cam = MakeCamera();
            ParticleRenderer r = MakeRenderer("behind", MakeMaterial("Particles/Alpha Blended"),
                new[] { P(new Vector3(0f, 0f, -5f)), P(new Vector3(0f, 0f, 5f)) });

            ParticleDrawItem item = Assert.Single(Build(cam, r));
            Assert.Equal(1, item.QuadCount);
        }

        [Fact]
        public void RenderersOnOtherLayersDisabledOrInactiveAreExcluded()
        {
            Camera cam = MakeCamera();
            Material mat = MakeMaterial("Particles/Alpha Blended");
            ParticleRenderer visible = MakeRenderer("visible", mat, new[] { P(new Vector3(0f, 0f, 10f)) });

            ParticleRenderer disabled = MakeRenderer("disabled", mat, new[] { P(new Vector3(0f, 0f, 10f)) });
            disabled.enabled = false;

            ParticleRenderer inactive = MakeRenderer("inactive", mat, new[] { P(new Vector3(0f, 0f, 10f)) });
            inactive.gameObject.SetActive(false);

            ParticleRenderer layered = MakeRenderer("layered", mat, new[] { P(new Vector3(0f, 0f, 10f)) });
            layered.gameObject.layer = 5;
            cam.cullingMask = ~(1 << 5);

            ParticleDrawItem item = Assert.Single(Build(cam, visible, disabled, inactive, layered));
            Assert.Equal(1, item.QuadCount);
        }

        [Fact]
        public void AlphaItemsAreOrderedBackToFrontAndAdditiveItemsAreNot()
        {
            Camera cam = MakeCamera();
            Particle near = P(new Vector3(0f, 0f, 5f));
            Particle far = P(new Vector3(0f, 0f, 20f));
            Particle mid = P(new Vector3(0f, 0f, 10f));

            ParticleRenderer alpha = MakeRenderer("alpha-sort", MakeMaterial("Particles/Alpha Blended"),
                new[] { near, far, mid });
            var list = new ParticleDrawList();
            ParticleDrawItem a = Assert.Single(list.Build(new[] { alpha }, cam, View(cam), Vector3.zero));
            Assert.Equal(SceneBlendMode.Alpha, a.Info.Blend);
            float[] v = list.Vertices;
            Assert.Equal(new[] { 20f, 10f, 5f }, Enumerable.Range(0, 3).Select(q => Pos(v, a.FirstVertex + q * 6).z).ToArray());

            ParticleRenderer additive = MakeRenderer("add-sort", MakeMaterial("Particles/Additive"),
                new[] { near, far, mid });
            var list2 = new ParticleDrawList();
            ParticleDrawItem add = Assert.Single(list2.Build(new[] { additive }, cam, View(cam), Vector3.zero));
            Assert.Equal(SceneBlendMode.Additive, add.Info.Blend);
            Assert.Equal(new[] { 5f, 20f, 10f }, Enumerable.Range(0, 3).Select(q => Pos(list2.Vertices, add.FirstVertex + q * 6).z).ToArray());
        }

        [Fact]
        public void EachRendererBecomesItsOwnItemWithItsMeanDepth()
        {
            Camera cam = MakeCamera();
            ParticleRenderer a = MakeRenderer("item-a", MakeMaterial("Particles/Alpha Blended"),
                new[] { P(new Vector3(0f, 0f, 4f)), P(new Vector3(0f, 0f, 8f)) });
            ParticleRenderer b = MakeRenderer("item-b", MakeMaterial("Particles/Additive"),
                new[] { P(new Vector3(0f, 0f, 30f)) });

            var list = new ParticleDrawList();
            List<ParticleDrawItem> items = list.Build(new[] { a, b }, cam, View(cam), Vector3.zero);

            Assert.Equal(2, items.Count);
            Assert.Equal(6f, items[0].CameraDepth, 3);
            Assert.Equal(30f, items[1].CameraDepth, 3);
            Assert.Equal(18, list.VertexCount); // three quads
        }

        [Fact]
        public void UnresolvedMaterialUsesTheDefaultParticleInfoAndRendererWithoutEmitterIsSkipped()
        {
            Camera cam = MakeCamera();
            // BOXGAME's particle renderers reference an engine built-in material the loader cannot resolve (null here).
            ParticleRenderer noMaterial = MakeRenderer("no-mat", null, new[] { P(new Vector3(0f, 0f, 10f)) });
            GameObject bare = _scope.CreateGameObject("no-emitter");
            var renderer = bare.AddComponent<ParticleRenderer>();
            renderer.sharedMaterial = MakeMaterial("Particles/Alpha Blended");

            ParticleDrawItem item = Assert.Single(Build(cam, noMaterial, renderer));
            Assert.Null(item.Material);
            Assert.Equal(ParticleDrawList.DefaultInfo.Blend, item.Info.Blend);
            Assert.Equal(SceneShaderKind.Particle, item.Info.Kind);
        }

        [Fact]
        public void BuildReusesItsBuffersAcrossCalls()
        {
            Camera cam = MakeCamera();
            var many = new Particle[200];
            for (int i = 0; i < many.Length; i++) many[i] = P(new Vector3(i * 0.01f, 0f, 10f));
            ParticleRenderer r = MakeRenderer("many", MakeMaterial("Particles/Alpha Blended"), many);

            var list = new ParticleDrawList();
            list.Build(new[] { r }, cam, View(cam), Vector3.zero);
            float[] first = list.Vertices;
            list.Build(new[] { r }, cam, View(cam), Vector3.zero);
            Assert.Same(first, list.Vertices);
            Assert.Equal(200 * 6, list.VertexCount);
        }
    }
}
