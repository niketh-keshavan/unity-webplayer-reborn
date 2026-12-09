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

        // Deactivates a target GameObject when the pair's Exit is dispatched, so the delivery to the
        // other side happens while that side's GameObject is inactive.
        private sealed class ExitDeactivator : MonoBehaviour
        {
            public GameObject Target;
            public void OnTriggerExit(Collider other) { Target.SetActive(false); }
        }

        private const int IgnoredLayerA = 30;
        private const int IgnoredLayerB = 31;

        private readonly List<GameObject> _objects = new List<GameObject>();
        private readonly List<Collider[]> _ignoredPairs = new List<Collider[]>();

        public PhysicsMessagesTests()
        {
            // PhysicsRegistry is process-wide, and the kinematic backend steps and pairs everything
            // in it, so a class that leaves a live collider or body behind adds pairs to this
            // class's TrackedPairCount. Fail loudly at the source instead of deleting another
            // class's objects (issue #139).
            AssertNoLivePhysicsObjects();
            PhysicsRuntime.Backend = new KinematicPhysicsBackend();
            PhysicsMessages.Reset();
        }

        private static void AssertNoLivePhysicsObjects()
        {
            List<string> live = new List<string>();
            foreach (Collider c in PhysicsRegistry.Colliders)
            {
                if ((object)c == null || c.IsDestroyed) continue;
                live.Add(c.GetType().Name + " on '" + ((object)c.gameObject != null ? c.gameObject.name : "<null object>") + "'");
            }
            foreach (Rigidbody rb in PhysicsRegistry.Rigidbodies)
            {
                if ((object)rb == null || rb.IsDestroyed) continue;
                live.Add("Rigidbody on '" + ((object)rb.gameObject != null ? rb.gameObject.name : "<null object>") + "'");
            }
            Assert.True(live.Count == 0,
                "A previous test class leaked live physics objects into the process-wide registry: " + string.Join(", ", live));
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
        public void Trigger_DeactivatingTheVolume_DropsThePairWithoutExit()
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

            // Unity does not send OnTriggerExit when a side's GameObject is deactivated; the pair
            // is dropped silently [verify]. Reading only the surviving side's recorder.
            zoneGo.SetActive(false);
            Tick(1);
            Assert.Equal(new[] { "OnTriggerEnter:zone" }, mover.Events);

            // A re-enabled collider that still overlaps gets a fresh Enter.
            zoneGo.SetActive(true);
            Tick(1);
            Assert.Equal(new[] { "OnTriggerEnter:zone", "OnTriggerEnter:zone" }, mover.Events);
        }

        [Fact]
        public void Trigger_DestroyingTheVolume_DropsThePairWithoutExit()
        {
            const float X = 40400f;
            GameObject zoneGo = NewObject("zone", new Vector3(X, 0f, 0f));
            Box(zoneGo, new Vector3(4f, 4f, 4f), trigger: true);

            GameObject moverGo = NewObject("mover", new Vector3(X, 0f, 0f));
            Box(moverGo, Vector3.one);
            Body(moverGo, Vector3.zero);
            Recorder mover = moverGo.AddComponent<Recorder>();

            Tick(1);
            // Destroyed colliders cannot appear in messages: the pair is dropped silently, so no
            // handler runs and nothing touches the destroyed zone. [verify]
            Object.DestroyImmediate(zoneGo);
            Tick(1);
            Assert.Equal(new[] { "OnTriggerEnter:zone" }, mover.Events);
        }

        [Fact]
        public void Trigger_DisablingTheCollider_DropsThePairWithoutExit()
        {
            const float X = 41800f;
            GameObject zoneGo = NewObject("zone", new Vector3(X, 0f, 0f));
            BoxCollider zoneCol = Box(zoneGo, new Vector3(4f, 4f, 4f), trigger: true);

            GameObject moverGo = NewObject("mover", new Vector3(X, 0f, 0f));
            Box(moverGo, Vector3.one);
            Body(moverGo, Vector3.zero);
            Recorder mover = moverGo.AddComponent<Recorder>();

            Tick(1);
            Assert.Equal(new[] { "OnTriggerEnter:zone" }, mover.Events);

            // Disabling a collider also drops the pair without an Exit [verify].
            zoneCol.enabled = false;
            Tick(1);
            Assert.Equal(new[] { "OnTriggerEnter:zone" }, mover.Events);

            // Re-enabling it while still overlapping gets a fresh Enter.
            zoneCol.enabled = true;
            Tick(1);
            Assert.Equal(new[] { "OnTriggerEnter:zone", "OnTriggerEnter:zone" }, mover.Events);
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
            // relativeVelocity convention: velocity of the receiver's body relative to the other
            // body's (self minus other), so the mover reads +X and the wall -X. [verify]
            Assert.True(Math.Abs(c.relativeVelocity.x + 1f) < 1e-3f, "wall relativeVelocity.x " + c.relativeVelocity.x);
            Assert.True(Math.Abs(c.relativeVelocity.y) < 1e-3f, "wall relativeVelocity.y");
            Assert.True(Math.Abs(c.relativeVelocity.z) < 1e-3f, "wall relativeVelocity.z");

            // The mover reads the opposite sign: its velocity minus the wall's (zero).
            Collision moverCollision = mover.Collisions[0];
            Assert.True(Math.Abs(moverCollision.relativeVelocity.x - 1f) < 1e-3f,
                        "mover relativeVelocity.x " + moverCollision.relativeVelocity.x);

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
        public void Collision_DeactivatingTheWall_DropsThePairWithoutExit()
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
            // Unity does not send OnCollisionExit when a side's GameObject is deactivated [verify].
            wallGo.SetActive(false);
            Tick(1);
            Assert.Equal(new[] { "OnCollisionEnter:wall" }, mover.Events);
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

        // ---- receiver gates ---------------------------------------------------

        [Fact]
        public void Trigger_DisabledListener_StillReceivesMessages()
        {
            // Collision/trigger events are sent to disabled MonoBehaviours, so a behaviour can be
            // enabled in response. [manual: Collider.OnCollisionEnter]
            const float X = 41400f;
            GameObject zoneGo = NewObject("zone", new Vector3(X, 0f, 0f));
            Box(zoneGo, new Vector3(4f, 4f, 4f), trigger: true);
            Recorder zone = zoneGo.AddComponent<Recorder>();
            zone.enabled = false;
            ZeroArgCounter counter = zoneGo.AddComponent<ZeroArgCounter>();
            counter.enabled = false;

            GameObject moverGo = NewObject("mover", new Vector3(X - 4f, 0f, 0f));
            Box(moverGo, Vector3.one);
            Body(moverGo, new Vector3(1f, 0f, 0f));

            Tick(7); // through and out of the volume: Enter, 4x Stay, Exit
            Assert.Equal(1, counter.Enters);
            Assert.Equal(1, counter.Exits);
            Assert.Equal(6, zone.Events.Count);
            Assert.Equal("OnTriggerEnter:mover", zone.Events[0]);
            Assert.Equal("OnTriggerExit:mover", zone.Events[5]);
        }

        [Fact]
        public void Trigger_ExitNotDeliveredToGameObjectDeactivatedDuringDispatch()
        {
            // Scripts on an inactive GameObject never receive On*Exit, for any phase.
            const float X = 41500f;
            GameObject zoneGo = NewObject("zone", new Vector3(X, 0f, 0f));
            Box(zoneGo, new Vector3(4f, 4f, 4f), trigger: true);
            Recorder zone = zoneGo.AddComponent<Recorder>();

            GameObject moverGo = NewObject("mover", new Vector3(X, 0f, 0f));
            Box(moverGo, Vector3.one);
            Body(moverGo, Vector3.zero);
            Recorder mover = moverGo.AddComponent<Recorder>();
            ExitDeactivator deactivator = moverGo.AddComponent<ExitDeactivator>();
            deactivator.Target = zoneGo;

            Tick(1);
            Assert.Equal(new[] { "OnTriggerEnter:zone" }, mover.Events);

            // Mover leaves the volume: Exit is decided for the pair. The mover's own Exit handler
            // runs first (bodied side is delivered first) and deactivates the zone, so the zone's
            // delivery happens with an inactive GameObject and must be skipped.
            moverGo.transform.position = new Vector3(X + 8f, 0f, 0f);
            Tick(1);
            Assert.Equal(new[] { "OnTriggerEnter:zone", "OnTriggerExit:zone" }, mover.Events);
            // The zone heard the Enter (it was active then) but not the Exit (its GameObject was
            // already inactive when the Exit was delivered).
            Assert.Equal(new[] { "OnTriggerEnter:mover" }, zone.Events);
        }

        // ---- state leaks between runs -----------------------------------------

        [Fact]
        public void TwoConsecutiveRuns_WithTheSameBackend_NoExitsFromTheFirstRun()
        {
            // Two "runs" against one backend instance, as in two player-loop tests in one process:
            // the second run must not see the first run's touching pairs. The first run's zone is
            // torn down by deactivation, which drops the pair silently (no Exit anywhere).
            const float X = 42000f;

            // Run 1.
            GameObject zone1Go = NewObject("zone1", new Vector3(X, 0f, 0f));
            Box(zone1Go, new Vector3(4f, 4f, 4f), trigger: true);
            GameObject mover1Go = NewObject("mover1", new Vector3(X, 0f, 0f));
            Box(mover1Go, Vector3.one);
            Body(mover1Go, Vector3.zero);
            Recorder mover1 = mover1Go.AddComponent<Recorder>();
            Tick(1);
            Assert.Equal(new[] { "OnTriggerEnter:zone1" }, mover1.Events);

            // Between runs: scene torn down, backend untouched (no Reset, no reinstall).
            zone1Go.SetActive(false);

            // Run 2: fresh scene elsewhere.
            GameObject zone2Go = NewObject("zone2", new Vector3(X + 1000f, 0f, 0f));
            Box(zone2Go, new Vector3(4f, 4f, 4f), trigger: true);
            GameObject mover2Go = NewObject("mover2", new Vector3(X + 1000f, 0f, 0f));
            Box(mover2Go, Vector3.one);
            Body(mover2Go, Vector3.zero);
            Recorder mover2 = mover2Go.AddComponent<Recorder>();
            Tick(1);

            Assert.Equal(new[] { "OnTriggerEnter:zone2" }, mover2.Events);
            Assert.Equal(new[] { "OnTriggerEnter:zone1" }, mover1.Events);
        }

        [Fact]
        public void ReinstallingTheBackend_ClearsTrackedPairs()
        {
            const float X = 42100f;
            GameObject zoneGo = NewObject("zone", new Vector3(X, 0f, 0f));
            Box(zoneGo, new Vector3(4f, 4f, 4f), trigger: true);
            GameObject moverGo = NewObject("mover", new Vector3(X, 0f, 0f));
            Box(moverGo, Vector3.one);
            Body(moverGo, Vector3.zero);

            Tick(1);
            Assert.Equal(1, PhysicsMessages.TrackedPairCount);

            PhysicsRuntime.Backend = new KinematicPhysicsBackend();
            Assert.Equal(0, PhysicsMessages.TrackedPairCount);
        }

        [Fact]
        public void ResetState_DropsTrackedPairsAndDestroyedRegistryEntries()
        {
            const float X = 42200f;
            GameObject zoneGo = NewObject("zone", new Vector3(X, 0f, 0f));
            BoxCollider zoneCol = Box(zoneGo, new Vector3(4f, 4f, 4f), trigger: true);
            GameObject moverGo = NewObject("mover", new Vector3(X, 0f, 0f));
            Box(moverGo, Vector3.one);
            Body(moverGo, Vector3.zero);

            Tick(1);
            Assert.Equal(1, PhysicsMessages.TrackedPairCount);

            Object.DestroyImmediate(zoneGo);
            PhysicsRuntime.ResetState();

            Assert.Equal(0, PhysicsMessages.TrackedPairCount);
            Assert.DoesNotContain(PhysicsRegistry.Colliders, c => ReferenceEquals(c, zoneCol));
        }
    }
}
