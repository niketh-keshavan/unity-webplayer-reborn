using System;
using System.Collections.Generic;
using Uwp.Backend.Bepu;
using Xunit;

namespace UnityEngine.Tests
{
    /// <summary>Installs a physics backend for one test and restores the previous one on dispose.
    /// "kinematic" is the shim's built-in query backend; "bepu" is the BepuPhysics v2 backend.
    /// The physics tests are parameterized over both, so one set of assertions covers each backend.</summary>
    internal sealed class PhysicsBackendScope : IDisposable
    {
        private readonly IPhysicsBackend _previous;

        private PhysicsBackendScope(IPhysicsBackend previous)
        {
            _previous = previous;
        }

        public static PhysicsBackendScope Use(string name)
        {
            IPhysicsBackend previous = PhysicsRuntime.Backend;
            // Earlier runs' colliders and rigidbodies are destroyed by their own PhysicsTestCleanup, so the
            // registry holds only this run's objects. Do not clear the shared lists here: that would hide
            // live objects from other classes' leak guard.
            switch (name)
            {
                case "kinematic":
                    PhysicsRuntime.Backend = new KinematicPhysicsBackend();
                    break;
                case "bepu":
                    BepuPhysicsInstaller.Install();
                    break;
                default:
                    throw new ArgumentException("unknown physics backend: " + name, nameof(name));
            }
            return new PhysicsBackendScope(previous);
        }

        public void Dispose()
        {
            (PhysicsRuntime.Backend as IDisposable)?.Dispose();
            PhysicsRuntime.Backend = _previous;
        }
    }

    public class PhysicsRaycastPickingTests : IDisposable
    {
        private readonly PhysicsTestCleanup _cleanup = new PhysicsTestCleanup();

        public void Dispose() => _cleanup.Dispose();

        private sealed class MouseRecorder : MonoBehaviour
        {
            public readonly List<string> Events = new List<string>();

            private void OnMouseEnter() => Events.Add("Enter");
            private void OnMouseOver() => Events.Add("Over");
            private void OnMouseExit() => Events.Add("Exit");
            private void OnMouseDown() => Events.Add("Down");
            private void OnMouseDrag() => Events.Add("Drag");
            private void OnMouseUp() => Events.Add("Up");
            private void OnMouseUpAsButton() => Events.Add("UpAsButton");
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void BoxCollider_RotatedAndScaled_RaycastHitsWithTransformedNormal(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            var go = new GameObject("rotBox");
            go.transform.position = new Vector3(20000f, 0f, 0f);
            go.transform.rotation = Quaternion.Euler(0f, 45f, 0f);
            go.transform.localScale = new Vector3(2f, 1f, 2f);
            var box = go.AddComponent<BoxCollider>();
            box.size = new Vector3(1f, 1f, 1f);

            RaycastHit hit = new RaycastHit();
            bool ok = Physics.Raycast(new Vector3(19990f, 0f, 0f), Vector3.right, ref hit, 50f);
            Assert.True(ok);
            Assert.Same(box, hit.collider);
            // Half-extent along X/Z is 1, rotated 45 deg -> corner at x = 20000 - sqrt(2)
            Assert.InRange(hit.point.x, 20000f - 1.42f, 20000f - 1.40f);
            Assert.InRange(hit.normal.x, -0.72f, -0.69f);
            Assert.InRange(System.Math.Abs(hit.normal.z), 0.69f, 0.72f);
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void SphereCollider_Scaled_RaycastHitsAtScaledRadius(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            var go = new GameObject("scaledSphere");
            go.transform.position = new Vector3(20100f, 0f, 0f);
            go.transform.localScale = new Vector3(1f, 3f, 1f);
            var sphere = go.AddComponent<SphereCollider>();
            sphere.radius = 1f; // world radius = 3

            RaycastHit hit = new RaycastHit();
            Assert.True(Physics.Raycast(new Vector3(20090f, 2.5f, 0f), Vector3.right, ref hit, 50f));
            Assert.Same(sphere, hit.collider);
            Assert.False(Physics.Raycast(new Vector3(20090f, 3.5f, 0f), Vector3.right, ref hit, 50f));
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void MeshCollider_HitsClosestTriangle_AndCullsBackface(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            var go = new GameObject("meshObj");
            go.transform.position = new Vector3(20200f, 0f, 0f);
            var mc = go.AddComponent<MeshCollider>();

            var mesh = new Mesh();
            // Two quads facing -X (front-facing to ray from -X toward +X):
            // Near quad at x = -1, Far quad at x = +1
            // Plus a back-facing quad at x = -2 (winding facing +X)
            mesh.vertices = new[]
            {
                // Back-facing quad at x = -2 (normal +X)
                new Vector3(-2f, -1f, -1f),
                new Vector3(-2f,  1f, -1f),
                new Vector3(-2f,  1f,  1f),
                // Near quad at x = -1 (normal -X)
                new Vector3(-1f, -1f, -1f),
                new Vector3(-1f, -1f,  1f),
                new Vector3(-1f,  1f,  1f),
                // Far quad at x = +1 (normal -X)
                new Vector3( 1f, -1f, -1f),
                new Vector3( 1f, -1f,  1f),
                new Vector3( 1f,  1f,  1f),
            };
            mesh.triangles = new[]
            {
                0, 1, 2,
                3, 4, 5,
                6, 7, 8,
            };
            mc.sharedMesh = mesh;

            RaycastHit hit = new RaycastHit();
            bool ok = Physics.Raycast(new Vector3(20190f, 0f, 0f), Vector3.right, ref hit, 50f);
            Assert.True(ok);
            Assert.Same(mc, hit.collider);
            // Should skip back-facing x=-2 and hit near quad at x=20199 (distance 9)
            Assert.InRange(hit.distance, 8.99f, 9.01f);
            Assert.InRange(hit.normal.x, -1.001f, -0.999f);

            // Misses outside triangle bounds
            Assert.False(Physics.Raycast(new Vector3(20190f, 5f, 0f), Vector3.right, ref hit, 50f));
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void Raycast_RespectsActiveInHierarchy_AndQueriesHitTriggers(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            var go = new GameObject("inactiveBox");
            go.transform.position = new Vector3(20300f, 0f, 0f);
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;

            RaycastHit hit = new RaycastHit();
            bool prevTriggers = Physics.queriesHitTriggers;
            try
            {
                Physics.queriesHitTriggers = false;
                Assert.False(Physics.Raycast(new Vector3(20290f, 0f, 0f), Vector3.right, ref hit, 50f));

                Physics.queriesHitTriggers = true;
                Assert.True(Physics.Raycast(new Vector3(20290f, 0f, 0f), Vector3.right, ref hit, 50f));

                go.SetActive(false);
                Assert.False(Physics.Raycast(new Vector3(20290f, 0f, 0f), Vector3.right, ref hit, 50f));
            }
            finally
            {
                Physics.queriesHitTriggers = prevTriggers;
            }
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void MousePicking_DispatchesEnterOverDownDragUpAndExit(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            MousePicking.Reset();

            var camGo = new GameObject("cam");
            camGo.transform.position = new Vector3(20400f, 0f, -10f);
            var cam = camGo.AddComponent<Camera>();
            cam.pixelRect = new Rect(0f, 0f, 800f, 600f);

            var targetGo = new GameObject("target");
            targetGo.transform.position = new Vector3(20400f, 0f, 0f);
            targetGo.AddComponent<BoxCollider>().size = new Vector3(4f, 4f, 4f);
            var rec = targetGo.AddComponent<MouseRecorder>();

            Vector3 centerScreen = new Vector3(400f, 300f, 0f);
            Vector3 missScreen = new Vector3(0f, 0f, 0f);

            // Frame 1: hover enter + over
            MousePicking.Update(cam, centerScreen, false);
            // Frame 2: mouse down
            MousePicking.Update(cam, centerScreen, true);
            // Frame 3: mouse drag
            MousePicking.Update(cam, centerScreen, true);
            // Frame 4: mouse up on same collider -> Up + UpAsButton
            MousePicking.Update(cam, centerScreen, false);
            // Frame 5: move off -> Exit
            MousePicking.Update(cam, missScreen, false);

            Assert.Equal(
                new[] { "Enter", "Over", "Over", "Down", "Over", "Drag", "Over", "Up", "UpAsButton", "Exit" },
                rec.Events);

            MousePicking.Reset();
        }

        // ---- MeshCollider ------------------------------------------------------

        // Unit quad in the plane x = <x>, wound so its front face points toward -X.
        private static Mesh QuadFacingNegativeX(float x)
        {
            var mesh = new Mesh();
            mesh.vertices = new[]
            {
                new Vector3(x, -0.5f, -0.5f),
                new Vector3(x, -0.5f,  0.5f),
                new Vector3(x,  0.5f,  0.5f),
                new Vector3(x,  0.5f, -0.5f),
            };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            return mesh;
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void MeshCollider_NullMesh_IsNeverHitNorOverlapped(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            var go = new GameObject("nullMesh");
            go.transform.position = new Vector3(20500f, 0f, 0f);
            go.transform.localScale = new Vector3(4f, 4f, 4f);
            go.AddComponent<MeshCollider>(); // sharedMesh left null

            RaycastHit hit = new RaycastHit();
            Assert.False(Physics.Raycast(new Vector3(20490f, 0f, 0f), Vector3.right, ref hit, 50f));
            Assert.False(Physics.CheckSphere(new Vector3(20500f, 0f, 0f), 1f));
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void MeshCollider_RotatedAndNonUniformlyScaled_NormalUsesInverseTranspose(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            // Oblique triangle in the local plane x + z = -1. Scale (2,1,1) makes the normal tilt
            // toward -X by inverse-transpose, not the plain rotated geometric normal.
            var go = new GameObject("rotNonUniformMesh");
            go.transform.position = new Vector3(20600f, 0f, 0f);
            go.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            go.transform.localScale = new Vector3(2f, 1f, 1f);
            var mc = go.AddComponent<MeshCollider>();
            var mesh = new Mesh();
            mesh.vertices = new[]
            {
                new Vector3(-1f, -2f, 0f),
                new Vector3(0f, 2f, -1f),
                new Vector3(0f, -2f, -1f),
            };
            mesh.triangles = new[] { 0, 1, 2 };
            mc.sharedMesh = mesh;

            // Expected world normal (-0.8944, 0, 0.4472); hit point (20599.4, 0, 0.8).
            // Aim from 5 units off the surface, back along the expected normal.
            Vector3 expectedN = new Vector3(-0.894427f, 0f, 0.447214f);
            Vector3 hitPoint = new Vector3(20599.4f, 0f, 0.8f);
            Vector3 origin = hitPoint + expectedN * 5f;

            RaycastHit hit = new RaycastHit();
            Assert.True(Physics.Raycast(origin, -expectedN, ref hit, 50f));
            Assert.Same(mc, hit.collider);
            Assert.InRange(hit.distance, 4.99f, 5.01f);
            Assert.InRange(hit.normal.x, -0.9f, -0.89f);
            Assert.InRange(hit.normal.z, 0.44f, 0.45f);
            Assert.InRange(hit.normal.y, -0.001f, 0.001f);
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void MeshCollider_MirroredScale_HitsWorldFrontFace(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            // Negative X scale mirrors the mesh: the local back face becomes the world front face.
            var go = new GameObject("mirroredMesh");
            go.transform.position = new Vector3(20700f, 0f, 0f);
            go.transform.localScale = new Vector3(-1f, 1f, 1f);
            var mc = go.AddComponent<MeshCollider>();
            mc.sharedMesh = QuadFacingNegativeX(-0.5f); // world plane x = 20700.5

            RaycastHit hit = new RaycastHit();
            Assert.True(Physics.Raycast(new Vector3(20695f, 0f, 0f), Vector3.right, ref hit, 50f));
            Assert.Same(mc, hit.collider);
            Assert.InRange(hit.distance, 5.49f, 5.51f);
            Assert.InRange(hit.normal.x, -1.001f, -0.999f); // faces the ray origin
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void MeshCollider_HitsTrianglesInEverySubmesh(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            var go = new GameObject("submeshObj");
            go.transform.position = new Vector3(20800f, 0f, 0f);
            var mc = go.AddComponent<MeshCollider>();
            var mesh = QuadFacingNegativeX(-0.5f);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 1); // submesh 0 is empty
            mc.sharedMesh = mesh;

            RaycastHit hit = new RaycastHit();
            Assert.True(Physics.Raycast(new Vector3(20795f, 0f, 0f), Vector3.right, ref hit, 50f));
            Assert.Same(mc, hit.collider);
        }

        // ---- filtering ----------------------------------------------------------

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void Raycast_RespectsMaxDistanceAndLayerMask(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            var go = new GameObject("filteredBox");
            go.transform.position = new Vector3(20900f, 0f, 0f);
            go.layer = 5;
            go.AddComponent<BoxCollider>();
            Vector3 origin = new Vector3(20890f, 0f, 0f); // front face is 9.5 away

            RaycastHit hit = new RaycastHit();
            Assert.False(Physics.Raycast(origin, Vector3.right, ref hit, 5f));
            Assert.True(Physics.Raycast(origin, Vector3.right, ref hit, 15f));
            Assert.InRange(hit.distance, 9.49f, 9.51f);

            Assert.False(Physics.Raycast(origin, Vector3.right, ref hit, 50f, 1 << 3));
            Assert.True(Physics.Raycast(origin, Vector3.right, ref hit, 50f, 1 << 5));
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void Raycast_IgnoreRaycastLayer_HitByAllLayersOnly(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            var go = new GameObject("ignoreRaycastBox");
            go.transform.position = new Vector3(20950f, 0f, 0f);
            go.layer = 2; // Ignore Raycast
            go.AddComponent<BoxCollider>();
            Vector3 origin = new Vector3(20940f, 0f, 0f);

            RaycastHit hit = new RaycastHit();
            Assert.True(Physics.Raycast(origin, Vector3.right, ref hit, 50f)); // AllLayers
            Assert.False(Physics.Raycast(origin, Vector3.right, ref hit, 50f, Physics.DefaultRaycastLayers));
        }

        // ---- OnMouse* picking -----------------------------------------------------

        private static Camera MakePickingCamera(Vector3 position)
        {
            var camGo = new GameObject("pickCam");
            camGo.transform.position = position;
            var cam = camGo.AddComponent<Camera>();
            cam.pixelRect = new Rect(0f, 0f, 800f, 600f);
            return cam;
        }

        private static GameObject MakePickingTarget(Vector3 position, Vector3 size, int layer = 0)
        {
            var go = new GameObject("pickTarget");
            go.transform.position = position;
            go.layer = layer;
            go.AddComponent<BoxCollider>().size = size;
            go.AddComponent<MouseRecorder>();
            return go;
        }

        private static readonly Vector3 CenterScreen = new Vector3(400f, 300f, 0f);
        private static readonly Vector3 MissScreen = new Vector3(0f, 0f, 0f);

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void MousePicking_HoverSwitch_ExitsOldAndEntersNew(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            MousePicking.Reset();
            Camera cam = MakePickingCamera(new Vector3(21000f, 0f, -10f));
            GameObject a = MakePickingTarget(new Vector3(21000f, 0f, 0f), new Vector3(4f, 4f, 4f));
            var recA = a.GetComponent<MouseRecorder>();

            MousePicking.Update(cam, CenterScreen, false);

            // B sits in front of A on the same ray, so it takes over hover.
            GameObject b = MakePickingTarget(new Vector3(21000f, 0f, -3f), new Vector3(1f, 1f, 1f));
            var recB = b.GetComponent<MouseRecorder>();
            MousePicking.Update(cam, CenterScreen, false);

            Assert.Equal(new[] { "Enter", "Over", "Exit" }, recA.Events);
            Assert.Equal(new[] { "Enter", "Over" }, recB.Events);
            MousePicking.Reset();
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void MousePicking_DragOffRelease_FiresUpWithoutUpAsButton(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            MousePicking.Reset();
            Camera cam = MakePickingCamera(new Vector3(21100f, 0f, -10f));
            GameObject t = MakePickingTarget(new Vector3(21100f, 0f, 0f), new Vector3(4f, 4f, 4f));
            var rec = t.GetComponent<MouseRecorder>();

            MousePicking.Update(cam, CenterScreen, false);  // enter
            MousePicking.Update(cam, CenterScreen, true);   // down
            MousePicking.Update(cam, MissScreen, true);     // drag off the collider
            MousePicking.Update(cam, MissScreen, false);    // release off the collider

            Assert.Equal(
                new[] { "Enter", "Over", "Over", "Down", "Exit", "Drag", "Up" },
                rec.Events);
            MousePicking.Reset();
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void MousePicking_NullOrDisabledCamera_PicksNothing(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            MousePicking.Reset();
            Camera cam = MakePickingCamera(new Vector3(21200f, 0f, -10f));
            GameObject t = MakePickingTarget(new Vector3(21200f, 0f, 0f), new Vector3(4f, 4f, 4f));
            var rec = t.GetComponent<MouseRecorder>();

            MousePicking.Update(cam, CenterScreen, false);  // enter + over
            cam.enabled = false;
            MousePicking.Update(cam, CenterScreen, false);  // disabled camera: exit
            MousePicking.Update(null, CenterScreen, false); // null camera: nothing
            cam.enabled = true;

            Assert.Equal(new[] { "Enter", "Over", "Exit" }, rec.Events);
            MousePicking.Reset();
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void MousePicking_IgnoreRaycastLayer_NotPicked(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            MousePicking.Reset();
            Camera cam = MakePickingCamera(new Vector3(21300f, 0f, -10f));
            GameObject t = MakePickingTarget(new Vector3(21300f, 0f, 0f), new Vector3(4f, 4f, 4f), layer: 2);
            var rec = t.GetComponent<MouseRecorder>();

            MousePicking.Update(cam, CenterScreen, false);
            MousePicking.Update(cam, CenterScreen, true);
            MousePicking.Update(cam, CenterScreen, false);

            Assert.Empty(rec.Events);
            MousePicking.Reset();
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void MousePicking_CullingMaskExcludesLayer_NotPicked(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            MousePicking.Reset();
            Camera cam = MakePickingCamera(new Vector3(21400f, 0f, -10f));
            cam.cullingMask = ~(1 << 5);
            GameObject t = MakePickingTarget(new Vector3(21400f, 0f, 0f), new Vector3(4f, 4f, 4f), layer: 5);
            var rec = t.GetComponent<MouseRecorder>();

            MousePicking.Update(cam, CenterScreen, false);
            Assert.Empty(rec.Events);

            cam.cullingMask = -1;
            MousePicking.Update(cam, CenterScreen, false);
            Assert.Equal(new[] { "Enter", "Over" }, rec.Events);
            MousePicking.Reset();
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void MousePicking_DisabledCollider_MidDrag_NoDragOrUp(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            MousePicking.Reset();
            Camera cam = MakePickingCamera(new Vector3(21500f, 0f, -10f));
            GameObject t = MakePickingTarget(new Vector3(21500f, 0f, 0f), new Vector3(4f, 4f, 4f));
            var rec = t.GetComponent<MouseRecorder>();

            MousePicking.Update(cam, CenterScreen, false);
            MousePicking.Update(cam, CenterScreen, true);
            t.GetComponent<BoxCollider>().enabled = false;
            MousePicking.Update(cam, CenterScreen, true);
            MousePicking.Update(cam, CenterScreen, false);

            Assert.Equal(new[] { "Enter", "Over", "Over", "Down" }, rec.Events);
            MousePicking.Reset();
        }

        [Theory]
        [InlineData("kinematic")]
        [InlineData("bepu")]
        public void MousePicking_DestroyedCollider_MidDrag_NoDragOrUp(string backend)
        {
            using var _backend = PhysicsBackendScope.Use(backend);
            MousePicking.Reset();
            Camera cam = MakePickingCamera(new Vector3(21600f, 0f, -10f));
            GameObject t = MakePickingTarget(new Vector3(21600f, 0f, 0f), new Vector3(4f, 4f, 4f));
            var rec = t.GetComponent<MouseRecorder>();

            MousePicking.Update(cam, CenterScreen, false);
            MousePicking.Update(cam, CenterScreen, true);
            UnityEngine.Object.DestroyImmediate(t);

            RaycastHit hit = new RaycastHit();
            Assert.False(Physics.Raycast(new Vector3(21590f, 0f, 0f), Vector3.right, ref hit, 50f));

            MousePicking.Update(cam, CenterScreen, true);
            MousePicking.Update(cam, CenterScreen, false);

            Assert.Equal(new[] { "Enter", "Over", "Over", "Down" }, rec.Events);
            MousePicking.Reset();
        }
    }
}
