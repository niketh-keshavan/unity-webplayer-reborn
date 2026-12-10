using System;

namespace UnityEngine
{
    public enum RigidbodyInterpolation2D { None, Interpolate, Extrapolate }
    public enum RigidbodySleepMode2D { NeverSleep, StartAwake, StartAsleep }
    public enum CollisionDetectionMode2D { Discrete = 0, Continuous = 1, None = Discrete }

    /// <summary>Stored 2D rigid body state. Not registered with the 3D physics backend.</summary>
    public sealed partial class Rigidbody2D : Component
    {
        public float mass { get; set; } = 1f;
        public float drag { get; set; }
        public float angularDrag { get; set; } = 0.05f;
        public float gravityScale { get; set; } = 1f;
        public bool fixedAngle { get; set; }
        public bool isKinematic { get; set; }
        public RigidbodyInterpolation2D interpolation { get; set; }
        public RigidbodySleepMode2D sleepMode { get; set; } = RigidbodySleepMode2D.StartAwake;
        public CollisionDetectionMode2D collisionDetectionMode { get; set; }
        public Vector2 centerOfMass { get; set; }
        public Vector2 velocity { get; set; }
        public float angularVelocity { get; set; }
        public float rotation
        {
            get => transform.eulerAngles.z;
            set { Vector3 angles = transform.eulerAngles; angles.z = value; transform.eulerAngles = angles; }
        }
        // Binding only until 2D simulation is implemented.
        public void AddForce(Vector2 force) { }
        public void AddTorque(float torque) { }
    }

    public sealed class PhysicsMaterial2D : Object
    {
        public float friction { get; set; }
        public float bounciness { get; set; }
    }

    public class Collider2D : Behaviour
    {
        public bool isTrigger { get; set; }
        public PhysicsMaterial2D sharedMaterial { get; set; }
        public bool OverlapPoint(Vector2 point) => false; // Binding only; no 2D queries yet.
    }

    public sealed class BoxCollider2D : Collider2D
    {
        public Vector2 center { get; set; }
        public Vector2 size { get; set; } = Vector2.one;
    }

    public sealed class CircleCollider2D : Collider2D
    {
        public Vector2 center { get; set; }
        public float radius { get; set; } = 0.5f;
    }

    public sealed partial class PolygonCollider2D : Collider2D
    {
        internal Vector2[][] Paths { get; set; } = Array.Empty<Vector2[]>();
        public Vector2[] points
        {
            get => Paths.Length == 0 ? Array.Empty<Vector2>() : (Vector2[])Paths[0].Clone();
            set => Paths = value == null ? Array.Empty<Vector2[]>() : new[] { (Vector2[])value.Clone() };
        }
    }

    public sealed partial class Collision2D
    {
        public Collider2D collider { get; internal set; }
        public GameObject gameObject => collider == null ? null : collider.gameObject;
        public Transform transform => collider == null ? null : collider.transform;
        public ContactPoint2D[] contacts { get; internal set; } = Array.Empty<ContactPoint2D>();
    }

    public struct ContactPoint2D
    {
        public Vector2 point { get; internal set; }
    }

    /// <summary>Binding-only subset used by the 4.5 bundles. No simulation, contact callbacks, or queries.</summary>
    public static partial class Physics2D
    {
        public static Vector2 gravity { get; set; } = new Vector2(0f, -9.81f);
        public static void IgnoreLayerCollision(int layer1, int layer2, bool ignore) { }
        public static Collider2D OverlapPoint(Vector2 point, int layerMask) => null;
        public static Collider2D[] OverlapPointAll(Vector2 point, int layerMask) => Array.Empty<Collider2D>();
        public static int OverlapPointNonAlloc(Vector2 point, Collider2D[] results, int layerMask) => 0;
    }

    public partial class Component
    {
        public Collider2D collider2D => GetComponent<Collider2D>();
        public Rigidbody2D rigidbody2D => GetComponent<Rigidbody2D>();
    }

    public partial class GameObject
    {
        public Collider2D collider2D => GetComponent<Collider2D>();
        public Rigidbody2D rigidbody2D => GetComponent<Rigidbody2D>();
    }
}
