#nullable enable

using System;
using System.Collections.Generic;
using Silk.NET.OpenGL;
using UnityEngine;
using GL = Silk.NET.OpenGL.GL;
using Texture = UnityEngine.Texture;

namespace Uwp.Backend.SilkGL;

/// <summary>GPU copy of one submesh: its own VAO (element buffer binding is VAO state) over the shared VBO.</summary>
public readonly struct GpuSubmesh
{
    public GpuSubmesh(uint vao, uint ebo, int indexCount)
    {
        Vao = vao;
        Ebo = ebo;
        IndexCount = indexCount;
    }

    public uint Vao { get; }
    public uint Ebo { get; }
    public int IndexCount { get; }
}

/// <summary>GPU buffers for one shim Mesh plus the fingerprint they were built from.</summary>
public sealed class GpuMesh
{
    internal GpuMesh(uint vbo, GpuSubmesh[] submeshes, object?[] fingerprint)
    {
        Vbo = vbo;
        Submeshes = submeshes;
        Fingerprint = fingerprint;
    }

    public uint Vbo { get; }
    public GpuSubmesh[] Submeshes { get; }
    internal object?[] Fingerprint { get; }
}

/// <summary>
/// Mesh upload cache keyed by shim Mesh instance. Interleaved vertex layout (12 floats):
/// position(0) normal(1) uv(2) color(3). Each submesh gets an index buffer and a VAO.
/// Dirty tracking uses array identity: the shim's Mesh setters store the array passed in, so
/// reassigning vertices/normals/uv/colors/triangles (Unity semantics) re-uploads on the next Get.
/// In-place element edits to an unchanged array are not detected, same as Unity.
/// </summary>
public sealed class GlMeshCache : IDisposable
{
    public const int FloatsPerVertex = 12;

    private readonly GL _gl;
    private readonly Dictionary<int, CacheEntry> _meshes = new Dictionary<int, CacheEntry>();

    private sealed class CacheEntry
    {
        public CacheEntry(Mesh mesh, GpuMesh gpu)
        {
            MeshRef = new WeakReference<Mesh>(mesh);
            Gpu = gpu;
        }

        public WeakReference<Mesh> MeshRef { get; }
        public GpuMesh Gpu { get; }
    }

    public GlMeshCache(GL gl)
    {
        _gl = gl;
    }

    public int Count => _meshes.Count;

    /// <summary>Returns uploaded buffers for the mesh, re-uploading when its data changed.</summary>
    public GpuMesh Get(Mesh mesh)
    {
        if (mesh == null) throw new ArgumentNullException(nameof(mesh));
        int id = mesh.GetInstanceID();
        object?[] fp = Fingerprint(mesh);
        CacheEntry? existing = null;
        if (_meshes.TryGetValue(id, out CacheEntry? entry))
        {
            if (entry.MeshRef.TryGetTarget(out Mesh? target) && ReferenceEquals(target, mesh) && Matches(entry.Gpu.Fingerprint, fp))
                return entry.Gpu;
            existing = entry;
        }

        // Upload replacement before releasing the old entry so a failed upload never leaves deleted handles cached.
        GpuMesh gpu = Upload(mesh, fp);
        _meshes[id] = new CacheEntry(mesh, gpu);
        if (existing != null) Release(existing.Gpu);
        return gpu;
    }

    /// <summary>Returns an entry for a mesh whose vertices are rewritten every frame, skipping the per-frame fingerprint.</summary>
    internal GpuMesh GetDynamic(Mesh mesh, out bool created)
    {
        if (mesh == null) throw new ArgumentNullException(nameof(mesh));
        int id = mesh.GetInstanceID();
        if (_meshes.TryGetValue(id, out CacheEntry? entry)
            && entry.MeshRef.TryGetTarget(out Mesh? target) && ReferenceEquals(target, mesh))
        {
            created = false;
            return entry.Gpu;
        }

        GpuMesh gpu = Upload(mesh, Fingerprint(mesh));
        _meshes[id] = new CacheEntry(mesh, gpu);
        created = true;
        return gpu;
    }

    /// <summary>Forces the next Get to re-upload the mesh.</summary>
    public void Invalidate(Mesh mesh)
    {
        if ((object)mesh == null) return;
        int id = mesh.GetInstanceID();
        if (_meshes.TryGetValue(id, out CacheEntry? entry))
        {
            Release(entry.Gpu);
            _meshes.Remove(id);
        }
    }

    /// <summary>Evicts destroyed or garbage-collected meshes and releases their GPU buffers. Must be called on the GL thread.</summary>
    public int Prune()
    {
        if (_meshes.Count == 0) return 0;
        List<int>? dead = null;
        foreach (KeyValuePair<int, CacheEntry> kv in _meshes)
        {
            if (!kv.Value.MeshRef.TryGetTarget(out Mesh? m) || m.IsDestroyed)
            {
                dead ??= new List<int>();
                dead.Add(kv.Key);
            }
        }
        if (dead == null) return 0;
        foreach (int id in dead)
        {
            Release(_meshes[id].Gpu);
            _meshes.Remove(id);
        }
        return dead.Count;
    }

    public void Dispose()
    {
        foreach (CacheEntry entry in _meshes.Values) Release(entry.Gpu);
        _meshes.Clear();
    }

    /// <summary>Identity fingerprint of the arrays a mesh is uploaded from. Empty arrays count as null.</summary>
    public static object?[] Fingerprint(Mesh mesh)
    {
        int subs = mesh.subMeshCount;
        object?[] fp = new object?[4 + subs];
        fp[0] = NonEmpty(mesh.vertices);
        fp[1] = NonEmpty(mesh.normals);
        fp[2] = NonEmpty(mesh.uv);
        fp[3] = NonEmpty(mesh.colors);
        for (int i = 0; i < subs; i++) fp[4 + i] = NonEmpty(mesh.GetTriangles(i));
        return fp;
    }

    public static bool Matches(object?[] a, object?[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
            if (!ReferenceEquals(a[i], b[i])) return false;
        return true;
    }

    private static object? NonEmpty(Array? array)
    {
        return array == null || array.Length == 0 ? null : array;
    }

    /// <summary>Reused interleaved stream for dynamic (skinned) uploads, so a per-frame refresh allocates nothing.</summary>
    private float[]? _vertexScratch;

    /// <summary>
    /// Re-uploads the vertex stream of an already uploaded mesh into its existing VBO, for CPU-skinned meshes whose
    /// vertex array is mutated in place every frame (issue #191). The layout, index buffers and VAOs do not change.
    /// </summary>
    public void RefreshVertices(GpuMesh gpu, Mesh mesh)
    {
        if (gpu == null) throw new ArgumentNullException(nameof(gpu));
        float[] data = PackVertices(mesh, ref _vertexScratch);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, gpu.Vbo);
        _gl.BufferData<float>(BufferTargetARB.ArrayBuffer, data, BufferUsageARB.DynamicDraw);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, 0);
    }

    /// <summary>
    /// Interleaves position, normal, uv and vertex colour per vertex (FloatsPerVertex floats). A vertex without a
    /// colour is opaque white. Mesh.colors and Mesh.colors32 both land here, so NGUI/Spine tint reaches the GL stream.
    /// </summary>
    internal static float[] PackVertices(Mesh mesh)
    {
        float[]? buffer = null;
        return PackVertices(mesh, ref buffer);
    }

    /// <summary>Packs into <paramref name="buffer"/> when it is large enough, so repeated skinning reuses one stream.</summary>
    internal static float[] PackVertices(Mesh mesh, ref float[]? buffer)
    {
        Vector3[] verts = mesh.vertices;
        int n = verts.Length;
        Vector3[] normals = mesh.normals;
        if (normals.Length != n) normals = ComputeSmoothNormals(mesh, verts);
        Vector2[] uvs = mesh.uv;
        Color[] colors = mesh.colors;

        if (buffer == null || buffer.Length != n * FloatsPerVertex)
        {
            buffer = new float[n * FloatsPerVertex];
        }

        float[] data = buffer;
        for (int i = 0; i < n; i++)
        {
            int o = i * FloatsPerVertex;
            data[o + 0] = verts[i].x;
            data[o + 1] = verts[i].y;
            data[o + 2] = verts[i].z;
            data[o + 3] = normals[i].x;
            data[o + 4] = normals[i].y;
            data[o + 5] = normals[i].z;
            Vector2 uv = i < uvs.Length ? uvs[i] : new Vector2(0f, 0f);
            data[o + 6] = uv.x;
            data[o + 7] = uv.y;
            if (i < colors.Length)
            {
                Color c = colors[i];
                data[o + 8] = c.r;
                data[o + 9] = c.g;
                data[o + 10] = c.b;
                data[o + 11] = c.a;
            }
            else
            {
                data[o + 8] = 1f;
                data[o + 9] = 1f;
                data[o + 10] = 1f;
                data[o + 11] = 1f;
            }
        }
        return data;
    }

    private GpuMesh Upload(Mesh mesh, object?[] fp)
    {
        float[] data = PackVertices(mesh);
        int n = mesh.vertices.Length;

        uint vbo = 0;
        int subCount = mesh.subMeshCount;
        GpuSubmesh[] subs = new GpuSubmesh[subCount];
        int createdSubs = 0;
        uint currentVao = 0;
        uint currentEbo = 0;
        try
        {
            vbo = _gl.GenBuffer();
            _gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);
            _gl.BufferData<float>(BufferTargetARB.ArrayBuffer, data, BufferUsageARB.StaticDraw);
            _gl.BindBuffer(BufferTargetARB.ArrayBuffer, 0);

            for (int s = 0; s < subCount; s++)
            {
                int[] tris = mesh.GetTriangles(s);
                uint[] indices = new uint[tris.Length];
                int count = 0;
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int a = tris[t], b = tris[t + 1], c = tris[t + 2];
                    if ((uint)a >= (uint)n || (uint)b >= (uint)n || (uint)c >= (uint)n) continue;
                    indices[count++] = (uint)a;
                    indices[count++] = (uint)b;
                    indices[count++] = (uint)c;
                }
                Array.Resize(ref indices, count);

                // Core profile requires a VAO to be bound before binding/uploading an ElementArrayBuffer.
                currentVao = _gl.GenVertexArray();
                _gl.BindVertexArray(currentVao);
                _gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);
                SetAttributes();

                currentEbo = _gl.GenBuffer();
                _gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, currentEbo);
                _gl.BufferData<uint>(BufferTargetARB.ElementArrayBuffer, indices, BufferUsageARB.StaticDraw);

                _gl.BindVertexArray(0);
                _gl.BindBuffer(BufferTargetARB.ArrayBuffer, 0);
                _gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, 0);

                subs[s] = new GpuSubmesh(currentVao, currentEbo, count);
                currentVao = 0;
                currentEbo = 0;
                createdSubs = s + 1;
            }
            return new GpuMesh(vbo, subs, fp);
        }
        catch
        {
            _gl.BindVertexArray(0);
            _gl.BindBuffer(BufferTargetARB.ArrayBuffer, 0);
            _gl.BindBuffer(BufferTargetARB.ElementArrayBuffer, 0);
            if (currentVao != 0) _gl.DeleteVertexArray(currentVao);
            if (currentEbo != 0) _gl.DeleteBuffer(currentEbo);
            for (int i = 0; i < createdSubs; i++)
            {
                _gl.DeleteVertexArray(subs[i].Vao);
                _gl.DeleteBuffer(subs[i].Ebo);
            }
            if (vbo != 0) _gl.DeleteBuffer(vbo);
            throw;
        }
    }

    private unsafe void SetAttributes()
    {
        uint stride = FloatsPerVertex * sizeof(float);
        _gl.EnableVertexAttribArray(0);
        _gl.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, stride, (void*)0);
        _gl.EnableVertexAttribArray(1);
        _gl.VertexAttribPointer(1, 3, VertexAttribPointerType.Float, false, stride, (void*)(3 * sizeof(float)));
        _gl.EnableVertexAttribArray(2);
        _gl.VertexAttribPointer(2, 2, VertexAttribPointerType.Float, false, stride, (void*)(6 * sizeof(float)));
        _gl.EnableVertexAttribArray(3);
        _gl.VertexAttribPointer(3, 4, VertexAttribPointerType.Float, false, stride, (void*)(8 * sizeof(float)));
    }

    private void Release(GpuMesh gpu)
    {
        foreach (GpuSubmesh s in gpu.Submeshes)
        {
            uint vao = s.Vao, ebo = s.Ebo;
            _gl.DeleteVertexArray(vao);
            _gl.DeleteBuffer(ebo);
        }
        _gl.DeleteBuffer(gpu.Vbo);
    }

    /// <summary>Area-weighted smooth normals computed on the CPU when a mesh has none (the mesh is not modified).</summary>
    public static Vector3[] ComputeSmoothNormals(Mesh mesh, Vector3[] v)
    {
        float[] nx = new float[v.Length], ny = new float[v.Length], nz = new float[v.Length];
        int subs = mesh.subMeshCount;
        for (int s = 0; s < subs; s++)
        {
            int[] tris = mesh.GetTriangles(s);
            for (int t = 0; t + 2 < tris.Length; t += 3)
            {
                int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                if ((uint)i0 >= (uint)v.Length || (uint)i1 >= (uint)v.Length || (uint)i2 >= (uint)v.Length) continue;
                float ax = v[i1].x - v[i0].x, ay = v[i1].y - v[i0].y, az = v[i1].z - v[i0].z;
                float bx = v[i2].x - v[i0].x, by = v[i2].y - v[i0].y, bz = v[i2].z - v[i0].z;
                float cx = ay * bz - az * by, cy = az * bx - ax * bz, cz = ax * by - ay * bx;
                nx[i0] += cx; ny[i0] += cy; nz[i0] += cz;
                nx[i1] += cx; ny[i1] += cy; nz[i1] += cz;
                nx[i2] += cx; ny[i2] += cy; nz[i2] += cz;
            }
        }
        Vector3[] result = new Vector3[v.Length];
        for (int i = 0; i < v.Length; i++)
        {
            float len = (float)Math.Sqrt(nx[i] * nx[i] + ny[i] * ny[i] + nz[i] * nz[i]);
            result[i] = len > 1e-12f ? new Vector3(nx[i] / len, ny[i] / len, nz[i] / len) : new Vector3(0f, 1f, 0f);
        }
        return result;
    }
}
