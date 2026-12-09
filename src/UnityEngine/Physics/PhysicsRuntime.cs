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

        /// <summary>Appends every hit of a capsule (segment p0..p1, radius) swept along direction.
        /// Same conventions as Sweep: unsorted, source excluded and its ignore rules applied.
        /// The default approximates the capsule with sphere sweeps along the segment and keeps the
        /// nearest hit per collider; backends with a real capsule sweep override it.</summary>
        void SweepCapsule(Vector3 p0, Vector3 p1, float radius, Vector3 direction, float maxDistance,
                          int layerMask, Collider source, List<RaycastHit> hits)
        {
            const int Samples = 5;
            List<RaycastHit> tmp = new List<RaycastHit>();
            Dictionary<Collider, int> index = new Dictionary<Collider, int>();
            for (int i = 0; i < Samples; i++)
            {
                Vector3 o = Vector3.Lerp(p0, p1, i / (float)(Samples - 1));
                tmp.Clear();
                Sweep(o, direction, maxDistance, radius, layerMask, source, tmp);
                foreach (RaycastHit h in tmp)
                {
                    int at;
                    if (index.TryGetValue(h.collider, out at))
                    {
                        if (h.distance < hits[at].distance) hits[at] = h;
                    }
                    else
                    {
                        index[h.collider] = hits.Count;
                        hits.Add(h);
                    }
                }
            }
        }
    }

    /// <summary>One contact point between two colliders after the last Step. Normal points from
    /// B towards A. Trigger overlaps are reported too (Point/Normal may be approximate).</summary>
    internal struct PhysicsContact
    {
        public Collider A;
        public Collider B;
        public Vector3 Point;
        public Vector3 Normal;
        public float Separation;
    }

    /// <summary>Optional backend capability: contact pairs produced by the last Step.
    /// Implementations report enabled, active colliders only, skip pairs filtered by
    /// Physics.IgnoreCollision / IgnoreLayerCollision, and may list a pair once per contact point.
    /// Deciding which pairs get OnCollision*/OnTrigger* messages is the dispatcher's job.</summary>
    internal interface IContactReporter
    {
        void GetContacts(List<PhysicsContact> contacts);
    }

    /// <summary>Internal registries shared by physics components and the query layer.</summary>
    internal static class PhysicsRegistry
    {
        internal static readonly List<Collider> Colliders = new List<Collider>();
        internal static readonly List<Rigidbody> Rigidbodies = new List<Rigidbody>();
        private static readonly List<Collider[]> IgnorePairs = new List<Collider[]>();
        private static readonly bool[,] LayerIgnore = new bool[32, 32];

        /// <summary>Bumped whenever something changes that a physics mirror must resync: registry
        /// membership, active/enabled/shape state. Backends with a mirrored world (Bepu) use it to skip
        /// their rescan when nothing changed. Transform moves are not tracked here; backends teleport
        /// those poses on every sync (see KinematicPhysicsBackend / BepuPhysicsBackend.Refresh).</summary>
        internal static int Version { get; private set; }

        /// <summary>Marks the registry state dirty for physics mirrors. Called by the setters that
        /// change collider/rigidbody shape and active state.</summary>
        internal static void Touch() { Version++; }

        internal static void Register(Collider c) { Colliders.Add(c); Touch(); }
        internal static void Register(Rigidbody r) { Rigidbodies.Add(r); Touch(); }

        /// <summary>Drops destroyed colliders and rigidbodies. Destroyed objects never come back, so this is safe
        /// to call between queries or steps (used by the Bepu backend to keep its mirror small).</summary>
        internal static void PruneDestroyed()
        {
            int before = Colliders.Count + Rigidbodies.Count;
            Colliders.RemoveAll(c => (object)c == null || c.IsDestroyed);
            Rigidbodies.RemoveAll(r => (object)r == null || r.IsDestroyed);
            if (Colliders.Count + Rigidbodies.Count != before) Touch();
        }

        /// <summary>Drops destroyed colliders and rigidbodies. Registry entries are never removed on
        /// destroy (queries skip them), so a scene clear is where the lists get pruned.</summary>
        internal static void PruneDestroyed()
        {
            Colliders.RemoveAll(c => (object)c != null && c.m_IsDestroyed);
            Rigidbodies.RemoveAll(r => (object)r != null && r.m_IsDestroyed);
        }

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
            set
            {
                _backend = value ?? new KinematicPhysicsBackend();
                // (Re)installing a backend starts a new touching set: the dispatcher must not see
                // pairs tracked for the previous backend (or a previous run) as its own state.
                PhysicsMessages.Reset();
            }
        }

        /// <summary>Clears per-run physics state: the dispatcher's touching-pair set and destroyed
        /// registry entries. Called when the player loop resets the shim for a new scene or run,
        /// so stale pairs never leak from one run into the next.</summary>
        internal static void ResetState()
        {
            PhysicsMessages.Reset();
            PhysicsRegistry.PruneDestroyed();
            KinematicPhysicsBackend kinematic = _backend as KinematicPhysicsBackend;
            if (kinematic != null) kinematic.ClearContactCache();
        }

        /// <summary>Called once per frame by the runtime (fixed-step in M5).</summary>
        internal static void Tick(float dt)
        {
            IPhysicsBackend backend = _backend;
            backend.Step(dt);
            PhysicsMessages.Dispatch(backend);
        }
    }
}
