// UnityEngine shim: physics runtime hooks (M2 headless).
// The query/simulation backend is pluggable so M5 (BepuPhysics) can replace it.
using System;
using System.Collections.Generic;

namespace UnityEngine
{
    /// <summary>World-space collision shape used by the query layer.
    /// Kind 0 = box (A = min, B = max), 1 = sphere (A = center, R = radius),
    /// 2 = capsule (A = segment start, B = segment end, R = radius).</summary>
    internal struct WorldShape
    {
        public const int Box = 0;
        public const int Sphere = 1;
        public const int Capsule = 2;

        public int Kind;
        public Vector3 A;
        public Vector3 B;
        public float R;
    }

    /// <summary>Hook implemented by the physics backend. M2 uses KinematicPhysicsBackend;
    /// M5 may install a different implementation via PhysicsRuntime.Backend.</summary>
    internal interface IPhysicsBackend
    {
        /// <summary>Appends every hit of a ray (radius 0) or sphere sweep (radius &gt; 0).
        /// Hits are unsorted; callers sort. source may be null (no ignore rules applied).</summary>
        void Sweep(Vector3 origin, Vector3 direction, float maxDistance, float radius,
                   int layerMask, Collider source, List<RaycastHit> hits);

        /// <summary>Appends colliders whose shape lies within radius of center.</summary>
        void Overlap(Vector3 center, float radius, int layerMask, Collider source, List<Collider> results);

        /// <summary>Advances the simulation by dt seconds.</summary>
        void Step(float dt);
    }

    /// <summary>Internal registries shared by physics components and the query layer.</summary>
    internal static class PhysicsRegistry
    {
        internal static readonly List<Collider> Colliders = new List<Collider>();
        internal static readonly List<Rigidbody> Rigidbodies = new List<Rigidbody>();
        private static readonly List<Collider[]> IgnorePairs = new List<Collider[]>();
        private static readonly bool[,] LayerIgnore = new bool[32, 32];

        internal static void Register(Collider c) { Colliders.Add(c); }
        internal static void Register(Rigidbody r) { Rigidbodies.Add(r); }

        internal static void SetIgnore(Collider a, Collider b, bool ignore)
        {
            if (a == null || b == null) return;
            for (int i = IgnorePairs.Count - 1; i >= 0; i--)
            {
                Collider[] p = IgnorePairs[i];
                if ((p[0] == a && p[1] == b) || (p[0] == b && p[1] == a))
                {
                    if (!ignore) IgnorePairs.RemoveAt(i);
                    return;
                }
            }
            if (ignore) IgnorePairs.Add(new Collider[] { a, b });
        }

        internal static bool IsIgnored(Collider a, Collider b)
        {
            if (a == null || b == null) return false;
            foreach (Collider[] p in IgnorePairs)
            {
                if ((p[0] == a && p[1] == b) || (p[0] == b && p[1] == a)) return true;
            }
            return false;
        }

        internal static void SetLayerIgnore(int a, int b, bool ignore)
        {
            if (a < 0 || a > 31 || b < 0 || b > 31) return;
            LayerIgnore[a, b] = ignore;
            LayerIgnore[b, a] = ignore;
        }

        internal static bool GetLayerIgnore(int a, int b)
        {
            if (a < 0 || a > 31 || b < 0 || b > 31) return false;
            return LayerIgnore[a, b];
        }
    }

    /// <summary>Per-frame entry point and backend slot for physics.</summary>
    internal static class PhysicsRuntime
    {
        private static IPhysicsBackend _backend = new KinematicPhysicsBackend();

        internal static IPhysicsBackend Backend
        {
            get { return _backend; }
            set { _backend = value ?? new KinematicPhysicsBackend(); }
        }

        /// <summary>Called once per frame by the runtime (fixed-step in M5).</summary>
        internal static void Tick(float dt)
        {
            _backend.Step(dt);
        }
    }
}
