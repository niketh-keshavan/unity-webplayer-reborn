// UnityEngine shim: Physics static facade (documented Unity API surface).
// Queries are served by PhysicsRuntime.Backend (kinematic analytic backend in M2).
using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public static partial class Physics
    {
        private const int AllLayers = -1;

        /// <summary>Every layer except Ignore Raycast (layer 2). Unity's default mask for OnMouse* picking.</summary>
        public const int DefaultRaycastLayers = ~(1 << 2);
        private static Vector3 _gravity = new Vector3(0f, -9.81f, 0f);

        public static Vector3 gravity
        {
            get { return _gravity; }
            set { _gravity = value; }
        }

        public static bool queriesHitTriggers { get; set; }

        static Physics()
        {
            queriesHitTriggers = true;
        }

        public static void IgnoreCollision(Collider collider1, Collider collider2, bool ignore)
        {
            PhysicsRegistry.SetIgnore(collider1, collider2, ignore);
        }

        public static void IgnoreCollision(Collider collider1, Collider collider2)
        {
            PhysicsRegistry.SetIgnore(collider1, collider2, true);
        }

        public static void IgnoreLayerCollision(int layer1, int layer2, bool ignore)
        {
            PhysicsRegistry.SetLayerIgnore(layer1, layer2, ignore);
        }

        public static void IgnoreLayerCollision(int layer1, int layer2)
        {
            PhysicsRegistry.SetLayerIgnore(layer1, layer2, true);
        }

        public static bool GetIgnoreLayerCollision(int layer1, int layer2)
        {
            return PhysicsRegistry.GetLayerIgnore(layer1, layer2);
        }

        /// <summary>Advances the physics backend by step seconds.</summary>
        public static void Simulate(float step)
        {
            PhysicsRuntime.Backend.Step(step);
        }

        // ---- Raycast ---------------------------------------------------------

        public static bool Raycast(Ray ray, ref RaycastHit hitInfo, float distance, int layerMask)
        {
            return RaycastInternal(ray.origin, ray.direction, ref hitInfo, distance, layerMask, 0f);
        }

        public static bool Raycast(Ray ray, ref RaycastHit hitInfo, float distance)
        {
            return Raycast(ray, ref hitInfo, distance, AllLayers);
        }

        public static bool Raycast(Ray ray, ref RaycastHit hitInfo)
        {
            return Raycast(ray, ref hitInfo, float.PositiveInfinity, AllLayers);
        }

        public static bool Raycast(Ray ray, float distance, int layerMask)
        {
            RaycastHit h = new RaycastHit();
            return Raycast(ray, ref h, distance, layerMask);
        }

        public static bool Raycast(Ray ray, float distance)
        {
            RaycastHit h = new RaycastHit();
            return Raycast(ray, ref h, distance, AllLayers);
        }

        public static bool Raycast(Ray ray)
        {
            RaycastHit h = new RaycastHit();
            return Raycast(ray, ref h, float.PositiveInfinity, AllLayers);
        }

        public static bool Raycast(Vector3 origin, Vector3 direction, ref RaycastHit hitInfo, float distance, int layerMask)
        {
            return RaycastInternal(origin, direction, ref hitInfo, distance, layerMask, 0f);
        }

        public static bool Raycast(Vector3 origin, Vector3 direction, ref RaycastHit hitInfo, float distance)
        {
            return Raycast(origin, direction, ref hitInfo, distance, AllLayers);
        }

        public static bool Raycast(Vector3 origin, Vector3 direction, ref RaycastHit hitInfo)
        {
            return Raycast(origin, direction, ref hitInfo, float.PositiveInfinity, AllLayers);
        }

        public static bool Raycast(Vector3 origin, Vector3 direction, float distance, int layerMask)
        {
            RaycastHit h = new RaycastHit();
            return Raycast(origin, direction, ref h, distance, layerMask);
        }

        public static bool Raycast(Vector3 origin, Vector3 direction, float distance)
        {
            RaycastHit h = new RaycastHit();
            return Raycast(origin, direction, ref h, distance, AllLayers);
        }

        public static bool Raycast(Vector3 origin, Vector3 direction)
        {
            RaycastHit h = new RaycastHit();
            return Raycast(origin, direction, ref h, float.PositiveInfinity, AllLayers);
        }

        public static RaycastHit[] RaycastAll(Ray ray, float distance, int layerMask)
        {
            return SweepAll(ray.origin, ray.direction, distance, 0f, layerMask);
        }

        public static RaycastHit[] RaycastAll(Ray ray, float distance)
        {
            return SweepAll(ray.origin, ray.direction, distance, 0f, AllLayers);
        }

        public static RaycastHit[] RaycastAll(Ray ray)
        {
            return SweepAll(ray.origin, ray.direction, float.PositiveInfinity, 0f, AllLayers);
        }

        public static RaycastHit[] RaycastAll(Vector3 origin, Vector3 direction, float distance, int layerMask)
        {
            return SweepAll(origin, direction, distance, 0f, layerMask);
        }

        public static RaycastHit[] RaycastAll(Vector3 origin, Vector3 direction, float distance)
        {
            return SweepAll(origin, direction, distance, 0f, AllLayers);
        }

        public static RaycastHit[] RaycastAll(Vector3 origin, Vector3 direction)
        {
            return SweepAll(origin, direction, float.PositiveInfinity, 0f, AllLayers);
        }

        // ---- Linecast --------------------------------------------------------

        public static bool Linecast(Vector3 start, Vector3 end, out RaycastHit hitInfo, int layerMask)
        {
            hitInfo = new RaycastHit();
            Vector3 d = end - start;
            return RaycastInternal(start, d, ref hitInfo, d.magnitude, layerMask, 0f);
        }

        public static bool Linecast(Vector3 start, Vector3 end, out RaycastHit hitInfo)
        {
            return Linecast(start, end, out hitInfo, AllLayers);
        }

        public static bool Linecast(Vector3 start, Vector3 end, int layerMask)
        {
            RaycastHit h;
            return Linecast(start, end, out h, layerMask);
        }

        public static bool Linecast(Vector3 start, Vector3 end)
        {
            RaycastHit h;
            return Linecast(start, end, out h, AllLayers);
        }

        // ---- SphereCast ------------------------------------------------------

        public static bool SphereCast(Ray ray, float radius, ref RaycastHit hitInfo, float distance, int layerMask)
        {
            return RaycastInternal(ray.origin, ray.direction, ref hitInfo, distance, layerMask, radius);
        }

        public static bool SphereCast(Ray ray, float radius, ref RaycastHit hitInfo, float distance)
        {
            return SphereCast(ray, radius, ref hitInfo, distance, AllLayers);
        }

        public static bool SphereCast(Vector3 origin, float radius, Vector3 direction, ref RaycastHit hitInfo, float distance, int layerMask)
        {
            return RaycastInternal(origin, direction, ref hitInfo, distance, layerMask, radius);
        }

        public static bool SphereCast(Vector3 origin, float radius, Vector3 direction, ref RaycastHit hitInfo, float distance)
        {
            return SphereCast(origin, radius, direction, ref hitInfo, distance, AllLayers);
        }

        public static bool SphereCast(Vector3 origin, float radius, Vector3 direction, ref RaycastHit hitInfo)
        {
            return SphereCast(origin, radius, direction, ref hitInfo, float.PositiveInfinity, AllLayers);
        }

        // ---- Overlaps --------------------------------------------------------

        public static bool CheckSphere(Vector3 position, float radius, int layerMask)
        {
            List<Collider> results = new List<Collider>();
            PhysicsRuntime.Backend.Overlap(position, radius, layerMask, null, results);
            return results.Count > 0;
        }

        public static bool CheckSphere(Vector3 position, float radius)
        {
            return CheckSphere(position, radius, AllLayers);
        }

        public static Collider[] OverlapSphere(Vector3 position, float radius, int layerMask)
        {
            List<Collider> results = new List<Collider>();
            PhysicsRuntime.Backend.Overlap(position, radius, layerMask, null, results);
            return results.ToArray();
        }

        public static Collider[] OverlapSphere(Vector3 position, float radius)
        {
            return OverlapSphere(position, radius, AllLayers);
        }

        // ---- internals -------------------------------------------------------

        private static RaycastHit[] SweepAll(Vector3 origin, Vector3 direction, float distance, float radius, int layerMask)
        {
            List<RaycastHit> hits = new List<RaycastHit>();
            PhysicsRuntime.Backend.Sweep(origin, direction, distance, radius, layerMask, null, hits);
            hits.Sort((a, b) => a.distance.CompareTo(b.distance));
            return hits.ToArray();
        }

        private static bool RaycastInternal(Vector3 origin, Vector3 direction, ref RaycastHit hitInfo,
                                            float distance, int layerMask, float radius)
        {
            List<RaycastHit> hits = new List<RaycastHit>();
            PhysicsRuntime.Backend.Sweep(origin, direction, distance, radius, layerMask, null, hits);
            if (hits.Count == 0) return false;
            RaycastHit best = hits[0];
            for (int i = 1; i < hits.Count; i++)
            {
                if (hits[i].distance < best.distance) best = hits[i];
            }
            hitInfo = best;
            return true;
        }
    }
}
