// CPU side of the legacy particle pass (issue #112 PR 2). Each enabled ParticleRenderer draws the live particles of
// the ParticleEmitter on its GameObject as quads: camera-facing billboards, or velocity-stretched quads in Stretch
// mode. No GL calls here, so tests can check quad counts, positions, colours and UVs.
//
// Vertex layout matches TextMeshGeometry: x y z, u v, r g b a (9 floats), six vertices per quad, no index buffer.
// All items of one Build share one vertex array; an item is the run [FirstVertex, FirstVertex + VertexCount).
//
// Supported: Billboard and Stretch render modes, maxParticleSize, uvAnimation tiles, vertex colour times the
// material tint. Not supported, drawn as Billboard: HorizontalBillboard, VerticalBillboard, Mesh.
// Items marked UNVERIFIED follow the shim's reading of the public docs (see the PR description).

#nullable enable

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Uwp.Backend.SilkGL;

/// <summary>One ParticleRenderer's visible particles: a run of quads inside <see cref="ParticleDrawList.Vertices"/>.</summary>
internal sealed class ParticleDrawItem
{
    public ParticleDrawItem(SceneShaderInfo info, Material? material, int firstVertex, int vertexCount, float cameraDepth)
    {
        Info = info;
        Material = material;
        FirstVertex = firstVertex;
        VertexCount = vertexCount;
        CameraDepth = cameraDepth;
    }

    /// <summary>Always the particle program; Alpha or Additive blending.</summary>
    public SceneShaderInfo Info { get; }

    /// <summary>The renderer's material, or null when it could not be resolved (the default particle material is used).</summary>
    public Material? Material { get; }

    public int FirstVertex { get; }

    /// <summary>Vertices, six per quad.</summary>
    public int VertexCount { get; }

    public int QuadCount => VertexCount / ParticleDrawList.VerticesPerQuad;

    /// <summary>Mean camera-space depth of the particles (used to sort the item among the transparent draws).</summary>
    public float CameraDepth { get; }
}

/// <summary>Builds the particle quads for one camera. Reuses its vertex and scratch arrays across calls.</summary>
internal sealed class ParticleDrawList
{
    public const int FloatsPerVertex = TextMeshGeometry.FloatsPerVertex;
    public const int VerticesPerQuad = TextMeshGeometry.VerticesPerQuad;

    private float[] _vertices = Array.Empty<float>();
    private float[] _keys = Array.Empty<float>();
    private int[] _order = Array.Empty<int>();

    /// <summary>Interleaved vertices of the last Build. Valid up to VertexCount * FloatsPerVertex floats.</summary>
    public float[] Vertices => _vertices;

    /// <summary>Vertices (not floats) written by the last Build.</summary>
    public int VertexCount { get; private set; }

    /// <summary>
    /// Builds one item per drawable ParticleRenderer. A renderer is drawable when it is enabled, its GameObject is
    /// active and on the camera's layers, it has an emitter with live particles, and it has a material. Particles
    /// behind the camera, or with no size, are skipped. Alpha-blended items are ordered farthest first.
    /// </summary>
    /// <param name="shimView">Row-major world-to-camera matrix (SceneMath.FromShim(camera.worldToCameraMatrix)).</param>
    /// <param name="cameraVelocity">Camera velocity in world units per second, used by the Stretch mode.</param>
    public List<ParticleDrawItem> Build(IEnumerable<ParticleRenderer> renderers, Camera camera, float[] shimView,
                                        Vector3 cameraVelocity, IEnumerable<TrailRenderer>? trails = null)
    {
        if (renderers == null) throw new ArgumentNullException(nameof(renderers));
        if (camera == null) throw new ArgumentNullException(nameof(camera));
        if (shimView == null) throw new ArgumentNullException(nameof(shimView));

        VertexCount = 0;
        var items = new List<ParticleDrawItem>();
        var frame = new Frame(camera, shimView, cameraVelocity);
        foreach (ParticleRenderer renderer in renderers)
        {
            if (renderer == null || !renderer.enabled) continue;
            GameObject go = renderer.gameObject;
            if (go == null || !go.activeInHierarchy) continue;
            if (!LayerIncluded(camera, go)) continue;

            ParticleEmitter emitter = renderer.GetComponent<ParticleEmitter>();
            if (emitter == null) continue;
            IReadOnlyList<Particle> live = emitter.LiveParticles;
            if (live.Count == 0) continue;

            // A null material means the bundle's reference is an engine built-in the loader cannot resolve (BOXGAME's
            // particle renderers, see the PR). Unity's default particle material is used instead.
            Material[] mats = renderer.EffectiveMaterials;
            Material? mat = mats.Length == 0 ? null : mats[0];

            ParticleDrawItem? item = BuildRenderer(frame, renderer, mat, live);
            if (item != null) items.Add(item);
        }
        if (trails != null)
            foreach (TrailRenderer trail in trails)
                if (trail != null && trail.enabled && trail.gameObject != null && trail.gameObject.activeInHierarchy
                    && LayerIncluded(camera, trail.gameObject) && BuildTrail(frame, trail) is { } item)
                    items.Add(item);
        return items;
    }

    private ParticleDrawItem? BuildTrail(in Frame frame, TrailRenderer trail)
    {
        var points = trail.Points;
        if (points.Length < 2) return null;
        Material[] mats = trail.EffectiveMaterials;
        Material? mat = mats.Length == 0 ? null : mats[0];
        Color tint = mat != null ? TintOf(mat) : Color.white;
        int first = VertexCount;
        EnsureVertices(first + (points.Length - 1) * VerticesPerQuad);
        var previous = Edge(frame, trail, 0, tint);
        float depthSum = 0f;
        for (int i = 1; i < points.Length; i++)
        {
            var next = Edge(frame, trail, i, tint);
            if (previous.Depth > 0f || next.Depth > 0f)
            {
                Vertex(previous.Low, previous.U, 0, previous.Color);
                Vertex(next.Low, next.U, 0, next.Color);
                Vertex(next.High, next.U, 1, next.Color);
                Vertex(previous.Low, previous.U, 0, previous.Color);
                Vertex(next.High, next.U, 1, next.Color);
                Vertex(previous.High, previous.U, 1, previous.Color);
                depthSum += (previous.Depth + next.Depth) * 0.5f;
            }
            previous = next;
        }
        int count = VertexCount - first;
        return count > 0 ? new ParticleDrawItem(mat != null ? ResolveInfo(mat) : DefaultInfo,
            mat, first, count, depthSum / (count / VerticesPerQuad)) : null;

        void Vertex(Vector3 p, float u, float v, Color c) => Put(p, u, v, c.r, c.g, c.b, c.a);
    }

    private static (Vector3 Low, Vector3 High, float U, Color Color, float Depth) Edge(
        in Frame frame, TrailRenderer trail, int index, Color tint)
    {
        var points = trail.Points;
        var point = points[index];
        Vector3 tangent = points[Math.Min(index + 1, points.Length - 1)].Position - points[Math.Max(0, index - 1)].Position;
        Vector3 facing = frame.Camera.orthographic ? -frame.Camera.transform.forward : frame.Position - point.Position;
        Vector3 right = Vector3.Cross(tangent, facing).normalized;
        if (right.sqrMagnitude < 0.001f) right = frame.Right;
        // The legacy trail keys colour, width and texture U along the strip, not by a point's age in seconds:
        // t = 0 at the head (newest point) and 1 at the tail. Uneven spacing therefore keeps the same gradient
        // while a point's lifetime only decides when it expires.
        float t = (points.Length - 1 - index) / (float)(points.Length - 1);
        float width = Mathf.Max(0f, Mathf.Lerp(trail.startWidth, trail.endWidth, t));
        Vector3 side = right * (width * 0.5f);
        Color color = trail.EvaluateColor(t) * tint;
        return (point.Position - side, point.Position + side, t, color, frame.Depth(point.Position));
    }

    private ParticleDrawItem? BuildRenderer(in Frame frame, ParticleRenderer renderer, Material? mat,
                                            IReadOnlyList<Particle> live)
    {
        int n = live.Count;
        EnsureScratch(n);

        int m = 0;
        for (int i = 0; i < n; i++)
        {
            Particle p = live[i];
            float depth = frame.Depth(p.position);
            if (!(depth > 0f) || !(p.size > 0f)) continue;
            _keys[m] = depth;
            _order[m] = i;
            m++;
        }
        if (m == 0) return null;

        SceneShaderInfo info = mat != null ? ResolveInfo(mat) : DefaultInfo;
        // Alpha blending depends on order: sort ascending, then write farthest first. Additive is order-independent,
        // so it keeps the scene's order.
        bool backToFront = info.Blend == SceneBlendMode.Alpha;
        if (backToFront) Array.Sort(_keys, _order, 0, m);

        Color tint = mat != null ? TintOf(mat) : Color.white;
        EnsureVertices(VertexCount + m * VerticesPerQuad);
        int first = VertexCount;
        double depthSum = 0.0;
        for (int j = 0; j < m; j++)
        {
            int k = backToFront ? m - 1 - j : j;
            Particle p = live[_order[k]];
            float depth = _keys[k];
            WriteQuad(frame, renderer, p, depth, tint);
            depthSum += depth;
        }
        return new ParticleDrawItem(info, mat, first, m * VerticesPerQuad, (float)(depthSum / m));
    }

    private void WriteQuad(in Frame frame, ParticleRenderer renderer, Particle p, float depth, Color tint)
    {
        float limit = MaxWorldSize(frame.Camera, renderer.maxParticleSize, depth);
        TileUv(renderer, p, out float u0, out float u1, out float v0, out float v1);

        Vector3 bl = Vector3.zero, br = Vector3.zero, tr = Vector3.zero, tl = Vector3.zero;
        bool stretched = renderer.particleRenderMode == ParticleRenderMode.Stretch
                         && TryStretchCorners(frame, renderer, p, limit, out bl, out br, out tr, out tl);
        if (!stretched)
        {
            // Billboard. Stretch with no speed falls back here, and so do the modes that are not supported.
            BillboardCorners(frame, p, limit, out bl, out br, out tr, out tl);
        }

        float r = p.color.r * tint.r, g = p.color.g * tint.g, b = p.color.b * tint.b, a = p.color.a * tint.a;
        Put(bl, u0, v0, r, g, b, a);
        Put(br, u1, v0, r, g, b, a);
        Put(tr, u1, v1, r, g, b, a);
        Put(bl, u0, v0, r, g, b, a);
        Put(tr, u1, v1, r, g, b, a);
        Put(tl, u0, v1, r, g, b, a);
    }

    /// <summary>
    /// Quad in the plane facing the camera, spanning the camera's right and up vectors. size is the full width and
    /// height (UNVERIFIED: the docs do not say whether size is the full or the half extent). rotation is in degrees,
    /// counter-clockwise as seen by the camera.
    /// </summary>
    private static void BillboardCorners(in Frame frame, Particle p, float limit,
                                         out Vector3 bl, out Vector3 br, out Vector3 tr, out Vector3 tl)
    {
        float h = Clamp(p.size, limit) * 0.5f;
        double rad = p.rotation * Math.PI / 180.0;
        float cs = (float)Math.Cos(rad), sn = (float)Math.Sin(rad);
        bl = Corner(frame, p.position, cs, sn, -h, -h);
        br = Corner(frame, p.position, cs, sn, h, -h);
        tr = Corner(frame, p.position, cs, sn, h, h);
        tl = Corner(frame, p.position, cs, sn, -h, h);
    }

    private static Vector3 Corner(in Frame frame, Vector3 center, float cs, float sn, float ox, float oy)
    {
        float x = cs * ox - sn * oy;
        float y = sn * ox + cs * oy;
        return center + frame.Right * x + frame.Up * y;
    }

    /// <summary>
    /// Stretched quad along the particle's motion. The stretch vector is velocity * velocityScale plus
    /// cameraVelocity * cameraVelocityScale. Length = size + speed * lengthScale; width = size. Both are clamped to
    /// the maxParticleSize limit. Returns false when the stretch vector is (almost) zero.
    /// UNVERIFIED: the length law. The docs name the three scales but not how they combine.
    /// </summary>
    private static bool TryStretchCorners(in Frame frame, ParticleRenderer r, Particle p, float limit,
                                          out Vector3 bl, out Vector3 br, out Vector3 tr, out Vector3 tl)
    {
        Vector3 s = p.velocity * r.velocityScale + frame.CameraVelocity * r.cameraVelocityScale;
        float speed = s.magnitude;
        if (!(speed > 1e-4f))
        {
            bl = br = tr = tl = Vector3.zero;
            return false;
        }

        Vector3 axis = s * (1f / speed);
        float width = Clamp(p.size, limit);
        float length = Clamp(p.size + speed * Math.Max(0f, r.lengthScale), limit);
        if (length < width) length = width;

        // Side vector: perpendicular to the motion and to the view ray, so the quad faces the camera.
        Vector3 toCamera = frame.Position - p.position;
        Vector3 side = Vector3.Cross(axis, toCamera);
        if (side.sqrMagnitude < 1e-12f) side = frame.Right;
        side = Vector3.Normalize(side);

        Vector3 halfAxis = axis * (length * 0.5f);
        Vector3 halfSide = side * (width * 0.5f);
        bl = p.position - halfAxis - halfSide;
        br = p.position + halfAxis - halfSide;
        tr = p.position + halfAxis + halfSide;
        tl = p.position - halfAxis + halfSide;
        return true;
    }

    /// <summary>
    /// UV rectangle of the current frame of the uvAnimation sheet (xTile columns by yTile rows, read left to right and
    /// top to bottom). The sheet plays uvAnimationCycles times over the particle's lifetime. One tile or fewer means the
    /// whole texture. UNVERIFIED: the tile order and the cycles at zero.
    /// </summary>
    internal static void TileUv(ParticleRenderer r, Particle p, out float u0, out float u1, out float v0, out float v1)
    {
        int cols = Math.Max(1, r.uvAnimationXTile);
        int rows = Math.Max(1, r.uvAnimationYTile);
        int frames = cols * rows;
        if (frames <= 1)
        {
            u0 = 0f; u1 = 1f; v0 = 0f; v1 = 1f;
            return;
        }

        float life = p.startEnergy > 0f ? 1f - Math.Clamp(p.energy / p.startEnergy, 0f, 1f) : 0f;
        float phase = life * Math.Max(0f, r.uvAnimationCycles);
        phase -= (float)Math.Floor(phase);
        int index = Math.Min(frames - 1, (int)Math.Floor(phase * frames));
        int col = index % cols;
        int row = index / cols;

        u0 = col / (float)cols;
        u1 = (col + 1) / (float)cols;
        // Texture v grows upward; row 0 is the top of the sheet.
        v1 = 1f - row / (float)rows;
        v0 = 1f - (row + 1) / (float)rows;
    }

    /// <summary>
    /// maxParticleSize is a fraction of the screen height. At depth d a perspective camera shows 2 d tan(fov / 2) world
    /// units of height; an orthographic camera shows 2 orthographicSize. A value of zero or less means no clamp
    /// (UNVERIFIED).
    /// </summary>
    internal static float MaxWorldSize(Camera camera, float maxParticleSize, float depth)
    {
        if (!(maxParticleSize > 0f)) return float.MaxValue;
        float span = camera.orthographic
            ? 2f * camera.orthographicSize
            : 2f * depth * (float)Math.Tan(camera.fieldOfView * 0.5 * Math.PI / 180.0);
        if (!(span > 0f)) return float.MaxValue;
        return maxParticleSize * span;
    }

    /// <summary>
    /// Used when the renderer has no resolvable material: alpha-blended, white, no texture (UNVERIFIED: Unity's default
    /// particle material; the blend is the shim's guess for it).
    /// </summary>
    internal static readonly SceneShaderInfo DefaultInfo =
        new SceneShaderInfo(SceneShaderKind.Particle, SceneBlendMode.Alpha, false, false);

    /// <summary>Blend and program for a particle renderer's material. Particles are always drawn with the particle program.</summary>
    internal static SceneShaderInfo ResolveInfo(Material mat)
    {
        SceneShaderInfo raw = SceneShaderMap.Classify(mat.shader == null ? null : mat.shader.shaderName, mat.renderQueue);
        SceneBlendMode blend = raw.Blend == SceneBlendMode.Additive ? SceneBlendMode.Additive : SceneBlendMode.Alpha;
        return new SceneShaderInfo(SceneShaderKind.Particle, blend, false, false);
    }

    /// <summary>Tint multiplied into the vertex colour: _TintColor when the shader has it, else the material colour.</summary>
    internal static Color TintOf(Material mat)
    {
        if (mat.HasProperty("_TintColor")) return mat.GetColor("_TintColor");
        return mat.color;
    }

    private static float Clamp(float value, float max) => value < max ? value : max;

    private void Put(Vector3 pos, float u, float v, float r, float g, float b, float a)
    {
        int o = VertexCount * FloatsPerVertex;
        float[] d = _vertices;
        d[o] = pos.x;
        d[o + 1] = pos.y;
        d[o + 2] = pos.z;
        d[o + 3] = u;
        d[o + 4] = v;
        d[o + 5] = r;
        d[o + 6] = g;
        d[o + 7] = b;
        d[o + 8] = a;
        VertexCount++;
    }

    private void EnsureVertices(int vertexCount)
    {
        int need = vertexCount * FloatsPerVertex;
        if (_vertices.Length >= need) return;
        Array.Resize(ref _vertices, Math.Max(need, _vertices.Length * 2));
    }

    private void EnsureScratch(int count)
    {
        if (_keys.Length >= count) return;
        int size = Math.Max(count, _keys.Length * 2);
        Array.Resize(ref _keys, size);
        Array.Resize(ref _order, size);
    }

    private static bool LayerIncluded(Camera camera, GameObject go)
    {
        int layer = go.layer;
        if (layer < 0 || layer > 31) return false;
        return ((camera.cullingMask >> layer) & 1) != 0;
    }

    /// <summary>Per-camera values read once per Build.</summary>
    private readonly struct Frame
    {
        public Frame(Camera camera, float[] view, Vector3 cameraVelocity)
        {
            Camera = camera;
            View = view;
            CameraVelocity = cameraVelocity;
            Position = camera.transform.position;
            Right = camera.transform.right;
            Up = camera.transform.up;
        }

        public Camera Camera { get; }
        public float[] View { get; }
        public Vector3 CameraVelocity { get; }
        public Vector3 Position { get; }
        public Vector3 Right { get; }
        public Vector3 Up { get; }

        /// <summary>Camera-space depth (positive in front of the camera).</summary>
        public float Depth(Vector3 p) => View[8] * p.x + View[9] * p.y + View[10] * p.z + View[11];
    }
}
