// UnityEngine shim: Rect, Bounds, Ray, Plane (documented Unity API semantics).
using System;

namespace UnityEngine
{
    public partial struct Rect
    {
        private float m_XMin;
        private float m_YMin;
        private float m_Width;
        private float m_Height;

        public Rect(float left, float top, float width, float height)
        {
            m_XMin = left; m_YMin = top; m_Width = width; m_Height = height;
        }

        public Rect(Vector2 position, Vector2 size)
        {
            m_XMin = position.x; m_YMin = position.y; m_Width = size.x; m_Height = size.y;
        }

        public Rect(Rect source)
        {
            m_XMin = source.m_XMin; m_YMin = source.m_YMin; m_Width = source.m_Width; m_Height = source.m_Height;
        }

        public static Rect MinMaxRect(float xmin, float ymin, float xmax, float ymax)
        {
            return new Rect(xmin, ymin, xmax - xmin, ymax - ymin);
        }

        public void Set(float left, float top, float width, float height)
        {
            m_XMin = left; m_YMin = top; m_Width = width; m_Height = height;
        }

        public float x { get { return m_XMin; } set { m_XMin = value; } }
        public float y { get { return m_YMin; } set { m_YMin = value; } }

        public Vector2 position
        {
            get { return new Vector2(m_XMin, m_YMin); }
            set { m_XMin = value.x; m_YMin = value.y; }
        }

        public Vector2 center
        {
            get { return new Vector2(m_XMin + m_Width / 2f, m_YMin + m_Height / 2f); }
            set { m_XMin = value.x - m_Width / 2f; m_YMin = value.y - m_Height / 2f; }
        }

        public Vector2 min
        {
            get { return new Vector2(xMin, yMin); }
            set { xMin = value.x; yMin = value.y; }
        }

        public Vector2 max
        {
            get { return new Vector2(xMax, yMax); }
            set { xMax = value.x; yMax = value.y; }
        }

        public float width { get { return m_Width; } set { m_Width = value; } }
        public float height { get { return m_Height; } set { m_Height = value; } }

        public Vector2 size
        {
            get { return new Vector2(m_Width, m_Height); }
            set { m_Width = value.x; m_Height = value.y; }
        }

        public float xMin
        {
            get { return m_XMin; }
            set
            {
                float oldXMax = xMax;
                m_XMin = value;
                m_Width = oldXMax - m_XMin;
            }
        }

        public float yMin
        {
            get { return m_YMin; }
            set
            {
                float oldYMax = yMax;
                m_YMin = value;
                m_Height = oldYMax - m_YMin;
            }
        }

        public float xMax
        {
            get { return m_Width + m_XMin; }
            set { m_Width = value - m_XMin; }
        }

        public float yMax
        {
            get { return m_Height + m_YMin; }
            set { m_Height = value - m_YMin; }
        }

        // Edge shorthands. Not in the current ScriptReference property table; the game bundles that call
        // Rect.get_top() come from an older API. UNVERIFIED: top/bottom are taken as yMin/yMax (GUI space,
        // y increasing downwards) and left/right as xMin/xMax, with the same resize-the-opposite-edge setters.
        public float left
        {
            get { return xMin; }
            set { xMin = value; }
        }

        public float right
        {
            get { return xMax; }
            set { xMax = value; }
        }

        public float top
        {
            get { return yMin; }
            set { yMin = value; }
        }

        public float bottom
        {
            get { return yMax; }
            set { yMax = value; }
        }

        public bool Contains(Vector2 point)
        {
            return point.x >= xMin && point.x < xMax && point.y >= yMin && point.y < yMax;
        }

        public bool Contains(Vector3 point)
        {
            return Contains(new Vector2(point.x, point.y));
        }

        public bool Contains(Vector3 point, bool allowInverse)
        {
            if (!allowInverse) return Contains(point);
            bool xOk = (width < 0f) ? (point.x <= xMin && point.x > xMax) : (point.x >= xMin && point.x < xMax);
            bool yOk = (height < 0f) ? (point.y <= yMin && point.y > yMax) : (point.y >= yMin && point.y < yMax);
            return xOk && yOk;
        }

        public bool Overlaps(Rect other)
        {
            return other.xMax > xMin && other.xMin < xMax && other.yMax > yMin && other.yMin < yMax;
        }

        public bool Overlaps(Rect other, bool allowInverse)
        {
            Rect self = this;
            if (allowInverse)
            {
                self = Normalize(self);
                other = Normalize(other);
            }
            return self.Overlaps(other);
        }

        private static Rect Normalize(Rect r)
        {
            if (r.width < 0f) { r.x += r.width; r.width = -r.width; }
            if (r.height < 0f) { r.y += r.height; r.height = -r.height; }
            return r;
        }

        public static Vector2 NormalizedToPoint(Rect rectangle, Vector2 normalizedRectCoordinates)
        {
            return new Vector2(
                Mathf.Lerp(rectangle.x, rectangle.x + rectangle.width, normalizedRectCoordinates.x),
                Mathf.Lerp(rectangle.y, rectangle.y + rectangle.height, normalizedRectCoordinates.y));
        }

        public static Vector2 PointToNormalized(Rect rectangle, Vector2 point)
        {
            return new Vector2(
                Mathf.InverseLerp(rectangle.x, rectangle.x + rectangle.width, point.x),
                Mathf.InverseLerp(rectangle.y, rectangle.y + rectangle.height, point.y));
        }

        public static bool operator ==(Rect lhs, Rect rhs)
        {
            return lhs.x == rhs.x && lhs.y == rhs.y && lhs.width == rhs.width && lhs.height == rhs.height;
        }

        public static bool operator !=(Rect lhs, Rect rhs) { return !(lhs == rhs); }

        public override bool Equals(object other)
        {
            if (!(other is Rect)) return false;
            return this == (Rect)other;
        }

        public override int GetHashCode()
        {
            return x.GetHashCode() ^ (width.GetHashCode() << 2) ^ (y.GetHashCode() >> 2) ^ (height.GetHashCode() >> 1);
        }

        public override string ToString()
        {
            return string.Format("(x:{0:F2}, y:{1:F2}, width:{2:F2}, height:{3:F2})", x, y, width, height);
        }
    }

    public struct Bounds
    {
        private Vector3 m_Center;
        private Vector3 m_Extents;

        public Bounds(Vector3 center, Vector3 size)
        {
            m_Center = center;
            m_Extents = size * 0.5f;
        }

        public Vector3 center { get { return m_Center; } set { m_Center = value; } }

        public Vector3 extents { get { return m_Extents; } set { m_Extents = value; } }

        public Vector3 size { get { return m_Extents * 2f; } set { m_Extents = value * 0.5f; } }

        public Vector3 min { get { return m_Center - m_Extents; } set { SetMinMax(value, max); } }

        public Vector3 max { get { return m_Center + m_Extents; } set { SetMinMax(min, value); } }

        public void SetMinMax(Vector3 min, Vector3 max)
        {
            m_Extents = (max - min) * 0.5f;
            m_Center = min + m_Extents;
        }

        public void SetMinMax(Vector3 min, Vector3 max, bool unused)
        {
            SetMinMax(min, max);
        }

        public void Encapsulate(Vector3 point)
        {
            SetMinMax(Vector3.Min(min, point), Vector3.Max(max, point));
        }

        public void Encapsulate(Bounds bounds)
        {
            Encapsulate(bounds.center - bounds.extents);
            Encapsulate(bounds.center + bounds.extents);
        }

        public void Expand(float amount)
        {
            amount *= 0.5f;
            m_Extents += new Vector3(amount, amount, amount);
        }

        public void Expand(Vector3 amount)
        {
            m_Extents += amount * 0.5f;
        }

        public void Translate(Vector3 amount)
        {
            m_Center += amount;
        }

        public bool Contains(Vector3 point)
        {
            return point.x >= min.x && point.x <= max.x
                && point.y >= min.y && point.y <= max.y
                && point.z >= min.z && point.z <= max.z;
        }

        public bool Intersects(Bounds bounds)
        {
            return min.x <= bounds.max.x && max.x >= bounds.min.x
                && min.y <= bounds.max.y && max.y >= bounds.min.y
                && min.z <= bounds.max.z && max.z >= bounds.min.z;
        }

        public Vector3 ClosestPoint(Vector3 point)
        {
            return new Vector3(
                Mathf.Clamp(point.x, min.x, max.x),
                Mathf.Clamp(point.y, min.y, max.y),
                Mathf.Clamp(point.z, min.z, max.z));
        }

        public float SqrDistance(Vector3 point)
        {
            Vector3 p = ClosestPoint(point) - point;
            return p.sqrMagnitude;
        }

        public bool IntersectRay(Ray ray)
        {
            float dist;
            return IntersectRay(ray, out dist);
        }

        public bool IntersectRay(Ray ray, out float distance)
        {
            float tmin = float.NegativeInfinity, tmax = float.PositiveInfinity;
            Vector3 o = ray.origin, d = ray.direction, lo = min, hi = max;
            for (int i = 0; i < 3; i++)
            {
                float oi = o[i], di = d[i], lb = lo[i], hb = hi[i];
                if (Math.Abs(di) < 1e-12f)
                {
                    if (oi < lb || oi > hb) { distance = 0f; return false; }
                    continue;
                }
                float t1 = (lb - oi) / di;
                float t2 = (hb - oi) / di;
                if (t1 > t2) { float tmp = t1; t1 = t2; t2 = tmp; }
                if (t1 > tmin) tmin = t1;
                if (t2 < tmax) tmax = t2;
                if (tmin > tmax) { distance = 0f; return false; }
            }
            distance = tmin >= 0f ? tmin : tmax;
            return tmax >= 0f;
        }

        public static bool operator ==(Bounds lhs, Bounds rhs)
        {
            return lhs.center == rhs.center && lhs.extents == rhs.extents;
        }

        public static bool operator !=(Bounds lhs, Bounds rhs) { return !(lhs == rhs); }

        public override bool Equals(object other)
        {
            if (!(other is Bounds)) return false;
            return this == (Bounds)other;
        }

        public override int GetHashCode()
        {
            return center.GetHashCode() ^ (extents.GetHashCode() << 2);
        }

        public override string ToString()
        {
            return string.Format("Center: {0}, Extents: {1}", center, extents);
        }
    }

    public struct Ray
    {
        private Vector3 m_Origin;
        private Vector3 m_Direction;

        public Ray(Vector3 origin, Vector3 direction)
        {
            m_Origin = origin;
            m_Direction = direction.normalized;
        }

        public Vector3 origin { get { return m_Origin; } set { m_Origin = value; } }

        public Vector3 direction { get { return m_Direction; } set { m_Direction = value.normalized; } }

        public Vector3 GetPoint(float distance)
        {
            return m_Origin + m_Direction * distance;
        }

        public override bool Equals(object other)
        {
            if (!(other is Ray)) return false;
            Ray rhs = (Ray)other;
            return m_Origin == rhs.m_Origin && m_Direction == rhs.m_Direction;
        }

        public override int GetHashCode()
        {
            return m_Origin.GetHashCode() ^ (m_Direction.GetHashCode() << 2);
        }

        public override string ToString()
        {
            return string.Format("Origin: {0}, Dir: {1}", m_Origin, m_Direction);
        }
    }

    public struct Plane
    {
        private Vector3 m_Normal;
        private float m_Distance;

        // Plane through inPoint with the given normal.
        public Plane(Vector3 inNormal, Vector3 inPoint)
        {
            m_Normal = inNormal.normalized;
            m_Distance = -Vector3.Dot(m_Normal, inPoint);
        }

        // Plane through three points (counter-clockwise order defines the normal).
        public Plane(Vector3 a, Vector3 b, Vector3 c)
        {
            m_Normal = Vector3.Cross(b - a, c - a).normalized;
            m_Distance = -Vector3.Dot(m_Normal, a);
        }

        public Plane(Vector3 inNormal, float d)
        {
            m_Normal = inNormal.normalized;
            m_Distance = d;
        }

        public Vector3 normal { get { return m_Normal; } set { m_Normal = value; } }

        public float distance { get { return m_Distance; } set { m_Distance = value; } }

        public void SetNormalAndPosition(Vector3 inNormal, Vector3 inPoint)
        {
            m_Normal = inNormal.normalized;
            m_Distance = -Vector3.Dot(m_Normal, inPoint);
        }

        public void Set3Points(Vector3 a, Vector3 b, Vector3 c)
        {
            this = new Plane(a, b, c);
        }

        public void Flip()
        {
            m_Normal = -m_Normal;
            m_Distance = -m_Distance;
        }

        public void Translate(Vector3 translation)
        {
            m_Distance += Vector3.Dot(m_Normal, translation);
        }

        public Vector3 ClosestPointOnPlane(Vector3 point)
        {
            float d = Vector3.Dot(m_Normal, point) + m_Distance;
            return point - m_Normal * d;
        }

        public float GetDistanceToPoint(Vector3 point)
        {
            return Vector3.Dot(m_Normal, point) + m_Distance;
        }

        public bool GetSide(Vector3 inPt)
        {
            return GetDistanceToPoint(inPt) > 0f;
        }

        public bool SameSide(Vector3 inPt0, Vector3 inPt1)
        {
            float d0 = GetDistanceToPoint(inPt0);
            float d1 = GetDistanceToPoint(inPt1);
            return (d0 > 0f && d1 > 0f) || (d0 <= 0f && d1 <= 0f);
        }

        // Matches the game's MemberRef: bool Raycast(Ray, ref float).
        public bool Raycast(Ray ray, ref float enter)
        {
            float vdot = Vector3.Dot(ray.direction, m_Normal);
            float ndist = -Vector3.Dot(ray.origin, m_Normal) - m_Distance;
            if (Math.Abs(vdot) < 1e-12f)
            {
                enter = 0f;
                return false;
            }
            float t = ndist / vdot;
            enter = t;
            return t >= 0f;
        }

        public override bool Equals(object other)
        {
            if (!(other is Plane)) return false;
            Plane rhs = (Plane)other;
            return m_Normal == rhs.m_Normal && m_Distance == rhs.m_Distance;
        }

        public override int GetHashCode()
        {
            return m_Normal.GetHashCode() ^ (m_Distance.GetHashCode() << 2);
        }

        public override string ToString()
        {
            return string.Format("(normal:{0}, distance:{1:F2})", m_Normal, m_Distance);
        }
    }
}
