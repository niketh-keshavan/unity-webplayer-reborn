// UnityEngine shim: Mesh data (managed arrays, no GPU upload in M2).
// Array getters return the stored array (no copy), matching the cheap path of Unity's API.

using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public struct BoneWeight
    {
        public float weight0 { get; set; }
        public float weight1 { get; set; }
        public float weight2 { get; set; }
        public float weight3 { get; set; }
        public int boneIndex0 { get; set; }
        public int boneIndex1 { get; set; }
        public int boneIndex2 { get; set; }
        public int boneIndex3 { get; set; }
    }

    public partial class Mesh : Object
    {
        private Vector3[] _vertices = new Vector3[0];
        private Vector3[] _normals;
        private Vector4[] _tangents;
        private Vector2[] _uv;
        private Vector2[] _uv1;
        private Vector2[] _uv2;
        private Color[] _colors;
        private BoneWeight[] _boneWeights = new BoneWeight[0];
        private Matrix4x4[] _bindposes = new Matrix4x4[0];
        private readonly List<int[]> _submeshes = new List<int[]> { new int[0] };
        private readonly Dictionary<int, int[]> _stripSources = new Dictionary<int, int[]>();
        private Bounds _bounds;
        private bool _boundsSet;

        public Mesh()
        {
        }

        public Vector3[] vertices
        {
            get { return _vertices; }
            set { _vertices = value ?? new Vector3[0]; _boundsSet = false; }
        }

        public int vertexCount
        {
            get { return _vertices.Length; }
        }

        public Vector3[] normals
        {
            get { return _normals ?? new Vector3[0]; }
            set { _normals = value; }
        }

        public Vector4[] tangents
        {
            get { return _tangents ?? new Vector4[0]; }
            set { _tangents = value; }
        }

        public Vector2[] uv
        {
            get { return _uv ?? new Vector2[0]; }
            set { _uv = value; }
        }

        public Vector2[] uv1
        {
            get { return _uv1 ?? new Vector2[0]; }
            set { _uv1 = value; }
        }

        public Vector2[] uv2
        {
            get { return _uv2 ?? new Vector2[0]; }
            set { _uv2 = value; }
        }

        public Color[] colors
        {
            get { return _colors ?? new Color[0]; }
            set { _colors = value; }
        }

        /// <summary>
        /// Vertex colours as bytes. Stored as the same Color array as colors (one source of truth): setting converts
        /// to float, getting converts back with rounding to the nearest byte.
        /// </summary>
        public Color32[] colors32
        {
            get
            {
                Color[] src = _colors;
                if (src == null) return new Color32[0];
                Color32[] result = new Color32[src.Length];
                for (int i = 0; i < src.Length; i++) result[i] = src[i];
                return result;
            }
            set
            {
                if (value == null) { _colors = null; return; }
                Color[] dst = new Color[value.Length];
                for (int i = 0; i < value.Length; i++)
                {
                    Color32 c = value[i];
                    dst[i] = new Color(c.r / 255f, c.g / 255f, c.b / 255f, c.a / 255f);
                }
                _colors = dst;
            }
        }

        /// <summary>Unity hint that the mesh changes often. The shim uploads on change regardless, so this is a no-op (UNVERIFIED).</summary>
        public void MarkDynamic()
        {
        }

        public int subMeshCount
        {
            get { return _submeshes.Count; }
            set
            {
                if (value < 0) throw new ArgumentOutOfRangeException("value");
                while (_submeshes.Count > value)
                {
                    _submeshes.RemoveAt(_submeshes.Count - 1);
                    _stripSources.Remove(_submeshes.Count);
                }
                while (_submeshes.Count < value) _submeshes.Add(new int[0]);
                _boundsSet = false;
            }
        }

        /// <summary>Triangle indices of submesh 0.</summary>
        public int[] triangles
        {
            get { return _submeshes.Count == 0 ? new int[0] : GetTriangles(0); }
            set
            {
                if (_submeshes.Count == 0) _submeshes.Add(new int[0]);
                SetTriangles(value, 0);
            }
        }

        public Bounds bounds
        {
            get
            {
                if (!_boundsSet) ComputeBounds();
                return _bounds;
            }
            set
            {
                _bounds = value;
                _boundsSet = true;
            }
        }

        public int[] GetTriangles(int submesh)
        {
            return _submeshes[CheckSubmesh(submesh)];
        }

        public void SetTriangles(int[] triangles, int submesh)
        {
            if (triangles == null) throw new ArgumentNullException("triangles");
            int index = CheckSubmesh(submesh);
            _submeshes[index] = triangles;
            _stripSources.Remove(index);
        }

        /// <summary>Triangle strip indices stored for a submesh (the strip set via SetTriangleStrip), else its triangle list.</summary>
        public int[] GetTriangleStrip(int submesh)
        {
            int index = CheckSubmesh(submesh);
            int[] strip;
            return _stripSources.TryGetValue(index, out strip) ? strip : _submeshes[index];
        }

        /// <summary>Expands a triangle strip into triangles (alternating winding; degenerate triangles dropped).</summary>
        public void SetTriangleStrip(int[] strip, int submesh)
        {
            if (strip == null) throw new ArgumentNullException("strip");
            int index = CheckSubmesh(submesh);
            List<int> tris = new List<int>();
            for (int i = 0; i + 2 < strip.Length; i++)
            {
                int a = i % 2 == 0 ? strip[i] : strip[i + 1];
                int b = i % 2 == 0 ? strip[i + 1] : strip[i];
                int c = strip[i + 2];
                if (a == b || b == c || a == c) continue;
                tris.Add(a); tris.Add(b); tris.Add(c);
            }
            _submeshes[index] = tris.ToArray();
            _stripSources[index] = strip;
        }

        public void SetIndices(int[] indices, MeshTopology topology, int submesh)
        {
            if (topology != MeshTopology.Triangles) throw new NotSupportedException("Only triangle topology is supported.");
            SetTriangles(indices, submesh);
        }

        public void Clear()
        {
            Clear(true);
        }

        public void Clear(bool keepVertexLayout)
        {
            _vertices = new Vector3[0];
            _normals = null;
            _tangents = null;
            _uv = null;
            _uv1 = null;
            _uv2 = null;
            _colors = null;
            _submeshes.Clear();
            _submeshes.Add(new int[0]);
            _stripSources.Clear();
            _boundsSet = false;
        }

        public void RecalculateNormals()
        {
            Vector3[] v = _vertices;
            float[] nx = new float[v.Length], ny = new float[v.Length], nz = new float[v.Length];
            foreach (int[] tris in _submeshes)
            {
                for (int t = 0; t + 2 < tris.Length; t += 3)
                {
                    int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                    if (i0 >= v.Length || i1 >= v.Length || i2 >= v.Length) continue;
                    float ax = v[i1].x - v[i0].x, ay = v[i1].y - v[i0].y, az = v[i1].z - v[i0].z;
                    float bx = v[i2].x - v[i0].x, by = v[i2].y - v[i0].y, bz = v[i2].z - v[i0].z;
                    // Cross product: area-weighted face normal (accumulated per vertex).
                    float cx = ay * bz - az * by, cy = az * bx - ax * bz, cz = ax * by - ay * bx;
                    nx[i0] += cx; ny[i0] += cy; nz[i0] += cz;
                    nx[i1] += cx; ny[i1] += cy; nz[i1] += cz;
                    nx[i2] += cx; ny[i2] += cy; nz[i2] += cz;
                }
            }
            Vector3[] normals = new Vector3[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                float len = (float)Math.Sqrt(nx[i] * nx[i] + ny[i] * ny[i] + nz[i] * nz[i]);
                normals[i] = len > 1e-12f ? new Vector3(nx[i] / len, ny[i] / len, nz[i] / len) : new Vector3(0f, 0f, 0f);
            }
            _normals = normals;
        }

        public void RecalculateBounds()
        {
            ComputeBounds();
        }

        private void ComputeBounds()
        {
            if (_vertices.Length == 0)
            {
                _bounds = new Bounds(new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 0f));
                _boundsSet = true;
                return;
            }
            float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
            foreach (Vector3 p in _vertices)
            {
                if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x;
                if (p.y < minY) minY = p.y; if (p.y > maxY) maxY = p.y;
                if (p.z < minZ) minZ = p.z; if (p.z > maxZ) maxZ = p.z;
            }
            Vector3 center = new Vector3((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, (minZ + maxZ) * 0.5f);
            Vector3 size = new Vector3(maxX - minX, maxY - minY, maxZ - minZ);
            _bounds = new Bounds(center, size);
            _boundsSet = true;
        }

        /// <summary>Combine meshes (merged submeshes, instance matrices applied).</summary>
        public void CombineMeshes(CombineInstance[] combine)
        {
            CombineMeshes(combine, true, true);
        }

        public void CombineMeshes(CombineInstance[] combine, bool mergeSubMeshes, bool useMatrices)
        {
            if (combine == null) throw new ArgumentNullException("combine");

            List<Vector3> verts = new List<Vector3>();
            List<Vector3> norms = new List<Vector3>();
            List<Vector2> uvs = new List<Vector2>();
            List<Color> cols = new List<Color>();
            bool anyNormals = false, anyUv = false, anyColors = false;
            List<List<int>> subs = new List<List<int>>();
            if (mergeSubMeshes) subs.Add(new List<int>());

            foreach (CombineInstance ci in combine)
            {
                Mesh m = ci.mesh;
                if (m == null) continue;
                int baseIndex = verts.Count;
                Matrix4x4 xf = ci.transform;
                bool apply = useMatrices && !IsZeroMatrix(xf);
                Vector3[] mv = m._vertices;
                for (int i = 0; i < mv.Length; i++)
                    verts.Add(apply ? xf.MultiplyPoint3x4(mv[i]) : mv[i]);

                Vector3[] mn = m._normals;
                if (mn != null)
                {
                    anyNormals = true;
                    for (int i = 0; i < mn.Length; i++)
                        norms.Add(apply ? Normalized(xf.MultiplyVector(mn[i])) : mn[i]);
                }
                for (int i = norms.Count; i < verts.Count; i++) norms.Add(new Vector3(0f, 0f, 0f));

                Vector2[] mu = m._uv;
                if (mu != null) anyUv = true;
                for (int i = 0; i < mv.Length; i++)
                    uvs.Add(mu != null && i < mu.Length ? mu[i] : new Vector2(0f, 0f));

                Color[] mc = m._colors;
                if (mc != null) anyColors = true;
                for (int i = 0; i < mv.Length; i++)
                    cols.Add(mc != null && i < mc.Length ? mc[i] : new Color(1f, 1f, 1f, 1f));

                int[] tris = m.GetTriangles(ci.subMeshIndex);
                List<int> target;
                if (mergeSubMeshes)
                {
                    target = subs[0];
                }
                else
                {
                    target = new List<int>();
                    subs.Add(target);
                }
                for (int i = 0; i < tris.Length; i++) target.Add(tris[i] + baseIndex);
            }

            _vertices = verts.ToArray();
            _normals = anyNormals ? norms.ToArray() : null;
            _uv = anyUv ? uvs.ToArray() : null;
            _colors = anyColors ? cols.ToArray() : null;
            _submeshes.Clear();
            foreach (List<int> s in subs) _submeshes.Add(s.ToArray());
            if (_submeshes.Count == 0) _submeshes.Add(new int[0]);
            _stripSources.Clear();
            _boundsSet = false;
        }

        internal void CopyFrom(Mesh source)
        {
            _vertices = (Vector3[])source._vertices.Clone();
            _normals = source._normals == null ? null : (Vector3[])source._normals.Clone();
            _tangents = source._tangents == null ? null : (Vector4[])source._tangents.Clone();
            _uv = source._uv == null ? null : (Vector2[])source._uv.Clone();
            _uv1 = source._uv1 == null ? null : (Vector2[])source._uv1.Clone();
            _uv2 = source._uv2 == null ? null : (Vector2[])source._uv2.Clone();
            _colors = source._colors == null ? null : (Color[])source._colors.Clone();
            _boneWeights = (BoneWeight[])source._boneWeights.Clone();
            _bindposes = (Matrix4x4[])source._bindposes.Clone();
            _submeshes.Clear();
            foreach (int[] s in source._submeshes) _submeshes.Add((int[])s.Clone());
            _stripSources.Clear();
            _boundsSet = false;
        }

        public BoneWeight[] boneWeights
        {
            get { return _boneWeights; }
            set { _boneWeights = value ?? new BoneWeight[0]; }
        }

        public Matrix4x4[] bindposes
        {
            get { return _bindposes; }
            set { _bindposes = value ?? new Matrix4x4[0]; }
        }

        private int CheckSubmesh(int submesh)
        {
            if (submesh < 0 || submesh >= _submeshes.Count)
                throw new ArgumentOutOfRangeException("submesh");
            return submesh;
        }

        private static bool IsZeroMatrix(Matrix4x4 m)
        {
            // An unset CombineInstance.transform is all zeros; treat it as identity.
            return m.m00 == 0f && m.m01 == 0f && m.m02 == 0f && m.m03 == 0f &&
                   m.m10 == 0f && m.m11 == 0f && m.m12 == 0f && m.m13 == 0f &&
                   m.m20 == 0f && m.m21 == 0f && m.m22 == 0f && m.m23 == 0f &&
                   m.m30 == 0f && m.m31 == 0f && m.m32 == 0f && m.m33 == 0f;
        }

        private static Vector3 Normalized(Vector3 v)
        {
            float len = (float)Math.Sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
            return len > 1e-12f ? new Vector3(v.x / len, v.y / len, v.z / len) : v;
        }
    }

    public struct CombineInstance
    {
        public Mesh mesh { get; set; }
        public Matrix4x4 transform { get; set; }
        public int subMeshIndex { get; set; }
        public Vector4 lightmapScaleOffset { get; set; }
    }

    public enum MeshTopology
    {
        Triangles = 0,
        Lines = 1,
        LineStrip = 2,
        Points = 3,
        Quads = 4
    }

    public partial class MeshFilter : Component
    {
        private Mesh _shared;
        private Mesh _instance;

        public Mesh sharedMesh
        {
            get { return _shared; }
            set { _shared = value; _instance = null; }
        }

        /// <summary>Instance mesh: cloned from the shared mesh on first access (Unity semantics).</summary>
        public Mesh mesh
        {
            get
            {
                if (_instance == null)
                {
                    _instance = new Mesh();
                    if (_shared != null) _instance.CopyFrom(_shared);
                }
                return _instance;
            }
            set
            {
                // Unity keeps one mesh reference per MeshFilter: assigning through `mesh` makes that
                // instance the filter's mesh, so `sharedMesh` reads back the same object afterwards.
                // Game code relies on this (assign `mesh = new Mesh()`, then call
                // `sharedMesh.RecalculateBounds()`), so the instance must also become the shared mesh.
                _instance = value;
                _shared = value;
            }
        }

        /// <summary>Effective mesh for rendering: the instance mesh if one was created/assigned, else sharedMesh (no clone).</summary>
        internal Mesh EffectiveMesh
        {
            get { return _instance ?? _shared; }
        }
    }

    public partial class Renderer : Component
    {
        private bool _enabled = true;
        private Material _shared;
        private Material[] _sharedMaterials = new Material[0];
        private Material _instance;
        private bool _visible = true;

        public Renderer()
        {
            castShadows = true;
            lightmapIndex = -1;
        }

        public bool enabled
        {
            get { return _enabled; }
            set { _enabled = value; }
        }

        public Material sharedMaterial
        {
            get { return _shared; }
            set { _shared = value; }
        }

        public Material[] sharedMaterials
        {
            get { return _sharedMaterials; }
            set { _sharedMaterials = value ?? new Material[0]; _shared = _sharedMaterials.Length > 0 ? _sharedMaterials[0] : _shared; }
        }

        /// <summary>Instance material: a copy of the shared material, created on first access.
        /// Assigning a material makes it the renderer's material, so sharedMaterial reads back the same object.</summary>
        public Material material
        {
            get
            {
                if (_instance == null && _shared != null) _instance = new Material(_shared);
                return _instance;
            }
            set
            {
                _instance = value;
                _shared = value;
                if (_sharedMaterials.Length == 0) _sharedMaterials = new Material[] { value };
                else _sharedMaterials[0] = value;
            }
        }

        public Material[] materials
        {
            get
            {
                Material[] result = new Material[_sharedMaterials.Length];
                for (int i = 0; i < result.Length; i++) result[i] = _sharedMaterials[i] == null ? null : new Material(_sharedMaterials[i]);
                return result;
            }
            set { sharedMaterials = value; }
        }

        public bool isVisible
        {
            get { return _visible; }
            internal set { _visible = value; }
        }

        public bool castShadows { get; set; }

        /// <summary>
        /// Stored only. NGUI sets it on its draw calls. The shim's draw order does not read it yet (UNVERIFIED impact:
        /// overlapping NGUI panels may draw in scene order rather than sortingOrder).
        /// </summary>
        public int sortingOrder { get; set; }

        public bool receiveShadows { get; set; }

        public int lightmapIndex { get; set; }

        /// <summary>World-space bounds: the mesh's bounds around the transform position, or a point at the transform if no mesh.</summary>
        public Bounds bounds
        {
            get
            {
                Mesh m = BoundsMesh();
                Vector3 pos = transform.position;
                if (m == null) return new Bounds(pos, new Vector3(0f, 0f, 0f));
                Bounds local = m.bounds;
                return new Bounds(new Vector3(pos.x + local.center.x, pos.y + local.center.y, pos.z + local.center.z), local.size);
            }
        }

        /// <summary>Effective materials for rendering without cloning shared materials.</summary>
        internal Material[] EffectiveMaterials
        {
            get
            {
                if (_sharedMaterials.Length > 0)
                {
                    if (_instance == null) return _sharedMaterials;
                    Material[] result = (Material[])_sharedMaterials.Clone();
                    result[0] = _instance;
                    return result;
                }
                Material single = _instance ?? _shared;
                return single != null ? new[] { single } : new Material[0];
            }
        }

        /// <summary>Mesh whose bounds describe this renderer (overridden by MeshRenderer / SkinnedMeshRenderer).</summary>
        internal virtual Mesh BoundsMesh()
        {
            return null;
        }
    }

    public partial class MeshRenderer : Renderer
    {
        /// <summary>
        /// Static-batch submesh selection (TypeTree m_SubsetIndices): entry i is the submesh of the (combined) mesh
        /// drawn with material i. Empty when the renderer draws every submesh of its mesh.
        /// </summary>
        internal int[] SubsetIndices { get; set; } = Array.Empty<int>();

        internal override Mesh BoundsMesh()
        {
            MeshFilter filter = GetComponent<MeshFilter>();
            return filter == null ? null : filter.EffectiveMesh;
        }
    }

    public partial class SkinnedMeshRenderer : Renderer
    {
        private Mesh _sharedMesh;
        private Transform[] _bones = new Transform[0];
        private Transform _rootBone;

        public Mesh sharedMesh
        {
            get { return _sharedMesh; }
            set { _sharedMesh = value; }
        }

        public Transform[] bones
        {
            get { return _bones; }
            set { _bones = value ?? new Transform[0]; }
        }

        public Transform rootBone
        {
            get { return _rootBone; }
            set { _rootBone = value; }
        }

        /// <summary>Bone quality. Stored only; the renderer always skins with the full bone set. Default Auto (UNVERIFIED).</summary>
        public SkinQuality quality { get; set; }

        public bool updateWhenOffscreen { get; set; }

        /// <summary>
        /// Skin matrix per bone index: worldToLocal * boneToWorld * bindpose. A null or missing bone,
        /// or a missing bindpose, maps to identity so the influenced vertices stay in rest pose.
        /// </summary>
        internal Matrix4x4[] ComputeBoneMatrices()
        {
            Matrix4x4[] matrices = new Matrix4x4[Math.Max(_bones.Length, _sharedMesh != null ? _sharedMesh.bindposes.Length : 0)];
            FillBoneMatrices(matrices);
            return matrices;
        }

        /// <summary>Fills <paramref name="matrices"/> with the skin matrices; the array must hold one slot per bone.</summary>
        private int FillBoneMatrices(Matrix4x4[] matrices)
        {
            Matrix4x4[] bindposes = _sharedMesh != null ? _sharedMesh.bindposes : new Matrix4x4[0];
            int count = Math.Min(matrices.Length, Math.Max(_bones.Length, bindposes.Length));
            Matrix4x4 worldToLocal = transform != null ? transform.worldToLocalMatrix : Matrix4x4.identity;
            for (int i = 0; i < count; i++)
            {
                if (i >= _bones.Length || _bones[i] == null || i >= bindposes.Length)
                {
                    matrices[i] = Matrix4x4.identity;
                    continue;
                }
                matrices[i] = worldToLocal * _bones[i].localToWorldMatrix * bindposes[i];
            }
            return count;
        }

        /// <summary>
        /// Reusable per-renderer buffers for CPU skinning (issue #191). One instance per SkinnedMeshRenderer,
        /// owned by the renderer that draws it, so a skinned draw allocates nothing per frame.
        /// </summary>
        internal sealed class SkinScratch
        {
            /// <summary>Mesh the target and arrays were built from; recreated when the renderer's shared mesh changes.</summary>
            public Mesh Source;

            /// <summary>Mesh handed to the draw path, holding the deformed vertex stream.</summary>
            public Mesh Target;

            public Vector3[] Vertices = Array.Empty<Vector3>();
            public Vector3[] Normals = Array.Empty<Vector3>();
            public Vector4[] Tangents = Array.Empty<Vector4>();
            public Matrix4x4[] BoneMatrices = Array.Empty<Matrix4x4>();
            public Matrix4x4[] NormalMatrices = Array.Empty<Matrix4x4>();

            /// <summary>True when the source mesh had normals / tangents, so callers know whether to read the arrays.</summary>
            public bool HasNormals;
            public bool HasTangents;
        }

        /// <summary>
        /// CPU-skins the shared mesh into <paramref name="scratch"/> for drawing. Returns the deformed mesh, or null
        /// when the renderer cannot skin (no bones, no bind poses, or weights that do not cover the vertices); the
        /// caller then draws <see cref="sharedMesh"/> in its rest pose. Buffers are reused between calls.
        /// </summary>
        internal Mesh DeformForDraw(SkinScratch scratch)
        {
            if (scratch == null) throw new ArgumentNullException(nameof(scratch));
            Mesh source = _sharedMesh;
            if (source == null) return null;
            Vector3[] sourceVertices = source.vertices;
            BoneWeight[] weights = source.boneWeights;
            if (_bones.Length == 0 || sourceVertices.Length == 0 || weights.Length != sourceVertices.Length) return null;
            if (source.bindposes.Length == 0) return null;

            EnsureSkinTarget(source, scratch);
            DeformInto(source, sourceVertices, weights, scratch);
            return scratch.Target;
        }

        /// <summary>Builds the draw mesh and its vertex arrays once per shared mesh (triangles and UVs are shared).</summary>
        private static void EnsureSkinTarget(Mesh source, SkinScratch scratch)
        {
            int vertices = source.vertices.Length;
            if (scratch.Target != null && ReferenceEquals(scratch.Source, source) && scratch.Vertices.Length == vertices)
            {
                return;
            }

            var target = new Mesh();
            target.subMeshCount = source.subMeshCount;
            for (int s = 0; s < source.subMeshCount; s++)
            {
                target.SetTriangles(source.GetTriangles(s), s);
            }

            target.uv = source.uv;
            target.uv1 = source.uv1;
            target.colors = source.colors;
            scratch.Source = source;
            scratch.Target = target;
            scratch.Vertices = new Vector3[vertices];
            scratch.Normals = new Vector3[vertices];
            scratch.Tangents = new Vector4[vertices];
        }

        /// <summary>
        /// Writes the skin result for every vertex into the scratch arrays and assigns them to the scratch mesh.
        /// Normals use the inverse transpose of each skin matrix; tangents transform like positions.
        /// </summary>
        private void DeformInto(Mesh source, Vector3[] sourceVertices, BoneWeight[] weights, SkinScratch scratch)
        {
            int count = Math.Max(_bones.Length, source.bindposes.Length);
            if (scratch.BoneMatrices.Length < count)
            {
                scratch.BoneMatrices = new Matrix4x4[count];
                scratch.NormalMatrices = new Matrix4x4[count];
            }

            int boneCount = FillBoneMatrices(scratch.BoneMatrices);
            for (int i = 0; i < boneCount; i++)
            {
                scratch.NormalMatrices[i] = scratch.BoneMatrices[i].inverse.transpose;
            }

            Vector3[] sourceNormals = source.normals;
            bool hasNormals = sourceNormals.Length == sourceVertices.Length;
            Vector4[] sourceTangents = source.tangents;
            bool hasTangents = sourceTangents.Length == sourceVertices.Length;
            scratch.HasNormals = hasNormals;
            scratch.HasTangents = hasTangents;
            Vector3[] outVertices = scratch.Vertices;
            Vector3[] outNormals = scratch.Normals;
            Vector4[] outTangents = scratch.Tangents;

            for (int v = 0; v < sourceVertices.Length; v++)
            {
                BoneWeight bw = weights[v];
                Vector3 srcNorm = hasNormals ? sourceNormals[v] : Vector3.zero;
                Vector3 srcTan = hasTangents ? new Vector3(sourceTangents[v].x, sourceTangents[v].y, sourceTangents[v].z) : Vector3.zero;
                Vector3 pos = Vector3.zero;
                Vector3 norm = Vector3.zero;
                Vector3 tan = Vector3.zero;
                float totalW = 0f;

                AccumulateBone(ref pos, ref norm, ref tan, ref totalW, sourceVertices[v], srcNorm, srcTan, hasNormals, hasTangents, scratch.BoneMatrices, scratch.NormalMatrices, boneCount, bw.boneIndex0, bw.weight0);
                AccumulateBone(ref pos, ref norm, ref tan, ref totalW, sourceVertices[v], srcNorm, srcTan, hasNormals, hasTangents, scratch.BoneMatrices, scratch.NormalMatrices, boneCount, bw.boneIndex1, bw.weight1);
                AccumulateBone(ref pos, ref norm, ref tan, ref totalW, sourceVertices[v], srcNorm, srcTan, hasNormals, hasTangents, scratch.BoneMatrices, scratch.NormalMatrices, boneCount, bw.boneIndex2, bw.weight2);
                AccumulateBone(ref pos, ref norm, ref tan, ref totalW, sourceVertices[v], srcNorm, srcTan, hasNormals, hasTangents, scratch.BoneMatrices, scratch.NormalMatrices, boneCount, bw.boneIndex3, bw.weight3);

                if (totalW > 0f)
                {
                    if (Math.Abs(totalW - 1f) > 1e-5f) pos /= totalW;
                    outVertices[v] = pos;
                    if (hasNormals) outNormals[v] = norm.sqrMagnitude > 1e-12f ? norm.normalized : srcNorm;
                    if (hasTangents)
                    {
                        Vector3 t = tan.sqrMagnitude > 1e-12f ? tan.normalized : srcTan;
                        outTangents[v] = new Vector4(t.x, t.y, t.z, sourceTangents[v].w);
                    }
                }
                else
                {
                    outVertices[v] = sourceVertices[v];
                    if (hasNormals) outNormals[v] = srcNorm;
                    if (hasTangents) outTangents[v] = sourceTangents[v];
                }
            }

            Mesh target = scratch.Target;
            target.vertices = outVertices;
            if (hasNormals) target.normals = outNormals;
            if (hasTangents) target.tangents = outTangents;
            target.RecalculateBounds();
        }

        public void BakeMesh(Mesh target)
        {
            if (target == null) throw new ArgumentNullException("target");
            if (_sharedMesh == null) return;
            target.CopyFrom(_sharedMesh);

            Vector3[] srcVerts = _sharedMesh.vertices;
            BoneWeight[] weights = _sharedMesh.boneWeights;
            if (srcVerts.Length == 0 || weights.Length != srcVerts.Length || _bones.Length == 0) return;

            var scratch = new SkinScratch();
            if (DeformForDraw(scratch) == null) return;
            target.vertices = scratch.Vertices;
            if (scratch.HasNormals) target.normals = scratch.Normals;
            if (scratch.HasTangents) target.tangents = scratch.Tangents;
            target.RecalculateBounds();
        }

        private static void AccumulateBone(
            ref Vector3 pos, ref Vector3 norm, ref Vector3 tan, ref float totalW,
            Vector3 srcPos, Vector3 srcNorm, Vector3 srcTan, bool hasNormals, bool hasTangents,
            Matrix4x4[] boneMatrices, Matrix4x4[] normalMatrices, int boneCount, int boneIndex, float weight)
        {
            if (weight <= 0f) return;
            // A bone index outside the bone list skins as identity (the vertex keeps its rest position).
            bool valid = boneIndex >= 0 && boneIndex < boneCount;
            Matrix4x4 m = valid ? boneMatrices[boneIndex] : Matrix4x4.identity;
            pos += m.MultiplyPoint3x4(srcPos) * weight;
            if (hasNormals)
            {
                Matrix4x4 nm = valid ? normalMatrices[boneIndex] : Matrix4x4.identity;
                norm += nm.MultiplyVector(srcNorm) * weight;
            }
            if (hasTangents) tan += m.MultiplyVector(srcTan) * weight;
            totalW += weight;
        }

        internal override Mesh BoundsMesh()
        {
            return _sharedMesh;
        }
    }

    public partial class LineRenderer : Renderer
    {
        private readonly List<Vector3> _positions = new List<Vector3>();

        public int positionCount
        {
            get { return _positions.Count; }
            set
            {
                if (value < 0) throw new ArgumentOutOfRangeException("value");
                while (_positions.Count < value) _positions.Add(new Vector3(0f, 0f, 0f));
                if (_positions.Count > value) _positions.RemoveRange(value, _positions.Count - value);
            }
        }

        public bool useWorldSpace { get; set; }

        public float startWidth { get; set; }

        public float endWidth { get; set; }

        public Color startColor { get; set; }

        public Color endColor { get; set; }

        public void SetVertexCount(int count)
        {
            positionCount = count;
        }

        public void SetPosition(int index, Vector3 position)
        {
            if (index < 0) throw new ArgumentOutOfRangeException("index");
            if (index >= _positions.Count) positionCount = index + 1;
            _positions[index] = position;
        }

        public Vector3 GetPosition(int index)
        {
            return _positions[index];
        }

        public void SetWidth(float start, float end)
        {
            startWidth = start;
            endWidth = end;
        }

        public void SetColors(Color start, Color end)
        {
            startColor = start;
            endColor = end;
        }
    }
}
