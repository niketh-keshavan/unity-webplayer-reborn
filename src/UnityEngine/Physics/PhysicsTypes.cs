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

    /// <summary>Contact point of a Collision. Read-only to user code, as in Unity; the shim fills it in.
    /// Exposed as properties, not fields: games bind the getters (get_point, get_normal, get_otherCollider, ...).</summary>
    public struct ContactPoint
    {
        private Vector3 _point;
        private Vector3 _normal;
        private Collider _thisCollider;
        private Collider _otherCollider;
        private float _separation;

        public Vector3 point { get { return _point; } internal set { _point = value; } }
        public Vector3 normal { get { return _normal; } internal set { _normal = value; } }
        public Collider thisCollider { get { return _thisCollider; } internal set { _thisCollider = value; } }
        public Collider otherCollider { get { return _otherCollider; } internal set { _otherCollider = value; } }
        public float separation { get { return _separation; } internal set { _separation = value; } }
    }

    public partial class Collision
    {
        private Collider _collider;
        private Rigidbody _rigidbody;
        private ContactPoint[] _contacts = new ContactPoint[0];
        private Vector3 _relativeVelocity;

        public Collider collider { get { return _collider; } internal set { _collider = value; } }
        public Rigidbody rigidbody { get { return _rigidbody; } internal set { _rigidbody = value; } }

        /// <summary>The GameObject of the other collider.</summary>
        public GameObject gameObject { get { return (object)_collider == null ? null : _collider.gameObject; } }

        /// <summary>The Transform of the other collider.</summary>
        public Transform transform { get { return (object)_collider == null ? null : _collider.transform; } }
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
