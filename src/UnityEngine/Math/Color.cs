// UnityEngine shim: Color and Color32 (documented Unity API semantics).
using System;

namespace UnityEngine
{
    public struct Color
    {
        public float r;
        public float g;
        public float b;
        public float a;

        public Color(float r, float g, float b, float a) { this.r = r; this.g = g; this.b = b; this.a = a; }
        public Color(float r, float g, float b) { this.r = r; this.g = g; this.b = b; this.a = 1f; }

        public float this[int index]
        {
            get
            {
                switch (index)
                {
                    case 0: return r;
                    case 1: return g;
                    case 2: return b;
                    case 3: return a;
                    default: throw new IndexOutOfRangeException("Invalid Color index!");
                }
            }
            set
            {
                switch (index)
                {
                    case 0: r = value; break;
                    case 1: g = value; break;
                    case 2: b = value; break;
                    case 3: a = value; break;
                    default: throw new IndexOutOfRangeException("Invalid Color index!");
                }
            }
        }

        public void Set(float newR, float newG, float newB, float newA) { r = newR; g = newG; b = newB; a = newA; }

        public static Color red { get { return new Color(1f, 0f, 0f, 1f); } }
        public static Color green { get { return new Color(0f, 1f, 0f, 1f); } }
        public static Color blue { get { return new Color(0f, 0f, 1f, 1f); } }
        public static Color white { get { return new Color(1f, 1f, 1f, 1f); } }
        public static Color black { get { return new Color(0f, 0f, 0f, 1f); } }
        public static Color yellow { get { return new Color(1f, 0.9568627f, 0.01568628f, 1f); } }
        public static Color cyan { get { return new Color(0f, 1f, 1f, 1f); } }
        public static Color magenta { get { return new Color(1f, 0f, 1f, 1f); } }
        public static Color gray { get { return new Color(0.5f, 0.5f, 0.5f, 1f); } }
        public static Color grey { get { return new Color(0.5f, 0.5f, 0.5f, 1f); } }
        public static Color clear { get { return new Color(0f, 0f, 0f, 0f); } }

        public float grayscale { get { return 0.299f * r + 0.587f * g + 0.114f * b; } }
        public float maxColorComponent { get { return Mathf.Max(Mathf.Max(r, g), b); } }

        public Color linear
        {
            get { return new Color(Mathf.GammaToLinearSpace(r), Mathf.GammaToLinearSpace(g), Mathf.GammaToLinearSpace(b), a); }
        }

        public Color gamma
        {
            get { return new Color(Mathf.LinearToGammaSpace(r), Mathf.LinearToGammaSpace(g), Mathf.LinearToGammaSpace(b), a); }
        }

        public static Color Lerp(Color a, Color b, float t)
        {
            t = Mathf.Clamp01(t);
            return LerpUnclamped(a, b, t);
        }

        public static Color LerpUnclamped(Color a, Color b, float t)
        {
            return new Color(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t, a.a + (b.a - a.a) * t);
        }

        public static void RGBToHSV(Color rgbColor, out float H, out float S, out float V)
        {
            float r = rgbColor.r, g = rgbColor.g, b = rgbColor.b;
            float max = Mathf.Max(r, Mathf.Max(g, b));
            float min = Mathf.Min(r, Mathf.Min(g, b));
            float delta = max - min;
            V = max;
            S = max == 0f ? 0f : delta / max;
            if (delta == 0f)
            {
                H = 0f;
                return;
            }
            float h;
            if (r == max) h = (g - b) / delta;
            else if (g == max) h = 2f + (b - r) / delta;
            else h = 4f + (r - g) / delta;
            h /= 6f;
            if (h < 0f) h += 1f;
            H = h;
        }

        public static Color HSVToRGB(float H, float S, float V)
        {
            return HSVToRGB(H, S, V, true);
        }

        public static Color HSVToRGB(float H, float S, float V, bool hdr)
        {
            if (S == 0f) return new Color(V, V, V, 1f);
            if (V == 0f) return new Color(0f, 0f, 0f, 1f);
            float h = H - (float)Math.Floor(H);
            h *= 6f;
            int i = (int)Math.Floor(h);
            float f = h - i;
            float p = V * (1f - S);
            float q = V * (1f - S * f);
            float t = V * (1f - S * (1f - f));
            switch (i)
            {
                case 0: return new Color(V, t, p, 1f);
                case 1: return new Color(q, V, p, 1f);
                case 2: return new Color(p, V, t, 1f);
                case 3: return new Color(p, q, V, 1f);
                case 4: return new Color(t, p, V, 1f);
                default: return new Color(V, p, q, 1f);
            }
        }

        public static Color operator +(Color a, Color b) { return new Color(a.r + b.r, a.g + b.g, a.b + b.b, a.a + b.a); }
        public static Color operator -(Color a, Color b) { return new Color(a.r - b.r, a.g - b.g, a.b - b.b, a.a - b.a); }
        public static Color operator *(Color a, Color b) { return new Color(a.r * b.r, a.g * b.g, a.b * b.b, a.a * b.a); }
        public static Color operator *(Color a, float s) { return new Color(a.r * s, a.g * s, a.b * s, a.a * s); }
        public static Color operator *(float s, Color a) { return new Color(a.r * s, a.g * s, a.b * s, a.a * s); }
        public static Color operator /(Color a, float s) { return new Color(a.r / s, a.g / s, a.b / s, a.a / s); }

        public static bool operator ==(Color lhs, Color rhs)
        {
            Vector4 d = (Vector4)lhs - (Vector4)rhs;
            return Vector4.Dot(d, d) < 9.99999944E-11f;
        }

        public static bool operator !=(Color lhs, Color rhs) { return !(lhs == rhs); }

        public static implicit operator Vector4(Color c) { return new Vector4(c.r, c.g, c.b, c.a); }
        public static implicit operator Color(Vector4 v) { return new Color(v.x, v.y, v.z, v.w); }

        public override bool Equals(object other)
        {
            if (!(other is Color)) return false;
            Color rhs = (Color)other;
            return r == rhs.r && g == rhs.g && b == rhs.b && a == rhs.a;
        }

        public override int GetHashCode()
        {
            return r.GetHashCode() ^ (g.GetHashCode() << 2) ^ (b.GetHashCode() >> 2) ^ (a.GetHashCode() >> 1);
        }

        public override string ToString() { return string.Format("RGBA({0:F3}, {1:F3}, {2:F3}, {3:F3})", r, g, b, a); }

        public string ToString(string format)
        {
            return string.Format("RGBA({0}, {1}, {2}, {3})", r.ToString(format), g.ToString(format), b.ToString(format), a.ToString(format));
        }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit, Size = 4)]
    public partial struct Color32
    {
        // Both era spellings address the same packed RGBA channels.
        [System.Runtime.InteropServices.FieldOffset(0)] public byte r;
        [System.Runtime.InteropServices.FieldOffset(1)] public byte g;
        [System.Runtime.InteropServices.FieldOffset(2)] public byte b;
        [System.Runtime.InteropServices.FieldOffset(3)] public byte a;
        [System.Runtime.InteropServices.FieldOffset(0)] public byte red;
        [System.Runtime.InteropServices.FieldOffset(1)] public byte green;
        [System.Runtime.InteropServices.FieldOffset(2)] public byte blue;
        [System.Runtime.InteropServices.FieldOffset(3)] public byte alpha;

        public Color32(byte r, byte g, byte b, byte a) { this.r = r; this.g = g; this.b = b; this.a = a; }

        /// <summary>
        /// Unity binds this conversion on Color32 (game MemberRef: Color32.op_Implicit(Color)). Each channel is clamped to [0,1]
        /// and rounded to the nearest byte. UNVERIFIED: rounding mode (the engine may truncate).
        /// </summary>
        public static implicit operator Color32(Color c)
        {
            return new Color32(ToByte(c.r), ToByte(c.g), ToByte(c.b), ToByte(c.a));
        }

        private static byte ToByte(float f)
        {
            return (byte)Mathf.Clamp(Mathf.RoundToInt(f * 255f), 0, 255);
        }

        /// <summary>Unity binds this conversion on Color32 (game MemberRef: Color32.op_Implicit(Color32) : Color).</summary>
        public static implicit operator Color(Color32 c)
        {
            return new Color(c.r / 255f, c.g / 255f, c.b / 255f, c.a / 255f);
        }

        public void Set(byte newR, byte newG, byte newB, byte newA) { r = newR; g = newG; b = newB; a = newA; }

        public static Color32 Lerp(Color32 a, Color32 b, float t)
        {
            t = Mathf.Clamp01(t);
            return new Color32(
                (byte)(a.r + (b.r - a.r) * t),
                (byte)(a.g + (b.g - a.g) * t),
                (byte)(a.b + (b.b - a.b) * t),
                (byte)(a.a + (b.a - a.a) * t));
        }

        public static Color32 LerpUnclamped(Color32 a, Color32 b, float t)
        {
            return Lerp(a, b, t);
        }

        // Color <-> Color32 implicit conversions are declared on Color (single definition).

        public override bool Equals(object other)
        {
            if (!(other is Color32)) return false;
            Color32 rhs = (Color32)other;
            return r == rhs.r && g == rhs.g && b == rhs.b && a == rhs.a;
        }

        public override int GetHashCode()
        {
            return r.GetHashCode() ^ (g.GetHashCode() << 8) ^ (b.GetHashCode() << 16) ^ (a.GetHashCode() << 24);
        }

        public override string ToString() { return string.Format("RGBA({0}, {1}, {2}, {3})", r, g, b, a); }
    }
}
