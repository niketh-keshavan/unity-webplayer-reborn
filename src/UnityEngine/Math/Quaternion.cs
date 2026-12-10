// UnityEngine shim: Quaternion (documented Unity API semantics).
// Left-handed Unity conventions over standard quaternion math: components are x,y,z,w;
// Euler(x,y,z) applies Z first, then X, then Y (q = qY * qX * qZ); angles in degrees.
using System;

namespace UnityEngine
{
    public partial struct Quaternion
    {
        public float x;
        public float y;
        public float z;
        public float w;

        public Quaternion(float x, float y, float z, float w) { this.x = x; this.y = y; this.z = z; this.w = w; }

        public static Quaternion identity { get { return new Quaternion(0f, 0f, 0f, 1f); } }

        public float this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return x;
                    case 1: return y;
                    case 2: return z;
                    case 3: return w;
                    default: throw new IndexOutOfRangeException("Invalid Quaternion index!");
                }
            }
            set
            {
                switch (index)
                {
                    case 0: x = value; break;
                    case 1: y = value; break;
                    case 2: z = value; break;
                    case 3: w = value; break;
                    default: throw new IndexOutOfRangeException("Invalid Quaternion index!");
                }
            }
        }

        public void Set(float newX, float newY, float newZ, float newW) { x = newX; y = newY; z = newZ; w = newW; }

        public void SetLookRotation(Vector3 view)
        {
            SetLookRotation(view, Vector3.up);
        }

        public void SetLookRotation(Vector3 view, Vector3 up)
        {
            this = LookRotation(view, up);
        }

        public void SetFromToRotation(Vector3 fromDirection, Vector3 toDirection)
        {
            this = FromToRotation(fromDirection, toDirection);
        }

        public Vector3 eulerAngles
        {
            get
            {
                Vector3 e = ToEulerRad(this) * Mathf.Rad2Deg;
                return new Vector3(Wrap360(e.x), Wrap360(e.y), Wrap360(e.z));
            }
            set { this = Euler(value); }
        }

        public Quaternion normalized
        {
            get { return Normalize(this); }
        }

        public static Quaternion Normalize(Quaternion q)
        {
            float mag = (float)Math.Sqrt(Dot(q, q));
            if (mag < 1e-6f) return identity;
            return new Quaternion(q.x / mag, q.y / mag, q.z / mag, q.w / mag);
        }

        public void Normalize()
        {
            this = Normalize(this);
        }

        public static float Dot(Quaternion a, Quaternion b)
        {
            return a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;
        }

        public static Quaternion Inverse(Quaternion rotation)
        {
            float d = Dot(rotation, rotation);
            if (d == 0f) return identity;
            float inv = 1f / d;
            return new Quaternion(-rotation.x * inv, -rotation.y * inv, -rotation.z * inv, rotation.w * inv);
        }

        public static float Angle(Quaternion a, Quaternion b)
        {
            float dot = Mathf.Clamp(Math.Abs(Dot(a, b)), -1f, 1f);
            return (float)Math.Acos(dot) * 2f * Mathf.Rad2Deg;
        }

        public static Quaternion AngleAxis(float angle, Vector3 axis)
        {
            float len = axis.magnitude;
            if (len < 1e-10f) return identity;
            axis = axis / len;
            float rad = angle * Mathf.Deg2Rad * 0.5f;
            float s = (float)Math.Sin(rad);
            return new Quaternion(axis.x * s, axis.y * s, axis.z * s, (float)Math.Cos(rad));
        }

        // Matches the game's MemberRef: void ToAngleAxis(ref float, ref Vector3). Angle in degrees.
        public void ToAngleAxis(ref float angle, ref Vector3 axis)
        {
            Quaternion q = this;
            if (Math.Abs(q.w) > 1f) q = Normalize(q);
            angle = 2f * (float)Math.Acos(q.w) * Mathf.Rad2Deg;
            float den = (float)Math.Sqrt(1f - q.w * q.w);
            if (den > 0.0001f)
                axis = new Vector3(q.x / den, q.y / den, q.z / den);
            else
                axis = new Vector3(1f, 0f, 0f);
        }

        public static Quaternion Euler(float x, float y, float z)
        {
            Quaternion qx = AngleAxis(x, Vector3.right);
            Quaternion qy = AngleAxis(y, Vector3.up);
            Quaternion qz = AngleAxis(z, Vector3.forward);
            return qy * qx * qz;
        }

        public static Quaternion Euler(Vector3 euler)
        {
            return Euler(euler.x, euler.y, euler.z);
        }

        // Returns Euler angles in radians (Unity ZXY order: Z, then X, then Y).
        private static Vector3 ToEulerRad(Quaternion q)
        {
            float n = (float)Math.Sqrt(Dot(q, q));
            if (n > 0f) { q.x /= n; q.y /= n; q.z /= n; q.w /= n; }
            // Rotation matrix elements R[row][col] for R = Ry * Rx * Rz.
            float xx = q.x * q.x, yy = q.y * q.y, zz = q.z * q.z;
            float xy = q.x * q.y, xz = q.x * q.z, yz = q.y * q.z;
            float wx = q.w * q.x, wy = q.w * q.y, wz = q.w * q.z;
            float r00 = 1f - 2f * (yy + zz), r01 = 2f * (xy - wz), r02 = 2f * (xz + wy);
            float r10 = 2f * (xy + wz), r11 = 1f - 2f * (xx + zz), r12 = 2f * (yz - wx);
            float r20 = 2f * (xz - wy), r21 = 2f * (yz + wx), r22 = 1f - 2f * (xx + yy);

            float sx = -r12;
            sx = Mathf.Clamp(sx, -1f, 1f);
            float ex = (float)Math.Asin(sx);
            float ey, ez;
            if (Math.Abs(sx) < 0.9999999f)
            {
                ey = (float)Math.Atan2(r02, r22);
                ez = (float)Math.Atan2(r10, r11);
            }
            else
            {
                // Gimbal lock: fold everything into Y.
                ey = (float)Math.Atan2(-r20, r00);
                ez = 0f;
            }
            return new Vector3(ex, ey, ez);
        }

        private static float Wrap360(float a)
        {
            a = a % 360f;
            if (a < 0f) a += 360f;
            return a;
        }

        public static Quaternion FromToRotation(Vector3 fromDirection, Vector3 toDirection)
        {
            Vector3 f = fromDirection.normalized;
            Vector3 t = toDirection.normalized;
            float d = Vector3.Dot(f, t);
            if (d >= 1f - 1e-6f) return identity;
            if (d <= -1f + 1e-6f)
            {
                Vector3 axis = Vector3.Cross(f, Vector3.right);
                if (axis.sqrMagnitude < 1e-10f) axis = Vector3.Cross(f, Vector3.up);
                return AngleAxis(180f, axis);
            }
            Vector3 c = Vector3.Cross(f, t);
            Quaternion q = new Quaternion(c.x, c.y, c.z, 1f + d);
            return Normalize(q);
        }

        public static Quaternion LookRotation(Vector3 forward, Vector3 upwards)
        {
            if (forward.sqrMagnitude < 1e-12f) return identity;
            Vector3 f = forward.normalized;
            Vector3 r = Vector3.Cross(upwards, f);
            if (r.sqrMagnitude < 1e-12f)
            {
                // forward is parallel to upwards: pick any perpendicular up.
                Vector3 alt = Math.Abs(f.y) < 0.9f ? Vector3.up : Vector3.right;
                r = Vector3.Cross(alt, f);
            }
            r = r.normalized;
            Vector3 u = Vector3.Cross(f, r);
            return FromBasis(r, u, f);
        }

        public static Quaternion LookRotation(Vector3 forward)
        {
            return LookRotation(forward, Vector3.up);
        }

        // Builds a quaternion from orthonormal basis columns (right, up, forward).
        private static Quaternion FromBasis(Vector3 r, Vector3 u, Vector3 f)
        {
            float m00 = r.x, m10 = r.y, m20 = r.z;
            float m01 = u.x, m11 = u.y, m21 = u.z;
            float m02 = f.x, m12 = f.y, m22 = f.z;
            float trace = m00 + m11 + m22;
            float qx, qy, qz, qw;
            if (trace > 0f)
            {
                float s = (float)Math.Sqrt(trace + 1f) * 2f;
                qw = 0.25f * s;
                qx = (m21 - m12) / s;
                qy = (m02 - m20) / s;
                qz = (m10 - m01) / s;
            }
            else if (m00 > m11 && m00 > m22)
            {
                float s = (float)Math.Sqrt(1f + m00 - m11 - m22) * 2f;
                qw = (m21 - m12) / s;
                qx = 0.25f * s;
                qy = (m01 + m10) / s;
                qz = (m02 + m20) / s;
            }
            else if (m11 > m22)
            {
                float s = (float)Math.Sqrt(1f + m11 - m00 - m22) * 2f;
                qw = (m02 - m20) / s;
                qx = (m01 + m10) / s;
                qy = 0.25f * s;
                qz = (m12 + m21) / s;
            }
            else
            {
                float s = (float)Math.Sqrt(1f + m22 - m00 - m11) * 2f;
                qw = (m10 - m01) / s;
                qx = (m02 + m20) / s;
                qy = (m12 + m21) / s;
                qz = 0.25f * s;
            }
            return Normalize(new Quaternion(qx, qy, qz, qw));
        }

        public static Quaternion RotateTowards(Quaternion from, Quaternion to, float maxDegreesDelta)
        {
            float angle = Angle(from, to);
            if (angle == 0f) return to;
            float t = Mathf.Min(1f, maxDegreesDelta / angle);
            return SlerpUnclamped(from, to, t);
        }

        public static Quaternion Lerp(Quaternion a, Quaternion b, float t)
        {
            t = Mathf.Clamp01(t);
            return LerpUnclamped(a, b, t);
        }

        public static Quaternion LerpUnclamped(Quaternion a, Quaternion b, float t)
        {
            float dot = Dot(a, b);
            float s = dot < 0f ? -1f : 1f;
            Quaternion r = new Quaternion(
                a.x + (s * b.x - a.x) * t,
                a.y + (s * b.y - a.y) * t,
                a.z + (s * b.z - a.z) * t,
                a.w + (s * b.w - a.w) * t);
            return Normalize(r);
        }

        public static Quaternion Slerp(Quaternion a, Quaternion b, float t)
        {
            t = Mathf.Clamp01(t);
            return SlerpUnclamped(a, b, t);
        }

        public static Quaternion SlerpUnclamped(Quaternion a, Quaternion b, float t)
        {
            float dot = Dot(a, b);
            Quaternion end = b;
            if (dot < 0f)
            {
                dot = -dot;
                end = new Quaternion(-b.x, -b.y, -b.z, -b.w);
            }
            if (dot > 1f - 1e-6f)
                return LerpUnclamped(a, end, t);

            float theta = (float)Math.Acos(dot);
            float sinTheta = (float)Math.Sin(theta);
            float wa = (float)Math.Sin((1f - t) * theta) / sinTheta;
            float wb = (float)Math.Sin(t * theta) / sinTheta;
            return new Quaternion(
                a.x * wa + end.x * wb,
                a.y * wa + end.y * wb,
                a.z * wa + end.z * wb,
                a.w * wa + end.w * wb);
        }

        public static Quaternion operator *(Quaternion lhs, Quaternion rhs)
        {
            return new Quaternion(
                lhs.w * rhs.x + lhs.x * rhs.w + lhs.y * rhs.z - lhs.z * rhs.y,
                lhs.w * rhs.y - lhs.x * rhs.z + lhs.y * rhs.w + lhs.z * rhs.x,
                lhs.w * rhs.z + lhs.x * rhs.y - lhs.y * rhs.x + lhs.z * rhs.w,
                lhs.w * rhs.w - lhs.x * rhs.x - lhs.y * rhs.y - lhs.z * rhs.z);
        }

        public static Vector3 operator *(Quaternion rotation, Vector3 point)
        {
            float x2 = rotation.x * 2f, y2 = rotation.y * 2f, z2 = rotation.z * 2f;
            float xx2 = rotation.x * x2, yy2 = rotation.y * y2, zz2 = rotation.z * z2;
            float xy2 = rotation.x * y2, xz2 = rotation.x * z2, yz2 = rotation.y * z2;
            float wx2 = rotation.w * x2, wy2 = rotation.w * y2, wz2 = rotation.w * z2;
            return new Vector3(
                (1f - (yy2 + zz2)) * point.x + (xy2 - wz2) * point.y + (xz2 + wy2) * point.z,
                (xy2 + wz2) * point.x + (1f - (xx2 + zz2)) * point.y + (yz2 - wx2) * point.z,
                (xz2 - wy2) * point.x + (yz2 + wx2) * point.y + (1f - (xx2 + yy2)) * point.z);
        }

        public static bool operator ==(Quaternion lhs, Quaternion rhs)
        {
            return Dot(lhs, rhs) > 1f - 0.000001f;
        }

        public static bool operator !=(Quaternion lhs, Quaternion rhs) { return !(lhs == rhs); }

        public override bool Equals(object other)
        {
            if (!(other is Quaternion)) return false;
            Quaternion rhs = (Quaternion)other;
            return x == rhs.x && y == rhs.y && z == rhs.z && w == rhs.w;
        }

        public override int GetHashCode()
        {
            return x.GetHashCode() ^ (y.GetHashCode() << 2) ^ (z.GetHashCode() >> 2) ^ (w.GetHashCode() >> 1);
        }

        public override string ToString() { return string.Format("({0:F1}, {1:F1}, {2:F1}, {3:F1})", x, y, z, w); }

        public string ToString(string format)
        {
            return string.Format("({0}, {1}, {2}, {3})", x.ToString(format), y.ToString(format), z.ToString(format), w.ToString(format));
        }
    }
}
