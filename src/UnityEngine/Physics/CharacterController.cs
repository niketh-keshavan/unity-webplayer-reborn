// UnityEngine shim: CharacterController (approximate, M2).
// Move applies the motion, then snaps the capsule's feet onto the nearest collider below
// (simple ground clamp). Wall sliding and slope response are not simulated until M5.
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

        /// <summary>Moves the controller by motion (world units for this frame).</summary>
        public CollisionFlags Move(Vector3 motion)
        {
            Vector3 start = transform.position;
            Vector3 target = start + motion;
            CollisionFlags flags = CollisionFlags.None;
            bool grounded = false;

            Vector3 s = WorldScale();
            float halfH = _height * Math.Abs(s.y) * 0.5f;
            // Feet sit at center.y - halfHeight for the capsule's world center.
            float centerOffsetY = _center.y * s.y;
            float feetRelative = centerOffsetY - halfH;

            if (motion.y <= 0f)
            {
                float probeTop = target.y + feetRelative + _stepOffset;
                float maxDist = _stepOffset * 2f + _skinWidth;
                RaycastHit hit;
                if (FindGround(new Vector3(target.x, probeTop, target.z), maxDist, out hit))
                {
                    float feetY = target.y + feetRelative;
                    float drop = feetY - hit.point.y;
                    if (drop >= -_skinWidth && drop <= maxDist)
                    {
                        target.y -= drop;
                        flags |= CollisionFlags.Below;
                        grounded = hit.normal.y >= Math.Cos(_slopeLimit * Math.PI / 180.0) - 1e-4f;
                    }
                }
            }

            transform.position = target;

            float dt = Time.deltaTime;
            _velocity = dt > 0f ? (target - start) / dt : Vector3.zero;
            _isGrounded = grounded;
            _collisionFlags = flags;
            return flags;
        }

        /// <summary>Moves with horizontal speed plus gravity, using Time.deltaTime. Returns isGrounded.</summary>
        public bool SimpleMove(Vector3 speed)
        {
            float dt = Time.deltaTime;
            Vector3 motion = speed * dt + Physics.gravity * dt * dt;
            Move(motion);
            return _isGrounded;
        }

        private bool FindGround(Vector3 origin, float maxDist, out RaycastHit hit)
        {
            List<RaycastHit> hits = new List<RaycastHit>();
            PhysicsRuntime.Backend.Sweep(origin, Vector3.down, maxDist, 0f, -1, this, hits);
            hit = new RaycastHit();
            if (hits.Count == 0) return false;
            RaycastHit best = hits[0];
            for (int i = 1; i < hits.Count; i++)
            {
                if (hits[i].distance < best.distance) best = hits[i];
            }
            hit = best;
            return true;
        }
    }
}
