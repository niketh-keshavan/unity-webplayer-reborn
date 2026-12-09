// UnityEngine shim: colliders. World shapes are axis-aligned (rotation is ignored
// for the query layer; documented approximation until M5).
using System;

namespace UnityEngine
{
    public partial class Collider
    {
        private bool _enabled = true;
        private bool _isTrigger;
        private PhysicMaterial _material;
        private PhysicMaterial _sharedMaterial;

        public Collider()
        {
            PhysicsRegistry.Register(this);
        }

        public bool enabled
        {
            get { return _enabled; }
            set { if (_enabled != value) { _enabled = value; PhysicsRegistry.Touch(); } }
        }

        public bool isTrigger
        {
            get { return _isTrigger; }
            set { if (_isTrigger != value) { _isTrigger = value; PhysicsRegistry.Touch(); } }
        }

        public PhysicMaterial material
        {
            get { return _material ?? (_material = new PhysicMaterial()); }
            set { _material = value; }
        }

        public PhysicMaterial sharedMaterial
        {
            get { return _sharedMaterial; }
            set { _sharedMaterial = value; }
        }

        /// <summary>The Rigidbody on this collider's GameObject, or the nearest one on an ancestor.
        /// [verify] whether Unity skips a disabled/inactive Rigidbody on the way up; this shim has no
        /// Rigidbody enabled state, so it returns the nearest one regardless.</summary>
        public Rigidbody attachedRigidbody
        {
            get
            {
                for (Transform t = transform; (object)t != null; t = t.parent)
                {
                    Rigidbody rb = t.GetComponent<Rigidbody>();
                    if (rb != null) return rb;
                }
                return null;
            }
        }

        /// <summary>World-space axis-aligned bounds of the shape.</summary>
        public Bounds bounds
        {
            get
            {
                WorldShape s = GetWorldShape();
                Vector3 min, max;
                if (s.Kind == WorldShape.Box)
                {
                    min = s.A; max = s.B;
                }
                else if (s.Kind == WorldShape.Sphere)
                {
                    Vector3 r = new Vector3(s.R, s.R, s.R);
                    min = s.A - r; max = s.A + r;
                }
                else
                {
                    Vector3 r = new Vector3(s.R, s.R, s.R);
                    min = new Vector3(Math.Min(s.A.x, s.B.x), Math.Min(s.A.y, s.B.y), Math.Min(s.A.z, s.B.z)) - r;
                    max = new Vector3(Math.Max(s.A.x, s.B.x), Math.Max(s.A.y, s.B.y), Math.Max(s.A.z, s.B.z)) + r;
                }
                Vector3 center = (min + max) * 0.5f;
                Vector3 size = max - min;
                return new Bounds(center, size);
            }
        }

        public Vector3 ClosestPointOnBounds(Vector3 position)
        {
            Bounds b = bounds;
            Vector3 min = b.min, max = b.max;
            Vector3 p = position;
            Vector3 q = new Vector3(Clamp(p.x, min.x, max.x), Clamp(p.y, min.y, max.y), Clamp(p.z, min.z, max.z));
            if (q != p) return q;
            // Inside: push to the nearest face.
            float dx = Math.Min(p.x - min.x, max.x - p.x);
            float dy = Math.Min(p.y - min.y, max.y - p.y);
            float dz = Math.Min(p.z - min.z, max.z - p.z);
            if (dx <= dy && dx <= dz) q.x = (p.x - min.x <= max.x - p.x) ? min.x : max.x;
            else if (dy <= dz) q.y = (p.y - min.y <= max.y - p.y) ? min.y : max.y;
            else q.z = (p.z - min.z <= max.z - p.z) ? min.z : max.z;
            return q;
        }

        /// <summary>Ray test against this collider only.</summary>
        public bool Raycast(Ray ray, ref RaycastHit hitInfo, float maxDistance)
        {
            RaycastHit[] hits = Physics.RaycastAll(ray, maxDistance);
            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i].collider == this)
                {
                    hitInfo = hits[i];
                    return true;
                }
            }
            return false;
        }

        /// <summary>World-space shape used by the query layer. Overridden by each collider type.</summary>
        internal virtual WorldShape GetWorldShape()
        {
            WorldShape s = new WorldShape();
            Vector3 c = WorldPoint(Vector3.zero);
            Vector3 h = new Vector3(0.5f, 0.5f, 0.5f);
            s.Kind = WorldShape.Box;
            s.A = c - h;
            s.B = c + h;
            return s;
        }

        /// <summary>Maps a local-space point to world space.</summary>
        internal Vector3 WorldPoint(Vector3 local)
        {
            return transform.TransformPoint(local);
        }

        internal Vector3 WorldScale()
        {
            return transform.lossyScale;
        }

        internal static float Clamp(float v, float lo, float hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }
    }

    public partial class BoxCollider
    {
        private Vector3 _center;
        private Vector3 _size = new Vector3(1f, 1f, 1f);

        public Vector3 center
        {
            get { return _center; }
            set { if (_center != value) { _center = value; PhysicsRegistry.Touch(); } }
        }

        public Vector3 size
        {
            get { return _size; }
            set { if (_size != value) { _size = value; PhysicsRegistry.Touch(); } }
        }

        internal override WorldShape GetWorldShape()
        {
            Vector3 s = WorldScale();
            Vector3 half = Vector3.Scale(_size, s) * 0.5f;
            Vector3 c = WorldPoint(_center);
            WorldShape w = new WorldShape();
            w.Kind = WorldShape.Box;
            w.A = c - half;
            w.B = c + half;
            return w;
        }
    }

    public partial class SphereCollider
    {
        private Vector3 _center;
        private float _radius = 0.5f;

        public Vector3 center
        {
            get { return _center; }
            set { if (_center != value) { _center = value; PhysicsRegistry.Touch(); } }
        }

        public float radius
        {
            get { return _radius; }
            set { if (_radius != value) { _radius = value; PhysicsRegistry.Touch(); } }
        }

        internal override WorldShape GetWorldShape()
        {
            Vector3 s = WorldScale();
            WorldShape w = new WorldShape();
            w.Kind = WorldShape.Sphere;
            w.A = WorldPoint(_center);
            w.R = _radius * Math.Max(Math.Abs(s.x), Math.Max(Math.Abs(s.y), Math.Abs(s.z)));
            return w;
        }
    }

    public partial class CapsuleCollider
    {
        private Vector3 _center;
        private float _radius = 0.5f;
        private float _height = 2f;
        private int _direction = 1; // 0 = X, 1 = Y, 2 = Z

        public Vector3 center
        {
            get { return _center; }
            set { _center = value; }
        }

        public float radius
        {
            get { return _radius; }
            set { if (_radius != value) { _radius = value; PhysicsRegistry.Touch(); } }
        }

        public float height
        {
            get { return _height; }
            set { if (_height != value) { _height = value; PhysicsRegistry.Touch(); } }
        }

        public int direction
        {
            get { return _direction; }
            set { if (_direction != value) { _direction = value; PhysicsRegistry.Touch(); } }
        }

        internal override WorldShape GetWorldShape()
        {
            return CapsuleShape(this, _center, _radius, _height, _direction);
        }

        internal static WorldShape CapsuleShape(Collider owner, Vector3 center, float radius, float height, int direction)
        {
            Vector3 s = owner.WorldScale();
            int d = direction < 0 || direction > 2 ? 1 : direction;
            float sAxis = Math.Abs(s[d]);
            float sPerp = 0f;
            for (int i = 0; i < 3; i++) if (i != d) sPerp = Math.Max(sPerp, Math.Abs(s[i]));
            float R = radius * sPerp;
            float half = Math.Max(0f, height * sAxis * 0.5f - R);
            Vector3 axis = d == 0 ? new Vector3(1f, 0f, 0f) : (d == 1 ? new Vector3(0f, 1f, 0f) : new Vector3(0f, 0f, 1f));
            Vector3 c = owner.WorldPoint(center);
            WorldShape w = new WorldShape();
            w.Kind = WorldShape.Capsule;
            w.A = c - axis * half;
            w.B = c + axis * half;
            w.R = R;
            return w;
        }
    }

    /// <summary>Mesh collider. The M2 query layer has no mesh data, so it uses a unit box
    /// (scaled by the transform) as a placeholder until mesh-accurate collision lands in M5.</summary>
    public partial class MeshCollider
    {
        private Mesh _sharedMesh;
        private bool _convex;

        public Mesh sharedMesh
        {
            get { return _sharedMesh; }
            set { if (_sharedMesh != value) { _sharedMesh = value; PhysicsRegistry.Touch(); } }
        }

        public bool convex
        {
            get { return _convex; }
            set { if (_convex != value) { _convex = value; PhysicsRegistry.Touch(); } }
        }
    }
}
