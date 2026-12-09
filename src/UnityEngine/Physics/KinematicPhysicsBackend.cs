// UnityEngine shim: built-in kinematic query backend (M2).
// Analytic ray/sweep/overlap tests against world-space shapes. No contact solving.
using System;
using System.Collections.Generic;

namespace UnityEngine
{
    internal sealed class KinematicPhysicsBackend : IPhysicsBackend, IContactReporter
    {
        private const float Eps = 1e-8f;

        public void Sweep(Vector3 origin, Vector3 direction, float maxDistance, float radius,
                          int layerMask, Collider source, List<RaycastHit> hits)
        {
            float len = direction.magnitude;
            if (len < Eps || maxDistance < 0f) return;
            Vector3 d = direction / len;
            float r = radius < 0f ? 0f : radius;

            foreach (Collider c in PhysicsRegistry.Colliders)
            {
                if (c == source || !Accept(c, layerMask, source)) continue;
                float t;
                Vector3 n;
                if (r == 0f && c is BoxCollider box)
                {
                    if (!RayHitsBox(box, origin, d, maxDistance, out t, out n)) continue;
                }
                else if (r == 0f && c is MeshCollider meshCol)
                {
                    if (!RayHitsMesh(meshCol, origin, d, maxDistance, out t, out n)) continue;
                }
                else
                {
                    WorldShape s = c.GetWorldShape();
                    if (!RayHitsShape(s, origin, d, maxDistance, r, out t, out n)) continue;
                }

                RaycastHit h = new RaycastHit();
                h.point = origin + d * t;
                h.normal = n;
                h.distance = t;
                h.collider = c;
                h.transform = c.transform;
                hits.Add(h);
            }
        }

        public void Overlap(Vector3 center, float radius, int layerMask, Collider source, List<Collider> results)
        {
            foreach (Collider c in PhysicsRegistry.Colliders)
            {
                if (c == source || !Accept(c, layerMask, source)) continue;
                if (DistanceToShape(c.GetWorldShape(), center) <= radius) results.Add(c);
            }
        }

        public void Step(float dt)
        {
            if (dt <= 0f) return;
            foreach (Rigidbody rb in PhysicsRegistry.Rigidbodies)
            {
                rb.Integrate(dt);
            }
        }

        // ---- filtering -------------------------------------------------------

        private static bool Accept(Collider c, int layerMask, Collider source)
        {
            if ((object)c == null || c.IsDestroyed) return false;
            if (!c.enabled) return false;
            if (c.gameObject != null && !c.gameObject.activeInHierarchy) return false;
            if (!Physics.queriesHitTriggers && c.isTrigger) return false;
            // Unity: a MeshCollider without a mesh has no shape. Never fall back to the base box.
            if (c is MeshCollider mc && mc.sharedMesh == null) return false;
            int layer = c.gameObject != null ? c.gameObject.layer : 0;
            if ((layerMask & (1 << layer)) == 0) return false;
            if (source != null)
            {
                int srcLayer = source.gameObject != null ? source.gameObject.layer : 0;
                if (PhysicsRegistry.GetLayerIgnore(srcLayer, layer)) return false;
                if (PhysicsRegistry.IsIgnored(source, c)) return false;
            }
            return true;
        }

        // ---- ray / sweep tests -------------------------------------------------

        private static bool RayHitsShape(WorldShape s, Vector3 o, Vector3 d, float maxT, float r,
                                         out float t, out Vector3 n)
        {
            switch (s.Kind)
            {
                case WorldShape.Box:
                {
                    Vector3 min = s.A - new Vector3(r, r, r);
                    Vector3 max = s.B + new Vector3(r, r, r);
                    return RayAabb(o, d, min, max, maxT, out t, out n);
                }
                case WorldShape.Sphere:
                    return RaySphere(o, d, s.A, s.R + r, maxT, out t, out n);
                default:
                    return RayCapsule(o, d, s.A, s.B, s.R + r, maxT, out t, out n);
            }
        }

        private static bool RayHitsBox(BoxCollider box, Vector3 o, Vector3 d, float maxT,
                                       out float t, out Vector3 n)
        {
            t = 0f;
            n = Vector3.zero;
            Transform tr = box.transform;
            Vector3 lo = tr.InverseTransformPoint(o);
            Vector3 ld = tr.InverseTransformPoint(o + d) - lo;
            if (ld.sqrMagnitude < Eps * Eps) return false;

            Vector3 half = box.size * 0.5f;
            Vector3 min = box.center - new Vector3(Math.Abs(half.x), Math.Abs(half.y), Math.Abs(half.z));
            Vector3 max = box.center + new Vector3(Math.Abs(half.x), Math.Abs(half.y), Math.Abs(half.z));

            float tLocal;
            Vector3 nLocal;
            if (!RayAabb(lo, ld, min, max, float.PositiveInfinity, out tLocal, out nLocal)) return false;

            Vector3 worldHit = tr.TransformPoint(lo + ld * tLocal);
            float dist = (worldHit - o).magnitude;
            if (dist > maxT) return false;

            Vector3 scale = tr.lossyScale;
            Vector3 invScaledN = new Vector3(
                Math.Abs(scale.x) > Eps ? nLocal.x / scale.x : nLocal.x,
                Math.Abs(scale.y) > Eps ? nLocal.y / scale.y : nLocal.y,
                Math.Abs(scale.z) > Eps ? nLocal.z / scale.z : nLocal.z);
            t = dist;
            n = Normalized(tr.rotation * invScaledN);
            return true;
        }

        private static bool RayHitsMesh(MeshCollider meshCol, Vector3 o, Vector3 d, float maxT,
                                        out float t, out Vector3 n)
        {
            t = 0f;
            n = Vector3.zero;
            Mesh mesh = meshCol.sharedMesh;
            if (mesh == null) return false;
            Vector3[] verts = mesh.vertices;
            if (verts == null || verts.Length < 3) return false;

            Transform tr = meshCol.transform;
            Vector3 lo = tr.InverseTransformPoint(o);
            Vector3 ld = tr.InverseTransformPoint(o + d) - lo;
            if (ld.sqrMagnitude < Eps * Eps) return false;

            // Broadphase against local mesh AABB
            Bounds b = mesh.bounds;
            if (!RayIntersectsAabb(lo, ld, b.min, b.max)) return false;

            // A mirrored transform (odd number of negative scale axes) flips triangle winding in
            // world space, so the front face is the one with det < -Eps in local space.
            Vector3 scale = tr.lossyScale;
            bool mirrored = scale.x * scale.y * scale.z < 0f;

            float bestT = float.PositiveInfinity;
            Vector3 bestNormal = Vector3.zero;
            bool hit = false;

            // Every submesh contributes triangles, not just submesh 0.
            for (int sm = 0; sm < mesh.subMeshCount; sm++)
            {
                int[] tris = mesh.GetTriangles(sm);
                if (tris == null) continue;

                for (int i = 0; i + 2 < tris.Length; i += 3)
                {
                    int i0 = tris[i], i1 = tris[i + 1], i2 = tris[i + 2];
                    if ((uint)i0 >= (uint)verts.Length || (uint)i1 >= (uint)verts.Length || (uint)i2 >= (uint)verts.Length)
                        continue;

                    Vector3 v0 = verts[i0];
                    Vector3 v1 = verts[i1];
                    Vector3 v2 = verts[i2];

                    Vector3 e1 = v1 - v0;
                    Vector3 e2 = v2 - v0;
                    Vector3 pvec = Vector3.Cross(ld, e2);
                    float det = Vector3.Dot(e1, pvec);
                    // Backface culling (front = det > Eps, or det < -Eps when mirrored) + parallel check.
                    if (mirrored ? det > -Eps : det < Eps) continue;

                    float invDet = 1f / det;
                    Vector3 tvec = lo - v0;
                    float u = Vector3.Dot(tvec, pvec) * invDet;
                    if (u < 0f || u > 1f) continue;

                    Vector3 qvec = Vector3.Cross(tvec, e1);
                    float v = Vector3.Dot(ld, qvec) * invDet;
                    if (v < 0f || u + v > 1f) continue;

                    float tTri = Vector3.Dot(e2, qvec) * invDet;
                    if (tTri < 0f || tTri >= bestT) continue;

                    bestT = tTri;
                    bestNormal = Vector3.Cross(e1, e2);
                    hit = true;
                }
            }

            if (!hit) return false;

            Vector3 worldHit = tr.TransformPoint(lo + ld * bestT);
            float dist = (worldHit - o).magnitude;
            if (dist > maxT) return false;

            Vector3 invScaledN = new Vector3(
                Math.Abs(scale.x) > Eps ? bestNormal.x / scale.x : bestNormal.x,
                Math.Abs(scale.y) > Eps ? bestNormal.y / scale.y : bestNormal.y,
                Math.Abs(scale.z) > Eps ? bestNormal.z / scale.z : bestNormal.z);
            n = Normalized(tr.rotation * invScaledN);
            // Report the normal on the side facing the ray origin, as Unity does for hits.
            if (Vector3.Dot(n, d) > 0f) n = -n;
            t = dist;
            return true;
        }

        private static bool RayIntersectsAabb(Vector3 o, Vector3 d, Vector3 min, Vector3 max)
        {
            float tNear = float.NegativeInfinity;
            float tFar = float.PositiveInfinity;
            for (int i = 0; i < 3; i++)
            {
                float di = d[i], oi = o[i], lo = min[i], hi = max[i];
                if (Math.Abs(di) < Eps)
                {
                    if (oi < lo || oi > hi) return false;
                    continue;
                }
                float tA = (lo - oi) / di;
                float tB = (hi - oi) / di;
                float tEnter = di > 0f ? tA : tB;
                float tExit = di > 0f ? tB : tA;
                if (tEnter > tNear) tNear = tEnter;
                if (tExit < tFar) tFar = tExit;
                if (tNear > tFar) return false;
            }
            return tFar >= 0f;
        }

        private static bool RayAabb(Vector3 o, Vector3 d, Vector3 min, Vector3 max, float maxT,
                                    out float t, out Vector3 n)
        {
            t = 0f;
            n = Vector3.zero;
            float tNear = float.NegativeInfinity;
            float tFar = float.PositiveInfinity;
            Vector3 normal = Vector3.zero;
            for (int i = 0; i < 3; i++)
            {
                float di = d[i], oi = o[i], lo = min[i], hi = max[i];
                if (Math.Abs(di) < Eps)
                {
                    if (oi < lo || oi > hi) return false;
                    continue;
                }
                float tA = (lo - oi) / di;
                float tB = (hi - oi) / di;
                Vector3 nEnter;
                float tEnter, tExit;
                if (di > 0f)
                {
                    tEnter = tA; tExit = tB;
                    nEnter = AxisVector(i, -1f);
                }
                else
                {
                    tEnter = tB; tExit = tA;
                    nEnter = AxisVector(i, 1f);
                }
                if (tEnter > tNear) { tNear = tEnter; normal = nEnter; }
                if (tExit < tFar) tFar = tExit;
                if (tNear > tFar) return false;
            }
            if (tNear < 0f || tNear > maxT) return false; // origin inside or behind
            t = tNear;
            n = normal;
            return true;
        }

        private static bool RaySphere(Vector3 o, Vector3 d, Vector3 c, float R, float maxT,
                                      out float t, out Vector3 n)
        {
            t = 0f;
            n = Vector3.zero;
            Vector3 oc = o - c;
            float b = Vector3.Dot(oc, d);
            float cc = Vector3.Dot(oc, oc) - R * R;
            float disc = b * b - cc;
            if (disc < 0f) return false;
            float t0 = -b - (float)Math.Sqrt(disc);
            if (t0 < 0f || t0 > maxT) return false;
            t = t0;
            n = Normalized(o + d * t0 - c);
            return true;
        }

        private static bool RayCapsule(Vector3 o, Vector3 d, Vector3 p0, Vector3 p1, float R, float maxT,
                                       out float t, out Vector3 n)
        {
            t = float.PositiveInfinity;
            n = Vector3.zero;
            bool found = false;
            float ts;
            Vector3 ns;

            if (RaySphere(o, d, p0, R, maxT, out ts, out ns) && ts < t) { t = ts; n = ns; found = true; }
            if (RaySphere(o, d, p1, R, maxT, out ts, out ns) && ts < t) { t = ts; n = ns; found = true; }

            Vector3 u = p1 - p0;
            float L = u.magnitude;
            if (L > Eps)
            {
                Vector3 ba = u / L;
                Vector3 oc = o - p0;
                Vector3 dd = d - ba * Vector3.Dot(d, ba);
                Vector3 oo = oc - ba * Vector3.Dot(oc, ba);
                float A = Vector3.Dot(dd, dd);
                float B = 2f * Vector3.Dot(oo, dd);
                float C = Vector3.Dot(oo, oo) - R * R;
                if (A > Eps)
                {
                    float disc = B * B - 4f * A * C;
                    if (disc >= 0f)
                    {
                        float sq = (float)Math.Sqrt(disc);
                        for (int k = 0; k < 2; k++)
                        {
                            float tt = (-B + (k == 0 ? -sq : sq)) / (2f * A);
                            if (tt < 0f || tt > maxT || tt >= t) continue;
                            float y = Vector3.Dot(oc + d * tt, ba);
                            if (y < 0f || y > L) continue;
                            Vector3 p = o + d * tt;
                            t = tt;
                            n = Normalized(p - (p0 + ba * y));
                            found = true;
                        }
                    }
                }
            }
            if (!found) t = 0f;
            return found;
        }

        // ---- distance / overlap ---------------------------------------------

        internal static float DistanceToShape(WorldShape s, Vector3 p)
        {
            switch (s.Kind)
            {
                case WorldShape.Box:
                {
                    Vector3 q = new Vector3(Clamp(p.x, s.A.x, s.B.x), Clamp(p.y, s.A.y, s.B.y), Clamp(p.z, s.A.z, s.B.z));
                    return (p - q).magnitude;
                }
                case WorldShape.Sphere:
                    return Math.Max(0f, (p - s.A).magnitude - s.R);
                default:
                {
                    Vector3 q = ClosestOnSegment(p, s.A, s.B);
                    return Math.Max(0f, (p - q).magnitude - s.R);
                }
            }
        }

        internal static Vector3 ClosestOnSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float len2 = Vector3.Dot(ab, ab);
            if (len2 < Eps) return a;
            float t = Clamp(Vector3.Dot(p - a, ab) / len2, 0f, 1f);
            return a + ab * t;
        }

        // ---- contact report (IContactReporter) -------------------------------
        // Fallback contact pass so triggers and collision messages work without a solver.
        // It is an overlap test, not a solver: no impulses, no positional correction.
        // Approximations, all deliberate:
        //  - Box and MeshCollider shapes are axis-aligned world boxes (MeshCollider: world AABB of
        //    sharedMesh.bounds, never triangles).
        //  - Sphere and capsule shapes are a core segment plus radius; box-vs-segment distance is a
        //    ternary search on a convex function.
        //  - Point is the midpoint of the two core points; separation is dist - (ra + rb), which is
        //    negative while overlapping. For overlapping boxes it is minus the smallest penetration axis.

        /// <summary>One live collider as the contact pass sees it: a box or a segment with radius, plus its body.</summary>
        private struct ContactShape
        {
            public Collider Col;
            public Rigidbody Body;
            public int Layer;
            public bool IsBox;
            public Vector3 P;       // box min, or segment start
            public Vector3 Q;       // box max, or segment end (== P for a sphere)
            public float R;         // radius; 0 for boxes
            public Vector3 AabbMin;
            public Vector3 AabbMax;
        }

        private readonly List<ContactShape> _contactShapes = new List<ContactShape>();

        // ---- per-collider shape cache ----------------------------------------
        // Describing a collider (attached-body walk, box/mesh shape transform) is the per-tick cost of
        // the contact pass, and most colliders never move. Each collider's ContactShape is cached and
        // invalidated when any input the shape depends on changes: the collider's world transform
        // (position, rotation, lossyScale cover the whole ancestor chain), its layer, its own shape
        // fields, its mesh, and the Rigidbody count (a body added to an ancestor). A tracked body
        // destroyed after caching is caught by an IsDestroyed check, since destroy leaves the stamp
        // intact. Reparenting to a parent with an identical world pose is the one case the stamp
        // misses; the shape is unaffected and the body is caught by the count/destroy checks.

        /// <summary>Everything the contact shape of one collider is derived from.</summary>
        private struct ShapeStamp : IEquatable<ShapeStamp>
        {
            public int Kind;        // 0 base, 1 box, 2 sphere, 3 capsule, 4 mesh, 5 character controller
            public Vector3 Pos;
            public Quaternion Rot;
            public Vector3 Scale;
            public int Layer;
            public int Version;     // PhysicsRegistry.Rigidbodies.Count
            public Vector3 V1;      // box/sphere/capsule/controller center; mesh bounds min
            public Vector3 V2;      // box size; mesh bounds max
            public float Radius;
            public float Height;
            public int Direction;
            public Mesh Mesh;

            public bool Equals(ShapeStamp o)
            {
                return Kind == o.Kind && Layer == o.Layer && Version == o.Version
                    && Direction == o.Direction && ReferenceEquals(Mesh, o.Mesh)
                    && Pos == o.Pos && Rot == o.Rot && Scale == o.Scale
                    && V1 == o.V1 && V2 == o.V2
                    && Radius == o.Radius && Height == o.Height;
            }
        }

        private struct CachedShape
        {
            public ShapeStamp Stamp;
            public ContactShape Shape;
        }

        private readonly Dictionary<Collider, CachedShape> _shapeCache = new Dictionary<Collider, CachedShape>();

        /// <summary>Drops cached per-collider contact shapes (scene reset).</summary>
        internal void ClearContactCache() { _shapeCache.Clear(); }

        private ContactShape GetCachedShape(Collider c)
        {
            ShapeStamp stamp = StampOf(c);
            CachedShape cached;
            if (_shapeCache.TryGetValue(c, out cached) && cached.Stamp.Equals(stamp))
            {
                ContactShape s = cached.Shape;
                if ((object)s.Body == null || !s.Body.IsDestroyed) return s;
            }

            ContactShape shape = Describe(c);
            _shapeCache[c] = new CachedShape { Stamp = stamp, Shape = shape };
            return shape;
        }

        private static ShapeStamp StampOf(Collider c)
        {
            Transform t = c.transform;
            var s = new ShapeStamp();
            s.Pos = t.position;
            s.Rot = t.rotation;
            s.Scale = t.lossyScale;
            s.Layer = c.gameObject != null ? c.gameObject.layer : 0;
            s.Version = PhysicsRegistry.Rigidbodies.Count;

            BoxCollider box = c as BoxCollider;
            if ((object)box != null)
            {
                s.Kind = 1;
                s.V1 = box.center;
                s.V2 = box.size;
                return s;
            }

            SphereCollider sphere = c as SphereCollider;
            if ((object)sphere != null)
            {
                s.Kind = 2;
                s.V1 = sphere.center;
                s.Radius = sphere.radius;
                return s;
            }

            CapsuleCollider capsule = c as CapsuleCollider;
            if ((object)capsule != null)
            {
                s.Kind = 3;
                s.V1 = capsule.center;
                s.Radius = capsule.radius;
                s.Height = capsule.height;
                s.Direction = capsule.direction;
                return s;
            }

            MeshCollider mesh = c as MeshCollider;
            if ((object)mesh != null)
            {
                s.Kind = 4;
                s.Mesh = mesh.sharedMesh;
                if (s.Mesh != null)
                {
                    Bounds b = s.Mesh.bounds;
                    s.V1 = b.min;
                    s.V2 = b.max;
                }
                return s;
            }

            CharacterController controller = c as CharacterController;
            if ((object)controller != null)
            {
                s.Kind = 5;
                s.V1 = controller.center;
                s.Radius = controller.radius;
                s.Height = controller.height;
                return s;
            }

            s.Kind = 0; // base collider: unit box at the transform
            return s;
        }

        public void GetContacts(List<PhysicsContact> contacts)
        {
            if (contacts == null) return;

            // Without a Rigidbody in the scene no pair can be admitted (both the trigger and the
            // collision rules need one), so the whole pass can be skipped. Destroyed bodies keep the
            // count above zero, which is only a missed skip, never a wrong result.
            if (PhysicsRegistry.Rigidbodies.Count == 0) return;

            List<ContactShape> shapes = _contactShapes;
            shapes.Clear();
            foreach (Collider c in PhysicsRegistry.Colliders)
            {
                if (!PhysicsMessages.IsLive(c)) continue;
                shapes.Add(GetCachedShape(c));
            }

            // Only colliders attached to a Rigidbody can produce a message (both the trigger and
            // collision rules need one). Every pair is visited once: a body-less collider is only
            // tested against bodied ones, and two bodied colliders are tested from the lower index.
            // The inner loop walks the list through a span of readonly refs: copying the ~100-byte
            // struct per candidate dominated the loop on collider-heavy scenes.
            ReadOnlySpan<ContactShape> span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(shapes);
            for (int i = 0; i < span.Length; i++)
            {
                ContactShape a = span[i];
                if (a.Body == null) continue;

                for (int j = 0; j < span.Length; j++)
                {
                    if (j == i) continue;
                    ref readonly ContactShape b = ref span[j];
                    if (b.Body != null && j < i) continue;
                    if (b.Body != null && ReferenceEquals(b.Body, a.Body)) continue; // compound collider on one body
                    if (ReferenceEquals(a.Col.gameObject, b.Col.gameObject)) continue;

                    // Bounds pre-check before anything else.
                    if (a.AabbMax.x < b.AabbMin.x || b.AabbMax.x < a.AabbMin.x) continue;
                    if (a.AabbMax.y < b.AabbMin.y || b.AabbMax.y < a.AabbMin.y) continue;
                    if (a.AabbMax.z < b.AabbMin.z || b.AabbMax.z < a.AabbMin.z) continue;

                    if (PhysicsRegistry.GetLayerIgnore(a.Layer, b.Layer)) continue;
                    if (PhysicsRegistry.IsIgnored(a.Col, b.Col)) continue;

                    Vector3 pa, pb;
                    CorePoints(a, b, out pa, out pb);
                    float dist = (pa - pb).magnitude;
                    float reach = a.R + b.R;
                    if (dist > reach) continue;

                    Vector3 n;
                    float sep;
                    if (dist > Eps)
                    {
                        n = (pa - pb) / dist;
                        sep = dist - reach;
                    }
                    else if (a.IsBox && b.IsBox)
                    {
                        BoxPenetration(a, b, out n, out sep);
                    }
                    else
                    {
                        // Cores touch or interpenetrate: fall back to the direction between core centres.
                        n = Normalized((a.P + a.Q) * 0.5f - (b.P + b.Q) * 0.5f);
                        sep = -reach;
                    }

                    PhysicsContact pc = new PhysicsContact();
                    pc.A = a.Col;
                    pc.B = b.Col;
                    pc.Point = (pa + pb) * 0.5f;
                    pc.Normal = n;          // from B towards A
                    pc.Separation = sep;
                    contacts.Add(pc);
                }
            }
        }

        private static ContactShape Describe(Collider c)
        {
            ContactShape s = new ContactShape();
            s.Col = c;
            s.Body = PhysicsMessages.AttachedBody(c);
            s.Layer = c.gameObject != null ? c.gameObject.layer : 0;

            if (c is MeshCollider mc)
            {
                // [approximation] MeshCollider contacts use the world AABB of the mesh's local bounds.
                Bounds b = mc.sharedMesh.bounds;
                Vector3 lo = b.min, hi = b.max;
                Transform tr = c.transform;
                Vector3 wmin = Vector3.zero, wmax = Vector3.zero;
                for (int k = 0; k < 8; k++)
                {
                    float x = (k & 1) == 0 ? lo.x : hi.x;
                    float y = (k & 2) == 0 ? lo.y : hi.y;
                    float z = (k & 4) == 0 ? lo.z : hi.z;
                    Vector3 w = tr.TransformPoint(new Vector3(x, y, z));
                    if (k == 0) { wmin = w; wmax = w; }
                    else { wmin = VMin(wmin, w); wmax = VMax(wmax, w); }
                }
                s.IsBox = true;
                s.P = wmin;
                s.Q = wmax;
                s.R = 0f;
            }
            else
            {
                WorldShape w = c.GetWorldShape();
                if (w.Kind == WorldShape.Box)
                {
                    s.IsBox = true;
                    s.P = VMin(w.A, w.B);
                    s.Q = VMax(w.A, w.B);
                    s.R = 0f;
                }
                else
                {
                    s.IsBox = false;
                    s.P = w.A;
                    s.Q = w.Kind == WorldShape.Sphere ? w.A : w.B;
                    s.R = w.R < 0f ? 0f : w.R;
                }
            }

            if (s.IsBox)
            {
                s.AabbMin = s.P;
                s.AabbMax = s.Q;
            }
            else
            {
                Vector3 r = new Vector3(s.R, s.R, s.R);
                s.AabbMin = VMin(s.P, s.Q) - r;
                s.AabbMax = VMax(s.P, s.Q) + r;
            }
            return s;
        }

        /// <summary>Closest pair of core points (pa on a, pb on b).</summary>
        private static void CorePoints(ContactShape a, ContactShape b, out Vector3 pa, out Vector3 pb)
        {
            if (a.IsBox && b.IsBox)
            {
                float ax, bx, ay, by, az, bz;
                AxisClosest(a.P.x, a.Q.x, b.P.x, b.Q.x, out ax, out bx);
                AxisClosest(a.P.y, a.Q.y, b.P.y, b.Q.y, out ay, out by);
                AxisClosest(a.P.z, a.Q.z, b.P.z, b.Q.z, out az, out bz);
                pa = new Vector3(ax, ay, az);
                pb = new Vector3(bx, by, bz);
            }
            else if (a.IsBox)
            {
                BoxSegment(a, b.P, b.Q, out pa, out pb);
            }
            else if (b.IsBox)
            {
                BoxSegment(b, a.P, a.Q, out pb, out pa);
            }
            else
            {
                SegmentSegment(a.P, a.Q, b.P, b.Q, out pa, out pb);
            }
        }

        // Exact per-axis closest points between two intervals (AABB distance separates per axis).
        private static void AxisClosest(float aMin, float aMax, float bMin, float bMax, out float pa, out float pb)
        {
            if (aMax < bMin) { pa = aMax; pb = bMin; }
            else if (aMin > bMax) { pa = aMin; pb = bMax; }
            else { pa = pb = (Math.Max(aMin, bMin) + Math.Min(aMax, bMax)) * 0.5f; }
        }

        private static void BoxSegment(ContactShape box, Vector3 s0, Vector3 s1, out Vector3 pBox, out Vector3 pSeg)
        {
            // point-to-box distance is convex, so along a segment it is convex in t: ternary search.
            // 24 iterations leave ~6e-5 of the segment length as error, which is far below the
            // shape approximation itself; the search runs per candidate pair every tick.
            float lo = 0f, hi = 1f;
            for (int it = 0; it < 24; it++)
            {
                float m1 = lo + (hi - lo) / 3f;
                float m2 = hi - (hi - lo) / 3f;
                if (PointBoxDistance(box, Vector3.Lerp(s0, s1, m1)) < PointBoxDistance(box, Vector3.Lerp(s0, s1, m2))) hi = m2;
                else lo = m1;
            }
            pSeg = Vector3.Lerp(s0, s1, (lo + hi) * 0.5f);
            pBox = ClampToBox(box, pSeg);
        }

        private static float PointBoxDistance(ContactShape box, Vector3 p)
        {
            return (p - ClampToBox(box, p)).magnitude;
        }

        private static Vector3 ClampToBox(ContactShape box, Vector3 p)
        {
            return new Vector3(Clamp(p.x, box.P.x, box.Q.x), Clamp(p.y, box.P.y, box.Q.y), Clamp(p.z, box.P.z, box.Q.z));
        }

        // Ericson, Real-Time Collision Detection, closest points between two segments.
        private static void SegmentSegment(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2, out Vector3 c1, out Vector3 c2)
        {
            Vector3 d1 = q1 - p1;
            Vector3 d2 = q2 - p2;
            Vector3 r = p1 - p2;
            float a = Vector3.Dot(d1, d1);
            float e = Vector3.Dot(d2, d2);
            float f = Vector3.Dot(d2, r);
            float s, t;
            if (a <= Eps && e <= Eps)
            {
                s = 0f; t = 0f;
            }
            else if (a <= Eps)
            {
                s = 0f;
                t = Clamp(f / e, 0f, 1f);
            }
            else
            {
                float c = Vector3.Dot(d1, r);
                if (e <= Eps)
                {
                    t = 0f;
                    s = Clamp(-c / a, 0f, 1f);
                }
                else
                {
                    float b = Vector3.Dot(d1, d2);
                    float denom = a * e - b * b;
                    s = denom > Eps ? Clamp((b * f - c * e) / denom, 0f, 1f) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f)
                    {
                        t = 0f;
                        s = Clamp(-c / a, 0f, 1f);
                    }
                    else if (t > 1f)
                    {
                        t = 1f;
                        s = Clamp((b - c) / a, 0f, 1f);
                    }
                }
            }
            c1 = p1 + d1 * s;
            c2 = p2 + d2 * t;
        }

        // Overlapping boxes with coincident core points: normal along the smallest penetration axis.
        private static void BoxPenetration(ContactShape a, ContactShape b, out Vector3 n, out float sep)
        {
            Vector3 ca = (a.P + a.Q) * 0.5f;
            Vector3 cb = (b.P + b.Q) * 0.5f;
            float bestDepth = float.PositiveInfinity;
            int bestAxis = 0;
            float bestSign = 1f;
            for (int k = 0; k < 3; k++)
            {
                float depth = Math.Min(Comp(a.Q, k) - Comp(b.P, k), Comp(b.Q, k) - Comp(a.P, k));
                if (depth < bestDepth)
                {
                    bestDepth = depth;
                    bestAxis = k;
                    bestSign = Comp(ca, k) >= Comp(cb, k) ? 1f : -1f;
                }
            }
            n = AxisVector(bestAxis, bestSign);
            sep = -Math.Max(0f, bestDepth);
        }

        private static float Comp(Vector3 v, int k)
        {
            return k == 0 ? v.x : (k == 1 ? v.y : v.z);
        }

        private static Vector3 VMin(Vector3 a, Vector3 b)
        {
            return new Vector3(Math.Min(a.x, b.x), Math.Min(a.y, b.y), Math.Min(a.z, b.z));
        }

        private static Vector3 VMax(Vector3 a, Vector3 b)
        {
            return new Vector3(Math.Max(a.x, b.x), Math.Max(a.y, b.y), Math.Max(a.z, b.z));
        }

        // ---- helpers ---------------------------------------------------------

        private static Vector3 AxisVector(int axis, float sign)
        {
            switch (axis)
            {
                case 0: return new Vector3(sign, 0f, 0f);
                case 1: return new Vector3(0f, sign, 0f);
                default: return new Vector3(0f, 0f, sign);
            }
        }

        private static Vector3 Normalized(Vector3 v)
        {
            float m = v.magnitude;
            return m < Eps ? Vector3.up : v / m;
        }

        private static float Clamp(float v, float lo, float hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }
    }
}
