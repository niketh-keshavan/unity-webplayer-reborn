// UnityEngine shim: Random (documented Unity API semantics).
// Deterministic PRNG: seed drives every draw, so headless runs reproduce exactly.
using System;

namespace UnityEngine
{
    public static partial class Random
    {
        // Fixed default seed so headless runs are reproducible unless the runtime reseeds.
        private const int DefaultSeed = 0x5EED;

        private static int _seed = DefaultSeed;
        private static System.Random _rng = new System.Random(DefaultSeed);

        public static int seed
        {
            get { return _seed; }
            set { SetSeed(value); }
        }

        // Deterministic seeding hook for headless runs (internal: used by Uwp.Runtime).
        internal static void SetSeed(int newSeed)
        {
            _seed = newSeed;
            _rng = new System.Random(newSeed);
        }

        public static float value
        {
            get { return (float)_rng.NextDouble(); }
        }

        // Uniform in [min, max] for floats (Unity: max inclusive for float overload).
        public static float Range(float min, float max)
        {
            return min + (max - min) * (float)_rng.NextDouble();
        }

        // Uniform int in [min, max) (Unity: max exclusive for int overload).
        public static int Range(int min, int max)
        {
            if (max <= min) return min;
            long span = (long)max - min;
            return (int)(min + (long)Math.Floor(_rng.NextDouble() * span));
        }

        public static Vector3 insideUnitSphere
        {
            get
            {
                while (true)
                {
                    Vector3 p = new Vector3(
                        Range(-1f, 1f), Range(-1f, 1f), Range(-1f, 1f));
                    if (p.sqrMagnitude <= 1f) return p;
                }
            }
        }

        public static Vector3 insideUnitCircle
        {
            get
            {
                while (true)
                {
                    Vector2 p = new Vector2(Range(-1f, 1f), Range(-1f, 1f));
                    if (p.sqrMagnitude <= 1f) return new Vector3(p.x, p.y, 0f);
                }
            }
        }

        public static Vector3 onUnitSphere
        {
            get
            {
                float z = Range(-1f, 1f);
                float phi = Range(0f, 2f * Mathf.PI);
                float r = (float)Math.Sqrt(Math.Max(0f, 1f - z * z));
                return new Vector3(r * (float)Math.Cos(phi), r * (float)Math.Sin(phi), z);
            }
        }

        // Uniformly distributed random rotation (Shoemake's method).
        public static Quaternion rotation
        {
            get
            {
                float u1 = value, u2 = value, u3 = value;
                float s1 = (float)Math.Sqrt(1f - u1);
                float s2 = (float)Math.Sqrt(u1);
                float t1 = 2f * Mathf.PI * u2;
                float t2 = 2f * Mathf.PI * u3;
                return new Quaternion(
                    s1 * (float)Math.Sin(t1),
                    s1 * (float)Math.Cos(t1),
                    s2 * (float)Math.Sin(t2),
                    s2 * (float)Math.Cos(t2));
            }
        }
    }
}
