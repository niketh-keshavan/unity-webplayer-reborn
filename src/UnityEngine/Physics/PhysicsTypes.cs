// UnityEngine shim: physics data types (documented Unity API surface).
namespace UnityEngine
{
    public enum ForceMode
    {
        Force = 0,
        Acceleration = 5,
        Impulse = 1,
        VelocityChange = 2
    }

    public struct ContactPoint
    {
        public Vector3 point;
        public Vector3 normal;
        public Collider thisCollider;
        public Collider otherCollider;
        public float separation;
    }

    public partial class Collision
    {
        private Collider _collider;
        private Rigidbody _rigidbody;
        private ContactPoint[] _contacts = new ContactPoint[0];
        private Vector3 _relativeVelocity;

        public Collider collider { get { return _collider; } internal set { _collider = value; } }
        public Rigidbody rigidbody { get { return _rigidbody; } internal set { _rigidbody = value; } }
        public ContactPoint[] contacts { get { return _contacts; } internal set { _contacts = value ?? new ContactPoint[0]; } }
        public Vector3 relativeVelocity { get { return _relativeVelocity; } internal set { _relativeVelocity = value; } }
    }

    public partial class PhysicMaterial
    {
        private float _dynamicFriction = 0.6f;
        private float _staticFriction = 0.6f;
        private float _bounciness;

        public PhysicMaterial() { }

        public float dynamicFriction { get { return _dynamicFriction; } set { _dynamicFriction = value; } }
        public float staticFriction { get { return _staticFriction; } set { _staticFriction = value; } }
        public float bounciness { get { return _bounciness; } set { _bounciness = value; } }
    }

    public partial class Joint
    {
        private Vector3 _anchor;
        private Rigidbody _connectedBody;

        public Vector3 anchor { get { return _anchor; } set { _anchor = value; } }
        public Rigidbody connectedBody { get { return _connectedBody; } set { _connectedBody = value; } }
    }

    public partial class SpringJoint
    {
        private float _spring;
        private float _damper;
        private float _minDistance;
        private float _maxDistance;
        private float _tolerance = 0.025f;

        public float spring { get { return _spring; } set { _spring = value; } }
        public float damper { get { return _damper; } set { _damper = value; } }
        public float minDistance { get { return _minDistance; } set { _minDistance = value; } }
        public float maxDistance { get { return _maxDistance; } set { _maxDistance = value; } }
        public float tolerance { get { return _tolerance; } set { _tolerance = value; } }
    }
}
