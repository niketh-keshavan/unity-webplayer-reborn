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
                WorldShape s = c.GetWorldShape();
                float t;
                Vector3 n;
                if (!RayHitsShape(s, origin, d, maxDistance, r, out t, out n)) continue;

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
            if (!c.enabled) return false;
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
