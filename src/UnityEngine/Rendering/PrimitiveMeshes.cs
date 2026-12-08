// UnityEngine shim: procedural fallback primitive meshes (Cube, Quad, Plane, Sphere,
// Cylinder, Capsule) with positions, outward normals, UVs, and triangle indices matching Unity's
// standard primitive dimensions (unit cube/quad/sphere, 10x10 plane, height-2 cylinder/capsule).

using System;
using System.Collections.Generic;

namespace UnityEngine
{
    internal static class PrimitiveMeshes
    {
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

        private static Mesh CreateQuad()
        {
            Mesh m = new Mesh { name = "Quad" };
            m.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3( 0.5f, -0.5f, 0f),
                new Vector3(-0.5f,  0.5f, 0f),
                new Vector3( 0.5f,  0.5f, 0f),
            };
            m.normals = new[]
            {
                new Vector3(0f, 0f, -1f),
                new Vector3(0f, 0f, -1f),
                new Vector3(0f, 0f, -1f),
                new Vector3(0f, 0f, -1f),
            };
            m.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
            };
            m.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            m.RecalculateBounds();
            return m;
        }

        private static Mesh CreateCube()
        {
            const float h = 0.5f;
            Vector3[] verts =
            {
                // Front (-Z)
                new Vector3(-h, -h, -h), new Vector3(-h,  h, -h), new Vector3( h,  h, -h), new Vector3( h, -h, -h),
                // Back (+Z)
                new Vector3( h, -h,  h), new Vector3( h,  h,  h), new Vector3(-h,  h,  h), new Vector3(-h, -h,  h),
                // Left (-X)
                new Vector3(-h, -h,  h), new Vector3(-h,  h,  h), new Vector3(-h,  h, -h), new Vector3(-h, -h, -h),
                // Right (+X)
                new Vector3( h, -h, -h), new Vector3( h,  h, -h), new Vector3( h,  h,  h), new Vector3( h, -h,  h),
                // Top (+Y)
                new Vector3(-h,  h, -h), new Vector3(-h,  h,  h), new Vector3( h,  h,  h), new Vector3( h,  h, -h),
                // Bottom (-Y)
                new Vector3(-h, -h,  h), new Vector3(-h, -h, -h), new Vector3( h, -h, -h), new Vector3( h, -h,  h),
            };
            Vector3[] faceNormals =
            {
                new Vector3( 0f,  0f, -1f),
                new Vector3( 0f,  0f,  1f),
                new Vector3(-1f,  0f,  0f),
                new Vector3( 1f,  0f,  0f),
                new Vector3( 0f,  1f,  0f),
                new Vector3( 0f, -1f,  0f),
            };
            Vector3[] normals = new Vector3[24];
            Vector2[] uvs = new Vector2[24];
            int[] tris = new int[36];
            for (int f = 0; f < 6; f++)
            {
                int v = f * 4;
                int t = f * 6;
                normals[v] = normals[v + 1] = normals[v + 2] = normals[v + 3] = faceNormals[f];
                uvs[v] = new Vector2(0f, 0f);
                uvs[v + 1] = new Vector2(0f, 1f);
                uvs[v + 2] = new Vector2(1f, 1f);
                uvs[v + 3] = new Vector2(1f, 0f);
                tris[t] = v; tris[t + 1] = v + 1; tris[t + 2] = v + 2;
                tris[t + 3] = v; tris[t + 4] = v + 2; tris[t + 5] = v + 3;
            }

            Mesh m = new Mesh { name = "Cube" };
            m.vertices = verts;
            m.normals = normals;
            m.uv = uvs;
            m.triangles = tris;
            m.RecalculateBounds();
            return m;
        }

        private static Mesh CreatePlane()
        {
            const int segs = 10;
            const float size = 10f;
            int cols = segs + 1;
            Vector3[] verts = new Vector3[cols * cols];
            Vector3[] normals = new Vector3[verts.Length];
            Vector2[] uvs = new Vector2[verts.Length];
            int[] tris = new int[segs * segs * 6];

            int vi = 0;
            for (int z = 0; z <= segs; z++)
            {
                float vz = (float)z / segs;
                float pz = (vz - 0.5f) * size;
                for (int x = 0; x <= segs; x++)
                {
                    float vx = (float)x / segs;
                    float px = (vx - 0.5f) * size;
                    verts[vi] = new Vector3(px, 0f, pz);
                    normals[vi] = new Vector3(0f, 1f, 0f);
                    uvs[vi] = new Vector2(vx, vz);
                    vi++;
                }
            }

            int ti = 0;
            for (int z = 0; z < segs; z++)
            {
                for (int x = 0; x < segs; x++)
                {
                    int a = z * cols + x;
                    int b = a + 1;
                    int c = a + cols;
                    int d = c + 1;
                    tris[ti++] = a; tris[ti++] = c; tris[ti++] = b;
                    tris[ti++] = b; tris[ti++] = c; tris[ti++] = d;
                }
            }

            Mesh m = new Mesh { name = "Plane" };
            m.vertices = verts;
            m.normals = normals;
            m.uv = uvs;
            m.triangles = tris;
            m.RecalculateBounds();
            return m;
        }

        private static Mesh CreateSphere()
        {
            const int rings = 16;
            const int sectors = 24;
            const float radius = 0.5f;
            List<Vector3> verts = new List<Vector3>();
            List<Vector3> normals = new List<Vector3>();
            List<Vector2> uvs = new List<Vector2>();
            List<int> tris = new List<int>();

            for (int r = 0; r <= rings; r++)
            {
                float v = (float)r / rings;
                float phi = v * (float)Math.PI;
                float sinPhi = (float)Math.Sin(phi);
                float cosPhi = (float)Math.Cos(phi);
                for (int s = 0; s <= sectors; s++)
                {
                    float u = (float)s / sectors;
                    float theta = u * 2f * (float)Math.PI;
                    float nx = (float)Math.Cos(theta) * sinPhi;
                    float ny = cosPhi;
                    float nz = (float)Math.Sin(theta) * sinPhi;
                    normals.Add(new Vector3(nx, ny, nz));
                    verts.Add(new Vector3(nx * radius, ny * radius, nz * radius));
                    uvs.Add(new Vector2(u, 1f - v));
                }
            }

            int stride = sectors + 1;
            for (int r = 0; r < rings; r++)
            {
                for (int s = 0; s < sectors; s++)
                {
                    int a = r * stride + s;
                    int b = a + 1;
                    int c = a + stride;
                    int d = c + 1;
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(b); tris.Add(d); tris.Add(c);
                }
            }

            Mesh m = new Mesh { name = "Sphere" };
            m.vertices = verts.ToArray();
            m.normals = normals.ToArray();
            m.uv = uvs.ToArray();
            m.triangles = tris.ToArray();
            m.RecalculateBounds();
            return m;
        }

        private static Mesh CreateCylinder()
        {
            const int sectors = 20;
            const float radius = 0.5f;
            const float halfH = 1f;
            List<Vector3> verts = new List<Vector3>();
            List<Vector3> normals = new List<Vector3>();
            List<Vector2> uvs = new List<Vector2>();
            List<int> tris = new List<int>();

            // Side wall
            for (int row = 0; row <= 1; row++)
            {
                float y = row == 0 ? -halfH : halfH;
                for (int s = 0; s <= sectors; s++)
                {
                    float u = (float)s / sectors;
                    float theta = u * 2f * (float)Math.PI;
                    float nx = (float)Math.Cos(theta);
                    float nz = (float)Math.Sin(theta);
                    verts.Add(new Vector3(nx * radius, y, nz * radius));
                    normals.Add(new Vector3(nx, 0f, nz));
                    uvs.Add(new Vector2(u, row));
                }
            }
            int stride = sectors + 1;
            for (int s = 0; s < sectors; s++)
            {
                int a = s;
                int b = s + 1;
                int c = stride + s;
                int d = stride + s + 1;
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(b); tris.Add(c); tris.Add(d);
            }

            // Top cap (+Y) and bottom cap (-Y)
            AddCap(verts, normals, uvs, tris, sectors, radius, halfH, 1f);
            AddCap(verts, normals, uvs, tris, sectors, radius, -halfH, -1f);

            Mesh m = new Mesh { name = "Cylinder" };
            m.vertices = verts.ToArray();
            m.normals = normals.ToArray();
            m.uv = uvs.ToArray();
            m.triangles = tris.ToArray();
            m.RecalculateBounds();
            return m;
        }

        private static void AddCap(List<Vector3> verts, List<Vector3> normals, List<Vector2> uvs,
                                   List<int> tris, int sectors, float radius, float y, float normalY)
        {
            int center = verts.Count;
            verts.Add(new Vector3(0f, y, 0f));
            normals.Add(new Vector3(0f, normalY, 0f));
            uvs.Add(new Vector2(0.5f, 0.5f));

            int ringStart = verts.Count;
            for (int s = 0; s <= sectors; s++)
            {
                float theta = (float)s / sectors * 2f * (float)Math.PI;
                float cx = (float)Math.Cos(theta);
                float cz = (float)Math.Sin(theta);
                verts.Add(new Vector3(cx * radius, y, cz * radius));
                normals.Add(new Vector3(0f, normalY, 0f));
                uvs.Add(new Vector2(0.5f + cx * 0.5f, 0.5f + cz * 0.5f));
            }
            for (int s = 0; s < sectors; s++)
            {
                if (normalY > 0f)
                {
                    tris.Add(center); tris.Add(ringStart + s + 1); tris.Add(ringStart + s);
                }
                else
                {
                    tris.Add(center); tris.Add(ringStart + s); tris.Add(ringStart + s + 1);
                }
            }
        }

        private static Mesh CreateCapsule()
        {
            const int hemiRings = 8;
            const int sectors = 20;
            const float radius = 0.5f;
            const float halfCyl = 0.5f; // total height = 2 * halfCyl + 2 * radius = 2.0
            List<Vector3> verts = new List<Vector3>();
            List<Vector3> normals = new List<Vector3>();
            List<Vector2> uvs = new List<Vector2>();
            List<int> tris = new List<int>();

            int totalRings = hemiRings * 2 + 1;
            for (int r = 0; r <= totalRings; r++)
            {
                float y, ringRadius, ny;
                if (r <= hemiRings)
                {
                    // Top hemisphere: phi from 0 (north pole) to pi/2 (equator)
                    float phi = (float)r / hemiRings * ((float)Math.PI * 0.5f);
                    ringRadius = (float)Math.Sin(phi);
                    ny = (float)Math.Cos(phi);
                    y = halfCyl + ny * radius;
                }
                else
                {
                    // Bottom hemisphere: phi from pi/2 (equator) to pi (south pole)
                    float phi = ((float)(r - hemiRings - 1) / hemiRings) * ((float)Math.PI * 0.5f) + ((float)Math.PI * 0.5f);
                    ringRadius = (float)Math.Sin(phi);
                    ny = (float)Math.Cos(phi);
                    y = -halfCyl + ny * radius;
                }

                float v = 1f - (y + halfCyl + radius) / (2f * (halfCyl + radius));
                for (int s = 0; s <= sectors; s++)
                {
                    float u = (float)s / sectors;
                    float theta = u * 2f * (float)Math.PI;
                    float nx = (float)Math.Cos(theta) * ringRadius;
                    float nz = (float)Math.Sin(theta) * ringRadius;
                    normals.Add(new Vector3(nx, ny, nz));
                    verts.Add(new Vector3(nx * radius, y, nz * radius));
                    uvs.Add(new Vector2(u, v));
                }
            }

            int stride = sectors + 1;
            for (int r = 0; r < totalRings; r++)
            {
                for (int s = 0; s < sectors; s++)
                {
                    int a = r * stride + s;
                    int b = a + 1;
                    int c = a + stride;
                    int d = c + 1;
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(b); tris.Add(d); tris.Add(c);
                }
            }

            Mesh m = new Mesh { name = "Capsule" };
            m.vertices = verts.ToArray();
            m.normals = normals.ToArray();
            m.uv = uvs.ToArray();
            m.triangles = tris.ToArray();
            m.RecalculateBounds();
            return m;
        }
    }
}
