using System.Collections.Generic;
using Xunit;

namespace UnityEngine.Tests
{
    public class PhysicsRaycastPickingTests
    {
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

        [Fact]
        public void BoxCollider_RotatedAndScaled_RaycastHitsWithTransformedNormal()
        {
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

        [Fact]
        public void SphereCollider_Scaled_RaycastHitsAtScaledRadius()
        {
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

        [Fact]
        public void MeshCollider_HitsClosestTriangle_AndCullsBackface()
        {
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

        [Fact]
        public void Raycast_RespectsActiveInHierarchy_AndQueriesHitTriggers()
        {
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

        [Fact]
        public void MousePicking_DispatchesEnterOverDownDragUpAndExit()
        {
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
    }
}
