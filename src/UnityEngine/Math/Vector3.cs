// UnityEngine shim: Vector3 (documented Unity API semantics).
using System;

namespace UnityEngine
{
    public partial struct Vector3
    {
        public float x;
        public float y;
        public float z;

        public const float kEpsilon = 0.00001F;
        public const float kEpsilonNormalSqrt = 1e-15F;

        public Vector3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
        public Vector3(float x, float y) { this.x = x; this.y = y; this.z = 0f; }

        public float this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return x;
                    case 1: return y;
                    case 2: return z;
                    default: throw new IndexOutOfRangeException("Invalid Vector3 index!");
                }
            }
            set
            {
                switch (index)
                {
                    case 0: x = value; break;
                    case 1: y = value; break;
                    case 2: z = value; break;
                    default: throw new IndexOutOfRangeException("Invalid Vector3 index!");
                }
            }
        }

        public void Set(float newX, float newY, float newZ) { x = newX; y = newY; z = newZ; }

        public void Scale(Vector3 scale) { x *= scale.x; y *= scale.y; z *= scale.z; }

        public void Normalize()
        {
            float mag = magnitude;
            if (mag > kEpsilon) this = this / mag;
            else this = zero;
        }

        public Vector3 normalized
        {
            get
            {
                Vector3 v = new Vector3(x, y, z);
                v.Normalize();
                return v;
            }
        }

        public float magnitude { get { return (float)Math.Sqrt(x * x + y * y + z * z); } }
        public float sqrMagnitude { get { return x * x + y * y + z * z; } }

        public static Vector3 zero { get { return new Vector3(0f, 0f, 0f); } }
        public static Vector3 one { get { return new Vector3(1f, 1f, 1f); } }
        public static Vector3 forward { get { return new Vector3(0f, 0f, 1f); } }
        public static Vector3 back { get { return new Vector3(0f, 0f, -1f); } }
        public static Vector3 up { get { return new Vector3(0f, 1f, 0f); } }
        public static Vector3 down { get { return new Vector3(0f, -1f, 0f); } }
        public static Vector3 left { get { return new Vector3(-1f, 0f, 0f); } }
        public static Vector3 right { get { return new Vector3(1f, 0f, 0f); } }

        public static Vector3 Scale(Vector3 a, Vector3 b) { return new Vector3(a.x * b.x, a.y * b.y, a.z * b.z); }

        public static Vector3 Cross(Vector3 lhs, Vector3 rhs)
        {
            return new Vector3(
                lhs.y * rhs.z - lhs.z * rhs.y,
                lhs.z * rhs.x - lhs.x * rhs.z,
                lhs.x * rhs.y - lhs.y * rhs.x);
        }

        public static float Dot(Vector3 lhs, Vector3 rhs) { return lhs.x * rhs.x + lhs.y * rhs.y + lhs.z * rhs.z; }

        public static float Distance(Vector3 a, Vector3 b) { return (a - b).magnitude; }

        public static float Magnitude(Vector3 a) { return a.magnitude; }

        public static float SqrMagnitude(Vector3 a) { return a.x * a.x + a.y * a.y + a.z * a.z; }

        public static Vector3 Normalize(Vector3 value)
        {
            float mag = value.magnitude;
            if (mag > kEpsilon) return value / mag;
            return zero;
        }

        public static Vector3 Min(Vector3 lhs, Vector3 rhs)
        {
            return new Vector3(Mathf.Min(lhs.x, rhs.x), Mathf.Min(lhs.y, rhs.y), Mathf.Min(lhs.z, rhs.z));
        }

        public static Vector3 Max(Vector3 lhs, Vector3 rhs)
        {
            return new Vector3(Mathf.Max(lhs.x, rhs.x), Mathf.Max(lhs.y, rhs.y), Mathf.Max(lhs.z, rhs.z));
        }

        public static Vector3 ClampMagnitude(Vector3 vector, float maxLength)
        {
            float sq = vector.sqrMagnitude;
            if (sq > maxLength * maxLength)
            {
                float mag = (float)Math.Sqrt(sq);
                return vector * (maxLength / mag);
            }
            return vector;
        }

        public static float Angle(Vector3 from, Vector3 to)
        {
            float denominator = (float)Math.Sqrt(from.sqrMagnitude * to.sqrMagnitude);
            if (denominator < kEpsilonNormalSqrt) return 0f;
            float dot = Mathf.Clamp(Dot(from, to) / denominator, -1f, 1f);
            return (float)Math.Acos(dot) * Mathf.Rad2Deg;
        }

        public static float SignedAngle(Vector3 from, Vector3 to, Vector3 axis)
        {
            float unsignedAngle = Angle(from, to);
            float sign = Dot(axis, Cross(from, to)) < 0f ? -1f : 1f;
            return unsignedAngle * sign;
        }

        public static Vector3 Project(Vector3 vector, Vector3 onNormal)
        {
            float sqr = SqrMagnitude(onNormal);
            if (sqr < kEpsilonNormalSqrt) return zero;
            float d = Dot(vector, onNormal);
            return onNormal * (d / sqr);
        }

        public static Vector3 ProjectOnPlane(Vector3 vector, Vector3 planeNormal)
        {
            return vector - Project(vector, planeNormal);
        }

        public static Vector3 Exclude(Vector3 excludeThis, Vector3 fromThat)
        {
            return fromThat - Project(fromThat, excludeThis);
        }

        public static Vector3 Reflect(Vector3 inDirection, Vector3 inNormal)
        {
            float factor = -2f * Dot(inNormal, inDirection);
            return new Vector3(factor * inNormal.x + inDirection.x, factor * inNormal.y + inDirection.y, factor * inNormal.z + inDirection.z);
        }

        public static Vector3 Lerp(Vector3 from, Vector3 to, float t)
        {
            t = Mathf.Clamp01(t);
            return LerpUnclamped(from, to, t);
        }

        public static Vector3 LerpUnclamped(Vector3 from, Vector3 to, float t)
        {
            return new Vector3(from.x + (to.x - from.x) * t, from.y + (to.y - from.y) * t, from.z + (to.z - from.z) * t);
        }

        public static Vector3 MoveTowards(Vector3 current, Vector3 target, float maxDistanceDelta)
        {
            Vector3 delta = target - current;
            float d = delta.magnitude;
            if (d <= maxDistanceDelta || d == 0f) return target;
            return current + delta / d * maxDistanceDelta;
        }

        public static Vector3 Slerp(Vector3 from, Vector3 to, float t)
        {
            t = Mathf.Clamp01(t);
            return SlerpUnclamped(from, to, t);
        }

        public static Vector3 SlerpUnclamped(Vector3 from, Vector3 to, float t)
        {
            float lenFrom = from.magnitude;
            float lenTo = to.magnitude;
            if (lenFrom < kEpsilon || lenTo < kEpsilon)
                return LerpUnclamped(from, to, t);

            float len = Mathf.Lerp(lenFrom, lenTo, t);
            Vector3 fromN = from / lenFrom;
            Vector3 toN = to / lenTo;
            float dot = Mathf.Clamp(Dot(fromN, toN), -1f, 1f);
            float angle = (float)Math.Acos(dot);
            float sinAngle = (float)Math.Sin(angle);
            if (Math.Abs(sinAngle) < 1e-6f)
                return LerpUnclamped(from, to, t) ;

            float wa = (float)Math.Sin((1f - t) * angle) / sinAngle;
            float wb = (float)Math.Sin(t * angle) / sinAngle;
            return (fromN * wa + toN * wb) * len;
        }

        public static Vector3 RotateTowards(Vector3 current, Vector3 target, float maxRadiansDelta, float maxMagnitudeDelta)
        {
            float curMag = current.magnitude;
            float tgtMag = target.magnitude;
            Vector3 result;
            if (curMag > kEpsilon && tgtMag > kEpsilon)
            {
                Vector3 curN = current / curMag;
                Vector3 tgtN = target / tgtMag;
                float dot = Mathf.Clamp(Dot(curN, tgtN), -1f, 1f);
                float angle = (float)Math.Acos(dot);
                Vector3 dir;
                if (angle <= maxRadiansDelta || angle < 1e-7f)
                {
                    dir = tgtN;
                }
                else
                {
                    Vector3 axis = Cross(curN, tgtN);
                    if (axis.sqrMagnitude < kEpsilonNormalSqrt)
                    {
                        dir = curN;
                    }
                    else
                    {
                        Vector3 k = axis.normalized;
                        float a = maxRadiansDelta;
                        // Rodrigues rotation of curN about k by a.
                        dir = curN * (float)Math.Cos(a) + Cross(k, curN) * (float)Math.Sin(a)
                            + k * (Dot(k, curN) * (1f - (float)Math.Cos(a)));
                    }
                }
                float newMag = Mathf.MoveTowards(curMag, tgtMag, maxMagnitudeDelta);
                result = dir * newMag;
            }
            else
            {
                result = MoveTowards(current, target, maxMagnitudeDelta);
            }
            return result;
        }

        public static Vector3 SmoothDamp(Vector3 current, Vector3 target, ref Vector3 currentVelocity, float smoothTime, float maxSpeed, float deltaTime)
        {
            smoothTime = Mathf.Max(0.0001f, smoothTime);
            float omega = 2f / smoothTime;
            float x = omega * deltaTime;
            float exp = 1f / (1f + x + 0.48f * x * x + 0.235f * x * x * x);
            Vector3 change = current - target;
            Vector3 originalTo = target;

            float maxChange = maxSpeed * smoothTime;
            float changeLen = change.magnitude;
            if (changeLen > maxChange)
                change = change.normalized * maxChange;
            target = current - change;

            Vector3 temp = (currentVelocity + change * omega) * deltaTime;
            currentVelocity = (currentVelocity - temp * omega) * exp;
            Vector3 output = target + (change + temp) * exp;

            if (Dot(originalTo - current, output - originalTo) > 0f)
            {
                output = originalTo;
                currentVelocity = (output - originalTo) / deltaTime;
            }
            return output;
        }

        public static Vector3 SmoothDamp(Vector3 current, Vector3 target, ref Vector3 currentVelocity, float smoothTime, float maxSpeed)
        {
            return SmoothDamp(current, target, ref currentVelocity, smoothTime, maxSpeed, MathRuntimeHooks.DeltaTime);
        }

        public static Vector3 SmoothDamp(Vector3 current, Vector3 target, ref Vector3 currentVelocity, float smoothTime)
        {
            return SmoothDamp(current, target, ref currentVelocity, smoothTime, float.PositiveInfinity, MathRuntimeHooks.DeltaTime);
        }

        public static Vector3 operator +(Vector3 a, Vector3 b) { return new Vector3(a.x + b.x, a.y + b.y, a.z + b.z); }
        public static Vector3 operator -(Vector3 a, Vector3 b) { return new Vector3(a.x - b.x, a.y - b.y, a.z - b.z); }
        public static Vector3 operator -(Vector3 a) { return new Vector3(-a.x, -a.y, -a.z); }
        public static Vector3 operator *(Vector3 a, float d) { return new Vector3(a.x * d, a.y * d, a.z * d); }
        public static Vector3 operator *(float d, Vector3 a) { return new Vector3(a.x * d, a.y * d, a.z * d); }
        public static Vector3 operator /(Vector3 a, float d) { return new Vector3(a.x / d, a.y / d, a.z / d); }

        public static bool operator ==(Vector3 lhs, Vector3 rhs)
        {
            return SqrMagnitude(lhs - rhs) < 9.99999944E-11f;
        }

        public static bool operator !=(Vector3 lhs, Vector3 rhs) { return !(lhs == rhs); }

        public override bool Equals(object other)
        {
            if (!(other is Vector3)) return false;
            Vector3 rhs = (Vector3)other;
            return x == rhs.x && y == rhs.y && z == rhs.z;
        }

        public override int GetHashCode()
        {
            return x.GetHashCode() ^ (y.GetHashCode() << 2) ^ (z.GetHashCode() >> 2);
        }

        public override string ToString() { return string.Format("({0:F1}, {1:F1}, {2:F1})", x, y, z); }

        public string ToString(string format)
        {
            return string.Format("({0}, {1}, {2})", x.ToString(format), y.ToString(format), z.ToString(format));
        }
    }
}
