#nullable enable

using System;
using System.Collections.Generic;
using System.Text;
using Uwp.Formats.Serialized;
using FA = Uwp.Formats.Assets;
using UE = UnityEngine;

namespace Uwp.Runtime.Player;

/// <summary>
/// Creates and hydrates clean-room shim objects for built-in Unity classes (components and assets).
/// Shell creation never reads references; <see cref="Populate"/> binds values and PPtrs afterwards, so the loader
/// can register each shell in its cache before any recursion happens.
/// </summary>
internal static class BuiltinComponentFactory
{
    private const int ClassCamera = 20;
    private const int ClassAnimationClip = 74;
    private const int ClassAnimation = 111;
    private const int ClassCapsuleCollider = 136;
    private const int ClassSphereCollider = 135;
    private const int ClassLineRenderer = 120;
    private const int ClassPhysicMaterial = 134;

    private sealed record Spec(Func<UE.Object> Create, bool IsComponent, (string Raw, string Member)[] Fields);

    private static readonly Dictionary<int, Spec> s_specs = Build();

    private static readonly Dictionary<int, string> s_names = new()
    {
        [FA.ClassId.Camera] = "Camera",
        [FA.ClassId.Material] = "Material",
        [FA.ClassId.MeshRenderer] = "MeshRenderer",
        [FA.ClassId.Texture2D] = "Texture2D",
        [FA.ClassId.MeshFilter] = "MeshFilter",
        [FA.ClassId.Mesh] = "Mesh",
        [FA.ClassId.Shader] = "Shader",
        [FA.ClassId.TextAsset] = "TextAsset",
        [FA.ClassId.AudioClip] = "AudioClip",
        [FA.ClassId.Light] = "Light",
        [FA.ClassId.Font] = "Font",
        [FA.ClassId.GUITexture] = "GUITexture",
        [FA.ClassId.GUIText] = "GUIText",
        [ClassAnimation] = "Animation",
        [ClassAnimationClip] = "AnimationClip",
        [54] = "Rigidbody",
        [64] = "MeshCollider",
        [65] = "BoxCollider",
        [ClassSphereCollider] = "SphereCollider",
        [ClassCapsuleCollider] = "CapsuleCollider",
        [ClassLineRenderer] = "LineRenderer",
        [ClassPhysicMaterial] = "PhysicMaterial",
        [81] = "AudioListener",
        [82] = "AudioSource",
    };

    /// <summary>True when the class is a built-in this factory can create.</summary>
    public static bool IsKnown(int classId) => s_specs.ContainsKey(classId);

    /// <summary>True for built-in components (attached to a GameObject through m_GameObject).</summary>
    public static bool IsComponent(int classId) => s_specs.TryGetValue(classId, out Spec? s) && s.IsComponent;

    /// <summary>Readable class name for diagnostics.</summary>
    public static string NameOf(int classId) => s_names.TryGetValue(classId, out string? n) ? n : $"class {classId}";

    /// <summary>Creates an empty shim object of the built-in class. Null when the class is unsupported or the data is unusable.</summary>
    public static UE.Object? CreateShell(int classId, TypeTreeObject raw, ValueBinder binder)
    {
        switch (classId)
        {
            case FA.ClassId.Texture2D:
                return CreateTexture(raw, binder);
            case FA.ClassId.Material:
                return CreateMaterial(raw, binder);
            case FA.ClassId.TextAsset:
                return new UE.TextAsset(TreeValues.Str(TreeValues.Get(raw, "m_Script")) is { Length: > 0 } s
                    ? s
                    : Encoding.UTF8.GetString(TreeValues.Bytes(TreeValues.Get(raw, "m_Script"))));
        }

        return s_specs.TryGetValue(classId, out Spec? spec) ? spec.Create() : null;
    }

    /// <summary>Binds the raw field values and PPtr references onto a freshly created shell.</summary>
    public static void Populate(UE.Object shim, int classId, TypeTreeObject raw, ValueBinder binder)
    {
        if (shim is UE.Behaviour behaviour)
        {
            // Direct field write: the enabled setter would run lifecycle hooks.
            behaviour.m_Enabled = TreeValues.Bool(TreeValues.Get(raw, "m_Enabled"), true);
        }
        else if (shim is UE.Renderer renderer && TreeValues.Get(raw, "m_Enabled") is { } rendererEnabled)
        {
            // Renderer is a Component, not a Behaviour, but it serializes m_Enabled too.
            renderer.enabled = TreeValues.Bool(rendererEnabled, true);
        }

        if (shim is UE.LineRenderer line)
        {
            line.useWorldSpace = TreeValues.Bool(TreeValues.Get(raw, "m_UseWorldSpace"), true);
            List<object?> positions = TreeValues.Items(TreeValues.Get(raw, "m_Positions"));
            line.SetVertexCount(positions.Count);
            for (int i = 0; i < positions.Count; i++)
            {
                if (positions[i] is IDictionary<string, object?> p)
                {
                    line.SetPosition(i, new UE.Vector3(
                        TreeValues.Float(TreeValues.Get(p, "x")),
                        TreeValues.Float(TreeValues.Get(p, "y")),
                        TreeValues.Float(TreeValues.Get(p, "z"))));
                }
            }
        }

        switch (classId)
        {
            case FA.ClassId.Texture2D:
                PopulateTexture((UE.Texture2D)shim, raw, binder);
                return;
            case FA.ClassId.Material:
                PopulateMaterial((UE.Material)shim, raw, binder);
                return;
            case FA.ClassId.Mesh:
                PopulateMesh((UE.Mesh)shim, raw, binder);
                return;
            case ClassAnimation:
                foreach (object? item in TreeValues.Items(TreeValues.Get(raw, "m_Animations")))
                {
                    if (TreeValues.TryPPtr(item, out PPtr pp) && binder.Resolve(pp) is UE.AnimationClip clip)
                    {
                        ((UE.Animation)shim).AddClip(clip, clip.name);
                    }
                }

                return;
        }

        if (!s_specs.TryGetValue(classId, out Spec? spec))
        {
            return;
        }

        foreach ((string rawName, string member) in spec.Fields)
        {
            binder.Set(shim, member, TreeValues.Get(raw, rawName));
        }
    }

    private static Dictionary<int, Spec> Build()
    {
        var m = new Dictionary<int, Spec>();
        void Component(int id, Func<UE.Object> create, params (string, string)[] fields) =>
            m[id] = new Spec(create, true, fields);
        void Asset(int id, Func<UE.Object> create, params (string, string)[] fields) =>
            m[id] = new Spec(create, false, fields);

        Component(ClassCamera, () => new UE.Camera(),
            ("m_Depth", "depth"), ("m_ClearFlags", "clearFlags"), ("m_BackGroundColor", "backgroundColor"),
            ("near clip plane", "nearClipPlane"), ("far clip plane", "farClipPlane"),
            ("field of view", "fieldOfView"), ("orthographic", "orthographic"), ("orthographic size", "orthographicSize"));
        Component(FA.ClassId.Light, () => new UE.Light(),
            ("m_Type", "type"), ("m_Color", "color"), ("m_Intensity", "intensity"), ("m_Range", "range"), ("m_SpotAngle", "spotAngle"));
        Component(FA.ClassId.MeshRenderer, () => new UE.MeshRenderer(),
            ("m_CastShadows", "castShadows"), ("m_ReceiveShadows", "receiveShadows"), ("m_Materials", "sharedMaterials"));
        Component(FA.ClassId.MeshFilter, () => new UE.MeshFilter(), ("m_Mesh", "mesh"));
        Component(54, () => new UE.Rigidbody(),
            ("m_Mass", "mass"), ("m_Drag", "drag"), ("m_AngularDrag", "angularDrag"),
            ("m_UseGravity", "useGravity"), ("m_IsKinematic", "isKinematic"));
        Component(64, () => new UE.MeshCollider(),
            ("m_IsTrigger", "isTrigger"), ("m_Material", "sharedMaterial"), ("m_Mesh", "sharedMesh"));
        Component(65, () => new UE.BoxCollider(),
            ("m_IsTrigger", "isTrigger"), ("m_Material", "sharedMaterial"), ("m_Center", "center"), ("m_Size", "size"));
        Component(ClassSphereCollider, () => new UE.SphereCollider(),
            ("m_IsTrigger", "isTrigger"), ("m_Material", "sharedMaterial"), ("m_Center", "center"), ("m_Radius", "radius"));
        Component(ClassCapsuleCollider, () => new UE.CapsuleCollider(),
            ("m_IsTrigger", "isTrigger"), ("m_Material", "sharedMaterial"), ("m_Center", "center"),
            ("m_Radius", "radius"), ("m_Height", "height"));
        Component(143, () => new UE.CharacterController(),
            ("m_Height", "height"), ("m_Radius", "radius"), ("m_SlopeLimit", "slopeLimit"),
            ("m_StepOffset", "stepOffset"), ("m_Center", "center"));
        Component(92, () => new UE.GUILayer());
        Component(81, () => new UE.AudioListener());
        Component(82, () => new UE.AudioSource(),
            ("m_audioClip", "clip"), ("m_Volume", "volume"), ("m_Pitch", "pitch"),
            ("m_Loop", "loop"), ("m_Mute", "mute"), ("m_PlayOnAwake", "playOnAwake"));
        Component(ClassAnimation, () => new UE.Animation());
        Component(FA.ClassId.GUITexture, () => new UE.GUITexture(),
            ("m_Texture", "texture"), ("m_Color", "color"), ("m_PixelInset", "pixelInset"));
        Component(FA.ClassId.GUIText, () => new UE.GUIText(),
            ("m_Text", "text"), ("m_Font", "font"), ("m_FontSize", "fontSize"), ("m_Color", "color"),
            ("m_PixelOffset", "pixelOffset"), ("m_Alignment", "alignment"), ("m_Anchor", "anchor"));
        Component(ClassLineRenderer, () => new UE.LineRenderer(), ("m_CastShadows", "castShadows"), ("m_ReceiveShadows", "receiveShadows"), ("m_Materials", "sharedMaterials"));
        Asset(ClassPhysicMaterial, () => new UE.PhysicMaterial(),
            ("m_DynamicFriction", "dynamicFriction"), ("m_StaticFriction", "staticFriction"), ("m_Bounciness", "bounciness"));

        Asset(FA.ClassId.Texture2D, () => new UE.Texture2D(1, 1));
        Asset(FA.ClassId.Material, () => new UE.Material(new UE.Shader()));
        Asset(FA.ClassId.Mesh, () => new UE.Mesh());
        Asset(FA.ClassId.Shader, () => new UE.Shader());
        Asset(FA.ClassId.TextAsset, () => new UE.TextAsset());
        Asset(ClassAnimationClip, () => new UE.AnimationClip());
        Asset(FA.ClassId.AudioClip, () => new UE.AudioClip());
        Asset(FA.ClassId.Font, () => new UE.Font(), ("m_FontSize", "fontSize"));
        return m;
    }

    // ---- Texture2D -------------------------------------------------------------------------------------------

    private static UE.Object? CreateTexture(TypeTreeObject raw, ValueBinder binder)
    {
        int width = TreeValues.Int(TreeValues.Get(raw, "m_Width"));
        int height = TreeValues.Int(TreeValues.Get(raw, "m_Height"));
        int format = TreeValues.Int(TreeValues.Get(raw, "m_TextureFormat"));
        if (width <= 0 || height <= 0)
        {
            binder.Report("texture:size", "Texture2D with empty size skipped");
            return null;
        }

        return new UE.Texture2D(width, height, ShimFormat(format) ?? UE.TextureFormat.RGBA32, false);
    }

    /// <summary>Maps Unity TextureFormat ids to the shim enum. Only the uncompressed formats we decode are named.</summary>
    private static UE.TextureFormat? ShimFormat(int unityId) => unityId switch
    {
        1 => UE.TextureFormat.Alpha8,
        3 => UE.TextureFormat.RGB24,
        4 => UE.TextureFormat.RGBA32,
        5 => UE.TextureFormat.ARGB32,
        _ => null,
    };

    private static void PopulateTexture(UE.Texture2D texture, TypeTreeObject raw, ValueBinder binder)
    {
        int format = TreeValues.Int(TreeValues.Get(raw, "m_TextureFormat"));
        byte[] data = TreeValues.Bytes(TreeValues.Get(raw, "image data"));
        if (data.Length == 0)
        {
            binder.Report("texture:stream", "Texture2D image data is streamed (.resS) and not loaded; texture left blank");
            return;
        }

        int bpp = format switch { 1 => 1, 3 => 3, 4 => 4, 5 => 4, _ => 0 };
        if (bpp == 0)
        {
            binder.Report($"texture:format:{format}", $"Texture2D format {format} is not decoded; texture left blank");
            return;
        }

        int count = texture.width * texture.height;
        if (data.Length < count * bpp)
        {
            binder.Report("texture:short", "Texture2D image data shorter than width*height; texture left blank");
            return;
        }

        var pixels = new UE.Color[count];
        for (int i = 0; i < count; i++)
        {
            int o = i * bpp;
            pixels[i] = format switch
            {
                4 => new UE.Color(data[o] / 255f, data[o + 1] / 255f, data[o + 2] / 255f, data[o + 3] / 255f),
                5 => new UE.Color(data[o + 1] / 255f, data[o + 2] / 255f, data[o + 3] / 255f, data[o] / 255f),
                3 => new UE.Color(data[o] / 255f, data[o + 1] / 255f, data[o + 2] / 255f, 1f),
                _ => new UE.Color(1f, 1f, 1f, data[o] / 255f),
            };
        }

        texture.SetPixels(pixels);
    }

    // ---- Material --------------------------------------------------------------------------------------------

    private static UE.Object CreateMaterial(TypeTreeObject raw, ValueBinder binder)
    {
        var shaderRef = TreeValues.PPtrField(raw, "m_Shader");
        UE.Shader? shader = binder.Resolve(shaderRef) as UE.Shader;
        if (shader is null)
        {
            // Built-in shaders live in the external resources file, which the bundle does not carry. Fall back to a
            // placeholder so the material still exists; the shader name is unknown without the built-in table.
            binder.Report("material:shader", "material shader is external or missing; using placeholder shader");
            shader = UE.Shader.Find("Diffuse") ?? new UE.Shader();
        }

        return new UE.Material(shader);
    }

    private static void PopulateMaterial(UE.Material material, TypeTreeObject raw, ValueBinder binder)
    {
        if (TreeValues.Get(raw, "m_SavedProperties") is not IDictionary<string, object?> saved)
        {
            return;
        }

        foreach ((string name, object? value) in TreeValues.Pairs(TreeValues.Get(saved, "m_TexEnvs")))
        {
            if (value is not IDictionary<string, object?> env)
            {
                continue;
            }

            material.SetTexture(name, binder.Resolve(TreeValues.PPtrField(env, "m_Texture")) as UE.Texture);
            if (binder.TryConvert(TreeValues.Get(env, "m_Offset"), typeof(UE.Vector2), out object? offset))
            {
                material.SetTextureOffset(name, (UE.Vector2)offset!);
            }

            if (binder.TryConvert(TreeValues.Get(env, "m_Scale"), typeof(UE.Vector2), out object? scale))
            {
                material.SetTextureScale(name, (UE.Vector2)scale!);
            }
        }

        foreach ((string name, object? value) in TreeValues.Pairs(TreeValues.Get(saved, "m_Floats")))
        {
            if (TreeValues.TryDouble(value, out double f))
            {
                material.SetFloat(name, (float)f);
            }
        }

        foreach ((string name, object? value) in TreeValues.Pairs(TreeValues.Get(saved, "m_Colors")))
        {
            if (binder.TryConvert(value, typeof(UE.Color), out object? color))
            {
                material.SetColor(name, (UE.Color)color!);
            }
        }
    }

    // ---- Mesh ------------------------------------------------------------------------------------------------

    /// <summary>Legacy flat-array meshes only; modern VertexData/IndexBuffer geometry is not decoded yet.</summary>
    private static void PopulateMesh(UE.Mesh mesh, TypeTreeObject raw, ValueBinder binder)
    {
        binder.Set(mesh, "vertices", TreeValues.Get(raw, "m_Vertices"));
        binder.Set(mesh, "normals", TreeValues.Get(raw, "m_Normals"));
        binder.Set(mesh, "uv", TreeValues.Get(raw, "m_UV0") ?? TreeValues.Get(raw, "m_UV"));
        binder.Set(mesh, "triangles", TreeValues.Get(raw, "m_Triangles") ?? TreeValues.Get(raw, "m_Indices"));
    }
}
