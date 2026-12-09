// UnityEngine shim: CharacterController (M5 collide-and-slide).
// Move sweeps the controller capsule through PhysicsRuntime.Backend.SweepCapsule and slides along
// obstacles. The controller only collides: it never applies forces or moves Rigidbodies.
//
// Thresholds (approximations of the public manual; [verify] marks the ones not confirmed):
//  - Below (walkable ground): contact normal.y >= cos(slopeLimit).
//  - Above (ceiling): contact normal.y <= -0.5, i.e. undersides inclined up to 60 degrees. [verify]
//  - Sides: anything else. A Sides contact is a wall: the horizontal motion into it is removed and
//    the vertical part is kept. Under downward motion a too-steep slope slides along its true
//    surface plane instead (the manual promises gravity still slides you); horizontal and rising
//    motion stay blocked, so a steep slope cannot be climbed. [verify]
//  - Contacts stop at skinWidth from the surface. At most 4 slide iterations per Move.
//  - Steps: while grounded, a Sides contact tries a step up of stepOffset (lift, move forward,
//    drop onto a walkable surface), but never for a rising motion: a jump into a step face keeps
//    its vertical motion and does not report Below. [verify]
//  - Triggers are never obstacles.
//  - Depenetration: a controller that starts inside geometry is pushed out along the shortest
//    separation of the capsule from the shape, because sweeps cannot see a shape that contains
//    their origin. [verify]
//  - minMoveDistance: a motion shorter than this is ignored; the move reports the previous Move's
//    collisionFlags, isGrounded and velocity unchanged. [verify]
//  - OnControllerColliderHit: at most one message per collider per Move (nearest contact kept);
//    every contact reports the frame's move direction and length.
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
        private const int MaxDepenetrationRounds = 4;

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

        // Scratch state reused across Move calls (queries finish before any message is sent, so
        // no callback can observe a half-filled list).
        private readonly List<RaycastHit> _scratchHits = new List<RaycastHit>();
        private readonly List<Collider> _scratchColliders = new List<Collider>();
        private const int DepenetrationSamples = 5;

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
            Vector3 start = transform.position;

            // A controller that starts inside geometry is invisible to every sweep below (sweeps
            // bail out when their origin is inside the shape), so push it out of the overlap first.
            if (TryDepenetrate(ref start))
            {
                transform.position = start;
            }

            if (motion.magnitude < _minMoveDistance)
            {
                // A skipped move is not a move that collided: flags, grounding and velocity stay
                // as the previous Move left them, so isGrounded stays (collisionFlags & Below). [verify]
                return _collisionFlags;
            }

            bool wasGrounded = _isGrounded;
            float skin = Math.Max(0f, _skinWidth);
            float cosLimit = (float)Math.Cos(_slopeLimit * Math.PI / 180.0);
            float capR = ShapeAt(start).R;

            // Every contact reports the frame's move direction and length, including the snap.
            Vector3 moveDirection = motion.sqrMagnitude > 0f ? motion / motion.magnitude : Vector3.zero;
            float moveLength = motion.magnitude;

            var contacts = new List<ControllerColliderHit>();
            var contactDistances = new List<float>();
            var contactIndex = new Dictionary<Collider, int>();
            CollisionFlags flags = CollisionFlags.None;
            bool grounded = false;
            bool stepped = false;
            bool stepFailed = false;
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
                // The sweep cannot see a shape that already contains one of its sphere samples
                // (each sample query bails out inside a shape), so shorten a travel that would
                // keep the capsule inside the hit shape. Pure math against that one shape.
                if (travel > 0f) travel = ClearTravel(hit.collider.GetWorldShape(), cap, dir, travel);
                pos = iterStart + dir * travel;
                Vector3 n = Unit(hit.normal);
                RecordContact(contacts, contactDistances, contactIndex, hit, n, capR,
                              moveDirection, moveLength, replaceIfNearer: true);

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
                    bool rising = remaining.y > 0f;
                    // A rising motion is a jump: never step, keep the vertical part, so a jump
                    // into a step face is not absorbed into a step-up and does not report Below.
                    if (!rising && !stepFailed && (wasGrounded || grounded)
                        && horizontal.sqrMagnitude > 1e-12f
                        && TryStep(iterStart, horizontal, cosLimit, skin, out landed))
                    {
                        pos = landed;
                        remaining = new Vector3(0f, remaining.y, 0f);
                        stepped = true;
                        grounded = true;
                        flags |= CollisionFlags.Below;
                        // A downward remainder lands on the step in the next iteration.
                        continue;
                    }
                    // A failed step attempt is not retried within the same Move: the blocking
                    // geometry does not change between iterations and each probe costs sweeps.
                    stepFailed = true;
                    // Walls: block the horizontal component into the surface. A too-steep slope
                    // under downward motion slides along its true surface plane instead, so
                    // gravity keeps pulling it down; horizontal and rising motion stay blocked.
                    plane = (n.y > 0f && remaining.y < 0f) ? n : Unit(new Vector3(n.x, 0f, n.z));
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
                    // The snap only counts as that collider's hit when nothing else hit it.
                    RecordContact(contacts, contactDistances, contactIndex, ground, Unit(ground.normal),
                                  capR, moveDirection, moveLength, replaceIfNearer: false);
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

        /// <summary>Nearest non-trigger hit of the capsule swept along direction. Excludes this controller.
        /// Uses a scratch list so a Move does not allocate on every sweep.</summary>
        private bool FirstObstacle(WorldShape cap, Vector3 direction, float maxDistance, out RaycastHit best)
        {
            _scratchHits.Clear();
            PhysicsRuntime.Backend.SweepCapsule(cap.A, cap.B, cap.R, direction, maxDistance, AllLayers, this, _scratchHits);
            best = new RaycastHit();
            bool found = false;
            for (int i = 0; i < _scratchHits.Count; i++)
            {
                RaycastHit h = _scratchHits[i];
                if ((object)h.collider == null || h.collider.isTrigger) continue;
                if (!found || h.distance < best.distance)
                {
                    best = h;
                    found = true;
                }
            }
            return found;
        }

        /// <summary>Records one contact, at most one per collider per Move as Unity sends them:
        /// slide iterations keep the nearest contact, the ground snap never displaces one.</summary>
        private void RecordContact(List<ControllerColliderHit> contacts, List<float> distances,
                                          Dictionary<Collider, int> index, RaycastHit hit, Vector3 normal,
                                          float radius, Vector3 moveDirection, float moveLength,
                                          bool replaceIfNearer)
        {
            Collider c = hit.collider;
            int at;
            if (index.TryGetValue(c, out at))
            {
                if (!replaceIfNearer || hit.distance >= distances[at]) return;
                distances[at] = hit.distance;
                contacts[at] = MakeHit(hit, normal, radius, moveDirection, moveLength);
                return;
            }
            index[c] = contacts.Count;
            distances.Add(hit.distance);
            contacts.Add(MakeHit(hit, normal, radius, moveDirection, moveLength));
        }

        /// <summary>Pushes the capsule out of colliders it starts overlapping. Sweeps cannot see a
        /// shape that contains their origin, so a controller spawned inside geometry would
        /// otherwise neither ground nor stop; it walks through the collider until it exits.
        /// Pushes along the shortest separation of the capsule from the shape, repeating while a
        /// push leaves another part of the capsule inside a shape. [verify]</summary>
        private bool TryDepenetrate(ref Vector3 position)
        {
            bool moved = false;
            for (int round = 0; round < MaxDepenetrationRounds; round++)
            {
                WorldShape cap = ShapeAt(position);
                Vector3 center = (cap.A + cap.B) * 0.5f;
                float boundR = (cap.A - cap.B).magnitude * 0.5f + cap.R;

                _scratchColliders.Clear();
                PhysicsRuntime.Backend.Overlap(center, boundR, AllLayers, this, _scratchColliders);
                if (_scratchColliders.Count == 0) return moved;

                bool pushed = false;
                for (int i = 0; i < _scratchColliders.Count; i++)
                {
                    Collider c = _scratchColliders[i];
                    if ((object)c == null || c.isTrigger) continue;
                    Vector3 push = SeparationPush(c.GetWorldShape(), cap.A, cap.B, cap.R);
                    if (push.sqrMagnitude <= 0f) continue;
                    cap.A += push;
                    cap.B += push;
                    position += push;
                    pushed = true;
                    moved = true;
                }
                if (!pushed) return moved;
            }
            return moved;
        }

        /// <summary>Shortens a planned travel along direction until the capsule at the target no
        /// longer overlaps the shape it just hit (bisection between the clear start and the
        /// overlapping target). Returns the travel unchanged when the target is already clear.
        /// Math only: no registry scan.</summary>
        private static float ClearTravel(WorldShape shape, WorldShape cap, Vector3 direction, float travel)
        {
            if (SeparationPush(shape, cap.A + direction * travel, cap.B + direction * travel, cap.R).sqrMagnitude <= 0f)
            {
                return travel;
            }
            float lo = 0f, hi = travel; // lo is clear, hi is not
            for (int i = 0; i < 8; i++)
            {
                float mid = (lo + hi) * 0.5f;
                if (SeparationPush(shape, cap.A + direction * mid, cap.B + direction * mid, cap.R).sqrMagnitude > 0f) hi = mid;
                else lo = mid;
            }
            return lo;
        }

        /// <summary>Longest push along one direction that separates the capsule (segment A..B,
        /// radius) from the shape: for each sample on the segment the gap to the shape is
        /// distance - radius, and the largest shortfall is pushed back out.</summary>
        private static Vector3 SeparationPush(WorldShape s, Vector3 A, Vector3 B, float capR)
        {
            Vector3 best = Vector3.zero;
            float bestNeeded = 0f;
            for (int i = 0; i < DepenetrationSamples; i++)
            {
                Vector3 p = Vector3.Lerp(A, B, i / (float)(DepenetrationSamples - 1));
                float gap;
                Vector3 dir;
                if (s.Kind == WorldShape.Box)
                {
                    Vector3 q = new Vector3(Clamp(p.x, s.A.x, s.B.x), Clamp(p.y, s.A.y, s.B.y), Clamp(p.z, s.A.z, s.B.z));
                    if (q == p)
                    {
                        // Inside the box: exit through the nearest face.
                        float d;
                        if (!NearestFaceOut(s.A, s.B, p, out dir, out d)) continue;
                        gap = -d;
                    }
                    else
                    {
                        Vector3 off = p - q;
                        float m = off.magnitude;
                        if (m < 1e-8f) continue;
                        dir = off / m;
                        gap = m;
                    }
                }
                else if (s.Kind == WorldShape.Sphere)
                {
                    Vector3 off = p - s.A;
                    float m = off.magnitude;
                    if (m < 1e-8f) continue;
                    dir = off / m;
                    gap = m - s.R;
                }
                else
                {
                    Vector3 q = ClosestOnSegment(p, s.A, s.B);
                    Vector3 off = p - q;
                    float m = off.magnitude;
                    if (m < 1e-8f) continue; // segments coincide: no cheap direction
                    dir = off / m;
                    gap = m - s.R;
                }
                float needed = capR - gap;
                if (needed > bestNeeded)
                {
                    bestNeeded = needed;
                    best = dir * needed;
                }
            }
            return best;
        }

        /// <summary>Unit direction out of the box through the face nearest to p, and the distance to it.</summary>
        private static bool NearestFaceOut(Vector3 min, Vector3 max, Vector3 p, out Vector3 dir, out float distance)
        {
            dir = Vector3.zero;
            distance = 0f;
            float best = float.PositiveInfinity;
            int axis = -1;
            float sign = 0f;
            for (int i = 0; i < 3; i++)
            {
                float toMin = p[i] - min[i];
                float toMax = max[i] - p[i];
                if (toMin < best) { best = toMin; axis = i; sign = -1f; }
                if (toMax < best) { best = toMax; axis = i; sign = 1f; }
            }
            if (axis < 0) return false;
            distance = best;
            dir = axis == 0 ? new Vector3(sign, 0f, 0f) : axis == 1 ? new Vector3(0f, sign, 0f) : new Vector3(0f, 0f, sign);
            return true;
        }

        private static Vector3 ClosestOnSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float len2 = Vector3.Dot(ab, ab);
            if (len2 < 1e-8f) return a;
            float t = Clamp(Vector3.Dot(p - a, ab) / len2, 0f, 1f);
            return a + ab * t;
        }

        private static float Clamp(float v, float lo, float hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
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
