#nullable enable

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using UnityEngine;
using Texture = UnityEngine.Texture;

namespace Uwp.Backend.SilkGL;

/// <summary>
/// Draw diagnostics for one rendered frame (<c>uwp screenshot --trace-draws</c>): every camera with its state, every
/// mesh renderer the scene pass considered for each camera with the reason it was skipped or the flags it was drawn
/// with, the particle/sprite/TextMesh counts, every GUITexture/GUIText/OnGUI draw with its screen rect, and texture
/// uploads that fell back to white during the run. The renderers only record into it when one is installed, so a
/// normal frame pays a null check per renderer.
/// </summary>
public sealed class DrawTrace
{
    /// <summary>Renderer rows kept per camera; the counts in <see cref="CameraTrace.Skipped"/> cover all of them.</summary>
    public const int MaxRenderersPerCamera = 400;

    /// <summary>GUI draw rows kept per frame; <see cref="GuiDrawTotal"/> counts all of them.</summary>
    public const int MaxGuiDraws = 400;

    /// <summary>Texture failures kept per run.</summary>
    public const int MaxTextureFailures = 200;

    public int Frame { get; set; }
    public int ScreenWidth { get; set; }
    public int ScreenHeight { get; set; }
    public int FramebufferWidth { get; set; }
    public int FramebufferHeight { get; set; }

    /// <summary>Cameras drawn to the window this frame.</summary>
    public int CamerasRendered { get; set; }

    /// <summary>Every camera object, enabled or not, in draw order for the enabled ones.</summary>
    public List<CameraTrace> Cameras { get; } = new();

    /// <summary>Live Renderer components by concrete type (all types, drawn or not by this backend).</summary>
    public SortedDictionary<string, int> RendererTypes { get; } = new(StringComparer.Ordinal);

    public List<GuiDrawTrace> Gui { get; } = new();
    public int GuiDrawTotal { get; set; }

    /// <summary>GUIElements that were present but not drawn, with the reason.</summary>
    public List<string> GuiSkipped { get; } = new();

    /// <summary>Texture uploads that failed during the whole run (the renderer drew white for them).</summary>
    public List<string> TextureFailures { get; } = new();

    /// <summary>Which GUI source the next recorded GUI draw comes from (GUITexture, GUIText or OnGUI).</summary>
    [JsonIgnore]
    internal string GuiSource { get; set; } = "OnGUI";

    [JsonIgnore]
    internal CameraTrace? CurrentCamera { get; set; }

    private readonly HashSet<string> _failureKeys = new(StringComparer.Ordinal);

    internal void AddTextureFailure(Texture texture, string reason)
    {
        string name = texture == null ? "(null)" : $"{texture.name} {Describe(texture)}";
        string key = name + "|" + reason;
        if (!_failureKeys.Add(key) || TextureFailures.Count >= MaxTextureFailures) return;
        TextureFailures.Add($"{name}: {reason}");
    }

    internal void AddGui(string kind, Rect rect, Texture? texture, string textureState, Color color, string? text = null)
    {
        GuiDrawTotal++;
        if (Gui.Count >= MaxGuiDraws) return;
        Gui.Add(new GuiDrawTrace
        {
            Source = GuiSource,
            Kind = kind,
            Rect = new[] { rect.x, rect.y, rect.width, rect.height },
            Texture = texture == null ? null : $"{texture.name} {Describe(texture)}",
            TextureState = textureState,
            Color = new[] { color.r, color.g, color.b, color.a },
            Text = text == null ? null : (text.Length > 40 ? text.Substring(0, 40) : text),
        });
    }

    internal static string Describe(Texture texture)
    {
        string format = texture is Texture2D t2 ? t2.format.ToString() : texture.GetType().Name;
        return $"{texture.width}x{texture.height} {format}";
    }

    internal static string NameOf(Component c) => c.gameObject == null ? "(no object)" : PathOf(c.gameObject.transform);

    private static string PathOf(Transform t)
    {
        string path = t.gameObject.name;
        int depth = 0;
        for (Transform? p = t.parent; p != null && depth < 6; p = p.parent, depth++) path = p.gameObject.name + "/" + path;
        return path;
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
}

public sealed class CameraTrace
{
    public string Name { get; set; } = string.Empty;
    public bool Enabled { get; set; }

    /// <summary>True when the scene pass drew this camera to the window.</summary>
    public bool Rendered { get; set; }

    /// <summary>Why the camera was not rendered (disabled, targetTexture, empty rect), else null.</summary>
    public string? SkipReason { get; set; }

    public float Depth { get; set; }
    public string ClearFlags { get; set; } = string.Empty;
    public float[] Background { get; set; } = Array.Empty<float>();
    public int CullingMask { get; set; }
    public float[] Rect { get; set; } = Array.Empty<float>();
    public float[] PixelRect { get; set; } = Array.Empty<float>();
    public string? TargetTexture { get; set; }
    public bool Orthographic { get; set; }
    public float OrthographicSize { get; set; }
    public float FieldOfView { get; set; }
    public float Near { get; set; }
    public float Far { get; set; }
    public float[] Position { get; set; } = Array.Empty<float>();
    public float[] Rotation { get; set; } = Array.Empty<float>();

    /// <summary>How the camera was drawn when not by the frame loop (e.g. RenderWithShader), else null.</summary>
    public string? Note { get; set; }

    /// <summary>First glGetError after the camera's draws, when not GL_NO_ERROR.</summary>
    public string? GlError { get; set; }

    public int Considered { get; set; }
    public int Drawn { get; set; }
    public int SubmeshDraws { get; set; }
    public int ParticleVertices { get; set; }
    public int Sprites { get; set; }
    public int TextMeshes { get; set; }

    /// <summary>Renderers not drawn for this camera, by reason.</summary>
    public SortedDictionary<string, int> Skipped { get; } = new(StringComparer.Ordinal);

    /// <summary>Drawn renderers carrying a warning flag (outside frustum, white fallback texture, zero alpha...).</summary>
    public SortedDictionary<string, int> DrawnFlags { get; } = new(StringComparer.Ordinal);

    public List<RendererTrace> Renderers { get; } = new();

    internal void Skip(string reason) => Skipped[reason] = Skipped.TryGetValue(reason, out int n) ? n + 1 : 1;

    internal void Flag(string flag) => DrawnFlags[flag] = DrawnFlags.TryGetValue(flag, out int n) ? n + 1 : 1;
}

public sealed class RendererTrace
{
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public int Layer { get; set; }
    public bool Drawn { get; set; }
    public string? Reason { get; set; }
    public string? Mesh { get; set; }
    public int Submeshes { get; set; }
    public List<string>? Materials { get; set; }
    public List<string>? Flags { get; set; }
}

/// <summary>Builds trace rows. Pure CPU apart from the texture cache lookup, so it can be tested without GL.</summary>
internal static class DrawTraceRecorder
{
    // Reasons common enough to flood the rows (prefab instances parked inactive); counted only.
    private static bool CountOnly(string reason) => reason is "inactive" or "renderer disabled";

    internal static CameraTrace Camera(Camera camera, string? note)
    {
        Color bg = camera.backgroundColor;
        Rect r = camera.rect;
        Rect pr = camera.pixelRect;
        Transform t = camera.transform;
        Vector3 p = t.position;
        Vector3 e = t.eulerAngles;
        RenderTexture target = camera.targetTexture;
        return new CameraTrace
        {
            Name = DrawTrace.NameOf(camera),
            Enabled = camera.isActiveAndEnabled,
            Note = note,
            Depth = camera.depth,
            ClearFlags = camera.clearFlags.ToString(),
            Background = new[] { bg.r, bg.g, bg.b, bg.a },
            CullingMask = camera.cullingMask,
            Rect = new[] { r.x, r.y, r.width, r.height },
            PixelRect = new[] { pr.x, pr.y, pr.width, pr.height },
            TargetTexture = target == null ? null : $"{target.name} {target.width}x{target.height}",
            Orthographic = camera.orthographic,
            OrthographicSize = camera.orthographicSize,
            FieldOfView = camera.fieldOfView,
            Near = camera.nearClipPlane,
            Far = camera.farClipPlane,
            Position = new[] { p.x, p.y, p.z },
            Rotation = new[] { e.x, e.y, e.z },
        };
    }

    internal static void Skipped(CameraTrace trace, Renderer renderer, string reason)
    {
        trace.Skip(reason);
        if (CountOnly(reason) || trace.Renderers.Count >= DrawTrace.MaxRenderersPerCamera) return;
        trace.Renderers.Add(new RendererTrace
        {
            Name = DrawTrace.NameOf(renderer),
            Type = renderer.GetType().Name,
            Layer = renderer.gameObject.layer,
            Drawn = false,
            Reason = reason,
        });
    }

    internal static void Drawn(CameraTrace trace, Renderer renderer, Mesh mesh, int items, List<string> flags)
    {
        bool drawn = items > 0;
        string? reason = null;
        if (!drawn)
        {
            reason = mesh.vertexCount == 0 ? "mesh empty (no vertices)" : "mesh empty (no indices)";
            trace.Skip(reason);
        }
        else
        {
            trace.Drawn++;
            foreach (string f in flags) trace.Flag(f);
        }

        if (trace.Renderers.Count >= DrawTrace.MaxRenderersPerCamera) return;
        var materials = new List<string>();
        foreach (Material m in renderer.EffectiveMaterials)
            materials.Add(m == null ? "(null)" : $"{m.name} [{(m.shader == null ? "no shader" : m.shader.shaderName)}]");
        trace.Renderers.Add(new RendererTrace
        {
            Name = DrawTrace.NameOf(renderer),
            Type = renderer.GetType().Name,
            Layer = renderer.gameObject.layer,
            Drawn = drawn,
            Reason = reason,
            Mesh = $"{mesh.name} v{mesh.vertexCount} sub{mesh.subMeshCount}",
            Submeshes = items,
            Materials = materials,
            Flags = flags.Count == 0 ? null : flags,
        });
    }

    /// <summary>
    /// Warning flags for a renderer the scene pass draws: missing material or shader, a main texture that fell back to
    /// white, a transparent material with zero alpha, and world bounds entirely outside the camera frustum.
    /// </summary>
    internal static List<string> DrawFlags(Renderer renderer, Mesh mesh, float[] model, float[]? viewProj, IGlTextureCache? textures)
    {
        var flags = new List<string>();
        Material[] mats = renderer.EffectiveMaterials;
        if (mats.Length == 0) flags.Add("material missing");
        foreach (Material m in mats)
        {
            if (m == null) { flags.Add("material missing"); continue; }
            string? shaderName = m.shader == null ? null : m.shader.shaderName;
            if (string.IsNullOrEmpty(shaderName)) flags.Add("shader unresolved");
            SceneShaderInfo info = SceneShaderMap.Classify(shaderName, m.renderQueue);
            if (info.IsTransparent && m.color.a <= 0.004f) flags.Add("zero alpha");
            Texture main = m.mainTexture;
            if (main != null && textures != null && textures.Get(main) == textures.White)
                flags.Add("texture undecoded (white): " + DrawTrace.Describe(main));
        }

        if (viewProj != null && mesh.vertexCount > 0 && OutsideFrustum(mesh.bounds, model, viewProj))
            flags.Add("outside frustum");
        return flags;
    }

    /// <summary>True when all eight corners of the local bounds lie beyond one clip plane.</summary>
    internal static bool OutsideFrustum(Bounds local, float[] model, float[] viewProj)
    {
        float[] mvp = SceneMath.Multiply(viewProj, model);
        Vector3 c = local.center, x = local.extents;
        int[] outside = new int[6];
        for (int i = 0; i < 8; i++)
        {
            float px = c.x + ((i & 1) != 0 ? x.x : -x.x);
            float py = c.y + ((i & 2) != 0 ? x.y : -x.y);
            float pz = c.z + ((i & 4) != 0 ? x.z : -x.z);
            SceneMath.TransformPoint(mvp, px, py, pz, out float cx, out float cy, out float cz, out float cw);
            if (cx < -cw) outside[0]++;
            if (cx > cw) outside[1]++;
            if (cy < -cw) outside[2]++;
            if (cy > cw) outside[3]++;
            if (cz < -cw) outside[4]++;
            if (cz > cw) outside[5]++;
        }

        foreach (int n in outside) if (n == 8) return true;
        return false;
    }
}

public sealed class GuiDrawTrace
{
    public string Source { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;

    /// <summary>x, y, width, height in top-left logical screen pixels.</summary>
    public float[] Rect { get; set; } = Array.Empty<float>();
    public string? Texture { get; set; }

    /// <summary>none (untextured), ok, or fallback (upload failed, drawn white).</summary>
    public string TextureState { get; set; } = string.Empty;
    public float[] Color { get; set; } = Array.Empty<float>();
    public string? Text { get; set; }
}
