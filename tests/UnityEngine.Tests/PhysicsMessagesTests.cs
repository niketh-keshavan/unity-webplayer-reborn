// Tests for OnCollision* / OnTrigger* dispatch (#44 part 2). Synthetic scenes against the kinematic
// backend, which is the contact fallback. Each test places its objects in a unique X band.
// The assembly is already serial (PhysicsAudioAnimTests sets DisableTestParallelization).
using System;
using System.Collections.Generic;
using Xunit;

namespace UnityEngine.Tests
{
    public sealed class PhysicsMessagesTests : IDisposable
    {
        private sealed class Recorder : MonoBehaviour
        {
            public readonly List<string> Events = new List<string>();
            public readonly List<Collision> Collisions = new List<Collision>();

            public void OnTriggerEnter(Collider other) => Events.Add("OnTriggerEnter:" + other.gameObject.name);
            public void OnTriggerStay(Collider other) => Events.Add("OnTriggerStay:" + other.gameObject.name);
            public void OnTriggerExit(Collider other) => Events.Add("OnTriggerExit:" + other.gameObject.name);

            public void OnCollisionEnter(Collision c) { Events.Add("OnCollisionEnter:" + c.gameObject.name); Collisions.Add(c); }
            public void OnCollisionStay(Collision c) => Events.Add("OnCollisionStay:" + c.gameObject.name);
            public void OnCollisionExit(Collision c) => Events.Add("OnCollisionExit:" + c.gameObject.name);
        }

        // Handlers declared with no parameter are still called.
        private sealed class ZeroArgCounter : MonoBehaviour
        {
            public int Enters;
            public int Exits;
            public void OnTriggerEnter() => Enters++;
            public void OnTriggerExit() => Exits++;
        }

        private sealed class Thrower : MonoBehaviour
        {
            public void OnTriggerEnter(Collider other) { throw new InvalidOperationException("handler failure"); }
        }

        private const int IgnoredLayerA = 30;
        private const int IgnoredLayerB = 31;

        private readonly List<GameObject> _objects = new List<GameObject>();
        private readonly List<Collider[]> _ignoredPairs = new List<Collider[]>();

        public PhysicsMessagesTests()
        {
            PhysicsRuntime.Backend = new KinematicPhysicsBackend();
            PhysicsMessages.Reset();
        }

        public void Dispose()
        {
            foreach (Collider[] p in _ignoredPairs) Physics.IgnoreCollision(p[0], p[1], false);
            _ignoredPairs.Clear();
            Physics.IgnoreLayerCollision(IgnoredLayerA, IgnoredLayerB, false);
            foreach (GameObject go in _objects)
            {
                if (go != null) Object.DestroyImmediate(go);
            }
            _objects.Clear();
            PhysicsRuntime.Backend = new KinematicPhysicsBackend();
            PhysicsMessages.Reset();
        }

        // ---- helpers ----------------------------------------------------------

        private GameObject NewObject(string name, Vector3 position)
        {
            GameObject go = new GameObject(name);
            go.transform.position = position;
            _objects.Add(go);
            return go;
        }

        private static BoxCollider Box(GameObject go, Vector3 size, bool trigger = false)
        {
            BoxCollider b = go.AddComponent<BoxCollider>();
            b.size = size;
            b.isTrigger = trigger;
            return b;
        }

        private static Rigidbody Body(GameObject go, Vector3 velocity, bool kinematic = false)
        {
            Rigidbody rb = go.AddComponent<Rigidbody>();
            rb.useGravity = false;
            rb.isKinematic = kinematic; // setting isKinematic zeroes velocity, so it comes first
            rb.velocity = velocity;
            return rb;
        }

        // One fixed step of 1 second; a body with velocity v moves v units per tick.
        private static void Tick(int n)
        {
            for (int i = 0; i < n; i++) PhysicsRuntime.Tick(1f);
        }

        private void Ignore(Collider a, Collider b)
        {
            Physics.IgnoreCollision(a, b);
            _ignoredPairs.Add(new[] { a, b });
        }

        // ---- trigger rules ----------------------------------------------------

        [Fact]
        public void Trigger_EnterStayExit_AsRigidbodyCrossesVolume()
        {
            const float X = 40000f;
            GameObject zoneGo = NewObject("zone", new Vector3(X, 0f, 0f));
            Box(zoneGo, new Vector3(4f, 4f, 4f), trigger: true);
            Recorder zone = zoneGo.AddComponent<Recorder>();
            ZeroArgCounter counter = zoneGo.AddComponent<ZeroArgCounter>();

            GameObject moverGo = NewObject("mover", new Vector3(X - 4f, 0f, 0f));
            Box(moverGo, Vector3.one);
            Body(moverGo, new Vector3(1f, 0f, 0f));
            Recorder mover = moverGo.AddComponent<Recorder>();

            // Mover centre x: X-3 (no overlap: 3 > 2 + 0.5), X-2 enter, X-1..X+2 stay, X+3 exit.
            Tick(1);
            Assert.Empty(zone.Events);
            Tick(1);
            Assert.Equal("OnTriggerEnter:mover", zone.Events[0]);
            Tick(4);
            Tick(1);

            string[] expected =
            {
                "OnTriggerEnter:mover",
                "OnTriggerStay:mover", "OnTriggerStay:mover", "OnTriggerStay:mover", "OnTriggerStay:mover",
                "OnTriggerExit:mover",
            };
            Assert.Equal(expected, zone.Events);
            Assert.Equal(1, counter.Enters);
            Assert.Equal(1, counter.Exits);

            // The rigidbody's GameObject receives the same trigger messages, with the zone as the other collider.
            Assert.Equal("OnTriggerEnter:zone", mover.Events[0]);
            Assert.Equal(6, mover.Events.Count);
            Assert.Equal("OnTriggerExit:zone", mover.Events[5]);
        }

        [Fact]
        public void Trigger_WithoutRigidbody_NeverSendsMessages()
        {
            const float X = 40100f;
            GameObject zoneGo = NewObject("zone", new Vector3(X, 0f, 0f));
            Box(zoneGo, new Vector3(4f, 4f, 4f), trigger: true);
            Recorder zone = zoneGo.AddComponent<Recorder>();

            GameObject otherGo = NewObject("other", new Vector3(X, 0f, 0f));
            Box(otherGo, Vector3.one);

            Tick(3);
            Assert.Empty(zone.Events);
        }

        [Fact]
        public void KinematicBody_TriggersWithStaticTrigger_ButNeverCollidesWithStatic()
        {
            const float X = 40200f;
            GameObject zoneGo = NewObject("zone", new Vector3(X, 0f, 0f));
            Box(zoneGo, new Vector3(4f, 4f, 4f), trigger: true);
            Recorder zone = zoneGo.AddComponent<Recorder>();

            GameObject kinGo = NewObject("kin", new Vector3(X, 0f, 0f));
            Box(kinGo, Vector3.one);
            Body(kinGo, Vector3.zero, kinematic: true);
            Tick(1);
            Assert.Equal(new[] { "OnTriggerEnter:kin" }, zone.Events);

            // Kinematic vs a plain static box: no collision message.
            GameObject wallGo = NewObject("wall", new Vector3(X + 50f, 0f, 0f));
            Box(wallGo, new Vector3(2f, 2f, 2f));
            Recorder wall = wallGo.AddComponent<Recorder>();
            GameObject kin2 = NewObject("kin2", new Vector3(X + 50f, 0f, 0f));
            Box(kin2, Vector3.one);
            Body(kin2, Vector3.zero, kinematic: true);
            Tick(3);
            Assert.Empty(wall.Events);
        }

        [Fact]
        public void Trigger_DeactivatingTheVolume_FiresExitOnTheOtherSide()
        {
            const float X = 40300f;
            GameObject zoneGo = NewObject("zone", new Vector3(X, 0f, 0f));
            Box(zoneGo, new Vector3(4f, 4f, 4f), trigger: true);

            GameObject moverGo = NewObject("mover", new Vector3(X, 0f, 0f));
            Box(moverGo, Vector3.one);
            Body(moverGo, Vector3.zero);
            Recorder mover = moverGo.AddComponent<Recorder>();

            Tick(1);
            Assert.Equal(new[] { "OnTriggerEnter:zone" }, mover.Events);

            zoneGo.SetActive(false);
            Tick(1);
            Assert.Equal("OnTriggerExit:zone", mover.Events[mover.Events.Count - 1]);
            Assert.Equal(2, mover.Events.Count);
        }

        [Fact]
        public void Trigger_DestroyingTheVolume_FiresExitOnTheOtherSide()
        {
            const float X = 40400f;
            GameObject zoneGo = NewObject("zone", new Vector3(X, 0f, 0f));
            Box(zoneGo, new Vector3(4f, 4f, 4f), trigger: true);

            GameObject moverGo = NewObject("mover", new Vector3(X, 0f, 0f));
            Box(moverGo, Vector3.one);
            Body(moverGo, Vector3.zero);
            Recorder mover = moverGo.AddComponent<Recorder>();

            Tick(1);
            Object.DestroyImmediate(zoneGo);
            Tick(1);
            Assert.Equal("OnTriggerExit:zone", mover.Events[mover.Events.Count - 1]);
            Assert.Equal(2, mover.Events.Count);
        }

        [Fact]
        public void Handler_ThatThrows_DoesNotStopOtherHandlersOrLaterFrames()
        {
            const float X = 40500f;
            GameObject zoneGo = NewObject("zone", new Vector3(X, 0f, 0f));
            Box(zoneGo, new Vector3(4f, 4f, 4f), trigger: true);
            zoneGo.AddComponent<Thrower>();
            Recorder zone = zoneGo.AddComponent<Recorder>();

            GameObject moverGo = NewObject("mover", new Vector3(X, 0f, 0f));
            Box(moverGo, Vector3.one);
            Body(moverGo, Vector3.zero);

            Tick(1);
            Assert.Equal(new[] { "OnTriggerEnter:mover" }, zone.Events);
            Tick(1); // later frames still dispatch after the throw
            Assert.Equal(new[] { "OnTriggerEnter:mover", "OnTriggerStay:mover" }, zone.Events);
        }

        // ---- collision rules --------------------------------------------------

        [Fact]
        public void Collision_EnterStayExit_AndCollisionFieldsPopulated()
        {
            const float X = 40600f;
            GameObject wallGo = NewObject("wall", new Vector3(X, 0f, 0f));
            Box(wallGo, new Vector3(2f, 2f, 2f));
            Recorder wall = wallGo.AddComponent<Recorder>();

            GameObject moverGo = NewObject("mover", new Vector3(X - 3f, 0f, 0f));
            BoxCollider moverCol = Box(moverGo, Vector3.one);
            Rigidbody moverBody = Body(moverGo, new Vector3(1f, 0f, 0f));
            Recorder mover = moverGo.AddComponent<Recorder>();

            // Mover centre: X-2 no; X-1 enter; X stay; X+1 stay; X+2 exit (overlap needs |dx| <= 1.5).
            Tick(5);
            string[] expected =
            {
                "OnCollisionEnter:mover", "OnCollisionStay:mover", "OnCollisionStay:mover", "OnCollisionExit:mover",
            };
            Assert.Equal(expected, wall.Events);
            Assert.Equal(new[] { "OnCollisionEnter:wall", "OnCollisionStay:wall", "OnCollisionStay:wall", "OnCollisionExit:wall" },
                         mover.Events);

            // Fields as seen by the wall, on Enter (index 0 of its Collisions list).
            Collision c = wall.Collisions[0];
            Assert.Same(moverCol, c.collider);
            Assert.Same(moverBody, c.rigidbody);
            Assert.Same(moverGo, c.gameObject);
            Assert.Same(moverGo.transform, c.transform);
            Assert.True(Math.Abs(c.relativeVelocity.magnitude - 1f) < 1e-4f, "relativeVelocity magnitude");
            Assert.NotEmpty(c.contacts);
            ContactPoint cp = c.contacts[0];
            Assert.Same(wallGo.GetComponent<BoxCollider>(), cp.thisCollider);
            Assert.Same(moverCol, cp.otherCollider);
            Assert.True(cp.separation <= 0f);
            // Normal is oriented towards the receiver (the wall, on the +X side of the mover). [verify]
            Assert.True(cp.normal.x > 0.9f, "normal x " + cp.normal.x);
        }

        [Fact]
        public void Collision_StaticVsStatic_NeverSendsMessages()
        {
            const float X = 40700f;
            GameObject aGo = NewObject("a", new Vector3(X, 0f, 0f));
            Box(aGo, new Vector3(2f, 2f, 2f));
            Recorder a = aGo.AddComponent<Recorder>();
            GameObject bGo = NewObject("b", new Vector3(X + 0.5f, 0f, 0f));
            Box(bGo, new Vector3(2f, 2f, 2f));
            Recorder b = bGo.AddComponent<Recorder>();

            Tick(3);
            Assert.Empty(a.Events);
            Assert.Empty(b.Events);
        }

        [Fact]
        public void Collision_KinematicVsStatic_SendsNoCollisionMessage()
        {
            const float X = 40800f;
            GameObject wallGo = NewObject("wall", new Vector3(X, 0f, 0f));
            Box(wallGo, new Vector3(2f, 2f, 2f));
            Recorder wall = wallGo.AddComponent<Recorder>();
            GameObject kinGo = NewObject("kin", new Vector3(X, 0f, 0f));
            Box(kinGo, Vector3.one);
            Body(kinGo, Vector3.zero, kinematic: true);
            Recorder kin = kinGo.AddComponent<Recorder>();

            Tick(3);
            Assert.Empty(wall.Events);
            Assert.Empty(kin.Events);
        }

        [Fact]
        public void IgnoreCollision_SuppressesCollisionAndTriggerMessages()
        {
            const float X = 40900f;
            GameObject wallGo = NewObject("wall", new Vector3(X, 0f, 0f));
            BoxCollider wallCol = Box(wallGo, new Vector3(2f, 2f, 2f));
            Recorder wall = wallGo.AddComponent<Recorder>();

            GameObject moverGo = NewObject("mover", new Vector3(X - 3f, 0f, 0f));
            BoxCollider moverCol = Box(moverGo, Vector3.one);
            Body(moverGo, new Vector3(1f, 0f, 0f));

            GameObject zoneGo = NewObject("zone", new Vector3(X - 3f, 0f, 0f));
            BoxCollider zoneCol = Box(zoneGo, new Vector3(4f, 4f, 4f), trigger: true);
            Recorder zone = zoneGo.AddComponent<Recorder>();

            Ignore(moverCol, wallCol);
            Ignore(moverCol, zoneCol);
            Tick(5);
            Assert.Empty(wall.Events);
            Assert.Empty(zone.Events);
        }

        [Fact]
        public void IgnoreLayerCollision_SuppressesMessages()
        {
            const float X = 41000f;
            GameObject wallGo = NewObject("wall", new Vector3(X, 0f, 0f));
            Box(wallGo, new Vector3(2f, 2f, 2f));
            wallGo.layer = IgnoredLayerB;
            Recorder wall = wallGo.AddComponent<Recorder>();

            GameObject moverGo = NewObject("mover", new Vector3(X - 3f, 0f, 0f));
            Box(moverGo, Vector3.one);
            Body(moverGo, new Vector3(1f, 0f, 0f));
            moverGo.layer = IgnoredLayerA;

            Physics.IgnoreLayerCollision(IgnoredLayerA, IgnoredLayerB);
            Tick(5);
            Assert.Empty(wall.Events);

            // Same scene with the layer rule cleared produces messages again.
            Physics.IgnoreLayerCollision(IgnoredLayerA, IgnoredLayerB, false);
            moverGo.transform.position = new Vector3(X - 3f, 0f, 0f);
            Tick(5);
            Assert.NotEmpty(wall.Events);
        }

        [Fact]
        public void Collision_DeactivatingTheWall_FiresExitOnTheMover()
        {
            const float X = 41100f;
            GameObject wallGo = NewObject("wall", new Vector3(X, 0f, 0f));
            Box(wallGo, new Vector3(2f, 2f, 2f));

            GameObject moverGo = NewObject("mover", new Vector3(X, 0f, 0f));
            Box(moverGo, Vector3.one);
            Body(moverGo, Vector3.zero);
            Recorder mover = moverGo.AddComponent<Recorder>();

            Tick(1);
            Assert.Equal(new[] { "OnCollisionEnter:wall" }, mover.Events);
            wallGo.SetActive(false);
            Tick(1);
            Assert.Equal("OnCollisionExit:wall", mover.Events[mover.Events.Count - 1]);
        }

        [Fact]
        public void Collision_ChildColliderUnderRigidbody_MessagesBothGameObjects()
        {
            const float X = 41200f;
            GameObject wallGo = NewObject("wall", new Vector3(X, 0f, 0f));
            Box(wallGo, new Vector3(2f, 2f, 2f));
            Recorder wall = wallGo.AddComponent<Recorder>();

            GameObject bodyGo = NewObject("body", new Vector3(X - 3f, 0f, 0f));
            Body(bodyGo, new Vector3(1f, 0f, 0f));
            Recorder body = bodyGo.AddComponent<Recorder>();

            GameObject childGo = new GameObject("hitbox");
            _objects.Add(childGo);
            childGo.transform.SetParent(bodyGo.transform, false);
            Box(childGo, Vector3.one);
            Recorder child = childGo.AddComponent<Recorder>();

            Tick(2);
            // The wall gets one Enter for the pair; the child collider's GameObject and the body's GameObject
            // each get one Enter for that same pair. The body is not messaged twice.
            Assert.Equal(new[] { "OnCollisionEnter:hitbox" }, wall.Events);
            Assert.Equal(new[] { "OnCollisionEnter:wall" }, child.Events);
            Assert.Equal(new[] { "OnCollisionEnter:wall" }, body.Events);
        }

        [Fact]
        public void CollisionEventsDispatchInTheStepAfterSimulation()
        {
            // Messages are dispatched after Step, so a handler sees the post-step transform.
            const float X = 41300f;
            GameObject wallGo = NewObject("wall", new Vector3(X, 0f, 0f));
            Box(wallGo, new Vector3(2f, 2f, 2f));
            Recorder wall = wallGo.AddComponent<Recorder>();

            GameObject moverGo = NewObject("mover", new Vector3(X - 3f, 0f, 0f));
            Box(moverGo, Vector3.one);
            Body(moverGo, new Vector3(1f, 0f, 0f));

            Tick(1); // mover now at X-2: no overlap yet
            Assert.Empty(wall.Events);
            Tick(1); // mover now at X-1: overlaps
            Assert.Single(wall.Events);
        }
    }
}
