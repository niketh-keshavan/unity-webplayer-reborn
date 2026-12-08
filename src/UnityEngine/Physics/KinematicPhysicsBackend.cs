// UnityEngine shim: built-in kinematic query backend (M2).
// Analytic ray/sweep/overlap tests against world-space shapes. No contact solving.
using System;
using System.Collections.Generic;

namespace UnityEngine
{
    internal sealed class KinematicPhysicsBackend : IPhysicsBackend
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
