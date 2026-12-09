// Synthetic scenes for the Bepu backend. Each test owns an X (or Y) band so leftover objects from other tests
// do not interact with it. Tolerances are loose: the solver is not bit-exact across machines.
using System;
using System.Collections.Generic;
using System.Linq;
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

        // ---- compound bodies: child colliders under a Rigidbody ---------------------------------

        [Fact]
        public void ChildCollider_UnderParentRigidbody_FallsAndRestsWithRightFootprint()
        {
            using var scene = new BepuScene();
            StaticBox("floor-child", new Vector3(60000f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            GameObject parent = new GameObject("rb-parent-child");
            parent.transform.position = new Vector3(60000f, 3f, 0f);
            Rigidbody rb = parent.AddComponent<Rigidbody>();
            GameObject child = new GameObject("box-child");
            child.transform.SetParent(parent.transform);
            child.transform.localPosition = Vector3.zero;
            child.AddComponent<BoxCollider>().size = new Vector3(2f, 0.5f, 1f);

            scene.Run(4f);

            // The child box (half height 0.25 below the parent origin) is what rests on the plane.
            Assert.InRange(parent.transform.position.y, 0.2f, 0.3f);
            Assert.True(rb.velocity.magnitude < 0.1f, $"speed {rb.velocity.magnitude}");
        }

        [Fact]
        public void ColliderWithCenterOffset_RestsAtTheShimShapeHeight()
        {
            using var scene = new BepuScene();
            StaticBox("floor-offset", new Vector3(60100f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            GameObject go = DynamicSphere("sphere-offset", new Vector3(60100f, 3f, 0f), 0.5f);
            SphereCollider sphere = go.GetComponent<SphereCollider>();
            sphere.center = new Vector3(0f, 1f, 0f);

            scene.Run(4f);

            // Shim query layer: sphere center at parent.y + 1, radius 0.5, so it rests at parent.y = -0.5.
            Assert.InRange(go.transform.position.y, -0.55f, -0.45f);
        }

        // ---- kinematic pairs (Unity sends trigger messages for kinematic+trigger) ----------------

        [Fact]
        public void DynamicSphere_ApproachingStaticTrigger_IsNotSlowedBySpeculativeContact()
        {
            // The sphere starts 5 cm above a trigger slab (inside Bepu's speculative margin) moving down at
            // 10 m/s. A trigger never creates a solver constraint, speculative or not, so the step keeps the
            // full velocity and the sphere enters the slab.
            using var scene = new BepuScene(Vector3.zero);
            GameObject slab = StaticBox("spec-trigger", new Vector3(60500f, -1f, 0f), new Vector3(4f, 2f, 4f));
            slab.GetComponent<BoxCollider>().isTrigger = true;
            GameObject ball = DynamicSphere("spec-ball", new Vector3(60500f, 0.55f, 0f), 0.5f);
            Rigidbody rb = ball.GetComponent<Rigidbody>();
            rb.velocity = new Vector3(0f, -10f, 0f);

            UnityEngine.PhysicsRuntime.Tick(1f / 50f);

            Assert.True(rb.velocity.y < -9.9f, $"trigger slowed the sphere: vy {rb.velocity.y}");
            Assert.True(ball.transform.position.y < 0.4f, $"sphere stopped at the trigger surface: y {ball.transform.position.y}");
            Assert.Equal(0, scene.Backend.ConstraintCount);
        }

        [Fact]
        public void KinematicBody_VsStaticTrigger_ReportsContactWithoutBlocking()
        {
            using var scene = new BepuScene(Vector3.zero);
            GameObject zone = StaticBox("trigger-zone", new Vector3(60200f, 0f, 0f), new Vector3(4f, 4f, 4f));
            BoxCollider zoneCollider = zone.GetComponent<BoxCollider>();
            zoneCollider.isTrigger = true;
            GameObject pusher = DynamicBox("kinematic-pusher", new Vector3(60198.5f, 0f, 0f), Vector3.one);
            pusher.GetComponent<Rigidbody>().isKinematic = true;
            float startX = pusher.transform.position.x;

            var contacts = new List<PhysicsContact>();
            bool sawPair = false;
            for (int i = 0; i < 90; i++)
            {
                pusher.transform.position = new Vector3(startX + 1.5f * (i + 1) / 60f, 0f, 0f);
                UnityEngine.PhysicsRuntime.Tick(1f / 60f);
                scene.Backend.GetContacts(contacts);
                if (contacts.Exists(c => c.A == zoneCollider || c.B == zoneCollider)) sawPair = true;
            }

            Assert.True(sawPair, "kinematic-vs-static trigger pair never reported a contact");
            // The trigger must not have blocked the kinematic body (no solver constraint).
            Assert.InRange(pusher.transform.position.x, startX + 2.2f, startX + 2.3f);
        }

        [Fact]
        public void KinematicTrigger_VsKinematicBody_ReportsContact()
        {
            using var scene = new BepuScene(Vector3.zero);
            GameObject triggerGo = DynamicBox("kin-trigger", new Vector3(60300f, 0f, 0f), Vector3.one);
            triggerGo.GetComponent<Rigidbody>().isKinematic = true;
            BoxCollider trigger = triggerGo.GetComponent<BoxCollider>();
            trigger.isTrigger = true;
            GameObject mover = DynamicBox("kin-mover", new Vector3(60300.9f, 0f, 0f), Vector3.one);
            mover.GetComponent<Rigidbody>().isKinematic = true;
            float startX = mover.transform.position.x;

            var contacts = new List<PhysicsContact>();
            bool sawPair = false;
            for (int i = 0; i < 30; i++)
            {
                mover.transform.position = new Vector3(startX - 0.5f * (i + 1) / 60f, 0f, 0f);
                UnityEngine.PhysicsRuntime.Tick(1f / 60f);
                scene.Backend.GetContacts(contacts);
                if (contacts.Exists(c => (c.A == trigger && c.B == mover.GetComponent<BoxCollider>())
                                      || (c.A == mover.GetComponent<BoxCollider>() && c.B == trigger))) sawPair = true;
            }

            Assert.True(sawPair, "kinematic-vs-kinematic trigger pair never reported a contact");
        }

        [Fact]
        public void KinematicBody_VsStaticCollider_WithoutTrigger_ReportsNoContact()
        {
            using var scene = new BepuScene(Vector3.zero);
            BoxCollider floor = StaticBox("static-wall", new Vector3(60400f, 0f, 0f), new Vector3(4f, 4f, 4f)).GetComponent<BoxCollider>();
            GameObject kin = DynamicBox("kin-plain", new Vector3(60399.7f, 0f, 0f), Vector3.one);
            kin.GetComponent<Rigidbody>().isKinematic = true;
            BoxCollider kinCollider = kin.GetComponent<BoxCollider>();

            UnityEngine.PhysicsRuntime.Tick(1f / 60f);

            var contacts = new List<PhysicsContact>();
            scene.Backend.GetContacts(contacts);
            Assert.DoesNotContain(contacts, c => (c.A == floor && c.B == kinCollider) || (c.A == kinCollider && c.B == floor));
        }

        // ---- contact depth (speculative contacts must not be reported) ---------------------------

        [Fact]
        public void BoxHovering5cmAbovePlane_ReportsNoContact()
        {
            using var scene = new BepuScene();
            StaticBox("floor-hover", new Vector3(60500f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            GameObject hover = DynamicBox("hover-box", new Vector3(60500f, 0.55f, 0f), Vector3.one);
            BoxCollider hoverCollider = hover.GetComponent<BoxCollider>();

            scene.Run(0.05f); // a few ticks of free fall, still well above the plane

            var contacts = new List<PhysicsContact>();
            scene.Backend.GetContacts(contacts);
            Assert.DoesNotContain(contacts, c => (c.A == hoverCollider || c.B == hoverCollider));
        }

        [Fact]
        public void ApproachingBox_OnlyReportsActuallyTouchingContacts()
        {
            using var scene = new BepuScene();
            StaticBox("floor-approach", new Vector3(60500f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            GameObject lower = DynamicBox("lower-box", new Vector3(60500f, 0.5f, 0f), Vector3.one);
            GameObject upper = DynamicBox("upper-box", new Vector3(60500f, 2.05f, 0f), Vector3.one);
            BoxCollider lowerCollider = lower.GetComponent<BoxCollider>();
            BoxCollider upperCollider = upper.GetComponent<BoxCollider>();

            var contacts = new List<PhysicsContact>();
            for (int i = 0; i < 90; i++)
            {
                UnityEngine.PhysicsRuntime.Tick(1f / 60f);
                scene.Backend.GetContacts(contacts);
                foreach (PhysicsContact c in contacts)
                {
                    if ((c.A == lowerCollider && c.B == upperCollider) || (c.A == upperCollider && c.B == lowerCollider))
                    {
                        // Only contacts that actually touch or penetrate (within the documented tolerance).
                        Assert.True(c.Separation <= Uwp.Backend.Bepu.BepuPhysicsBackend.ContactDepthTolerance + 1e-4f,
                            $"contact reported while {c.Separation} apart");
                    }
                }
            }

            // The upper box rests on the lower one (whose top face is at y = 1).
            Assert.InRange(upper.transform.position.y, 1.45f, 1.55f);
        }

        // ---- compound contacts: per-child attribution and contact point ---------------------------

        [Fact]
        public void CompoundContacts_AttributeToChildCollider_WithCorrectPoint()
        {
            using var scene = new BepuScene();
            BoxCollider floor = StaticBox("floor-compound", new Vector3(60600f, -0.5f, 0f), new Vector3(20f, 1f, 20f)).GetComponent<BoxCollider>();
            GameObject go = new GameObject("twin-spheres");
            go.transform.position = new Vector3(60600f, 3f, 0f);
            go.AddComponent<Rigidbody>();
            SphereCollider left = go.AddComponent<SphereCollider>();
            left.center = new Vector3(-1f, 0f, 0f);
            left.radius = 0.5f;
            SphereCollider right = go.AddComponent<SphereCollider>();
            right.center = new Vector3(1f, 0f, 0f);
            right.radius = 0.5f;

            scene.Run(4f);

            var contacts = new List<PhysicsContact>();
            scene.Backend.GetContacts(contacts);
            var pair = contacts.FindAll(c => c.B == floor || c.A == floor);
            Assert.True(pair.Count >= 2, $"expected contacts on both spheres, got {pair.Count}");
            foreach (PhysicsContact c in pair)
            {
                Collider sphere = c.A == floor ? c.B : c.A;
                float x = c.Point.x - 60600f;
                if (sphere == left)
                {
                    Assert.InRange(x, -1.5f, -0.5f);
                }
                else if (sphere == right)
                {
                    Assert.InRange(x, 0.5f, 1.5f);
                }
                else
                {
                    Assert.Fail($"contact attributed to {sphere} instead of a compound child");
                }
                // The contact point sits on the plane (floor surface), not displaced by a child offset.
                Assert.InRange(c.Point.y, -0.05f, 0.05f);
            }
        }

        // ---- kinematic bodies driven by rb.velocity -----------------------------------------------

        [Fact]
        public void KinematicBody_SetVelocity_MovesByVelocityTimesDt()
        {
            using var scene = new BepuScene(Vector3.zero);
            GameObject go = DynamicBox("kin-velocity", new Vector3(60700f, 1f, 0f), Vector3.one);
            go.GetComponent<Rigidbody>().isKinematic = true;
            go.GetComponent<Rigidbody>().velocity = new Vector3(2.4f, 0f, 0f);
            float startX = go.transform.position.x;

            for (int i = 0; i < 30; i++) UnityEngine.PhysicsRuntime.Tick(1f / 60f);

            // 2.4 m/s for 0.5 s.
            Assert.InRange(go.transform.position.x, startX + 1.15f, startX + 1.25f);
        }

        [Fact]
        public void KinematicBody_ScriptTeleport_WinsOverVelocity()
        {
            using var scene = new BepuScene(Vector3.zero);
            GameObject go = DynamicBox("kin-teleport", new Vector3(60750f, 1f, 0f), Vector3.one);
            go.GetComponent<Rigidbody>().isKinematic = true;
            go.GetComponent<Rigidbody>().velocity = new Vector3(2.4f, 0f, 0f);
            UnityEngine.PhysicsRuntime.Tick(1f / 60f);

            // A script-set position is authoritative for the next step.
            go.transform.position = new Vector3(60750f, 1f, 5f);
            UnityEngine.PhysicsRuntime.Tick(1f / 60f);

            Assert.InRange(go.transform.position.x, 60749.95f, 60750.05f);
            Assert.InRange(go.transform.position.z, 4.95f, 5.05f);
        }

        // ---- compound rebuild on child rotation ----------------------------------------------------

        [Fact]
        public void RotatingChildCollider_RebuildsCompoundShape()
        {
            using var scene = new BepuScene(Vector3.zero);
            GameObject parent = new GameObject("rot-compound");
            parent.transform.position = new Vector3(60800f, 0f, 0f);
            parent.AddComponent<Rigidbody>().isKinematic = true;
            GameObject child = new GameObject("rot-child");
            child.transform.SetParent(parent.transform);
            child.transform.localPosition = Vector3.zero;
            child.AddComponent<BoxCollider>().size = new Vector3(2f, 1f, 1f);

            RaycastHit hit = new RaycastHit();
            bool ok = Physics.Raycast(new Vector3(60795f, 0f, 0f), Vector3.right, ref hit, 50f);
            Assert.True(ok);
            Assert.InRange(hit.distance, 3.97f, 4.03f); // face at 60799 (half extent 1)

            child.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            ok = Physics.Raycast(new Vector3(60795f, 0f, 0f), Vector3.right, ref hit, 50f);
            Assert.True(ok);
            // Half extent along X after the 90 degree turn is 0.5: face at 60799.5.
            Assert.InRange(hit.distance, 4.47f, 4.53f);
        }

        // ---- sweep/overlap child attribution --------------------------------------------------------

        [Fact]
        public void SweepAndOverlap_AttributeHitsToChildCollider()
        {
            using var scene = new BepuScene(Vector3.zero);
            GameObject go = new GameObject("sweep-compound");
            go.transform.position = new Vector3(60900f, 0f, 0f);
            go.AddComponent<Rigidbody>().isKinematic = true;
            SphereCollider left = go.AddComponent<SphereCollider>();
            left.center = new Vector3(-1f, 0f, 0f);
            left.radius = 0.5f;
            SphereCollider right = go.AddComponent<SphereCollider>();
            right.center = new Vector3(1f, 0f, 0f);
            right.radius = 0.5f;

            Collider[] overlapped = Physics.OverlapSphere(new Vector3(60901f, 0f, 0f), 0.6f);
            Assert.Equal(new[] { right }, overlapped.Where(c => c.gameObject == go).ToArray());

            overlapped = Physics.OverlapSphere(new Vector3(60899f, 0f, 0f), 0.6f);
            Assert.Equal(new[] { left }, overlapped.Where(c => c.gameObject == go).ToArray());

            RaycastHit hit = new RaycastHit();
            Assert.True(Physics.SphereCast(new Vector3(60901f, 5f, 0f), 0.1f, Vector3.down, ref hit, 50f));
            Assert.Same(right, hit.collider);
        }

        // ---- mirror sync dirty check ---------------------------------------------------------------

        [Fact]
        public void Sync_SkipsRegistryRescanWhenNothingChanged()
        {
            using var scene = new BepuScene(Vector3.zero);
            GameObject box = StaticBox("sync-clean", new Vector3(60950f, 0f, 0f), Vector3.one);
            var hits = new List<RaycastHit>();
            scene.Backend.Sweep(new Vector3(60940f, 0f, 0f), Vector3.right, 50f, 0f, -1, null, hits);
            int afterFirst = scene.Backend.RegistryScanCount;
            Assert.Equal(1, afterFirst);

            scene.Backend.Sweep(new Vector3(60940f, 0f, 0f), Vector3.right, 50f, 0f, -1, null, hits);
            Assert.Equal(afterFirst, scene.Backend.RegistryScanCount);

            box.transform.position = new Vector3(60950f, 2f, 0f);
            scene.Backend.Sweep(new Vector3(60940f, 2f, 0f), Vector3.right, 50f, 0f, -1, null, hits);
            Assert.Equal(afterFirst + 1, scene.Backend.RegistryScanCount);
        }

        // ---- mesh slice length (BufferPool discipline) ----------------------------------------------

        [Fact]
        public void MeshShape_SkippedTriangles_TakeExactSliceLength()
        {
            using var scene = new BepuScene(Vector3.zero);
            var mesh = new UnityEngine.Mesh();
            mesh.vertices = new[]
            {
                new Vector3(-1f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f),
                new Vector3(-1f, -1f, 0f), new Vector3(1f, -1f, 0f), new Vector3(0f, -2f, 0f),
            };
            // Three valid triangles plus one with an out of range index.
            mesh.triangles = new[] { 0, 1, 2, 0, 3, 4, 1, 4, 5, 0, 1, 999 };

            int taken = scene.Backend.MeshPoolTakeLengthForTest(mesh);
            Assert.Equal(6, taken); // 3 valid triangles, doubled for two-sided triangles

            mesh.triangles = new[] { 0, 1, 2, 0, 3, 4 };
            Assert.Equal(4, scene.Backend.MeshPoolTakeLengthForTest(mesh));
        }

        // ---- installer ------------------------------------------------------------------------------

        [Fact]
        public void Install_DisposesPreviousBepuBackend()
        {
            var previous = UnityEngine.PhysicsRuntime.Backend;
            try
            {
                var first = new BepuPhysicsBackend();
                UnityEngine.PhysicsRuntime.Backend = first;
                BepuPhysicsInstaller.Install();
                Assert.True(first.IsDisposed, "Install() left the previous Bepu backend undisposed");
            }
            finally
            {
                (UnityEngine.PhysicsRuntime.Backend as IDisposable)?.Dispose();
                UnityEngine.PhysicsRuntime.Backend = previous;
            }
        }

        // ---- mirror maintenance ---------------------------------------------------------------------

        [Fact]
        public void DestroyedCollider_IsRemovedFromQueries()
        {
            using var scene = new BepuScene(Vector3.zero);
            GameObject box = StaticBox("destroy-collider", new Vector3(61100f, 0f, 0f), Vector3.one);
            var hits = new List<RaycastHit>();
            scene.Backend.Sweep(new Vector3(61090f, 0f, 0f), Vector3.right, 50f, 0f, -1, null, hits);
            Assert.Single(hits);

            UnityEngine.Object.DestroyImmediate(box.GetComponent<BoxCollider>());
            hits.Clear();
            scene.Backend.Sweep(new Vector3(61090f, 0f, 0f), Vector3.right, 50f, 0f, -1, null, hits);
            Assert.Empty(hits);
        }

        [Fact]
        public void DestroyedRigidbody_ColliderKeepsAnsweringQueries()
        {
            using var scene = new BepuScene(Vector3.zero);
            GameObject go = DynamicBox("destroy-rb", new Vector3(61150f, 0f, 0f), Vector3.one);
            go.GetComponent<Rigidbody>().isKinematic = true;
            BoxCollider collider = go.GetComponent<BoxCollider>();
            var hits = new List<RaycastHit>();
            scene.Backend.Sweep(new Vector3(61140f, 0f, 0f), Vector3.right, 50f, 0f, -1, null, hits);
            Assert.Single(hits);

            UnityEngine.Object.DestroyImmediate(go.GetComponent<Rigidbody>());
            Assert.True((object)collider != null && !collider.IsDestroyed);
            hits.Clear();
            scene.Backend.Sweep(new Vector3(61140f, 0f, 0f), Vector3.right, 50f, 0f, -1, null, hits);
            Assert.Single(hits);
        }

        [Fact]
        public void SetActiveFalse_StopsTheBodyAndRemovesItFromQueries()
        {
            using var scene = new BepuScene();
            StaticBox("floor-setactive", new Vector3(61200f, -0.5f, 0f), new Vector3(20f, 1f, 20f));
            GameObject box = DynamicBox("falling-setactive", new Vector3(61200f, 2f, 0f), Vector3.one);

            scene.Run(0.5f);
            float yAtDisable = box.transform.position.y;
            box.SetActive(false);
            scene.Run(1f);

            Assert.Equal(yAtDisable, box.transform.position.y); // no longer simulated
            var hits = new List<RaycastHit>();
            scene.Backend.Sweep(new Vector3(61190f, yAtDisable, 0f), Vector3.right, 50f, 0f, -1, null, hits);
            Assert.Empty(hits);
        }

        [Fact]
        public void AddingColliderToRigidbody_RebuildsCompound()
        {
            using var scene = new BepuScene(Vector3.zero);
            GameObject go = new GameObject("add-collider");
            go.transform.position = new Vector3(61300f, 0f, 0f);
            go.AddComponent<Rigidbody>().isKinematic = true;
            go.AddComponent<SphereCollider>().radius = 0.5f;

            RaycastHit hit = new RaycastHit();
            Assert.True(Physics.Raycast(new Vector3(61295f, 0f, 0f), Vector3.right, ref hit, 50f));
            Assert.InRange(hit.distance, 4.48f, 4.52f); // sphere face at 61299.5

            BoxCollider added = go.AddComponent<BoxCollider>();
            added.size = new Vector3(4f, 1f, 1f);
            Assert.True(Physics.Raycast(new Vector3(61295f, 0f, 0f), Vector3.right, ref hit, 50f));
            Assert.Same(added, hit.collider);
            Assert.InRange(hit.distance, 2.98f, 3.02f); // box face at 61298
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
