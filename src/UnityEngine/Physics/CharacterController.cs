// UnityEngine shim: CharacterController (M5 collide-and-slide).
// Move sweeps the controller capsule through PhysicsRuntime.Backend.SweepCapsule and slides along
// obstacles. The controller only collides: it never applies forces or moves Rigidbodies.
//
// Thresholds (approximations of the public manual; [verify] marks the ones not confirmed):
//  - Below (walkable ground): contact normal.y >= cos(slopeLimit).
//  - Above (ceiling): contact normal.y <= -0.5, i.e. undersides inclined up to 60 degrees. [verify]
//  - Sides: anything else. A Sides contact is a wall: the horizontal motion into it is removed and
//    the vertical part is kept, so a too-steep slope cannot be climbed but still lets gravity slide you.
//  - Contacts stop at skinWidth from the surface. At most 4 slide iterations per Move.
//  - Steps: while grounded, a Sides contact tries a step up of stepOffset (lift, move forward,
//    drop onto a walkable surface). A raised path that is still blocked fails the step. [verify]
//  - Triggers are never obstacles.
//  - minMoveDistance: a motion shorter than this is ignored; collisionFlags becomes None and
//    isGrounded keeps its value. [verify]
//  - Ground snap: after a Move with no upward motion that ends without a Below contact, the capsule is
//    pulled down onto walkable ground within stepOffset + skinWidth (as the pre-M5 ground clamp did),
//    so gentle downhill walking and hovering feet stay grounded.
//  - SimpleMove applies Physics.gravity while airborne (accumulated across calls) and resets when grounded.
using System;
using System.Collections.Generic;

namespace UnityEngine
{
    [Flags]
    public enum CollisionFlags
    {
        None = 0,
        Sides = 1,
        Above = 2,
        Below = 4,
    }

    public partial class CharacterController
    {
        private const int MaxSlideIterations = 4;
        private const float AboveNormalY = -0.5f;
        private const int AllLayers = -1;

        private Vector3 _center;
        private float _radius = 0.5f;
        private float _height = 2f;
        private float _slopeLimit = 45f;
        private float _stepOffset = 0.3f;
        private float _skinWidth = 0.08f;
        private float _minMoveDistance = 0.001f;
        private bool _detectCollisions = true;
        private bool _isGrounded;
        private CollisionFlags _collisionFlags = CollisionFlags.None;
        private Vector3 _velocity;
        private float _verticalSpeed;

        public Vector3 center { get { return _center; } set { _center = value; } }
        public float radius { get { return _radius; } set { _radius = value; } }
        public float height { get { return _height; } set { _height = value; } }
        public float slopeLimit { get { return _slopeLimit; } set { _slopeLimit = value; } }
        public float stepOffset { get { return _stepOffset; } set { _stepOffset = value; } }
        public float skinWidth { get { return _skinWidth; } set { _skinWidth = value; } }
        public float minMoveDistance { get { return _minMoveDistance; } set { _minMoveDistance = value; } }
        public bool detectCollisions { get { return _detectCollisions; } set { _detectCollisions = value; } }
        public bool isGrounded { get { return _isGrounded; } }
        public CollisionFlags collisionFlags { get { return _collisionFlags; } }
        public Vector3 velocity { get { return _velocity; } }

        internal override WorldShape GetWorldShape()
        {
            return CapsuleCollider.CapsuleShape(this, _center, _radius, _height, 1);
        }

        /// <summary>Moves the controller by motion (world units for this frame), sliding along obstacles.
        /// Sends OnControllerColliderHit to this GameObject for each obstacle contact.</summary>
        public CollisionFlags Move(Vector3 motion)
        {
            float dt = Time.deltaTime;
            if (motion.magnitude < _minMoveDistance)
            {
                _velocity = Vector3.zero;
                _collisionFlags = CollisionFlags.None;
                return CollisionFlags.None;
            }

            Vector3 start = transform.position;
            bool wasGrounded = _isGrounded;
            float skin = Math.Max(0f, _skinWidth);
            float cosLimit = (float)Math.Cos(_slopeLimit * Math.PI / 180.0);
            float capR = ShapeAt(start).R;

            var contacts = new List<ControllerColliderHit>();
            CollisionFlags flags = CollisionFlags.None;
            bool grounded = false;
            bool stepped = false;
            Vector3 pos = start;
            Vector3 remaining = motion;

            for (int iter = 0; iter < MaxSlideIterations && remaining.sqrMagnitude > 1e-12f; iter++)
            {
                float len = remaining.magnitude;
                Vector3 dir = remaining / len;
                Vector3 iterStart = pos;
                WorldShape cap = ShapeAt(iterStart);

                RaycastHit hit;
                if (!FirstObstacle(cap, dir, len + skin, out hit))
                {
                    pos = iterStart + remaining;
                    remaining = Vector3.zero;
                    break;
                }

                float travel = Math.Max(0f, hit.distance - skin);
                pos = iterStart + dir * travel;
                Vector3 n = Unit(hit.normal);
                contacts.Add(MakeHit(hit, n, capR, dir, (pos - start).magnitude));

                Vector3 plane;
                if (n.y >= cosLimit)
                {
                    flags |= CollisionFlags.Below;
                    grounded = true;
                    plane = n;
                }
                else if (n.y <= AboveNormalY)
                {
                    flags |= CollisionFlags.Above;
                    plane = n;
                }
                else
                {
                    flags |= CollisionFlags.Sides;
                    Vector3 horizontal = new Vector3(remaining.x, 0f, remaining.z);
                    Vector3 landed;
                    if ((wasGrounded || grounded) && horizontal.sqrMagnitude > 1e-12f
                        && TryStep(iterStart, horizontal, cosLimit, skin, out landed))
                    {
                        pos = landed;
                        remaining = Vector3.zero;
                        grounded = true;
                        stepped = true;
                        flags |= CollisionFlags.Below;
                        break;
                    }
                    // Walls and too-steep slopes: block the horizontal component into the surface.
                    plane = Unit(new Vector3(n.x, 0f, n.z));
                }

                float leftover = len - travel;
                remaining = ProjectOnPlane(dir * leftover, plane);
            }

            // Ground snap for any non-upward Move: the sweep only reaches motion + skin, so a floor a
            // little further below (e.g. the feet hovering within stepOffset) is still found here.
            if (!stepped && !grounded && motion.y <= 0f)
            {
                Vector3 snapped;
                RaycastHit ground;
                if (SnapToGround(pos, cosLimit, skin, out snapped, out ground))
                {
                    contacts.Add(MakeHit(ground, Unit(ground.normal), capR, Vector3.down, (snapped - start).magnitude));
                    pos = snapped;
                    grounded = true;
                    flags |= CollisionFlags.Below;
                }
            }

            transform.position = pos;
            Vector3 displacement = pos - start;
            _velocity = dt > 0f ? displacement / dt : Vector3.zero;
            _isGrounded = grounded;
            _collisionFlags = flags;

            // The controller does not push rigidbodies. Messages go out after the position is final.
            for (int i = 0; i < contacts.Count; i++)
            {
                gameObject.SendMessage("OnControllerColliderHit", contacts[i], SendMessageOptions.DontRequireReceiver);
            }
            return flags;
        }

        /// <summary>Moves with horizontal speed plus gravity, using Time.deltaTime. speed.y is ignored.
        /// Returns isGrounded.</summary>
        public bool SimpleMove(Vector3 speed)
        {
            float dt = Time.deltaTime;
            if (_isGrounded) _verticalSpeed = 0f;
            else _verticalSpeed += Physics.gravity.y * dt;
            Move(new Vector3(speed.x * dt, _verticalSpeed * dt, speed.z * dt));
            return _isGrounded;
        }

        // ---- internals ------------------------------------------------------

        private WorldShape ShapeAt(Vector3 position)
        {
            transform.position = position;
            return GetWorldShape();
        }

        /// <summary>Nearest non-trigger hit of the capsule swept along direction. Excludes this controller.</summary>
        private bool FirstObstacle(WorldShape cap, Vector3 direction, float maxDistance, out RaycastHit best)
        {
            var hits = new List<RaycastHit>();
            PhysicsRuntime.Backend.SweepCapsule(cap.A, cap.B, cap.R, direction, maxDistance, AllLayers, this, hits);
            best = new RaycastHit();
            bool found = false;
            for (int i = 0; i < hits.Count; i++)
            {
                RaycastHit h = hits[i];
                if ((object)h.collider == null || h.collider.isTrigger) continue;
                if (!found || h.distance < best.distance)
                {
                    best = h;
                    found = true;
                }
            }
            return found;
        }

        /// <summary>Lift by up to stepOffset, move horizontally at that height, drop onto walkable ground.</summary>
        private bool TryStep(Vector3 from, Vector3 horizontal, float cosLimit, float skin, out Vector3 landed)
        {
            landed = from;
            float stepUp = Math.Max(0f, _stepOffset);
            if (stepUp <= 0f) return false;

            RaycastHit hit;
            float up = stepUp;
            if (FirstObstacle(ShapeAt(from), Vector3.up, stepUp + skin, out hit))
            {
                up = Math.Min(up, hit.distance - skin);
            }
            if (up <= 0f) return false;

            Vector3 raised = from + Vector3.up * up;
            float hLen = horizontal.magnitude;
            if (FirstObstacle(ShapeAt(raised), horizontal / hLen, hLen + skin, out hit)) return false;

            Vector3 end = raised + horizontal;
            if (!FirstObstacle(ShapeAt(end), Vector3.down, up + skin, out hit)) return false;
            if (Unit(hit.normal).y < cosLimit) return false;

            landed = end + Vector3.down * Math.Max(0f, hit.distance - skin);
            return true;
        }

        /// <summary>Pulls the capsule down onto walkable ground within stepOffset (+ skin).</summary>
        private bool SnapToGround(Vector3 from, float cosLimit, float skin, out Vector3 landed, out RaycastHit ground)
        {
            landed = from;
            float maxDown = Math.Max(0f, _stepOffset) + skin;
            if (!FirstObstacle(ShapeAt(from), Vector3.down, maxDown, out ground)) return false;
            if (Unit(ground.normal).y < cosLimit) return false;
            landed = from + Vector3.down * Math.Max(0f, ground.distance - skin);
            return true;
        }

        private ControllerColliderHit MakeHit(RaycastHit hit, Vector3 normal, float radius,
                                              Vector3 moveDirection, float moveLength)
        {
            Collider c = hit.collider;
            return new ControllerColliderHit
            {
                controller = this,
                collider = c,
                rigidbody = c.attachedRigidbody,
                gameObject = c.gameObject,
                transform = c.transform,
                // The sweep reports the sphere centre at contact; the surface point is one radius back along the normal.
                point = hit.point - normal * radius,
                normal = normal,
                moveDirection = moveDirection,
                moveLength = moveLength,
            };
        }

        private static Vector3 ProjectOnPlane(Vector3 v, Vector3 unitNormal)
        {
            return v - unitNormal * Vector3.Dot(v, unitNormal);
        }

        private static Vector3 Unit(Vector3 v)
        {
            float m = v.magnitude;
            return m > 1e-8f ? v / m : Vector3.up;
        }
    }
}
