// Synthetic CharacterController tests on the kinematic query backend. Each test builds its scene in
// its own X band (far from other tests) and destroys it afterwards. Shares Time with ServicesTests,
// so it joins the same serialized collection.
using System;
using System.Collections.Generic;
using System.Threading;
using Xunit;

namespace UnityEngine.Tests
{
    [Collection("ServicesStatic")]
    public class CharacterControllerSlideTests : IDisposable
    {
        private static int s_bands;

        private readonly List<GameObject> _created = new List<GameObject>();
        private readonly float _x0;

        public CharacterControllerSlideTests()
        {
            Time.Reset();
            Time.BeginFrame(1f / 60f);
            _x0 = 60000f + 500f * Interlocked.Increment(ref s_bands);
        }

        public void Dispose()
        {
            foreach (GameObject go in _created)
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
            Time.Reset();
        }

        private sealed class HitRecorder : MonoBehaviour
        {
            public readonly List<ControllerColliderHit> Hits = new List<ControllerColliderHit>();

            private void OnControllerColliderHit(ControllerColliderHit hit) => Hits.Add(hit);
        }

        // ---- scene helpers ----------------------------------------------------

        private GameObject Place(string name, Vector3 position)
        {
            var go = new GameObject(name);
            go.transform.position = position;
            _created.Add(go);
            return go;
        }

        private BoxCollider Box(string name, Vector3 center, Vector3 size, bool trigger = false)
        {
            GameObject go = Place(name, center);
            var box = go.AddComponent<BoxCollider>();
            box.size = size;
            box.isTrigger = trigger;
            return box;
        }

        // Flat ground: top face at y = 0, wide enough for every test in its band.
        private void Ground()
        {
            Box("ground", new Vector3(_x0, -0.5f, 0f), new Vector3(200f, 1f, 200f));
        }

        // Controller whose feet (bottom of the capsule) sit at feetY. Default capsule: radius 0.5,
        // height 2, so the capsule centre is 1 above the feet.
        private CharacterController Controller(Vector3 feet)
        {
            GameObject go = Place("controller", feet + new Vector3(0f, 1f, 0f));
            return go.AddComponent<CharacterController>();
        }

        private static float Feet(CharacterController cc)
        {
            return cc.transform.position.y - 1f;
        }

        // Large sphere as a smooth hill: top at y = 0, centre (x0, -40, 0), radius 40.
        private void Hill(float x0)
        {
            GameObject go = Place("hill", new Vector3(x0, -40f, 0f));
            go.AddComponent<SphereCollider>().radius = 40f;
        }

        // Height of the hill surface above the top at horizontal offset d from the hill centre.
        private static float HillSurfaceY(float d)
        {
            return -40f + (float)Math.Sqrt(1600.0 - d * d);
        }

        // ---- wall and slide --------------------------------------------------

        [Fact]
        public void Move_IntoWall_StopsAtSkinWidth()
        {
            Box("wall", new Vector3(_x0 + 5f, 2f, 0f), new Vector3(1f, 4f, 20f));
            CharacterController cc = Controller(new Vector3(_x0, 0.2f, 0f));

            CollisionFlags flags = cc.Move(new Vector3(10f, 0f, 0f));

            // Wall face at x0+4.5; the capsule radius 0.5 and the 0.08 skin keep the centre at x0+3.92.
            Assert.InRange(cc.transform.position.x, _x0 + 3.90f, _x0 + 3.94f);
            Assert.True((flags & CollisionFlags.Sides) != 0);
            Assert.False(cc.isGrounded);
        }

        [Fact]
        public void Move_DiagonalIntoWall_SlidesAlongIt()
        {
            Box("wall", new Vector3(_x0 + 5f, 2f, 0f), new Vector3(1f, 4f, 20f));
            CharacterController cc = Controller(new Vector3(_x0, 0.2f, 0f));

            cc.Move(new Vector3(10f, 0f, 2f));

            // X is blocked at the wall; the Z component of the motion is kept in full.
            Assert.InRange(cc.transform.position.x, _x0 + 3.90f, _x0 + 3.94f);
            Assert.InRange(cc.transform.position.z, 1.99f, 2.01f);
        }

        // ---- steps -------------------------------------------------------------

        [Fact]
        public void Move_StepBelowStepOffset_ClimbsOntoIt()
        {
            Ground();
            Box("step", new Vector3(_x0 + 5f, 0.1f, 0f), new Vector3(2f, 0.2f, 20f)); // top at 0.2 < 0.3
            CharacterController cc = Controller(new Vector3(_x0, 0.05f, 0f));
            cc.Move(new Vector3(0f, -0.1f, 0f)); // settle onto the ground
            Assert.True(cc.isGrounded);

            CollisionFlags flags = cc.Move(new Vector3(5f, 0f, 0f));

            // Feet land on the step top plus the skin.
            Assert.InRange(Feet(cc), 0.2f, 0.3f);
            Assert.InRange(cc.transform.position.x, _x0 + 4.95f, _x0 + 5.05f);
            Assert.True(cc.isGrounded);
            Assert.True((flags & CollisionFlags.Below) != 0);
        }

        [Fact]
        public void Move_StepAboveStepOffset_IsBlocked()
        {
            Ground();
            Box("tallStep", new Vector3(_x0 + 5f, 0.3f, 0f), new Vector3(2f, 0.6f, 20f)); // top at 0.6 > 0.3
            CharacterController cc = Controller(new Vector3(_x0, 0.05f, 0f));
            cc.Move(new Vector3(0f, -0.1f, 0f));

            CollisionFlags flags = cc.Move(new Vector3(5f, 0f, 0f));

            // Wall face at x0+4 minus radius minus skin.
            Assert.InRange(cc.transform.position.x, _x0 + 3.40f, _x0 + 3.44f);
            Assert.InRange(Feet(cc), 0.04f, 0.06f); // never lifted onto the step
            Assert.True((flags & CollisionFlags.Sides) != 0);
        }

        // ---- slopes ----------------------------------------------------------

        [Fact]
        public void Move_UphillSlope30Degrees_IsClimbed()
        {
            Hill(_x0);
            float d0 = 20f; // normal tilt asin(20/40) = 30 degrees
            CharacterController cc = Controller(new Vector3(_x0 + d0, HillSurfaceY(d0) + 0.3f, 0f));
            cc.slopeLimit = 45f;
            cc.Move(new Vector3(0f, -0.6f, 0f)); // land on the hill
            Assert.True(cc.isGrounded);
            float startY = Feet(cc);

            CollisionFlags flags = cc.Move(new Vector3(-2f, 0f, 0f)); // uphill, toward the hill top

            Assert.True(cc.isGrounded);
            Assert.True((flags & CollisionFlags.Below) != 0);
            Assert.True(Feet(cc) > startY + 0.5f, $"expected a climb, feet {startY} -> {Feet(cc)}");
            Assert.True(cc.transform.position.x < _x0 + d0 - 1f);
        }

        [Fact]
        public void Move_UphillSlope60Degrees_IsBlockedWithSlopeLimit45()
        {
            Hill(_x0);
            float d0 = 34.641f; // normal tilt 60 degrees
            CharacterController cc = Controller(new Vector3(_x0 + d0, HillSurfaceY(d0) + 0.3f, 0f));
            cc.slopeLimit = 45f;
            cc.Move(new Vector3(0f, -0.6f, 0f));
            float startX = cc.transform.position.x;
            float startY = Feet(cc);

            CollisionFlags flags = cc.Move(new Vector3(-5f, 0f, 0f));

            // Too steep: the uphill motion is removed like a wall. No horizontal progress, no climb.
            Assert.InRange(cc.transform.position.x - startX, -0.02f, 0.02f);
            Assert.True(Feet(cc) <= startY + 0.01f);
            Assert.True((flags & CollisionFlags.Sides) != 0);
            Assert.False(cc.isGrounded);
        }

        [Fact]
        public void Move_DownhillOnSlope_StaysGrounded()
        {
            Hill(_x0);
            float d0 = 20f;
            CharacterController cc = Controller(new Vector3(_x0 + d0, HillSurfaceY(d0) + 0.3f, 0f));
            cc.Move(new Vector3(0f, -0.6f, 0f));
            Assert.True(cc.isGrounded);
            float startY = Feet(cc);

            cc.Move(new Vector3(0.5f, 0f, 0f)); // outward is downhill on this hill

            Assert.True(cc.isGrounded, "ground snap should keep the controller grounded going downhill");
            Assert.True(Feet(cc) < startY);
        }

        // ---- collision flags ---------------------------------------------------

        [Fact]
        public void Move_OnFlatGround_ReportsBelowAndIsGrounded()
        {
            Ground();
            CharacterController cc = Controller(new Vector3(_x0, 0.05f, 0f));

            CollisionFlags flags = cc.Move(new Vector3(0f, -0.1f, 0f));

            Assert.Equal(CollisionFlags.Below, flags);
            Assert.Equal(CollisionFlags.Below, cc.collisionFlags);
            Assert.True(cc.isGrounded);
        }

        [Fact]
        public void Move_IntoCeiling_ReportsAbove()
        {
            Box("ceiling", new Vector3(_x0, 2.55f, 0f), new Vector3(4f, 0.2f, 4f)); // underside at 2.45
            CharacterController cc = Controller(new Vector3(_x0, 0.05f, 0f));

            CollisionFlags flags = cc.Move(new Vector3(0f, 1f, 0f));

            // Top sphere centre stops at 1.95 - skin (0.08) and the centre is 0.5 below it.
            Assert.InRange(cc.transform.position.y, 1.35f, 1.40f);
            Assert.True((flags & CollisionFlags.Above) != 0);
            Assert.False(cc.isGrounded);
        }

        [Fact]
        public void Move_BelowMinMoveDistance_DoesNotMove()
        {
            CharacterController cc = Controller(new Vector3(_x0, 1f, 0f));
            Vector3 before = cc.transform.position;

            CollisionFlags flags = cc.Move(new Vector3(0.0005f, 0f, 0f));

            // A skipped move is not a move that collided: the state stays as the previous Move
            // left it (here the initial None state), and isGrounded stays readable from the flags.
            Assert.Equal(before, cc.transform.position);
            Assert.Equal(CollisionFlags.None, flags);
            Assert.Equal(cc.isGrounded, (cc.collisionFlags & CollisionFlags.Below) != 0);

            cc.Move(new Vector3(0.01f, 0f, 0f));
            Assert.InRange(cc.transform.position.x, _x0 + 0.009f, _x0 + 0.011f);
        }

        [Fact]
        public void Move_BelowMinMoveDistance_KeepsPreviousCollisionState()
        {
            Ground();
            Box("wall", new Vector3(_x0 + 5f, 2f, 0f), new Vector3(1f, 4f, 20f));
            CharacterController cc = Controller(new Vector3(_x0, 0.05f, 0f));
            cc.Move(new Vector3(0f, -0.1f, 0f)); // grounded on the floor
            Assert.True(cc.isGrounded);

            CollisionFlags flags = cc.Move(new Vector3(0.0005f, 0f, 0f));

            // isGrounded is (collisionFlags & Below): a skipped move must not split the two.
            Assert.Equal(CollisionFlags.Below, flags);
            Assert.Equal(CollisionFlags.Below, cc.collisionFlags);
            Assert.True(cc.isGrounded);

            // Walking into the wall leaves Sides plus a velocity; a skipped move keeps both.
            cc.Move(new Vector3(10f, 0f, 0f));
            Assert.True((cc.collisionFlags & CollisionFlags.Sides) != 0);
            Vector3 velocityAfterWalk = cc.velocity;
            Assert.NotEqual(Vector3.zero, velocityAfterWalk);

            flags = cc.Move(new Vector3(0.0005f, 0f, 0f));
            Assert.True((flags & CollisionFlags.Sides) != 0);
            Assert.Equal(velocityAfterWalk, cc.velocity);
        }

        // ---- steps with vertical motion ---------------------------------------

        [Fact]
        public void Move_JumpIntoStepFace_KeepsVerticalMotionAndDoesNotReportBelow()
        {
            Ground();
            Box("step", new Vector3(_x0 + 5f, 0.1f, 0f), new Vector3(2f, 0.2f, 20f)); // top at 0.2 < 0.3
            CharacterController cc = Controller(new Vector3(_x0, 0.05f, 0f));
            cc.Move(new Vector3(0f, -0.1f, 0f)); // settle onto the ground
            Assert.True(cc.isGrounded);

            CollisionFlags flags = cc.Move(new Vector3(5f, 3f, 0f)); // jump into the step face

            // The rising motion is not absorbed into a step-up: the controller keeps its jump
            // height, reports no Below and is not grounded on the jump frame.
            Assert.True(Feet(cc) > 1.5f, $"expected the jump to keep its height, feet {Feet(cc)}");
            Assert.True((flags & CollisionFlags.Below) == 0);
            Assert.False(cc.isGrounded);

            // Falling back down lands on the step top (kept its height, then came down onto it).
            for (int i = 0; i < 30 && !cc.isGrounded; i++) cc.Move(new Vector3(0f, -0.2f, 0f));
            Assert.True(cc.isGrounded);
            Assert.InRange(Feet(cc), 0.19f, 0.32f);
        }

        [Fact]
        public void Move_RisingIntoLowStepFace_IsBlockedSidewaysAndKeepsRise()
        {
            // The step face is touched on the first sweep while the motion still rises. A step-up
            // here would put the feet on the step top (0.2) and report Below; the fix treats the
            // face as a wall instead, so the controller keeps its small rise and is not grounded.
            Ground();
            Box("step", new Vector3(_x0 + 1.7f, 0.1f, 0f), new Vector3(2f, 0.2f, 20f)); // face at x0+0.7, top 0.2 < stepOffset
            CharacterController cc = Controller(new Vector3(_x0, 0.05f, 0f));
            cc.Move(new Vector3(0f, -0.1f, 0f));
            Assert.True(cc.isGrounded);
            float feet0 = Feet(cc);

            CollisionFlags flags = cc.Move(new Vector3(2f, 0.05f, 0f));

            Assert.True((flags & CollisionFlags.Sides) != 0, $"expected Sides, got {flags}");
            Assert.True((flags & CollisionFlags.Below) == 0, $"rising move reported Below, got {flags}");
            Assert.False(cc.isGrounded);
            Assert.InRange(Feet(cc), feet0 + 0.04f, feet0 + 0.06f);
            Assert.True(cc.transform.position.x < _x0 + 0.7f, $"controller passed the step face, x {cc.transform.position.x - _x0}");
        }

        [Fact]
        public void Move_FallingOntoStepFace_LandsOnTopWithOneHitPerCollider()
        {
            Box("step", new Vector3(_x0 + 5f, 0.1f, 0f), new Vector3(2f, 0.2f, 20f));
            CharacterController cc = Controller(new Vector3(_x0, 0.5f, 0f));
            var rec = cc.gameObject.AddComponent<HitRecorder>();

            CollisionFlags flags = cc.Move(new Vector3(10f, -0.5f, 0f)); // fall into the step face

            Assert.InRange(Feet(cc), 0.19f, 0.32f); // landed on the step top
            Assert.True(cc.isGrounded);
            Assert.True((flags & CollisionFlags.Below) != 0);
            // Unity delivers at most one OnControllerColliderHit per collider per Move.
            var seen = new HashSet<Collider>();
            foreach (ControllerColliderHit hit in rec.Hits)
            {
                Assert.True(seen.Add(hit.collider), "duplicate hit for the same collider in one Move");
            }
        }

        // ---- steep slopes under gravity ---------------------------------------

        [Fact]
        public void Move_DownSteepSlope_UnderGravitySlidesDownAndIsNotWalkable()
        {
            Hill(_x0);
            float d0 = 34.641f; // normal tilt 60 degrees, steeper than slopeLimit 45
            CharacterController cc = Controller(new Vector3(_x0 + d0, HillSurfaceY(d0) + 0.3f, 0f));
            cc.slopeLimit = 45f;
            var rec = cc.gameObject.AddComponent<HitRecorder>();
            cc.Move(new Vector3(0f, -0.6f, 0f)); // touch the slope
            float startY = Feet(cc);
            int hitsBefore = rec.Hits.Count;

            CollisionFlags flags = cc.Move(new Vector3(0f, -1f, 0f)); // gravity

            // Too steep to stand on: the drop slides down the true surface plane instead of
            // hovering at skin width, and the contact is a Sides hit, not walkable ground.
            Assert.True(Feet(cc) < startY - 0.05f, $"expected a slide down the slope, feet {startY} -> {Feet(cc)}");
            Assert.True((flags & CollisionFlags.Sides) != 0);
            Assert.False(cc.isGrounded);
            Assert.True((flags & CollisionFlags.Below) == 0);
            // One contact for the slope: the slide must not burn its iterations re-hitting it.
            Assert.Equal(1, rec.Hits.Count - hitsBefore);
        }

        // ---- messages: frame move direction and dedupe -------------------------

        [Fact]
        public void OnControllerColliderHit_SnapReportsFrameMoveDirectionAndLength()
        {
            Ground();
            CharacterController cc = Controller(new Vector3(_x0, 0.2f, 0f)); // feet above skin
            var rec = cc.gameObject.AddComponent<HitRecorder>();

            cc.Move(new Vector3(1f, 0f, 0f)); // pure horizontal: the floor is found by the snap

            ControllerColliderHit hit = Assert.Single(rec.Hits);
            Assert.InRange(hit.moveDirection.x, 0.999f, 1.001f);
            Assert.InRange(hit.moveDirection.y, -0.001f, 0.001f);
            Assert.InRange(hit.moveLength, 0.999f, 1.001f);
            Assert.True(cc.isGrounded);
        }

        // ---- spawn inside geometry ---------------------------------------------

        [Fact]
        public void Move_SpawnedInsideGround_DepenetratesAndGrounds()
        {
            Ground();
            CharacterController cc = Controller(new Vector3(_x0, -0.15f, 0f)); // feet 0.15 inside the floor

            CollisionFlags flags = cc.Move(new Vector3(0f, -0.1f, 0f));

            Assert.InRange(Feet(cc), -0.02f, 0.02f); // pushed out of the floor
            Assert.True(cc.isGrounded);
            Assert.True((flags & CollisionFlags.Below) != 0);
        }

        [Fact]
        public void Move_SpawnedInsideWall_PushedOutAndBlocked()
        {
            Box("wall", new Vector3(_x0 + 5f, 2f, 0f), new Vector3(1f, 4f, 20f)); // face at _x0 + 4.5
            CharacterController cc = Controller(new Vector3(_x0 + 4.6f, 0.2f, 0f)); // 0.1 into the wall

            CollisionFlags flags = cc.Move(new Vector3(5f, 0f, 0f));

            // Pushed back out to the wall face, then blocked by it instead of walking through.
            Assert.InRange(cc.transform.position.x, _x0 + 3.98f, _x0 + 4.02f);
            Assert.True((flags & CollisionFlags.Sides) != 0);
        }

        // ---- inside corner ------------------------------------------------------

        [Fact]
        public void Move_DiagonalIntoInsideCorner_StopsAtSkinWidthFromBothWalls()
        {
            Box("wallX", new Vector3(_x0 + 5f, 2f, 0f), new Vector3(1f, 4f, 20f)); // faces -x at _x0 + 4.5
            Box("wallZ", new Vector3(_x0, 2f, 5f), new Vector3(20f, 4f, 1f)); // faces -z at z = 4.5
            CharacterController cc = Controller(new Vector3(_x0, 0.2f, 0f));

            cc.Move(new Vector3(10f, 0f, 10f));

            // Diagonal contacts back off along the motion ray, so the gap is skin * cos(45).
            Assert.InRange(cc.transform.position.x, _x0 + 3.90f, _x0 + 3.95f);
            Assert.InRange(cc.transform.position.z, 3.90f, 3.95f);
            Assert.InRange(cc.transform.position.y, 1.19f, 1.21f);

            // A second push into the corner does not jitter or tunnel.
            Vector3 settled = cc.transform.position;
            cc.Move(new Vector3(10f, 0f, 10f));
            Assert.Equal(settled, cc.transform.position);
        }

        [Fact]
        public void Move_ReportsVelocityAsDisplacementOverDeltaTime()
        {
            CharacterController cc = Controller(new Vector3(_x0, 1f, 0f));
            cc.Move(new Vector3(0.5f, 0f, 0f));

            // Time.deltaTime is 1/60 in this band.
            Assert.InRange(cc.velocity.x, 29.9f, 30.1f);
        }

        // ---- SimpleMove -------------------------------------------------------

        [Fact]
        public void SimpleMove_FallsUnderGravityAndLands()
        {
            Ground();
            CharacterController cc = Controller(new Vector3(_x0, 3f, 0f));

            bool grounded = false;
            for (int i = 0; i < 300 && !grounded; i++)
            {
                grounded = cc.SimpleMove(Vector3.zero);
                Assert.Equal(cc.isGrounded, grounded);
            }

            Assert.True(grounded, "controller should land within 5 simulated seconds");
            Assert.InRange(Feet(cc), 0f, 0.1f);

            // speed.y is ignored: a grounded controller does not launch upward.
            float landed = Feet(cc);
            cc.SimpleMove(new Vector3(0f, 50f, 0f));
            Assert.InRange(Feet(cc), landed - 0.01f, landed + 0.01f);
        }

        // ---- messages ----------------------------------------------------------

        [Fact]
        public void OnControllerColliderHit_ReceivesColliderNormalAndController()
        {
            BoxCollider wall = Box("wall", new Vector3(_x0 + 5f, 2f, 0f), new Vector3(1f, 4f, 20f));
            CharacterController cc = Controller(new Vector3(_x0, 0.2f, 0f));
            var rec = cc.gameObject.AddComponent<HitRecorder>();

            cc.Move(new Vector3(10f, 0f, 0f));

            Assert.Single(rec.Hits);
            ControllerColliderHit hit = rec.Hits[0];
            Assert.Same(cc, hit.controller);
            Assert.Same(wall, hit.collider);
            Assert.Same(wall.gameObject, hit.gameObject);
            Assert.Same(wall.transform, hit.transform);
            Assert.Null(hit.rigidbody);
            Assert.InRange(hit.normal.x, -1.001f, -0.999f);
            Assert.InRange(hit.normal.y, -0.001f, 0.001f);
            Assert.InRange(hit.point.x, _x0 + 4.49f, _x0 + 4.51f); // the wall face
            Assert.InRange(hit.moveDirection.x, 0.999f, 1.001f);
        }

        [Fact]
        public void Triggers_AreNotObstacles()
        {
            Ground();
            BoxCollider trigger = Box("trigger", new Vector3(_x0 + 5f, 1f, 0f), new Vector3(1f, 2f, 20f), trigger: true);
            CharacterController cc = Controller(new Vector3(_x0, 0.2f, 0f));
            var rec = cc.gameObject.AddComponent<HitRecorder>();

            cc.Move(new Vector3(10f, 0f, 0f));

            Assert.InRange(cc.transform.position.x, _x0 + 9.99f, _x0 + 10.01f);
            // The floor under the path is reported (ground snap); the trigger is never reported.
            foreach (ControllerColliderHit hit in rec.Hits)
            {
                Assert.NotSame(trigger, hit.collider);
            }
        }

        [Fact]
        public void Controller_DoesNotPushRigidbody()
        {
            BoxCollider box = Box("crate", new Vector3(_x0 + 5f, 1f, 0f), new Vector3(1f, 2f, 2f));
            var rb = box.gameObject.AddComponent<Rigidbody>();
            rb.useGravity = false;
            Vector3 crateStart = box.transform.position;
            CharacterController cc = Controller(new Vector3(_x0, 0.2f, 0f));
            var rec = cc.gameObject.AddComponent<HitRecorder>();

            cc.Move(new Vector3(10f, 0f, 0f));

            // The controller stops at the crate; the crate itself is untouched.
            Assert.InRange(cc.transform.position.x, _x0 + 3.90f, _x0 + 3.94f);
            Assert.Equal(crateStart, box.transform.position);
            Assert.Equal(Vector3.zero, rb.velocity);
            Assert.Single(rec.Hits);
            Assert.Same(rb, rec.Hits[0].rigidbody);
        }
    }
}
