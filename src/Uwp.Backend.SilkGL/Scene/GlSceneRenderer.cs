#nullable enable

using System;
using System.Collections.Generic;
using Silk.NET.OpenGL;
using Uwp.Backend.SilkGL.Assets;
using Uwp.Backend.SilkGL.Gui;
using UnityEngine;
using GL = Silk.NET.OpenGL.GL;
using PrimitiveType = Silk.NET.OpenGL.PrimitiveType;
using Shader = UnityEngine.Shader;
using Texture = UnityEngine.Texture;
using UnityEngine.Internal;

namespace Uwp.Backend.SilkGL;

/// <summary>
/// 3D scene pass. Implements the shim's IRenderBackend for camera rendering and draws MeshRenderers
/// with the Tier-1 built-in GLSL programs. Must be used on the window thread with the GL context current.
/// Blit, GL immediate mode, gizmos and ReadPixels are not implemented here (no-ops).
/// </summary>
public sealed class GlSceneRenderer : IRenderBackend, IDisposable
{
    /// <summary>Ambient term used for lit materials (the shim has no RenderSettings yet).</summary>
    public static readonly Vector3 DefaultAmbient = new Vector3(0.2f, 0.2f, 0.2f);

    public const int MaxLights = 4;

    private GL? _gl;
    private GlProgram?[]? _programs;
    private GlMeshCache? _meshes;
    // Reused per-renderer submesh plan (see PlanSubmeshes); avoids allocating a list for every renderer every frame.
    private readonly List<(int Submesh, int Material)> _plan = new List<(int Submesh, int Material)>();
    private GlTextMeshRenderer? _textMeshes;
    private readonly SpriteDrawList _spriteDraws = new();
    private readonly GlParticleRenderer _spriteGl = new();
    private readonly FontAtlasCache _fonts;
    private readonly TextMeshGeometryCache _textGeometry = new TextMeshGeometryCache();
    private readonly ParticleDrawList _particleDraws = new ParticleDrawList();
    private GlParticleRenderer? _particleGl;
    private readonly GlSkybox _skybox = new();
    private readonly Dictionary<Camera, Vector3> _lastCameraPositions = new Dictionary<Camera, Vector3>(ReferenceEqualityComparer.Instance);
    // Per-renderer skinning buffers, keyed weakly so destroyed renderers are collectable (#191).
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<SkinnedMeshRenderer, SkinnedMeshRenderer.SkinScratch> _skinScratch =
        new System.Runtime.CompilerServices.ConditionalWeakTable<SkinnedMeshRenderer, SkinnedMeshRenderer.SkinScratch>();
    private static readonly float[] IdentityMatrix = SceneMath.Identity();
    private static readonly float[] IdentityNormal = { 1, 0, 0, 0, 1, 0, 0, 0, 1 };

    /// <summary>Context used by RenderCamera when the game calls Camera.Render(). Set by GlFrameRenderer each frame.</summary>
    public GlContext? Context { get; set; }

    /// <summary>When set, DrawCamera records cameras and renderer decisions into it (see <see cref="DrawTrace"/>).</summary>
    public DrawTrace? Trace { get; set; }

    // View-projection of the camera being traced, for the frustum flag. Only read while Trace is set.
    private float[]? _traceViewProj;

    /// <summary>Number of meshes currently retained in the GPU mesh cache.</summary>
    internal int CachedMeshCount => _meshes?.Count ?? 0;

    /// <summary>True while GL programs and mesh buffers are allocated (after the first draw, until Dispose).</summary>
    internal bool HasGlResources => _programs != null && _meshes != null;

    public GlSceneRenderer()
        : this(null, null)
    {
    }

    public GlSceneRenderer(GlContext context)
        : this(context, null)
    {
    }

    /// <param name="fonts">
    /// Glyph atlas cache shared with the 2D GUI pass (see GlBackendFactory). Null creates a private cache.
    /// </param>
    internal GlSceneRenderer(FontAtlasCache fonts)
        : this(null, fonts)
    {
    }

    private GlSceneRenderer(GlContext? context, FontAtlasCache? fonts)
    {
        Context = context;
        _fonts = fonts ?? new FontAtlasCache(DefaultAssets.RegularFontBytes, DefaultAssets.BoldFontBytes);
    }

    // ---- IRenderBackend ----

    /// <summary>Called by Camera.Render() / Camera.RenderWithShader(). Draws the camera into the currently bound framebuffer.</summary>
    public void RenderCamera(Camera camera, Shader replacementShader, string replacementTag)
    {
        GlContext? ctx = Context;
        if (ctx == null || camera == null) return;
        DrawCamera(ctx, camera, replacementShader, replacementTag);
    }

    public void Blit(Texture source, RenderTexture destination, Material material, int pass)
    {
        // Full-screen blits belong to the texture/post path; not part of the 3D scene pass yet.
    }

    public void BlitMultiTap(Texture source, RenderTexture destination, Material material, Vector2[] offsets)
    {
    }

    public void TextureChanged(Texture texture)
    {
        if (texture == null) return;
        Context?.Textures.Invalidate(texture);
    }

    public void ReadPixels(Texture2D target, Rect source, int destX, int destY)
    {
    }

    public void GLImmediate(int mode, Vector3[] vertices, Vector2[] texCoords, bool revertBackfacing)
    {
    }

    public void GizmoLine(Vector3 from, Vector3 to, Color color)
    {
    }

    public bool SetPass(Material material, int pass)
    {
        GlContext? ctx = Context;
        if (material == null || ctx == null || pass < 0 || pass >= material.passCount) return false;

        GL gl = ctx.Gl;
        EnsureResources(gl);

        SceneShaderInfo info = SceneShaderMap.Classify(
            material.shader == null ? null : material.shader.shaderName,
            material.renderQueue);
        GlProgram program = _programs![(int)info.Kind]!;
        program.Use();
        ApplyBlend(gl, info.Blend);
        BindMaterialUniforms(ctx, program, material, info);
        return true;
    }

    // ---- scene drawing ----

    /// <summary>
    /// Renders one camera into its pixelRect with clear flags, then opaque and transparent meshes.
    /// Returns true if the camera drew to the window framebuffer, false if skipped (e.g. targetTexture or empty rect).
    /// </summary>
    public bool DrawCamera(GlContext ctx, Camera camera, Shader? replacementShader = null, string? replacementTag = null)
    {
        if (camera == null) return false;
        CameraTrace? trace = null;
        if (Trace != null)
        {
            trace = DrawTraceRecorder.Camera(camera, replacementShader != null ? "RenderWithShader" : null);
            Trace.Cameras.Add(trace);
            Trace.CurrentCamera = trace;
        }

        // Render-texture targets are not supported in M3; those cameras are skipped so they cannot paint the window.
        if (camera.targetTexture != null)
        {
            if (trace != null) trace.SkipReason = "targetTexture (render textures are not drawn)";
            return false;
        }

        GL gl = ctx.Gl;
        EnsureResources(gl);
        _meshes!.Prune();

        Rect pr = camera.pixelRect;
        double sx = Screen.width > 0 ? ctx.FramebufferWidth / (double)Screen.width : 1.0;
        double sy = Screen.height > 0 ? ctx.FramebufferHeight / (double)Screen.height : 1.0;
        int x = (int)Math.Round(pr.x * sx);
        int y = (int)Math.Round(pr.y * sy);
        int w = (int)Math.Round(pr.width * sx);
        int h = (int)Math.Round(pr.height * sy);
        if (w <= 0 || h <= 0)
        {
            if (trace != null) trace.SkipReason = "empty pixel rect";
            return false;
        }

        gl.Enable(EnableCap.ScissorTest);
        gl.Scissor(x, y, (uint)w, (uint)h);
        gl.Viewport(x, y, (uint)w, (uint)h);
        gl.DepthMask(true);
        gl.ColorMask(true, true, true, false); // RGB only: the frame's alpha stays opaque (see GlFrameRenderer)
        ClearFor(gl, camera);
        _skybox.Draw(ctx, camera);
        gl.Disable(EnableCap.ScissorTest);

        float[] viewProj = SceneMath.ViewProjection(camera);
        float[] shimView = SceneMath.FromShim(camera.worldToCameraMatrix);
        List<DrawItem> opaque = new List<DrawItem>();
        List<DrawItem> transparent = new List<DrawItem>();
        CollectLights(out float[] lightPos, out float[] lightColor, out float[] lightSpotDir, out int lightCount);
        _traceViewProj = trace != null ? viewProj : null;
        CollectDraws(ctx, camera, shimView, replacementShader, replacementTag, opaque, transparent);
        int particleVertices = CollectParticleDraws(camera, shimView, replacementShader, transparent);
        if (trace != null)
        {
            trace.Rendered = true;
            trace.SubmeshDraws = opaque.Count + transparent.Count;
            trace.ParticleVertices = particleVertices;
        }

        float[] ambient = { DefaultAmbient.x, DefaultAmbient.y, DefaultAmbient.z };
        List<DrawItem> sortedOpaque = SceneSorting.SortOpaque(opaque, d => d.CameraDepth);
        List<SpriteDrawItem>? sprites = replacementShader == null ? CollectSpriteDraws(camera, shimView) : null;
        bool hasSprites = sprites is { Count: > 0 };
        if (hasSprites)
            foreach (SpriteDrawItem sprite in sprites!) transparent.Add(new DrawItem(sprite));
        List<DrawItem> sortedTransparent = SortTransparentDraws(transparent, hasSprites);

        gl.Enable(EnableCap.DepthTest);
        gl.DepthFunc(DepthFunction.Lequal);
        gl.Enable(EnableCap.CullFace);
        gl.CullFace(TriangleFace.Back);
        gl.Disable(EnableCap.Blend);
        gl.DepthMask(true);
        foreach (DrawItem item in sortedOpaque)
            Draw(ctx, item, viewProj, ambient, lightPos, lightColor, lightSpotDir, lightCount);

        // Meshes and particles share the transparent queue, back to front. Particle quads are not culled: their
        // winding follows the camera, not the author.
        if (particleVertices > 0)
        {
            _particleGl!.Upload(gl, _particleDraws.Vertices, particleVertices);
            _particleGl.Begin(gl, viewProj);
        }
        if (hasSprites)
        {
            _spriteGl.Upload(gl, SpriteVertices, _spriteDraws.VertexCount);
            _spriteGl.Begin(gl, viewProj);
        }
        foreach (DrawItem item in sortedTransparent)
        {
            if (item.Sprite is SpriteDrawItem sprite)
            {
                ApplyBlend(gl, SceneBlendMode.Alpha);
                gl.Disable(EnableCap.CullFace);
                _spriteGl.Draw(gl, ctx.Textures.Get(sprite.Texture), sprite.FirstVertex, sprite.VertexCount);
                gl.Enable(EnableCap.CullFace);
                continue;
            }
            ApplyBlend(gl, item.Info.Blend);
            if (item.Particle != null)
            {
                gl.Disable(EnableCap.CullFace);
                uint tex = ctx.Textures.Get(item.Particle.Material?.mainTexture);
                _particleGl!.Draw(gl, tex, item.Particle.FirstVertex, item.Particle.VertexCount);
                gl.Enable(EnableCap.CullFace);
            }
            else
            {
                Draw(ctx, item, viewProj, ambient, lightPos, lightColor, lightSpotDir, lightCount);
            }
        }
        if (hasSprites) _spriteGl.End(gl);
        if (particleVertices > 0) _particleGl!.End(gl);

        // TextMesh glyph quads: alpha-blended, after the meshes, back to front. Text writes no depth, so it composites
        // over transparent geometry in front of it regardless of distance (known gap, same as the transparent pass).
        List<TextMeshDrawItem> texts = CollectTextDraws(camera, shimView);
        _textMeshes!.Draw(gl, texts, viewProj);
        if (trace != null)
        {
            trace.Sprites = sprites?.Count ?? 0;
            trace.TextMeshes = texts.Count;
            GLEnum error = gl.GetError();
            if (error != GLEnum.NoError) trace.GlError = error.ToString();
            Trace!.CurrentCamera = null;
        }

        gl.Disable(EnableCap.Blend);
        gl.Disable(EnableCap.CullFace);
        gl.FrontFace(FrontFaceDirection.Ccw);
        gl.DepthMask(true);
        gl.BindVertexArray(0);
        gl.UseProgram(0);
        return true;
    }

    /// <summary>
    /// TextMesh draw items for one camera, sorted back to front. Pure CPU (no GL), so the collection can be tested
    /// without a context. DrawCamera draws the result after the opaque and transparent passes.
    /// </summary>
    internal List<TextMeshDrawItem> CollectTextDraws(Camera camera, float[] shimView)
    {
        List<TextMeshDrawItem> texts = TextMeshDrawList.Build(ObjectRegistry.OfType<TextMesh>(), _fonts,
                                                              camera, shimView, _textGeometry);
        texts.Sort((a, b) => b.CameraDepth.CompareTo(a.CameraDepth));
        return texts;
    }

    // UNVERIFIED: exact mixed renderer ordering, distance anchor and Unity's final tie-breaker.
    internal static List<DrawItem> SortTransparentDraws(List<DrawItem> transparent, bool hasSprites) => hasSprites
        ? transparent.OrderBy(d => d.Sprite?.LayerRank ?? SortingLayers.Rank(0))
                     .ThenBy(d => d.Sprite?.Order ?? 0).ThenByDescending(d => d.CameraDepth).ToList()
        : SceneSorting.SortTransparent(transparent, d => d.CameraDepth);

    internal float[] SpriteVertices => _spriteDraws.Vertices;

    internal List<SpriteDrawItem> CollectSpriteDraws(Camera camera, float[] shimView) =>
        _spriteDraws.Build(ObjectRegistry.OfType<SpriteRenderer>(), camera, shimView);

    /// <summary>Releases GL objects. Call on the window thread while the context is current.</summary>
    public void Dispose()
    {
        if (_programs != null)
        {
            foreach (GlProgram? p in _programs) p?.Dispose();
            _programs = null;
        }
        _meshes?.Dispose();
        _meshes = null;
        _textMeshes?.Dispose();
        _textMeshes = null;
        _particleGl?.Dispose();
        _particleGl = null;
        _spriteGl.Dispose();
        _skybox.Dispose();
        _gl = null;
    }

    private void EnsureResources(GL gl)
    {
        if (_gl == gl && _programs != null && _meshes != null) return;
        Dispose();
        _gl = gl;
        _programs = new GlProgram?[3];
        _programs[(int)SceneShaderKind.Lit] = new GlProgram(gl, GlShaderSources.Vertex, GlShaderSources.LitFragment);
        _programs[(int)SceneShaderKind.Unlit] = new GlProgram(gl, GlShaderSources.Vertex, GlShaderSources.UnlitFragment);
        _programs[(int)SceneShaderKind.Particle] = new GlProgram(gl, GlShaderSources.Vertex, GlShaderSources.ParticleFragment);
        _meshes = new GlMeshCache(gl);
        _textMeshes = new GlTextMeshRenderer(_fonts);
        _particleGl = new GlParticleRenderer();
    }

    private static void ClearFor(GL gl, Camera camera)
    {
        switch (camera.clearFlags)
        {
            case CameraClearFlags.Skybox: // The background pass paints over this when it can draw the sky material.
            case CameraClearFlags.SolidColor:
                Color bg = camera.backgroundColor;
                gl.ClearColor(bg.r, bg.g, bg.b, bg.a);
                gl.ClearDepth(1.0);
                gl.Clear((uint)(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit));
                break;
            case CameraClearFlags.Depth:
                gl.ClearDepth(1.0);
                gl.Clear((uint)ClearBufferMask.DepthBufferBit);
                break;
            case CameraClearFlags.Nothing:
                break;
        }
    }

    private static void ApplyBlend(GL gl, SceneBlendMode mode)
    {
        switch (mode)
        {
            case SceneBlendMode.Alpha:
                gl.Enable(EnableCap.Blend);
                gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
                gl.DepthMask(false);
                break;
            case SceneBlendMode.Additive:
                gl.Enable(EnableCap.Blend);
                gl.BlendFunc(BlendingFactor.One, BlendingFactor.One);
                gl.DepthMask(false);
                break;
            default:
                gl.Disable(EnableCap.Blend);
                gl.DepthMask(true);
                break;
        }
    }

    private static bool LayerIncluded(Camera camera, GameObject go)
    {
        int layer = go.layer;
        if (layer < 0 || layer > 31) return false;
        return ((camera.cullingMask >> layer) & 1) != 0;
    }

    /// <summary>
    /// Adds the particle items of ParticleRenderers to the transparent list and returns the vertex count to upload
    /// (0 when there are none). Particles are not drawn with a replacement shader (RenderWithShader), so that case
    /// returns 0. The camera velocity for the Stretch mode is the displacement since this camera was last drawn,
    /// divided by Time.deltaTime (UNVERIFIED against the original's definition).
    /// </summary>
    private int CollectParticleDraws(Camera camera, float[] shimView, Shader? replacementShader,
                                     List<DrawItem> transparent)
    {
        if (replacementShader != null) return 0;

        Vector3 pos = camera.transform.position;
        Vector3 velocity = Vector3.zero;
        float dt = Time.deltaTime;
        if (_lastCameraPositions.TryGetValue(camera, out Vector3 last) && dt > 0f)
            velocity = (pos - last) * (1f / dt);
        // Cameras are few; a bounded map avoids keeping destroyed ones alive.
        if (_lastCameraPositions.Count > 32) _lastCameraPositions.Clear();
        _lastCameraPositions[camera] = pos;

        List<ParticleDrawItem> items = _particleDraws.Build(ObjectRegistry.OfType<ParticleRenderer>(), camera,
                                                            shimView, velocity, ObjectRegistry.OfType<TrailRenderer>());
        foreach (ParticleDrawItem item in items)
            transparent.Add(new DrawItem(item));
        return _particleDraws.VertexCount;
    }

    private void CollectDraws(GlContext ctx, Camera camera, float[] shimView,
                              Shader? replacementShader, string? replacementTag,
                              List<DrawItem> opaque, List<DrawItem> transparent)
    {
        CameraTrace? trace = Trace?.CurrentCamera;
        foreach (MeshRenderer renderer in ObjectRegistry.OfType<MeshRenderer>())
        {
            if (trace != null) trace.Considered++;
            string? skip = SkipReason(camera, renderer);
            MeshFilter? filter = null;
            Mesh? mesh = null;
            if (skip == null)
            {
                filter = renderer.gameObject.GetComponent<MeshFilter>();
                mesh = filter == null ? null : filter.EffectiveMesh;
                if (filter == null) skip = "no MeshFilter";
                else if (mesh == null) skip = "no mesh";
            }
            if (skip != null)
            {
                if (trace != null) DrawTraceRecorder.Skipped(trace, renderer, skip);
                continue;
            }
            int before = opaque.Count + transparent.Count;
            AddRenderer(ctx, renderer, mesh!, shimView, replacementShader, replacementTag, opaque, transparent);
            if (trace != null) TraceDrawn(ctx, trace, renderer, mesh!, opaque.Count + transparent.Count - before);
        }

        foreach (SkinnedMeshRenderer renderer in ObjectRegistry.OfType<SkinnedMeshRenderer>())
        {
            // updateWhenOffscreen is hydrated for script reads; this GL path has no frustum/offscreen culling yet.
            if (trace != null) trace.Considered++;
            string? skip = SkipReason(camera, renderer);
            if (skip == null && renderer.sharedMesh == null) skip = "no mesh";
            if (skip != null)
            {
                if (trace != null) DrawTraceRecorder.Skipped(trace, renderer, skip);
                continue;
            }
            // Bones present: draw the CPU-skinned mesh for this frame. Otherwise the shared mesh's rest pose.
            Mesh? mesh = SkinnedDrawMesh(renderer, out GpuMesh? gpu);
            if (mesh == null)
            {
                if (trace != null) DrawTraceRecorder.Skipped(trace, renderer, "no mesh");
                continue;
            }
            int before = opaque.Count + transparent.Count;
            AddRenderer(ctx, renderer, mesh, shimView, replacementShader, replacementTag, opaque, transparent, gpu);
            if (trace != null) TraceDrawn(ctx, trace, renderer, mesh, opaque.Count + transparent.Count - before);
        }
    }

    /// <summary>First-order reason a renderer is not drawn by this camera, or null when it passes.</summary>
    internal static string? SkipReason(Camera camera, Renderer renderer)
    {
        if (!renderer.enabled) return "renderer disabled";
        if (!renderer.gameObject.activeInHierarchy) return "inactive";
        if (!LayerIncluded(camera, renderer.gameObject)) return "layer not in culling mask";
        return null;
    }

    private void TraceDrawn(GlContext ctx, CameraTrace trace, Renderer renderer, Mesh mesh, int items)
    {
        float[] model = SceneMath.FromShim(renderer.transform.localToWorldMatrix);
        List<string> flags = DrawTraceRecorder.DrawFlags(renderer, mesh, model, _traceViewProj, ctx.Textures);
        DrawTraceRecorder.Drawn(trace, renderer, mesh, items, flags);
    }

    /// <summary>
    /// The mesh a SkinnedMeshRenderer draws: the CPU-skinned scratch mesh (re-uploaded into its VBO) when the
    /// renderer has bones, bone weights and bind poses, else the shared mesh in rest pose. Exposed to tests so the
    /// draw-path decision can be asserted without a GL context (the GpuMesh is null then).
    /// </summary>
    internal Mesh? SkinnedDrawMesh(SkinnedMeshRenderer renderer, out GpuMesh? uploaded) =>
        SkinnedDrawMesh(renderer, out uploaded, null);

    /// <summary>Optional upload seam for verifying the per-frame deformed vertex stream without a GL context.</summary>
    internal Mesh? SkinnedDrawMesh(SkinnedMeshRenderer renderer, out GpuMesh? uploaded, Action<Mesh>? refreshVertices)
    {
        uploaded = null;
        Mesh? shared = renderer.sharedMesh;
        if (shared == null) return null;
        if (renderer.bones.Length == 0) return shared;

        SkinnedMeshRenderer.SkinScratch scratch = _skinScratch.GetValue(
            renderer, static _ => new SkinnedMeshRenderer.SkinScratch());
        Mesh? deformed = renderer.DeformForDraw(scratch);
        if (deformed == null) return shared;

        if (_meshes != null)
        {
            uploaded = _meshes.GetDynamic(deformed, out bool created);
            if (!created)
            {
                if (refreshVertices != null) refreshVertices(deformed);
                else _meshes.RefreshVertices(uploaded, deformed);
            }
        }
        else
        {
            refreshVertices?.Invoke(deformed);
        }

        return deformed;
    }

    private void AddRenderer(GlContext ctx, Renderer renderer, Mesh mesh, float[] shimView,
                             Shader? replacementShader, string? replacementTag,
                             List<DrawItem> opaque, List<DrawItem> transparent, GpuMesh? uploaded = null)
    {
        GpuMesh gpu = uploaded ?? _meshes!.Get(mesh);
        float[] model = SceneMath.FromShim(renderer.transform.localToWorldMatrix);
        float[] normal = SceneMath.NormalMatrix3(model);
        bool mirrored = SceneMath.Upper3x3Determinant(model) < 0f;

        // Sort by camera-space depth of the world-space bounds center (or transform pivot if empty).
        float cx, cy, cz;
        if (mesh.vertexCount > 0)
        {
            Vector3 lc = mesh.bounds.center;
            SceneMath.TransformPoint(model, lc.x, lc.y, lc.z, out cx, out cy, out cz, out _);
        }
        else
        {
            Vector3 p = renderer.transform.position;
            cx = p.x; cy = p.y; cz = p.z;
        }
        float cameraDepth = shimView[8] * cx + shimView[9] * cy + shimView[10] * cz + shimView[11];

        AppendMeshRendererItems(renderer, mesh, gpu.Submeshes, model, normal, cameraDepth, mirrored,
                                replacementShader, replacementTag, opaque, transparent);
    }

    /// <summary>
    /// The draw items one mesh renderer contributes: the same code AddRenderer runs after uploading the mesh. Static-batch
    /// renderers (#188) draw only the submeshes their m_SubsetIndices select; others draw every submesh. Submeshes with no
    /// indices are skipped. Takes the uploaded submeshes as a parameter, so tests can drive it with real bundle renderers
    /// without a GL context.
    /// </summary>
    internal void AppendMeshRendererItems(Renderer renderer, Mesh mesh, GpuSubmesh[] submeshes, float[] model, float[] normal,
                                          float cameraDepth, bool mirrored, Shader? replacementShader, string? replacementTag,
                                          List<DrawItem> opaque, List<DrawItem> transparent)
    {
        Material[] mats = renderer.EffectiveMaterials;
        int subCount = Math.Min(submeshes.Length, Math.Max(1, mesh.subMeshCount));
        int[] subsets = renderer is MeshRenderer meshRenderer ? meshRenderer.SubsetIndices : Array.Empty<int>();
        PlanSubmeshes(subsets, subCount, mats.Length, _plan);
        foreach ((int s, int m) in _plan)
        {
            if (submeshes[s].IndexCount == 0) continue;
            AddSubmesh(submeshes[s], m < 0 ? null : mats[m], model, normal, cameraDepth, mirrored, replacementShader, replacementTag, opaque, transparent);
        }
    }

    /// <summary>
    /// Fills <paramref name="plan"/> with the (submesh, material index) pairs a renderer draws. With a static-batch subset
    /// list (#188) entry i selects submesh subsets[i] drawn with material i; out-of-range or repeated submeshes are dropped,
    /// so no submesh is drawn twice by one renderer. Without a list every submesh s is drawn with material min(s, last).
    /// Material index is -1 when the renderer has no materials. The list is cleared and reused; the duplicate check scans
    /// the plan, which holds at most one entry per material, so it allocates nothing.
    /// </summary>
    internal static void PlanSubmeshes(int[] subsets, int subCount, int materialCount, List<(int Submesh, int Material)> plan)
    {
        plan.Clear();
        if (subsets.Length > 0)
        {
            for (int i = 0; i < subsets.Length; i++)
            {
                int s = subsets[i];
                if (s < 0 || s >= subCount || ContainsSubmesh(plan, s)) continue;
                plan.Add((s, materialCount == 0 ? -1 : Math.Min(i, materialCount - 1)));
            }

            return;
        }

        for (int s = 0; s < subCount; s++)
        {
            plan.Add((s, materialCount == 0 ? -1 : Math.Min(s, materialCount - 1)));
        }
    }

    private static bool ContainsSubmesh(List<(int Submesh, int Material)> plan, int submesh)
    {
        foreach ((int s, int _) in plan)
        {
            if (s == submesh) return true;
        }

        return false;
    }

    private static void AddSubmesh(GpuSubmesh submesh, Material? mat, float[] model, float[] normal, float cameraDepth,
                                   bool mirrored, Shader? replacementShader, string? replacementTag,
                                   List<DrawItem> opaque, List<DrawItem> transparent)
    {
        SceneShaderInfo info;
        if (replacementShader != null)
        {
            if (!string.IsNullOrEmpty(replacementTag))
            {
                if (mat == null || string.IsNullOrEmpty(mat.GetTag(replacementTag, false)))
                    return;
            }
            int queue = mat != null ? mat.renderQueue : 2000;
            info = SceneShaderMap.Classify(replacementShader.shaderName, queue);
        }
        else
        {
            info = mat == null
                ? SceneShaderMap.Classify(null, 2000)
                : SceneShaderMap.Classify(mat.shader == null ? null : mat.shader.shaderName, mat.renderQueue);
        }

        DrawItem item = new DrawItem(submesh, mat, info, model, normal, cameraDepth, mirrored);
        if (info.IsTransparent) transparent.Add(item);
        else opaque.Add(item);
    }

    internal static void CollectLights(out float[] lightPos, out float[] lightColor, out float[] lightSpotDir, out int count)
    {
        lightPos = new float[MaxLights * 4];
        lightColor = new float[MaxLights * 4];
        lightSpotDir = new float[MaxLights * 4];
        for (int i = 0; i < MaxLights; i++) lightSpotDir[i * 4 + 3] = -2f;
        count = 0;
        foreach (Light light in ObjectRegistry.OfType<Light>())
        {
            if (count >= MaxLights) break;
            if (!light.enabled || !light.gameObject.activeInHierarchy) continue;
            if (light.type != LightType.Directional && light.type != LightType.Point && light.type != LightType.Spot) continue;
            Color c = light.color;
            float intensity = light.intensity;
            int o = count * 4;
            if (light.type == LightType.Directional)
            {
                // Lights shine along transform.forward; the shader wants the direction toward the light.
                Vector3 toLight = -light.transform.forward;
                lightPos[o] = toLight.x;
                lightPos[o + 1] = toLight.y;
                lightPos[o + 2] = toLight.z;
                lightPos[o + 3] = 0f;
            }
            else
            {
                Vector3 pos = light.transform.position;
                lightPos[o] = pos.x;
                lightPos[o + 1] = pos.y;
                lightPos[o + 2] = pos.z;
                lightPos[o + 3] = 1f;
                if (light.type == LightType.Spot)
                {
                    Vector3 fwd = light.transform.forward;
                    float len = (float)Math.Sqrt(fwd.x * fwd.x + fwd.y * fwd.y + fwd.z * fwd.z);
                    if (len > 1e-6f) { fwd.x /= len; fwd.y /= len; fwd.z /= len; }
                    else { fwd = new Vector3(0f, 0f, 1f); }
                    float halfDeg = Math.Clamp(light.spotAngle, 1f, 179f) * 0.5f;
                    lightSpotDir[o] = fwd.x;
                    lightSpotDir[o + 1] = fwd.y;
                    lightSpotDir[o + 2] = fwd.z;
                    lightSpotDir[o + 3] = (float)Math.Cos(halfDeg * Math.PI / 180.0);
                }
            }
            lightColor[o] = c.r * intensity;
            lightColor[o + 1] = c.g * intensity;
            lightColor[o + 2] = c.b * intensity;
            lightColor[o + 3] = light.range > 0f ? light.range : 10f;
            count++;
        }
    }

    private static void BindMaterialUniforms(GlContext ctx, GlProgram program, Material? mat, SceneShaderInfo info)
    {
        Color tint = mat != null ? mat.color : new Color(1f, 1f, 1f, 1f);
        Vector2 scale = mat != null ? mat.mainTextureScale : new Vector2(1f, 1f);
        Vector2 offset = mat != null ? mat.mainTextureOffset : new Vector2(0f, 0f);
        program.SetVec4("uMainST", scale.x, scale.y, offset.x, offset.y);
        program.SetVec4("uColor", tint.r, tint.g, tint.b, tint.a);
        float cutoff = -1f;
        if (info.AlphaTest)
            cutoff = mat != null && mat.HasProperty("_Cutoff") ? mat.GetFloat("_Cutoff") : 0.5f;
        program.SetFloat("uCutoff", cutoff);
        program.SetFloat("uEmissive", info.Emissive ? 0.5f : 0f);
        program.SetInt("uMainTex", 0);

        uint tex = ctx.Textures.Get(mat != null ? mat.mainTexture : null);
        ctx.Gl.ActiveTexture(TextureUnit.Texture0);
        ctx.Gl.BindTexture(TextureTarget.Texture2D, tex);
    }

    private void Draw(GlContext ctx, DrawItem item, float[] viewProj, float[] ambient,
                      float[] lightPos, float[] lightColor, float[] lightSpotDir, int lightCount)
    {
        GL gl = ctx.Gl;
        GlProgram program = _programs![(int)item.Info.Kind]!;
        program.Use();

        // Unity uses left-handed CW front faces; mirrored transforms (negative scale determinant) flip winding to CCW.
        gl.FrontFace(item.Mirrored ? FrontFaceDirection.Ccw : FrontFaceDirection.CW);

        program.SetMat4RowMajor("uViewProj", viewProj);
        program.SetMat4RowMajor("uModel", item.Model);
        program.SetMat3RowMajor("uNormalMatrix", item.Normal);
        program.SetVec3("uAmbient", ambient[0], ambient[1], ambient[2]);
        program.SetInt("uLightCount", lightCount);
        program.SetVec4Array("uLightPos", lightPos);
        program.SetVec4Array("uLightColor", lightColor);
        program.SetVec4Array("uLightSpotDir", lightSpotDir);

        BindMaterialUniforms(ctx, program, item.Material, item.Info);

        gl.BindVertexArray(item.Submesh.Vao);
        unsafe
        {
            gl.DrawElements(PrimitiveType.Triangles, (uint)item.Submesh.IndexCount, DrawElementsType.UnsignedInt, (void*)0);
        }
        gl.BindVertexArray(0);
    }

    internal readonly struct DrawItem
    {
        public DrawItem(GpuSubmesh submesh, Material? material, SceneShaderInfo info,
                        float[] model, float[] normal, float cameraDepth, bool mirrored)
        {
            Submesh = submesh;
            Material = material;
            Info = info;
            Model = model;
            Normal = normal;
            CameraDepth = cameraDepth;
            Mirrored = mirrored;
            Particle = null;
        }

        /// <summary>A ParticleRenderer run. Drawn by GlParticleRenderer; the mesh fields are unused.</summary>
        public DrawItem(ParticleDrawItem particle)
        {
            Submesh = default;
            Material = particle.Material;
            Info = particle.Info;
            Model = IdentityMatrix;
            Normal = IdentityNormal;
            CameraDepth = particle.CameraDepth;
            Mirrored = false;
            Particle = particle;
        }

        public DrawItem(SpriteDrawItem sprite) : this()
        {
            Sprite = sprite;
            Model = IdentityMatrix;
            Normal = IdentityNormal;
            CameraDepth = sprite.Distance;
        }

        public SpriteDrawItem? Sprite { get; }
        public GpuSubmesh Submesh { get; }
        public Material? Material { get; }
        public SceneShaderInfo Info { get; }
        public float[] Model { get; }
        public float[] Normal { get; }
        public float CameraDepth { get; }
        public bool Mirrored { get; }
        public ParticleDrawItem? Particle { get; }
    }
}
