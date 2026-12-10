// UnityEngine shim: procedural built-in primitive meshes (Cube, Quad, Plane, Sphere, Cylinder, Capsule).
// Sizes and pivots follow Unity's documented primitives: unit cube, quad and sphere (diameter 1) centred on the
// origin, a 10 x 10 plane in XZ facing +Y, and cylinder/capsule of height 2 and diameter 1 along Y. UV layout follows
// the engine's own primitives: per-face cube UVs, a plane whose UV origin is the (+X, +Z) corner, a 20-sector
// sphere/cylinder/capsule whose U seam sits at 198 degrees (just past -X), cylinder sides spanning V 1/(2pi)..3/(2pi)
// with the caps mapped from the same strip, and capsule hemispheres mapped like a sphere's halves. Triangles are
// clockwise seen from outside (Unity's front faces), checked against the vertex normals as they are emitted.

using System;
using System.Collections.Generic;

namespace UnityEngine
{
    internal static class PrimitiveMeshes
    {
        /// <summary>Sectors around Y for the sphere, cylinder and capsule.</summary>
        internal const int Sectors = 20;

        /// <summary>Latitude steps from pole to pole on the sphere (each step is 1/20 of V).</summary>
        internal const int SphereRings = 20;

        /// <summary>Latitude steps from the equator to the pole on each capsule hemisphere.</summary>
        internal const int HemisphereRings = 10;

        /// <summary>U = 0 lies at this angle (radians, x = cos, z = sin): 198 degrees.</summary>
        private const float SeamAngle = (float)(Math.PI * 1.1);

        private const float CylinderBottomV = (float)(1.0 / (2.0 * Math.PI));
        private const float CylinderTopV = (float)(3.0 / (2.0 * Math.PI));
        private const float CylinderTopCapV = (float)(2.0 / Math.PI);

        internal static Mesh Create(PrimitiveType type)
        {
            switch (type)
            {
                case PrimitiveType.Sphere: return CreateSphere();
                case PrimitiveType.Capsule: return CreateCapsule();
                case PrimitiveType.Cylinder: return CreateCylinder();
                case PrimitiveType.Plane: return CreatePlane();
                case PrimitiveType.Quad: return CreateQuad();
                default: return CreateCube();
            }
        }

        private sealed class Builder
        {
            internal readonly List<Vector3> Vertices = new List<Vector3>();
            internal readonly List<Vector3> Normals = new List<Vector3>();
            internal readonly List<Vector2> Uvs = new List<Vector2>();
            internal readonly List<int> Triangles = new List<int>();

            internal int Add(Vector3 position, Vector3 normal, Vector2 uv)
            {
                Vertices.Add(position);
                Normals.Add(normal);
                Uvs.Add(uv);
                return Vertices.Count - 1;
            }

            /// <summary>Adds a triangle, ordered so it is clockwise seen from the side its normals point to.</summary>
            internal void Triangle(int a, int b, int c)
            {
                Vector3 pa = Vertices[a];
                Vector3 face = Vector3.Cross(Vertices[b] - pa, Vertices[c] - pa);
                Vector3 normal = Normals[a] + Normals[b] + Normals[c];
                if (Vector3.Dot(face, normal) < 0f)
                {
                    int t = b;
                    b = c;
                    c = t;
                }

                Triangles.Add(a);
                Triangles.Add(b);
                Triangles.Add(c);
            }

            /// <summary>Quad a-b-d-c where a,b share one edge and c,d the opposite one (a above c, b above d).</summary>
            internal void Quad(int a, int b, int c, int d)
            {
                Triangle(a, d, b);
                Triangle(a, c, d);
            }

            internal Mesh Build(string name)
            {
                Mesh m = new Mesh { name = name };
                m.vertices = Vertices.ToArray();
                m.normals = Normals.ToArray();
                m.uv = Uvs.ToArray();
                m.triangles = Triangles.ToArray();
                m.RecalculateBounds();
                return m;
            }
        }

        private static Vector3 Radial(float u, float radius, float y)
        {
            double theta = SeamAngle + u * 2.0 * Math.PI;
            return new Vector3((float)Math.Cos(theta) * radius, y, (float)Math.Sin(theta) * radius);
        }

        private static Mesh CreateQuad()
        {
            var b = new Builder();
            Vector3 n = new Vector3(0f, 0f, -1f);
            int v0 = b.Add(new Vector3(-0.5f, -0.5f, 0f), n, new Vector2(0f, 0f));
            int v1 = b.Add(new Vector3(0.5f, -0.5f, 0f), n, new Vector2(1f, 0f));
            int v2 = b.Add(new Vector3(-0.5f, 0.5f, 0f), n, new Vector2(0f, 1f));
            int v3 = b.Add(new Vector3(0.5f, 0.5f, 0f), n, new Vector2(1f, 1f));
            b.Triangle(v0, v2, v1);
            b.Triangle(v2, v3, v1);
            return b.Build("Quad");
        }

        private static Mesh CreateCube()
        {
            // Unity's cube: 24 vertices, four per face, in the engine's order and with its per-face UV orientation.
            var b = new Builder();
            Vector3 P(float x, float y, float z) => new Vector3(x * 0.5f, y * 0.5f, z * 0.5f);
            Vector3 front = new Vector3(0f, 0f, 1f), up = new Vector3(0f, 1f, 0f), back = new Vector3(0f, 0f, -1f);
            Vector3 down = new Vector3(0f, -1f, 0f), left = new Vector3(-1f, 0f, 0f), right = new Vector3(1f, 0f, 0f);
            b.Add(P(1, -1, 1), front, new Vector2(0, 0));    // 0
            b.Add(P(-1, -1, 1), front, new Vector2(1, 0));   // 1
            b.Add(P(1, 1, 1), front, new Vector2(0, 1));     // 2
            b.Add(P(-1, 1, 1), front, new Vector2(1, 1));    // 3
            b.Add(P(1, 1, -1), up, new Vector2(0, 1));       // 4
            b.Add(P(-1, 1, -1), up, new Vector2(1, 1));      // 5
            b.Add(P(1, -1, -1), back, new Vector2(0, 1));    // 6
            b.Add(P(-1, -1, -1), back, new Vector2(1, 1));   // 7
            b.Add(P(1, 1, 1), up, new Vector2(0, 0));        // 8
            b.Add(P(-1, 1, 1), up, new Vector2(1, 0));       // 9
            b.Add(P(1, 1, -1), back, new Vector2(0, 0));     // 10
            b.Add(P(-1, 1, -1), back, new Vector2(1, 0));    // 11
            b.Add(P(1, -1, -1), down, new Vector2(0, 0));    // 12
            b.Add(P(-1, -1, 1), down, new Vector2(1, 1));    // 13
            b.Add(P(-1, -1, -1), down, new Vector2(1, 0));   // 14
            b.Add(P(1, -1, 1), down, new Vector2(0, 1));     // 15
            b.Add(P(-1, -1, 1), left, new Vector2(0, 0));    // 16
            b.Add(P(-1, 1, -1), left, new Vector2(1, 1));    // 17
            b.Add(P(-1, -1, -1), left, new Vector2(1, 0));   // 18
            b.Add(P(-1, 1, 1), left, new Vector2(0, 1));     // 19
            b.Add(P(1, -1, -1), right, new Vector2(0, 0));   // 20
            b.Add(P(1, 1, 1), right, new Vector2(1, 1));     // 21
            b.Add(P(1, -1, 1), right, new Vector2(1, 0));    // 22
            b.Add(P(1, 1, -1), right, new Vector2(0, 1));    // 23
            // Each face as (uv 0,0), (1,0), (0,1), (1,1).
            int[][] faces = { new[] { 0, 1, 2, 3 }, new[] { 8, 9, 4, 5 }, new[] { 10, 11, 6, 7 },
                              new[] { 12, 14, 15, 13 }, new[] { 16, 18, 19, 17 }, new[] { 20, 22, 23, 21 } };
            foreach (int[] f in faces)
            {
                b.Triangle(f[0], f[3], f[1]);
                b.Triangle(f[0], f[2], f[3]);
            }

            return b.Build("Cube");
        }

        private static Mesh CreatePlane()
        {
            // 11 x 11 vertices; rows run from z = +5 to -5 and columns from x = +5 to -5, UV = (column, row) / 10.
            const int segs = 10;
            var b = new Builder();
            Vector3 n = new Vector3(0f, 1f, 0f);
            for (int row = 0; row <= segs; row++)
            {
                for (int col = 0; col <= segs; col++)
                {
                    b.Add(new Vector3(5f - col, 0f, 5f - row), n, new Vector2(col / (float)segs, row / (float)segs));
                }
            }

            for (int row = 0; row < segs; row++)
            {
                for (int col = 0; col < segs; col++)
                {
                    int a = row * (segs + 1) + col;
                    b.Quad(a, a + 1, a + segs + 1, a + segs + 2);
                }
            }

            return b.Build("Plane");
        }

        private static Mesh CreateSphere()
        {
            const float radius = 0.5f;
            var b = new Builder();
            int stride = Sectors + 1;
            int first = 0;
            // Rings 1..19 (V = ring / 20), each with a duplicated seam vertex at U = 1.
            for (int ring = 1; ring < SphereRings; ring++)
            {
                float v = ring / (float)SphereRings;
                double phi = Math.PI * v;
                float y = -(float)Math.Cos(phi) * radius;
                float r = (float)Math.Sin(phi) * radius;
                for (int s = 0; s <= Sectors; s++)
                {
                    float u = s / (float)Sectors;
                    Vector3 p = Radial(u, r, y);
                    int index = b.Add(p, p / radius, new Vector2(u, v));
                    if (ring == 1 && s == 0) first = index;
                }
            }

            for (int ring = 0; ring < SphereRings - 2; ring++)
            {
                for (int s = 0; s < Sectors; s++)
                {
                    int lower = first + ring * stride + s;
                    int upper = lower + stride;
                    b.Quad(upper, upper + 1, lower, lower + 1);
                }
            }

            // Pole fans: one pole vertex per sector, U = 0.5 like the engine's own sphere.
            int top = first + (SphereRings - 2) * stride;
            for (int s = 0; s < Sectors; s++)
            {
                int south = b.Add(new Vector3(0f, -radius, 0f), new Vector3(0f, -1f, 0f), new Vector2(0.5f, 0f));
                b.Triangle(south, first + s, first + s + 1);
                int north = b.Add(new Vector3(0f, radius, 0f), new Vector3(0f, 1f, 0f), new Vector2(0.5f, 1f));
                b.Triangle(north, top + s, top + s + 1);
            }

            return b.Build("Sphere");
        }

        private static Mesh CreateCylinder()
        {
            const float radius = 0.5f;
            const float halfHeight = 1f;
            var b = new Builder();
            int stride = Sectors + 1;

            // Side wall: two rings with outward normals.
            int side = b.Vertices.Count;
            for (int row = 0; row <= 1; row++)
            {
                float y = row == 0 ? -halfHeight : halfHeight;
                float v = row == 0 ? CylinderBottomV : CylinderTopV;
                for (int s = 0; s <= Sectors; s++)
                {
                    float u = s / (float)Sectors;
                    Vector3 p = Radial(u, radius, y);
                    b.Add(p, new Vector3(p.x / radius, 0f, p.z / radius), new Vector2(u, v));
                }
            }

            for (int s = 0; s < Sectors; s++)
            {
                b.Quad(side + stride + s, side + stride + s + 1, side + s, side + s + 1);
            }

            AddCap(b, radius, -halfHeight, -1f, CylinderBottomV, 0f);
            AddCap(b, radius, halfHeight, 1f, CylinderTopV, CylinderTopCapV);
            return b.Build("Cylinder");
        }

        /// <summary>Cap fan; the rim keeps the side wall's UVs and the centre sits at (0.5, <paramref name="centreV"/>).</summary>
        private static void AddCap(Builder b, float radius, float y, float normalY, float rimV, float centreV)
        {
            Vector3 n = new Vector3(0f, normalY, 0f);
            int centre = b.Add(new Vector3(0f, y, 0f), n, new Vector2(0.5f, centreV));
            int rim = b.Vertices.Count;
            for (int s = 0; s <= Sectors; s++)
            {
                float u = s / (float)Sectors;
                b.Add(Radial(u, radius, y), n, new Vector2(u, rimV));
            }

            for (int s = 0; s < Sectors; s++)
            {
                b.Triangle(centre, rim + s, rim + s + 1);
            }
        }

        private static Mesh CreateCapsule()
        {
            const float radius = 0.5f;
            const float halfCylinder = 0.5f; // total height 2 * (halfCylinder + radius) = 2
            var b = new Builder();
            int stride = Sectors + 1;

            // Cylinder band between the hemispheres, mapped like the cylinder primitive's side.
            int band = b.Vertices.Count;
            for (int row = 0; row <= 1; row++)
            {
                float y = row == 0 ? -halfCylinder : halfCylinder;
                float v = row == 0 ? CylinderBottomV : CylinderTopV;
                for (int s = 0; s <= Sectors; s++)
                {
                    float u = s / (float)Sectors;
                    Vector3 p = Radial(u, radius, y);
                    b.Add(p, new Vector3(p.x / radius, 0f, p.z / radius), new Vector2(u, v));
                }
            }

            for (int s = 0; s < Sectors; s++)
            {
                b.Quad(band + stride + s, band + stride + s + 1, band + s, band + s + 1);
            }

            AddHemisphere(b, radius, halfCylinder, 1f);
            AddHemisphere(b, radius, -halfCylinder, -1f);
            return b.Build("Capsule");
        }

        /// <summary>Hemisphere above (<paramref name="sign"/> 1) or below (-1) <paramref name="baseY"/>; V runs 0.5 to 1 or 0.5 to 0.</summary>
        private static void AddHemisphere(Builder b, float radius, float baseY, float sign)
        {
            int stride = Sectors + 1;
            int first = b.Vertices.Count;
            for (int ring = 0; ring < HemisphereRings; ring++)
            {
                double phi = Math.PI * 0.5 * ring / HemisphereRings; // 0 at the equator
                float r = (float)Math.Cos(phi) * radius;
                float dy = (float)Math.Sin(phi) * radius * sign;
                float v = 0.5f + sign * 0.5f * ring / HemisphereRings;
                for (int s = 0; s <= Sectors; s++)
                {
                    float u = s / (float)Sectors;
                    Vector3 p = Radial(u, r, baseY + dy);
                    b.Add(p, new Vector3(p.x, dy, p.z) / radius, new Vector2(u, v));
                }
            }

            for (int ring = 0; ring < HemisphereRings - 1; ring++)
            {
                for (int s = 0; s < Sectors; s++)
                {
                    int a = first + ring * stride + s;
                    int c = a + stride;
                    b.Quad(c, c + 1, a, a + 1);
                }
            }

            int last = first + (HemisphereRings - 1) * stride;
            for (int s = 0; s < Sectors; s++)
            {
                int pole = b.Add(new Vector3(0f, baseY + radius * sign, 0f), new Vector3(0f, sign, 0f),
                    new Vector2(0.5f, sign > 0f ? 1f : 0f));
                b.Triangle(pole, last + s, last + s + 1);
            }
        }
    }
}
