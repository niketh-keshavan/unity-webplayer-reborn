// UnityEngine shim: Matrix4x4 (documented Unity API semantics).
// Field naming mRC = row R, column C. Indexer is column-major: this[col*4 + row].
// Column-vector convention: translation lives in m03, m13, m23.
using System;

namespace UnityEngine
{
    public struct Matrix4x4
    {
        public float m00, m10, m20, m30;
        public float m01, m11, m21, m31;
        public float m02, m12, m22, m32;
        public float m03, m13, m23, m33;

        public Matrix4x4(float m00, float m01, float m02, float m03,
                         float m10, float m11, float m12, float m13,
                         float m20, float m21, float m22, float m23,
                         float m30, float m31, float m32, float m33)
        {
            this.m00 = m00; this.m01 = m01; this.m02 = m02; this.m03 = m03;
            this.m10 = m10; this.m11 = m11; this.m12 = m12; this.m13 = m13;
            this.m20 = m20; this.m21 = m21; this.m22 = m22; this.m23 = m23;
            this.m30 = m30; this.m31 = m31; this.m32 = m32; this.m33 = m33;
        }

        public static Matrix4x4 identity
        {
            get
            {
                return new Matrix4x4(1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f);
            }
        }

        public static Matrix4x4 zero
        {
            get { return new Matrix4x4(0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f); }
        }

        public float this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return m00;
                    case 1: return m10;
                    case 2: return m20;
                    case 3: return m30;
                    case 4: return m01;
                    case 5: return m11;
                    case 6: return m21;
                    case 7: return m31;
                    case 8: return m02;
                    case 9: return m12;
                    case 10: return m22;
                    case 11: return m32;
                    case 12: return m03;
                    case 13: return m13;
                    case 14: return m23;
                    case 15: return m33;
                    default: throw new IndexOutOfRangeException("Invalid matrix index!");
                }
            }
            set
            {
                switch (index)
                {
                    case 0: m00 = value; break;
                    case 1: m10 = value; break;
                    case 2: m20 = value; break;
                    case 3: m30 = value; break;
                    case 4: m01 = value; break;
                    case 5: m11 = value; break;
                    case 6: m21 = value; break;
                    case 7: m31 = value; break;
                    case 8: m02 = value; break;
                    case 9: m12 = value; break;
                    case 10: m22 = value; break;
                    case 11: m32 = value; break;
                    case 12: m03 = value; break;
                    case 13: m13 = value; break;
                    case 14: m23 = value; break;
                    case 15: m33 = value; break;
                    default: throw new IndexOutOfRangeException("Invalid matrix index!");
                }
            }
        }

        public float this[int row, int column]
        {
            get { return this[row + column * 4]; }
            set { this[row + column * 4] = value; }
        }

        public Vector4 GetRow(int index)
        {
            return new Vector4(this[index, 0], this[index, 1], this[index, 2], this[index, 3]);
        }

        public void SetRow(int index, Vector4 row)
        {
            this[index, 0] = row.x; this[index, 1] = row.y; this[index, 2] = row.z; this[index, 3] = row.w;
        }

        public Vector4 GetColumn(int index)
        {
            return new Vector4(this[0, index], this[1, index], this[2, index], this[3, index]);
        }

        public void SetColumn(int index, Vector4 column)
        {
            this[0, index] = column.x; this[1, index] = column.y; this[2, index] = column.z; this[3, index] = column.w;
        }

        public Matrix4x4 transpose
        {
            get
            {
                return new Matrix4x4(
                    m00, m10, m20, m30,
                    m01, m11, m21, m31,
                    m02, m12, m22, m32,
                    m03, m13, m23, m33);
            }
        }

        public float determinant
        {
            get
            {
                return Determinant(this);
            }
        }

        public bool isIdentity
        {
            get { return this == identity; }
        }

        public Matrix4x4 inverse
        {
            get { return Inverse(this); }
        }

        public Vector3 MultiplyPoint(Vector3 v)
        {
            float x = m00 * v.x + m01 * v.y + m02 * v.z + m03;
            float y = m10 * v.x + m11 * v.y + m12 * v.z + m13;
            float z = m20 * v.x + m21 * v.y + m22 * v.z + m23;
            float w = m30 * v.x + m31 * v.y + m32 * v.z + m33;
            if (w == 0f || w == 1f) return new Vector3(x, y, z);
            return new Vector3(x / w, y / w, z / w);
        }

        public Vector3 MultiplyPoint3x4(Vector3 v)
        {
            return new Vector3(
                m00 * v.x + m01 * v.y + m02 * v.z + m03,
                m10 * v.x + m11 * v.y + m12 * v.z + m13,
                m20 * v.x + m21 * v.y + m22 * v.z + m23);
        }

        public Vector3 MultiplyVector(Vector3 v)
        {
            return new Vector3(
                m00 * v.x + m01 * v.y + m02 * v.z,
                m10 * v.x + m11 * v.y + m12 * v.z,
                m20 * v.x + m21 * v.y + m22 * v.z);
        }

        public void SetTRS(Vector3 pos, Quaternion q, Vector3 s)
        {
            this = TRS(pos, q, s);
        }

        public static Matrix4x4 TRS(Vector3 pos, Quaternion q, Vector3 s)
        {
            Matrix4x4 m = new Matrix4x4();
            float xx = q.x * q.x, yy = q.y * q.y, zz = q.z * q.z;
            float xy = q.x * q.y, xz = q.x * q.z, yz = q.y * q.z;
            float wx = q.w * q.x, wy = q.w * q.y, wz = q.w * q.z;
            m.m00 = (1f - 2f * (yy + zz)) * s.x;
            m.m10 = (2f * (xy + wz)) * s.x;
            m.m20 = (2f * (xz - wy)) * s.x;
            m.m01 = (2f * (xy - wz)) * s.y;
            m.m11 = (1f - 2f * (xx + zz)) * s.y;
            m.m21 = (2f * (yz + wx)) * s.y;
            m.m02 = (2f * (xz + wy)) * s.z;
            m.m12 = (2f * (yz - wx)) * s.z;
            m.m22 = (1f - 2f * (xx + yy)) * s.z;
            m.m03 = pos.x;
            m.m13 = pos.y;
            m.m23 = pos.z;
            m.m30 = 0f; m.m31 = 0f; m.m32 = 0f; m.m33 = 1f;
            return m;
        }

        public static Matrix4x4 Ortho(float left, float right, float bottom, float top, float zNear, float zFar)
        {
            Matrix4x4 m = identity;
            m.m00 = 2f / (right - left);
            m.m03 = -(right + left) / (right - left);
            m.m11 = 2f / (top - bottom);
            m.m13 = -(top + bottom) / (top - bottom);
            m.m22 = -2f / (zFar - zNear);
            m.m23 = -(zFar + zNear) / (zFar - zNear);
            return m;
        }

        public static Matrix4x4 Perspective(float fov, float aspect, float zNear, float zFar)
        {
            float f = 1f / (float)Math.Tan(fov * Mathf.Deg2Rad * 0.5f);
            Matrix4x4 m = zero;
            m.m00 = f / aspect;
            m.m11 = f;
            m.m22 = (zFar + zNear) / (zNear - zFar);
            m.m23 = 2f * zFar * zNear / (zNear - zFar);
            m.m32 = -1f;
            return m;
        }

        public static Matrix4x4 LookAt(Vector3 from, Vector3 to, Vector3 up)
        {
            Quaternion q = Quaternion.LookRotation(to - from, up);
            Matrix4x4 r = TRS(Vector3.zero, Quaternion.Inverse(q), Vector3.one);
            return r * TRS(-from, Quaternion.identity, Vector3.one);
        }

        public static Matrix4x4 Translate(Vector3 vector)
        {
            Matrix4x4 m = identity;
            m.m03 = vector.x; m.m13 = vector.y; m.m23 = vector.z;
            return m;
        }

        public static Matrix4x4 Scale(Vector3 vector)
        {
            Matrix4x4 m = identity;
            m.m00 = vector.x; m.m11 = vector.y; m.m22 = vector.z;
            return m;
        }

        public static Matrix4x4 Rotate(Quaternion q)
        {
            return TRS(Vector3.zero, q, Vector3.one);
        }

        public static Matrix4x4 operator *(Matrix4x4 lhs, Matrix4x4 rhs)
        {
            Matrix4x4 r = new Matrix4x4();
            for (int row = 0; row < 4; row++)
            {
                for (int col = 0; col < 4; col++)
                {
                    r[row, col] = lhs[row, 0] * rhs[0, col] + lhs[row, 1] * rhs[1, col]
                                + lhs[row, 2] * rhs[2, col] + lhs[row, 3] * rhs[3, col];
                }
            }
            return r;
        }

        public static Vector4 operator *(Matrix4x4 lhs, Vector4 v)
        {
            return new Vector4(
                lhs.m00 * v.x + lhs.m01 * v.y + lhs.m02 * v.z + lhs.m03 * v.w,
                lhs.m10 * v.x + lhs.m11 * v.y + lhs.m12 * v.z + lhs.m13 * v.w,
                lhs.m20 * v.x + lhs.m21 * v.y + lhs.m22 * v.z + lhs.m23 * v.w,
                lhs.m30 * v.x + lhs.m31 * v.y + lhs.m32 * v.z + lhs.m33 * v.w);
        }

        public static Matrix4x4 Inverse(Matrix4x4 m)
        {
            // Cofactor expansion (general 4x4 inverse). Singular input returns the zero matrix.
            float[] a = new float[16];
            for (int i = 0; i < 16; i++) a[i] = m[i];

            float[] inv = new float[16];
            inv[0] = a[5] * a[10] * a[15] - a[5] * a[11] * a[14] - a[9] * a[6] * a[15] + a[9] * a[7] * a[14] + a[13] * a[6] * a[11] - a[13] * a[7] * a[10];
            inv[4] = -a[4] * a[10] * a[15] + a[4] * a[11] * a[14] + a[8] * a[6] * a[15] - a[8] * a[7] * a[14] - a[12] * a[6] * a[11] + a[12] * a[7] * a[10];
            inv[8] = a[4] * a[9] * a[15] - a[4] * a[11] * a[13] - a[8] * a[5] * a[15] + a[8] * a[7] * a[13] + a[12] * a[5] * a[11] - a[12] * a[7] * a[9];
            inv[12] = -a[4] * a[9] * a[14] + a[4] * a[10] * a[13] + a[8] * a[5] * a[14] - a[8] * a[6] * a[13] - a[12] * a[5] * a[10] + a[12] * a[6] * a[9];
            inv[1] = -a[1] * a[10] * a[15] + a[1] * a[11] * a[14] + a[9] * a[2] * a[15] - a[9] * a[3] * a[14] - a[13] * a[2] * a[11] + a[13] * a[3] * a[10];
            inv[5] = a[0] * a[10] * a[15] - a[0] * a[11] * a[14] - a[8] * a[2] * a[15] + a[8] * a[3] * a[14] + a[12] * a[2] * a[11] - a[12] * a[3] * a[10];
            inv[9] = -a[0] * a[9] * a[15] + a[0] * a[11] * a[13] + a[8] * a[1] * a[15] - a[8] * a[3] * a[13] - a[12] * a[1] * a[11] + a[12] * a[3] * a[9];
            inv[13] = a[0] * a[9] * a[14] - a[0] * a[10] * a[13] - a[8] * a[1] * a[14] + a[8] * a[2] * a[13] + a[12] * a[1] * a[10] - a[12] * a[2] * a[9];
            inv[2] = a[1] * a[6] * a[15] - a[1] * a[7] * a[14] - a[5] * a[2] * a[15] + a[5] * a[3] * a[14] + a[13] * a[2] * a[7] - a[13] * a[3] * a[6];
            inv[6] = -a[0] * a[6] * a[15] + a[0] * a[7] * a[14] + a[4] * a[2] * a[15] - a[4] * a[3] * a[14] - a[12] * a[2] * a[7] + a[12] * a[3] * a[6];
            inv[10] = a[0] * a[5] * a[15] - a[0] * a[7] * a[13] - a[4] * a[1] * a[15] + a[4] * a[3] * a[13] + a[12] * a[1] * a[7] - a[12] * a[3] * a[5];
            inv[14] = -a[0] * a[5] * a[14] + a[0] * a[6] * a[13] + a[4] * a[1] * a[14] - a[4] * a[2] * a[13] - a[12] * a[1] * a[6] + a[12] * a[2] * a[5];
            inv[3] = -a[1] * a[6] * a[11] + a[1] * a[7] * a[10] + a[5] * a[2] * a[11] - a[5] * a[3] * a[10] - a[9] * a[2] * a[7] + a[9] * a[3] * a[6];
            inv[7] = a[0] * a[6] * a[11] - a[0] * a[7] * a[10] - a[4] * a[2] * a[11] + a[4] * a[3] * a[10] + a[8] * a[2] * a[7] - a[8] * a[3] * a[6];
            inv[11] = -a[0] * a[5] * a[11] + a[0] * a[7] * a[9] + a[4] * a[1] * a[11] - a[4] * a[3] * a[9] - a[8] * a[1] * a[7] + a[8] * a[3] * a[5];
            inv[15] = a[0] * a[5] * a[10] - a[0] * a[6] * a[9] - a[4] * a[1] * a[10] + a[4] * a[2] * a[9] + a[8] * a[1] * a[6] - a[8] * a[2] * a[5];

            float det = a[0] * inv[0] + a[1] * inv[4] + a[2] * inv[8] + a[3] * inv[12];
            Matrix4x4 r = new Matrix4x4();
            if (det == 0f) return r;
            float invDet = 1f / det;
            for (int i = 0; i < 16; i++) r[i] = inv[i] * invDet;
            return r;
        }

        public static float Determinant(Matrix4x4 m)
        {
            float s0 = m.m00 * m.m11 - m.m10 * m.m01;
            float s1 = m.m00 * m.m12 - m.m10 * m.m02;
            float s2 = m.m00 * m.m13 - m.m10 * m.m03;
            float s3 = m.m01 * m.m12 - m.m11 * m.m02;
            float s4 = m.m01 * m.m13 - m.m11 * m.m03;
            float s5 = m.m02 * m.m13 - m.m12 * m.m03;
            float c5 = m.m22 * m.m33 - m.m32 * m.m23;
            float c4 = m.m21 * m.m33 - m.m31 * m.m23;
            float c3 = m.m21 * m.m32 - m.m31 * m.m22;
            float c2 = m.m20 * m.m33 - m.m30 * m.m23;
            float c1 = m.m20 * m.m32 - m.m30 * m.m22;
            float c0 = m.m20 * m.m31 - m.m30 * m.m21;
            return s0 * c5 - s1 * c4 + s2 * c3 + s3 * c2 - s4 * c1 + s5 * c0;
        }

        public static bool operator ==(Matrix4x4 lhs, Matrix4x4 rhs)
        {
            for (int i = 0; i < 16; i++)
                if (lhs[i] != rhs[i]) return false;
            return true;
        }

        public static bool operator !=(Matrix4x4 lhs, Matrix4x4 rhs) { return !(lhs == rhs); }

        public override bool Equals(object other)
        {
            if (!(other is Matrix4x4)) return false;
            return this == (Matrix4x4)other;
        }

        public override int GetHashCode()
        {
            return m00.GetHashCode() ^ (m01.GetHashCode() << 1) ^ (m02.GetHashCode() >> 1) ^ (m03.GetHashCode() >> 2)
                 ^ (m10.GetHashCode() << 2) ^ (m33.GetHashCode() >> 3);
        }

        public override string ToString()
        {
            return string.Format("{0:F5}\t{1:F5}\t{2:F5}\t{3:F5}\n{4:F5}\t{5:F5}\t{6:F5}\t{7:F5}\n{8:F5}\t{9:F5}\t{10:F5}\t{11:F5}\n{12:F5}\t{13:F5}\t{14:F5}\t{15:F5}\n",
                m00, m01, m02, m03, m10, m11, m12, m13, m20, m21, m22, m23, m30, m31, m32, m33);
        }
    }
}
