// UnityEngine shim: Rigidbody state (M2 headless).
// Properties round-trip. Forces/torques are queued and integrated by the physics backend
// (PhysicsRuntime.Step). No contact resolution until M5.
using System;

namespace UnityEngine
{
    public partial class Rigidbody
    {
        private float _mass = 1f;
        private float _drag;
        private float _angularDrag = 0.05f;
        private bool _useGravity = true;
        private bool _isKinematic;
        private bool _sleeping;
        private Vector3 _velocity;
        private Vector3 _angularVelocity;
        private Vector3 _centerOfMass;
        private RigidbodyConstraints _constraints = RigidbodyConstraints.None;

        // Pending work consumed by Integrate().
        private Vector3 _pendingForce;
        private Vector3 _pendingAcceleration;
        private Vector3 _pendingTorque;

        public Rigidbody()
        {
            PhysicsRegistry.Register(this);
        }

        public float mass
        {
            get { return _mass; }
            set
            {
                float m = value > 0f ? value : 0.00001f;
                if (m == _mass) return;
                _mass = m;
                PhysicsRegistry.Touch(); // mirrors update inertia
            }
        }

        public float drag
        {
            get { return _drag; }
            set { _drag = value < 0f ? 0f : value; }
        }

        public float angularDrag
        {
            get { return _angularDrag; }
            set { _angularDrag = value < 0f ? 0f : value; }
        }

        public bool useGravity
        {
            get { return _useGravity; }
            set { _useGravity = value; }
        }

        public bool isKinematic
        {
            get { return _isKinematic; }
            set
            {
                if (_isKinematic != value)
                {
                    _isKinematic = value;
                    if (value) _velocity = Vector3.zero;
                    PhysicsRegistry.Touch(); // mirrors rebuild: body <-> static/kinematic kind changes
                }
            }
        }

        public bool freezeRotation
        {
            get { return (_constraints & RigidbodyConstraints.FreezeRotation) == RigidbodyConstraints.FreezeRotation; }
            set
            {
                RigidbodyConstraints updated = value
                    ? _constraints | RigidbodyConstraints.FreezeRotation
                    : _constraints & ~RigidbodyConstraints.FreezeRotation;
                if (_constraints == updated) return;
                _constraints = updated;
                PhysicsRegistry.Touch();
            }
        }

        public RigidbodyConstraints constraints
        {
            get { return _constraints; }
            set
            {
                if (_constraints == value) return;
                _constraints = value;
                PhysicsRegistry.Touch(); // mirrors update frozen axes
            }
        }

        public Vector3 velocity
        {
            get { return _velocity; }
            set { _velocity = value; _sleeping = false; }
        }

        public Vector3 angularVelocity
        {
            get { return _angularVelocity; }
            set { _angularVelocity = value; _sleeping = false; }
        }

        public Vector3 centerOfMass
        {
            get { return _centerOfMass; }
            set { _centerOfMass = value; }
        }

        public Vector3 position
        {
            get { return transform.position; }
            set { transform.position = value; }
        }

        public Quaternion rotation
        {
            get { return transform.rotation; }
            set { transform.rotation = value; }
        }

        public void AddForce(Vector3 force, ForceMode mode)
        {
            _sleeping = false;
            switch (mode)
            {
                case ForceMode.Force:
                    _pendingForce += force;
                    break;
                case ForceMode.Acceleration:
                    _pendingAcceleration += force;
                    break;
                case ForceMode.Impulse:
                    _velocity += force / _mass;
                    break;
                case ForceMode.VelocityChange:
                    _velocity += force;
                    break;
            }
        }

        public void AddForce(Vector3 force)
        {
            AddForce(force, ForceMode.Force);
        }

        public void AddForce(float x, float y, float z, ForceMode mode)
        {
            AddForce(new Vector3(x, y, z), mode);
        }

        public void AddForce(float x, float y, float z)
        {
            AddForce(new Vector3(x, y, z), ForceMode.Force);
        }

        public void AddForceAtPosition(Vector3 force, Vector3 position, ForceMode mode)
        {
            AddForce(force, mode);
            Vector3 r = position - WorldCenterOfMass();
            AddTorque(Vector3.Cross(r, force), mode);
        }

        public void AddForceAtPosition(Vector3 force, Vector3 position)
        {
            AddForceAtPosition(force, position, ForceMode.Force);
        }

        public void AddTorque(Vector3 torque, ForceMode mode)
        {
            _sleeping = false;
            switch (mode)
            {
                case ForceMode.Force:
                    _pendingTorque += torque;
                    break;
                case ForceMode.Acceleration:
                    _pendingTorque += torque * _mass;
                    break;
                case ForceMode.Impulse:
                    _angularVelocity += torque / _mass;
                    break;
                case ForceMode.VelocityChange:
                    _angularVelocity += torque;
                    break;
            }
        }

        public void AddTorque(Vector3 torque)
        {
            AddTorque(torque, ForceMode.Force);
        }

        /// <summary>Radial impulse falling off linearly to zero at explosionRadius (approximate Unity behavior).</summary>
        public void AddExplosionForce(float explosionForce, Vector3 explosionPosition, float explosionRadius,
                                      float upwardsModifier, ForceMode mode)
        {
            Vector3 dir = position - explosionPosition;
            float dist = dir.magnitude;
            if (explosionRadius <= 0f || dist > explosionRadius) return;
            Vector3 n = dist > 1e-6f ? dir / dist : Vector3.up;
            float falloff = 1f - dist / explosionRadius;
            Vector3 f = n * (explosionForce * falloff) + Vector3.up * (upwardsModifier * explosionForce * falloff);
            AddForce(f, mode);
        }

        public void AddExplosionForce(float explosionForce, Vector3 explosionPosition, float explosionRadius, float upwardsModifier)
        {
            AddExplosionForce(explosionForce, explosionPosition, explosionRadius, upwardsModifier, ForceMode.Force);
        }

        public Vector3 GetPointVelocity(Vector3 worldPoint)
        {
            return _velocity + Vector3.Cross(_angularVelocity, worldPoint - WorldCenterOfMass());
        }

        public void MovePosition(Vector3 position)
        {
            transform.position = position;
        }

        public void MoveRotation(Quaternion rot)
        {
            transform.rotation = rot;
        }

        public void Sleep()
        {
            _sleeping = true;
            _velocity = Vector3.zero;
            _angularVelocity = Vector3.zero;
        }

        public void WakeUp()
        {
            _sleeping = false;
        }

        public bool IsSleeping()
        {
            return _sleeping;
        }

        /// <summary>Headless integration used by the kinematic backend. M5 replaces this with the solver.</summary>
        internal void Integrate(float dt)
        {
            if (_isKinematic || _sleeping) { ClearPending(); return; }

            Vector3 g = _useGravity ? Physics.gravity : Vector3.zero;
            Vector3 accel = g + _pendingAcceleration + _pendingForce / _mass;
            Vector3 v = _velocity + accel * dt;
            v = v / (1f + _drag * dt);
            v = ApplyPositionConstraints(v);
            _velocity = v;

            Vector3 w = _angularVelocity + (_pendingTorque / _mass) * dt;
            w = w / (1f + _angularDrag * dt);
            if (freezeRotation) w = Vector3.zero;
            _angularVelocity = w;

            if (_velocity.sqrMagnitude > 0f)
            {
                transform.position = position + _velocity * dt;
            }
            ClearPending();
        }

        /// <summary>Bepu backend, dynamic bodies: applies gravity, queued forces/accelerations, drag and
        /// constraints to the rigidbody's velocity before the solver runs, then clears the queue. Same
        /// arithmetic as Integrate, minus the position update (the solver moves the body).
        /// Drag uses Unity's v *= 1/(1+drag*dt) form, applied after the gravity/force impulse.</summary>
        internal void PrepareSimulatedVelocity(float dt, Vector3 gravity)
        {
            if (_isKinematic || _sleeping) { ClearPending(); return; }

            Vector3 g = _useGravity ? gravity : Vector3.zero;
            Vector3 accel = g + _pendingAcceleration + _pendingForce / _mass;
            Vector3 v = _velocity + accel * dt;
            v = v / (1f + _drag * dt);
            _velocity = ApplyPositionConstraints(v);

            Vector3 w = _angularVelocity + (_pendingTorque / _mass) * dt;
            w = w / (1f + _angularDrag * dt);
            _angularVelocity = ApplyRotationConstraints(w);
            ClearPending();
        }

        /// <summary>Bepu backend: writes the solver's result back without waking or otherwise touching the body.</summary>
        internal void SetSimulatedVelocity(Vector3 linear, Vector3 angular)
        {
            _velocity = ApplyPositionConstraints(linear);
            _angularVelocity = ApplyRotationConstraints(angular);
        }

        private Vector3 ApplyRotationConstraints(Vector3 w)
        {
            if ((_constraints & RigidbodyConstraints.FreezeRotationX) != 0) w.x = 0f;
            if ((_constraints & RigidbodyConstraints.FreezeRotationY) != 0) w.y = 0f;
            if ((_constraints & RigidbodyConstraints.FreezeRotationZ) != 0) w.z = 0f;
            return w;
        }

        private void ClearPending()
        {
            _pendingForce = Vector3.zero;
            _pendingAcceleration = Vector3.zero;
            _pendingTorque = Vector3.zero;
        }

        private Vector3 ApplyPositionConstraints(Vector3 v)
        {
            if ((_constraints & RigidbodyConstraints.FreezePositionX) != 0) v.x = 0f;
            if ((_constraints & RigidbodyConstraints.FreezePositionY) != 0) v.y = 0f;
            if ((_constraints & RigidbodyConstraints.FreezePositionZ) != 0) v.z = 0f;
            return v;
        }

        private Vector3 WorldCenterOfMass()
        {
            return transform.position + _centerOfMass;
        }
    }

    [Flags]
    public enum RigidbodyConstraints
    {
        None = 0,
        FreezePositionX = 2,
        FreezePositionY = 4,
        FreezePositionZ = 8,
        FreezeRotationX = 16,
        FreezeRotationY = 32,
        FreezeRotationZ = 64,
        FreezePosition = 14,
        FreezeRotation = 112,
        FreezeAll = 126
    }
}
