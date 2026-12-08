// Synthetic scenes for the Bepu backend. Each test owns an X (or Y) band so leftover objects from other tests
// do not interact with it. Tolerances are loose: the solver is not bit-exact across machines.
using System.Collections.Generic;
using UnityEngine;
using Xunit;
using static Uwp.Backend.Bepu.Tests.SceneBuild;

namespace Uwp.Backend.Bepu.Tests
{
    public class BepuBackendTests
    {
        [Fact]
        public void FallingBox_RestsOnStaticPlane()
        {
            using var scene = new BepuScene();
            StaticBox("floor-a", new Vector3(30000f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            GameObject box = DynamicBox("box-a", new Vector3(30000f, 5f, 0f), Vector3.one);
            Rigidbody rb = box.GetComponent<Rigidbody>();

            scene.Run(4f);

            Assert.InRange(box.transform.position.y, 0.45f, 0.55f);
            Assert.True(rb.velocity.magnitude < 0.1f, $"speed {rb.velocity.magnitude}");
        }

        [Fact]
        public void SphereStack_StaysStacked()
        {
            using var scene = new BepuScene();
            StaticBox("floor-b", new Vector3(30100f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            GameObject a = DynamicSphere("s-a", new Vector3(30100f, 0.5f, 0f), 0.5f);
            GameObject b = DynamicSphere("s-b", new Vector3(30100f, 1.5f, 0f), 0.5f);
            GameObject c = DynamicSphere("s-c", new Vector3(30100f, 2.5f, 0f), 0.5f);

            scene.Run(4f);

            Assert.InRange(a.transform.position.y, 0.4f, 0.6f);
            Assert.InRange(b.transform.position.y, 1.4f, 1.6f);
            Assert.InRange(c.transform.position.y, 2.35f, 2.65f);
            Assert.InRange(c.transform.position.x, 30099.9f, 30100.1f);
        }

        [Fact]
        public void KinematicBody_MovedByScript_PushesDynamicBody()
        {
            using var scene = new BepuScene(Vector3.zero);
            GameObject pusher = DynamicBox("pusher", new Vector3(30200f - 1f, 0.5f, 0f), Vector3.one);
            pusher.GetComponent<Rigidbody>().isKinematic = true;
            GameObject target = DynamicBox("target", new Vector3(30200f + 1.5f, 0.5f, 0f), Vector3.one);
            float startX = pusher.transform.position.x;

            for (int i = 0; i < 90; i++)
            {
                // Scripted motion of 2.4 m/s, applied between steps as a game would.
                pusher.transform.position = new Vector3(startX + 2.4f * (i + 1) / 60f, 0.5f, 0f);
                UnityEngine.PhysicsRuntime.Tick(1f / 60f);
            }

            Assert.True(target.transform.position.x > 30202.5f, $"target x {target.transform.position.x}");
        }

        [Fact]
        public void IgnoreLayerCollision_LetsBoxFallThroughPlane()
        {
            using var scene = new BepuScene();
            StaticBox("floor-c", new Vector3(30300f, -0.5f, 0f), new Vector3(20f, 1f, 20f), layer: 8);
            GameObject box = DynamicBox("box-c", new Vector3(30300f, 3f, 0f), Vector3.one, layer: 9);
            Physics.IgnoreLayerCollision(8, 9);
            try
            {
                scene.Run(3f);
            }
            finally
            {
                Physics.IgnoreLayerCollision(8, 9, false);
            }

            Assert.True(box.transform.position.y < -1f, $"box y {box.transform.position.y}");
        }

        [Fact]
        public void IgnoreCollision_PairIsSkipped()
        {
            using var scene = new BepuScene();
            GameObject floor = StaticBox("floor-d", new Vector3(30350f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            GameObject box = DynamicBox("box-d", new Vector3(30350f, 3f, 0f), Vector3.one);
            Physics.IgnoreCollision(floor.GetComponent<BoxCollider>(), box.GetComponent<BoxCollider>());

            scene.Run(3f);

            Assert.True(box.transform.position.y < -1f, $"box y {box.transform.position.y}");
        }

        [Fact]
        public void Trigger_DoesNotStopFallingBox_AndAppearsInContacts()
        {
            using var scene = new BepuScene();
            StaticBox("floor-e", new Vector3(30400f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            GameObject zone = StaticBox("zone-e", new Vector3(30400f, 1.25f, 0f), new Vector3(2f, 3.5f, 2f));
            BoxCollider zoneCollider = zone.GetComponent<BoxCollider>();
            zoneCollider.isTrigger = true;
            GameObject box = DynamicBox("box-e", new Vector3(30400f, 5f, 0f), Vector3.one);

            scene.Run(4f);

            // Rests on the floor (0.5), not on the trigger's top face (3.0).
            Assert.InRange(box.transform.position.y, 0.45f, 0.55f);
            var contacts = new List<PhysicsContact>();
            scene.Backend.GetContacts(contacts);
            Assert.Contains(contacts, c => c.A == zoneCollider || c.B == zoneCollider);
        }

        [Fact]
        public void Contacts_NormalPointsFromBTowardsA()
        {
            using var scene = new BepuScene();
            BoxCollider floor = StaticBox("floor-f", new Vector3(30450f, -0.5f, 0f), new Vector3(20f, 1f, 20f)).GetComponent<BoxCollider>();
            GameObject box = DynamicBox("box-f", new Vector3(30450f, 0.6f, 0f), Vector3.one);
            BoxCollider boxCollider = box.GetComponent<BoxCollider>();

            scene.Run(0.5f);

            var contacts = new List<PhysicsContact>();
            scene.Backend.GetContacts(contacts);
            var pair = contacts.FindAll(c => (c.A == floor && c.B == boxCollider) || (c.A == boxCollider && c.B == floor));
            Assert.NotEmpty(pair);
            foreach (PhysicsContact c in pair)
            {
                // Normal from B towards A: pointing up from the floor onto the box, whichever side is A.
                Vector3 upFromFloor = c.A == boxCollider ? c.Normal : -c.Normal;
                Assert.True(upFromFloor.y > 0.9f, $"normal {c.Normal} (A is box: {c.A == boxCollider})");
                Assert.InRange(c.Point.y, -0.05f, 0.05f);
            }
        }

        [Fact]
        public void FreezeRotation_KeepsRotationWhileFalling()
        {
            using var scene = new BepuScene();
            StaticBox("floor-g", new Vector3(30500f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            GameObject box = DynamicBox("box-g", new Vector3(30500f, 3f, 0f), Vector3.one);
            Rigidbody rb = box.GetComponent<Rigidbody>();
            rb.freezeRotation = true;
            box.transform.rotation = Quaternion.Euler(0f, 0f, 45f);
            Quaternion start = box.transform.rotation;

            scene.Run(3f);

            Assert.True(Quaternion.Angle(start, box.transform.rotation) < 0.01f,
                $"rotated by {Quaternion.Angle(start, box.transform.rotation)} degrees");
            Assert.True(rb.angularVelocity.magnitude < 1e-3f);
        }

        [Fact]
        public void CapsuleSweep_HitsWall()
        {
            using var scene = new BepuScene();
            GameObject wall = StaticBox("wall-h", new Vector3(30600f + 5f, 1f, 0f), new Vector3(1f, 4f, 4f));
            var hits = new List<RaycastHit>();

            scene.Backend.SweepCapsule(new Vector3(30600f, 0f, 0f), new Vector3(30600f, 2f, 0f), 0.5f,
                Vector3.right, 10f, -1, null, hits);

            Assert.Single(hits);
            Assert.Same(wall.GetComponent<BoxCollider>(), hits[0].collider);
            Assert.InRange(hits[0].distance, 3.95f, 4.05f);
        }

        [Fact]
        public void Sweep_ExcludesSourceAndHonoursLayerMask()
        {
            using var scene = new BepuScene();
            GameObject box = StaticBox("box-i", new Vector3(30700f, 0f, 0f), Vector3.one, layer: 5);
            var hits = new List<RaycastHit>();

            scene.Backend.Sweep(new Vector3(30690f, 0f, 0f), Vector3.right, 50f, 0f, 1 << 3, null, hits);
            Assert.Empty(hits);

            scene.Backend.Sweep(new Vector3(30690f, 0f, 0f), Vector3.right, 50f, 0f, 1 << 5, box.GetComponent<BoxCollider>(), hits);
            Assert.Empty(hits);

            scene.Backend.Sweep(new Vector3(30690f, 0f, 0f), Vector3.right, 50f, 0f, 1 << 5, null, hits);
            Assert.Single(hits);
        }

        [Fact]
        public void Rigidbody_WithoutColliders_StillFalls()
        {
            using var scene = new BepuScene();
            var go = new GameObject("phantom-j");
            go.transform.position = new Vector3(30800f, 10f, 0f);
            Rigidbody rb = go.AddComponent<Rigidbody>();

            scene.Run(1f);

            Assert.True(go.transform.position.y < 10f - 3f, $"y {go.transform.position.y}");
            Assert.True(rb.velocity.y < -5f);
        }

        [Fact]
        public void Disabling_Collider_RemovesItFromTheMirror()
        {
            using var scene = new BepuScene();
            GameObject box = StaticBox("box-k", new Vector3(30900f, 0f, 0f), Vector3.one);
            var hits = new List<RaycastHit>();
            scene.Backend.Sweep(new Vector3(30890f, 0f, 0f), Vector3.right, 50f, 0f, -1, null, hits);
            Assert.Single(hits);

            box.GetComponent<BoxCollider>().enabled = false;
            hits.Clear();
            scene.Backend.Sweep(new Vector3(30890f, 0f, 0f), Vector3.right, 50f, 0f, -1, null, hits);
            Assert.Empty(hits);
        }
    }
}
