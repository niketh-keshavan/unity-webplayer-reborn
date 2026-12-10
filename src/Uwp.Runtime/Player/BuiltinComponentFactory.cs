#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Uwp.Formats.Assets;
using Uwp.Formats.Audio;
using Uwp.Formats.Serialized;
using FA = Uwp.Formats.Assets;
using UE = UnityEngine;

namespace Uwp.Runtime.Player;

/// <summary>
/// Creates and hydrates shim objects for built-in Unity classes (components and assets).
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
    private const int ClassBehaviour = 124;
    private const int ClassLineRenderer = 120;
    private const int ClassSkinnedMeshRenderer = 137;
    private const int ClassPhysicMaterial = 134;
    private const int ClassAnimator = 95;
    private const int ClassParticleAnimator = 12;
    private const int ClassParticleEmitter = 15;
    private const int ClassParticleRenderer = 26;

    /// <summary>
    /// Built-in classes the player has no simulation for (terrain colliders, reverb zones, LOD groups, light probes).
    /// They are dropped silently: they are expected in game content, not loader failures. Names were confirmed from
    /// the type tree root of the sample bundles. ParticleAnimator (12), EllipsoidParticleEmitter (15) and
    /// ParticleRenderer (26) are hydrated and simulated, see LegacyParticles.cs and LegacyParticleEmitters.cs.
    /// </summary>
    private static readonly HashSet<int> s_quiet = new()
    {
        154, // TerrainCollider
        167, // AudioReverbZone
        205, // LODGroup
        220, // LightProbeGroup
        SceneRenderSettings.ClassId, // RenderSettings: applied to the static shim when its scene loads (SceneLoader)
    };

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
        [81] = "AudioListener",
        [82] = "AudioSource",
        [ClassBehaviour] = "Behaviour",
        [ClassLineRenderer] = "LineRenderer",
        [ClassSkinnedMeshRenderer] = "SkinnedMeshRenderer",
        [ClassPhysicMaterial] = "PhysicMaterial",
        [ClassAnimator] = "Animator",
        [102] = "TextMesh",
        [FA.ClassId.Sprite] = "Sprite",
        [FA.ClassId.SpriteRenderer] = "SpriteRenderer",
        [FA.ClassId.Rigidbody2D] = "Rigidbody2D",
        [FA.ClassId.CircleCollider2D] = "CircleCollider2D",
        [FA.ClassId.PolygonCollider2D] = "PolygonCollider2D",
        [FA.ClassId.BoxCollider2D] = "BoxCollider2D",
        [FA.ClassId.PhysicsMaterial2D] = "PhysicsMaterial2D",
    };

    /// <summary>True when the class is a built-in this factory can create.</summary>
    public static bool IsKnown(int classId) => s_specs.ContainsKey(classId);

    /// <summary>True when the class is a known engine component the player deliberately does not simulate.</summary>
    public static bool IsQuiet(int classId) => s_quiet.Contains(classId);

    /// <summary>True for built-in components (attached to a GameObject through m_GameObject).</summary>
    public static bool IsComponent(int classId) => s_specs.TryGetValue(classId, out Spec? s) && s.IsComponent;

    /// <summary>Readable class name for diagnostics.</summary>
    public static string NameOf(int classId) => s_names.TryGetValue(classId, out string? n) ? n : $"class {classId}";

    /// <summary>Creates an empty shim object of the built-in class. Null when the class is unsupported or the data is unusable.</summary>
    public static UE.Object? CreateShell(int classId, TypeTreeObject raw, ValueBinder binder)
    {
        switch (classId)
        {
            case FA.ClassId.AudioClip:
                return CreateAudioClip(raw, binder);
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

    /// <summary>
    /// Runtime name of a Shader asset: the name its ShaderLab source declares (Unity's Shader.name), else m_Name for
    /// compiled shaders whose m_Script has no declaration.
    /// </summary>
    public static string ShaderAssetName(TypeTreeObject raw)
    {
        string assetName = TreeValues.Str(TreeValues.Get(raw, "m_Name"));
        object? script = TreeValues.Get(raw, "m_Script");
        string? source = script switch
        {
            string s => s,
            byte[] or List<object?> => Encoding.UTF8.GetString(TreeValues.Bytes(script)),
            _ => null,
        };
        return ShaderSourceName.DeclaredName(source) ?? assetName;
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

        if (shim is UE.Projector or UE.LensFlare && TreeValues.Get(raw, "m_IgnoreLayers") is IDictionary<string, object?> layers)
            binder.Set(shim, "ignoreLayers", TreeValues.Get(layers, "m_Bits"));

        if (shim is UE.TrailRenderer trail && TreeValues.Get(raw, "m_Colors") is IDictionary<string, object?> colors)
        {
            var keys = new UE.Color[5];
            for (int i = 0; i < keys.Length; i++)
                keys[i] = binder.TryConvert(TreeValues.Get(colors, $"m_Color[{i}]"), typeof(UE.Color), out object? color)
                    ? (UE.Color)color! : UE.Color.white;
            trail.Colors = keys;
        }

        if (shim is UE.ParticleAnimator particleAnimator)
        {
            particleAnimator.colorAnimation = ReadParticleColors(raw, binder);
        }

        if (shim is UE.ParticleRenderer particleRenderer && TreeValues.Get(raw, "UV Animation") is IDictionary<string, object?> uv)
        {
            // Serialized as a struct: "UV Animation" { x Tile, y Tile, cycles }.
            binder.Set(particleRenderer, "uvAnimationXTile", TreeValues.Get(uv, "x Tile"));
            binder.Set(particleRenderer, "uvAnimationYTile", TreeValues.Get(uv, "y Tile"));
            binder.Set(particleRenderer, "uvAnimationCycles", TreeValues.Get(uv, "cycles"));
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

            if (TreeValues.Get(raw, "m_Parameters") is IDictionary<string, object?> lineParams)
            {
                if (TreeValues.Get(lineParams, "startWidth") is { } sw)
                {
                    line.startWidth = TreeValues.Float(sw);
                }

                if (TreeValues.Get(lineParams, "endWidth") is { } ew)
                {
                    line.endWidth = TreeValues.Float(ew);
                }

                if (binder.TryConvert(TreeValues.Get(lineParams, "m_StartColor"), typeof(UE.Color), out object? sc))
                {
                    line.startColor = (UE.Color)sc!;
                }

                if (binder.TryConvert(TreeValues.Get(lineParams, "m_EndColor"), typeof(UE.Color), out object? ec))
                {
                    line.endColor = (UE.Color)ec!;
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
            case FA.ClassId.Sprite:
                SpriteSerialization.Populate((UE.Sprite)shim, raw, binder);
                return;
            case FA.ClassId.PolygonCollider2D:
                SpriteSerialization.PopulatePaths((UE.PolygonCollider2D)shim, raw, binder);
                break;
            case ClassAnimation:
                foreach (object? item in TreeValues.Items(TreeValues.Get(raw, "m_Animations")))
                {
                    if (TreeValues.TryPPtr(item, out PPtr pp) && binder.Resolve(pp) is UE.AnimationClip clip)
                    {
                        ((UE.Animation)shim).AddClip(clip, clip.name);
                    }
                }

                // The default clip (m_Animation, path 0 when unset) is what Animation.clip reports before the game
                // assigns one; hydrating it keeps Play()/isPlaying meaningful for content that ships a default.
                if (TreeValues.TryPPtr(TreeValues.Get(raw, "m_Animation"), out PPtr defaultClip)
                    && binder.Resolve(defaultClip) is UE.AnimationClip defaultAnimation)
                {
                    ((UE.Animation)shim).clip = defaultAnimation;
                }

                return;
            case ClassAnimationClip:
                PopulateAnimationClip((UE.AnimationClip)shim, raw);
                return;
            case ClassSkinnedMeshRenderer:
                PopulateSkinnedMeshRenderer((UE.SkinnedMeshRenderer)shim, raw, binder);
                break;
        }

        if (!s_specs.TryGetValue(classId, out Spec? spec))
        {
            return;
        }

        foreach ((string rawName, string member) in spec.Fields)
        {
            binder.Set(shim, member, TreeValues.Get(raw, rawName));
        }

        if (shim is UE.Camera camera)
        {
            PopulateCamera(camera, raw, binder);
        }

        if (shim is UE.MeshRenderer meshRenderer)
        {
            // Static batching: each material picks one submesh of the combined mesh (#188).
            meshRenderer.SubsetIndices = TreeValues.Items(TreeValues.Get(raw, "m_SubsetIndices"))
                .Select(v => TreeValues.Int(v, -1))
                .ToArray();
        }
    }

    private static Dictionary<int, Spec> Build()
    {
        var m = new Dictionary<int, Spec>();
        void Component(int id, Func<UE.Object> create, params (string, string)[] fields) =>
            m[id] = new Spec(create, true, fields);
        void Asset(int id, Func<UE.Object> create, params (string, string)[] fields) =>
            m[id] = new Spec(create, false, fields);

        Component(45, () => new UE.Skybox(), ("m_CustomSkybox", "material"));
        Component(96, () => new UE.TrailRenderer(), ("m_Materials", "sharedMaterials"),
            ("m_CastShadows", "castShadows"), ("m_ReceiveShadows", "receiveShadows"),
            ("m_Time", "time"), ("m_StartWidth", "startWidth"), ("m_EndWidth", "endWidth"),
            ("m_MinVertexDistance", "minVertexDistance"), ("m_Autodestruct", "autodestruct"));
        Component(119, () => new UE.Projector(), ("m_NearClipPlane", "nearClipPlane"),
            ("m_FarClipPlane", "farClipPlane"), ("m_FieldOfView", "fieldOfView"), ("m_AspectRatio", "aspectRatio"),
            ("m_Orthographic", "orthographic"), ("m_OrthographicSize", "orthographicSize"), ("m_Material", "material"));
        Component(122, () => new UE.Halo(), ("m_Color", "color"), ("m_Size", "size"));
        Component(123, () => new UE.LensFlare(), ("m_Flare", "flare"), ("m_Color", "color"),
            ("m_Brightness", "brightness"), ("m_FadeSpeed", "fadeSpeed"), ("m_Directional", "directional"));
        Asset(121, () => new UE.Flare(), ("m_Name", "name"));
        Component(ClassCamera, () => new UE.Camera(),
            ("m_Depth", "depth"), ("m_ClearFlags", "clearFlags"), ("m_BackGroundColor", "backgroundColor"),
            ("near clip plane", "nearClipPlane"), ("far clip plane", "farClipPlane"),
            ("field of view", "fieldOfView"), ("orthographic", "orthographic"), ("orthographic size", "orthographicSize"));
        Component(FA.ClassId.Light, () => new UE.Light(),
            ("m_Type", "type"), ("m_Color", "color"), ("m_Intensity", "intensity"), ("m_Range", "range"), ("m_SpotAngle", "spotAngle"));
        Asset(FA.ClassId.Sprite, () => new UE.Sprite());
        Asset(FA.ClassId.PhysicsMaterial2D, () => new UE.PhysicsMaterial2D(),
            ("friction", "friction"), ("bounciness", "bounciness"));
        Component(FA.ClassId.SpriteRenderer, () => new UE.SpriteRenderer(),
            ("m_Sprite", "sprite"), ("m_Color", "color"), ("m_Materials", "sharedMaterials"),
            ("m_SortingLayerID", "sortingLayerID"), ("m_SortingOrder", "sortingOrder"),
            ("m_CastShadows", "castShadows"), ("m_ReceiveShadows", "receiveShadows"));
        Component(FA.ClassId.Rigidbody2D, () => new UE.Rigidbody2D(),
            ("m_Mass", "mass"), ("m_LinearDrag", "drag"), ("m_AngularDrag", "angularDrag"),
            ("m_GravityScale", "gravityScale"), ("m_FixedAngle", "fixedAngle"), ("m_IsKinematic", "isKinematic"),
            ("m_Interpolate", "interpolation"), ("m_SleepingMode", "sleepMode"), ("m_CollisionDetection", "collisionDetectionMode"));
        Component(FA.ClassId.BoxCollider2D, () => new UE.BoxCollider2D(),
            ("m_IsTrigger", "isTrigger"), ("m_Material", "sharedMaterial"), ("m_Size", "size"), ("m_Center", "center"));
        Component(FA.ClassId.CircleCollider2D, () => new UE.CircleCollider2D(),
            ("m_IsTrigger", "isTrigger"), ("m_Material", "sharedMaterial"), ("m_Radius", "radius"), ("m_Center", "center"));
        Component(FA.ClassId.PolygonCollider2D, () => new UE.PolygonCollider2D(),
            ("m_IsTrigger", "isTrigger"), ("m_Material", "sharedMaterial"));
        Component(FA.ClassId.MeshRenderer, () => new UE.MeshRenderer(),
            ("m_CastShadows", "castShadows"), ("m_ReceiveShadows", "receiveShadows"), ("m_Materials", "sharedMaterials"));
        Component(ClassSkinnedMeshRenderer, () => new UE.SkinnedMeshRenderer(),
            ("m_CastShadows", "castShadows"), ("m_ReceiveShadows", "receiveShadows"),
            ("m_Materials", "sharedMaterials"), ("m_Mesh", "sharedMesh"));
        Component(ClassLineRenderer, () => new UE.LineRenderer(),
            ("m_CastShadows", "castShadows"), ("m_ReceiveShadows", "receiveShadows"), ("m_Materials", "sharedMaterials"));
        Component(ClassBehaviour, () => new UE.Behaviour());
        Component(ClassAnimator, () => new UE.Animator(),
            ("m_Controller", "runtimeAnimatorController"), ("m_ApplyRootMotion", "applyRootMotion"));
        Component(FA.ClassId.MeshFilter, () => new UE.MeshFilter(), ("m_Mesh", "sharedMesh"));
        Component(ClassParticleAnimator, () => new UE.ParticleAnimator(),
            ("Does Animate Color?", "doesAnimateColor"), ("worldRotationAxis", "worldRotationAxis"),
            ("localRotationAxis", "localRotationAxis"), ("sizeGrow", "sizeGrow"), ("rndForce", "rndForce"),
            ("force", "force"), ("damping", "damping"), ("autodestruct", "autodestruct"));
        // EllipsoidParticleEmitter (15). Scripts reach it through Component.particleEmitter. Serialized names come
        // from the 3.2.0f4 type tree (docs/format-notes.md 9.3b); the space in "Simulate in Worldspace?" is literal.
        Component(ClassParticleEmitter, () => new UE.EllipsoidParticleEmitter(),
            ("m_Enabled", "enabled"), ("m_Emit", "emit"),
            ("minSize", "minSize"), ("maxSize", "maxSize"),
            ("minEnergy", "minEnergy"), ("maxEnergy", "maxEnergy"),
            ("minEmission", "minEmission"), ("maxEmission", "maxEmission"),
            ("worldVelocity", "worldVelocity"), ("localVelocity", "localVelocity"), ("rndVelocity", "rndVelocity"),
            ("emitterVelocityScale", "emitterVelocityScale"), ("tangentVelocity", "tangentVelocity"),
            ("angularVelocity", "angularVelocity"), ("rndAngularVelocity", "rndAngularVelocity"),
            ("rndRotation", "rndRotation"), ("Simulate in Worldspace?", "useWorldSpace"),
            ("m_OneShot", "oneShot"), ("m_Ellipsoid", "ellipsoid"), ("m_MinEmitterRange", "minEmitterRange"));
        Component(ClassParticleRenderer, () => new UE.ParticleRenderer(),
            ("m_CastShadows", "castShadows"), ("m_ReceiveShadows", "receiveShadows"), ("m_Materials", "sharedMaterials"),
            ("m_CameraVelocityScale", "cameraVelocityScale"), ("m_LengthScale", "lengthScale"),
            ("m_VelocityScale", "velocityScale"), ("m_MaxParticleSize", "maxParticleSize"),
            ("m_StretchParticles", "particleRenderMode"));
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
        // TextMesh (class 102). Field names observed in the bundles' type trees; m_Color and m_RichText were
        // seen on some objects only, and the binder skips fields that are absent. m_Color is a packed rgba on
        // 4.x trees and r/g/b/a floats on 3.x (see ValueBinder.TryConvert).
        Component(102, () => new UE.TextMesh(),
            ("m_Text", "text"), ("m_Font", "font"), ("m_FontSize", "fontSize"), ("m_FontStyle", "fontStyle"),
            ("m_CharacterSize", "characterSize"), ("m_LineSpacing", "lineSpacing"), ("m_TabSize", "tabSize"),
            ("m_OffsetZ", "offsetZ"), ("m_Anchor", "anchor"), ("m_Alignment", "alignment"),
            ("m_Color", "color"), ("m_RichText", "richText"));
        Component(FA.ClassId.GUIText, () => new UE.GUIText(),
            ("m_Text", "text"), ("m_Font", "font"), ("m_FontSize", "fontSize"), ("m_Color", "color"),
            ("m_PixelOffset", "pixelOffset"), ("m_Alignment", "alignment"), ("m_Anchor", "anchor"));

        Asset(FA.ClassId.Texture2D, () => new UE.Texture2D(1, 1));
        Asset(FA.ClassId.Material, () => new UE.Material(new UE.Shader()));
        Asset(FA.ClassId.Mesh, () => new UE.Mesh());
        Asset(FA.ClassId.Shader, () => new UE.Shader());
        Asset(FA.ClassId.TextAsset, () => new UE.TextAsset());
        Asset(ClassAnimationClip, () => new UE.AnimationClip());
        Asset(FA.ClassId.AudioClip, () => new UE.AudioClip());
        Asset(FA.ClassId.Font, () => new UE.Font(), ("m_FontSize", "fontSize"));
        Asset(ClassPhysicMaterial, () => new UE.PhysicMaterial(),
            ("m_DynamicFriction", "dynamicFriction"), ("m_StaticFriction", "staticFriction"), ("m_Bounciness", "bounciness"));
        return m;
    }

    // ---- ParticleAnimator ------------------------------------------------------------------------------------

    /// <summary>
    /// Reads the five colour keys. The TypeTree has five ColorRGBA slots (colorAnimation[0..4]), each a packed UInt32
    /// named rgba. Missing slots stay default. Decoding is shared with the other packed colours (ValueBinder), with
    /// red in the low byte and alpha in the top byte (see docs/format-notes.md section 9c).
    /// </summary>
    private static UE.Color[] ReadParticleColors(TypeTreeObject raw, ValueBinder binder)
    {
        var colors = new UE.Color[5];
        for (int i = 0; i < colors.Length; i++)
        {
            if (binder.TryConvert(TreeValues.Get(raw, $"colorAnimation[{i}]"), typeof(UE.Color), out object? c))
            {
                colors[i] = (UE.Color)c!;
            }
        }

        return colors;
    }

    // ---- AudioClip -------------------------------------------------------------------------------------------

    private static UE.AudioClip CreateAudioClip(TypeTreeObject raw, ValueBinder binder)
    {
        FA.AudioClip clip = FA.AudioClip.Decode(raw);
        if (clip.AudioData.Length == 0)
        {
            // Streamed resource audio is not decoded here; retain a valid object for script references.
            return new UE.AudioClip();
        }

        try
        {
            DecodedAudio pcm = AudioDecoder.Decode(clip.AudioData);
            return UE.AudioClip.CreateFromSamples(clip.Name, pcm.Samples, pcm.Channels, pcm.SampleRate);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or ArgumentException)
        {
            binder.Report($"audio:decode:{clip.Name}", $"AudioClip '{clip.Name}' could not decode: {ex.Message}");
            return new UE.AudioClip();
        }
    }

    // ---- Texture2D -------------------------------------------------------------------------------------------

    private static UE.Object? CreateTexture(TypeTreeObject raw, ValueBinder binder)
    {
        int width = TreeValues.Int(TreeValues.Get(raw, "m_Width"));
        int height = TreeValues.Int(TreeValues.Get(raw, "m_Height"));
        int format = TreeValues.Int(TreeValues.Get(raw, "m_TextureFormat"));
        if (width <= 0 || height <= 0 || (long)width * height * 4 > Array.MaxLength)
        {
            binder.Report("texture:size", "Texture2D with invalid or oversized dimensions skipped");
            return null;
        }

        return new UE.Texture2D(width, height, ShimFormat(format) ?? UE.TextureFormat.RGBA32, false);
    }

    /// <summary>Maps Unity TextureFormat ids to the shim enum. Formats the codec does not decode keep the RGBA32 default.</summary>
    private static UE.TextureFormat? ShimFormat(int unityId) => unityId switch
    {
        1 => UE.TextureFormat.Alpha8,
        2 => UE.TextureFormat.ARGB4444,
        3 => UE.TextureFormat.RGB24,
        4 => UE.TextureFormat.RGBA32,
        5 => UE.TextureFormat.ARGB32,
        7 => UE.TextureFormat.RGB565,
        10 => UE.TextureFormat.DXT1,
        12 => UE.TextureFormat.DXT5,
        13 => UE.TextureFormat.RGBA4444,
        14 => UE.TextureFormat.BGRA32,
        _ => null,
    };

    /// <summary>StreamingInfo / StreamData {path, offset, size} as read from the TypeTree.</summary>
    private static StreamInfo? ReadStreamInfo(object? v)
    {
        if (v is not IDictionary<string, object?> d)
        {
            return null;
        }

        TreeValues.TryDouble(TreeValues.Get(d, "offset"), out double offset);
        TreeValues.TryDouble(TreeValues.Get(d, "size"), out double size);
        return new StreamInfo(TreeValues.Str(TreeValues.Get(d, "path")) ?? string.Empty, (long)offset, (long)size);
    }

    private static void PopulateTexture(UE.Texture2D texture, TypeTreeObject raw, ValueBinder binder)
    {
        int format = TreeValues.Int(TreeValues.Get(raw, "m_TextureFormat"));
        int w = texture.width, h = texture.height;
        if (!TextureCodec.IsSupported(format))
        {
            binder.Report($"texture:format:{format}", $"Texture2D format {format} is not decoded; texture left blank");
            return;
        }

        byte[] data = TreeValues.Bytes(TreeValues.Get(raw, "image data"));
        if (data.Length == 0)
        {
            StreamInfo? stream = ReadStreamInfo(TreeValues.Get(raw, "m_StreamData"));
            byte[]? streamed = stream is { Size: > 0 } && binder.StreamReader is not null
                ? binder.StreamReader(stream)
                : null;
            if (streamed is null)
            {
                binder.Report("texture:stream", "Texture2D image data is streamed (.resS) and the stream is missing; texture left blank");
                return;
            }

            data = streamed;
        }

        int need = TextureCodec.LevelByteSize(format, w, h);
        if (need <= 0)
        {
            binder.Report("texture:size", "Texture2D size exceeds supported limits; texture left blank");
            return;
        }

        if (data.Length < need)
        {
            binder.Report("texture:short", "Texture2D image data shorter than its top mip; texture left blank");
            return;
        }

        byte[] top = data.Length == need ? data : data[..need];
        if (TextureCodec.IsBlockCompressed(format))
        {
            // Kept verbatim so the renderer can upload the compressed blocks without a CPU round trip.
            texture.RawData = top;
            texture.RawFormat = format;
        }

        byte[]? rgba = TextureCodec.DecodeRgba(format, w, h, top);
        if (rgba is null)
        {
            binder.Report("texture:decode", "Texture2D pixels could not be decoded; texture left blank");
            return;
        }

        var pixels = new UE.Color[w * h];
        for (int i = 0; i < pixels.Length; i++)
        {
            int o = i * 4;
            pixels[i] = new UE.Color(rgba[o] / 255f, rgba[o + 1] / 255f, rgba[o + 2] / 255f, rgba[o + 3] / 255f);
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
            // Engine built-ins live in 'unity default resources' / 'unity_builtin_extra', which the bundle does not carry.
            // Map the reference to its legacy shader name; Shader.Find returns one shared shim per name.
            BuiltinShaders.Source source = shaderRef.FileId == 0
                ? BuiltinShaders.Source.Other
                : BuiltinShaders.Classify(binder.ExternalPath(shaderRef.FileId));
            string name = BuiltinShaders.Resolve(source, shaderRef.PathId, MaterialPropertyNames(raw), binder.Report);
            shader = UE.Shader.Find(name)!;
        }
        else if (string.IsNullOrEmpty(shader.name))
        {
            // A shader stored in the bundle whose name did not hydrate. Give the material a distinct, named placeholder.
            string unnamed = $"Hidden/Bundle/{shaderRef.PathId}";
            binder.Report($"bundle-shader:unnamed:{shaderRef.PathId}", $"bundle shader #{shaderRef.PathId} has no name; material uses '{unnamed}'");
            shader = UE.Shader.Find(unnamed)!;
        }

        return new UE.Material(shader);
    }

    /// <summary>Names of the saved texture, float and color properties of a material (empty when absent).</summary>
    private static IReadOnlySet<string> MaterialPropertyNames(TypeTreeObject raw)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (TreeValues.Get(raw, "m_SavedProperties") is not IDictionary<string, object?> saved)
        {
            return names;
        }

        foreach (string group in new[] { "m_TexEnvs", "m_Floats", "m_Colors" })
        {
            foreach ((string name, _) in TreeValues.Pairs(TreeValues.Get(saved, group)))
            {
                names.Add(name);
            }
        }

        return names;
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

    // ---- Camera ----------------------------------------------------------------------------------------------

    /// <summary>
    /// The camera fields the generic spec cannot bind: the normalized viewport rect, the culling mask (a BitField
    /// whose m_Bits is a UInt32, so Everything is 0xFFFFFFFF and must keep its bit pattern as -1) and the render
    /// target. Without them every camera drew full screen and every layer, so a UI or render-texture camera on top
    /// of the scene cleared and covered it.
    /// </summary>
    internal static void PopulateCamera(UE.Camera camera, TypeTreeObject raw, ValueBinder binder)
    {
        if (TreeValues.Get(raw, "m_NormalizedViewPortRect") is { } rect
            && binder.TryConvert(rect, typeof(UE.Rect), out object? r))
        {
            camera.rect = (UE.Rect)r!;
        }

        if (TreeValues.Get(raw, "m_CullingMask") is IDictionary<string, object?> mask
            && TreeValues.TryDouble(TreeValues.Get(mask, "m_Bits"), out double bits))
        {
            camera.cullingMask = unchecked((int)(uint)(long)bits);
        }

        if (TreeValues.TryPPtr(TreeValues.Get(raw, "m_TargetTexture"), out PPtr target)
            && binder.Resolve(target) is UE.RenderTexture texture)
        {
            camera.targetTexture = texture;
        }
    }

    // ---- Mesh ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Modern meshes decode m_VertexData channels and m_IndexBuffer; legacy meshes take the flat top-level arrays.
    /// </summary>
    private static void PopulateMesh(UE.Mesh mesh, TypeTreeObject raw, ValueBinder binder)
    {
        var warnings = new List<string>();
        MeshGeometry? geo = MeshGeometry.TryDecode(raw, warnings);
        // Legacy meshes (no m_VertexData) keep their indices in m_IndexBuffer with per-submesh strips (#168: the
        // BOXGAME player's skinned model is one of them and drew nothing without its triangles).
        // Gated on the legacy layout (no m_VertexData), not on the modern decode failing: a modern mesh that fails to
        // decode must not be read through the legacy m_SubMeshes rules.
        IReadOnlyList<int[]>? legacySubs = MeshGeometry.TryDecodeLegacyLayout(raw, warnings);
        foreach (string w in warnings)
        {
            binder.Report("mesh:" + w, w);
        }

        if (geo is null)
        {
            binder.Set(mesh, "vertices", TreeValues.Get(raw, "m_Vertices"));
            binder.Set(mesh, "normals", TreeValues.Get(raw, "m_Normals"));
            binder.Set(mesh, "uv", TreeValues.Get(raw, "m_UV0") ?? TreeValues.Get(raw, "m_UV"));
            if (legacySubs is { Count: > 0 })
            {
                mesh.subMeshCount = legacySubs.Count;
                for (int s = 0; s < legacySubs.Count; s++)
                {
                    mesh.SetTriangles(legacySubs[s], s);
                }
            }
            else
            {
                binder.Set(mesh, "triangles", TreeValues.Get(raw, "m_Triangles") ?? TreeValues.Get(raw, "m_Indices"));
            }
            PopulateMeshSkin(mesh, raw, binder);
            return;
        }

        if (geo.Positions is not null)
        {
            mesh.vertices = ToVector3(geo.Positions);
        }

        if (geo.Normals is not null)
        {
            mesh.normals = ToVector3(geo.Normals);
        }

        if (geo.Tangents is not null)
        {
            mesh.tangents = ToVector4(geo.Tangents);
        }

        if (geo.UV0 is not null)
        {
            mesh.uv = ToVector2(geo.UV0);
        }

        if (geo.UV1 is not null)
        {
            mesh.uv1 = ToVector2(geo.UV1);
        }

        if (geo.Colors is not null)
        {
            var colors = new UE.Color[geo.VertexCount];
            for (int i = 0; i < colors.Length; i++)
            {
                colors[i] = new UE.Color(geo.Colors[i * 4], geo.Colors[i * 4 + 1], geo.Colors[i * 4 + 2], geo.Colors[i * 4 + 3]);
            }

            mesh.colors = colors;
        }

        mesh.subMeshCount = geo.SubMeshes.Count;
        for (int s = 0; s < geo.SubMeshes.Count; s++)
        {
            mesh.SetTriangles(geo.SubMeshes[s], s);
        }

        PopulateMeshSkin(mesh, raw, binder);
    }

    // ---- SkinnedMeshRenderer ---------------------------------------------------------------------------------

    /// <summary>
    /// Binds m_Bones / m_RootBone / m_UpdateWhenOffscreen. Bone order is significant: every BoneWeight.boneIndex
    /// indexes this list, so unresolved PPtrs stay as null entries instead of being dropped.
    /// </summary>
    private static void PopulateSkinnedMeshRenderer(UE.SkinnedMeshRenderer renderer, TypeTreeObject raw, ValueBinder binder)
    {
        List<object?> refs = TreeValues.Items(TreeValues.Get(raw, "m_Bones"));
        var bones = new UE.Transform?[refs.Count];
        for (int i = 0; i < refs.Count; i++)
        {
            if (TreeValues.TryPPtr(refs[i], out PPtr pp))
            {
                bones[i] = binder.Resolve(pp) as UE.Transform;
            }
        }

        // Unresolved entries stay as null slots: bone weight indices address this exact list.
        renderer.bones = Array.ConvertAll(bones, b => b!);
        renderer.rootBone = binder.Resolve(TreeValues.PPtrField(raw, "m_RootBone")) as UE.Transform;
        renderer.updateWhenOffscreen = TreeValues.Bool(TreeValues.Get(raw, "m_UpdateWhenOffscreen"), false);
    }

    // ---- Skinning (mesh side) --------------------------------------------------------------------------------

    /// <summary>
    /// Binds the mesh's skin: m_BindPose is a Matrix4x4 array in both mesh layouts; m_Skin is the legacy
    /// BoneInfluence array (weight[0..3] / boneIndex[0..3]), one entry per vertex. A modern mesh stores its weights
    /// in m_VertexData/m_CompressedMesh instead; those channels are not decoded yet, so such a mesh loads unskinned.
    /// </summary>
    private static void PopulateMeshSkin(UE.Mesh mesh, TypeTreeObject raw, ValueBinder binder)
    {
        List<object?> bindPoses = TreeValues.Items(TreeValues.Get(raw, "m_BindPose"));
        if (bindPoses.Count > 0)
        {
            var poses = new UE.Matrix4x4[bindPoses.Count];
            for (int i = 0; i < bindPoses.Count; i++)
            {
                poses[i] = ReadMatrix4x4(bindPoses[i]);
            }

            mesh.bindposes = poses;
        }

        List<object?> skin = TreeValues.Items(TreeValues.Get(raw, "m_Skin"));
        if (skin.Count == 0)
        {
            return;
        }

        if (skin.Count != mesh.vertices.Length)
        {
            binder.Report("mesh:skin", $"Mesh '{mesh.name}' has {skin.Count} bone influences for {mesh.vertices.Length} vertices; left unskinned");
            return;
        }

        var weights = new UE.BoneWeight[skin.Count];
        for (int i = 0; i < skin.Count; i++)
        {
            weights[i] = ReadBoneWeight(skin[i]);
        }

        mesh.boneWeights = weights;
    }

    /// <summary>Serialized Matrix4x4: one float per cell named e&lt;row&gt;&lt;col&gt; (m&lt;row&gt;&lt;col&gt; also accepted).</summary>
    private static UE.Matrix4x4 ReadMatrix4x4(object? value)
    {
        UE.Matrix4x4 m = UE.Matrix4x4.identity;
        if (value is not IDictionary<string, object?> cells)
        {
            return m;
        }

        for (int row = 0; row < 4; row++)
        {
            for (int col = 0; col < 4; col++)
            {
                object? cell = TreeValues.Get(cells, $"e{row}{col}") ?? TreeValues.Get(cells, $"m{row}{col}");
                if (cell is not null)
                {
                    m[row, col] = TreeValues.Float(cell);
                }
            }
        }

        return m;
    }

    /// <summary>Legacy BoneInfluence: four weights and four bone indices, serialized as weight[N] / boneIndex[N].</summary>
    private static UE.BoneWeight ReadBoneWeight(object? value)
    {
        var bw = new UE.BoneWeight();
        if (value is not IDictionary<string, object?> d)
        {
            return bw;
        }

        bw.weight0 = TreeValues.Float(TreeValues.Get(d, "weight[0]") ?? TreeValues.Get(d, "weight0"));
        bw.weight1 = TreeValues.Float(TreeValues.Get(d, "weight[1]") ?? TreeValues.Get(d, "weight1"));
        bw.weight2 = TreeValues.Float(TreeValues.Get(d, "weight[2]") ?? TreeValues.Get(d, "weight2"));
        bw.weight3 = TreeValues.Float(TreeValues.Get(d, "weight[3]") ?? TreeValues.Get(d, "weight3"));
        bw.boneIndex0 = TreeValues.Int(TreeValues.Get(d, "boneIndex[0]") ?? TreeValues.Get(d, "boneIndex0"));
        bw.boneIndex1 = TreeValues.Int(TreeValues.Get(d, "boneIndex[1]") ?? TreeValues.Get(d, "boneIndex1"));
        bw.boneIndex2 = TreeValues.Int(TreeValues.Get(d, "boneIndex[2]") ?? TreeValues.Get(d, "boneIndex2"));
        bw.boneIndex3 = TreeValues.Int(TreeValues.Get(d, "boneIndex[3]") ?? TreeValues.Get(d, "boneIndex3"));
        return bw;
    }

    // ---- AnimationClip ---------------------------------------------------------------------------------------

    /// <summary>
    /// Decodes the legacy clip layout: m_RotationCurves / m_PositionCurves / m_ScaleCurves hold one
    /// { curve: AnimationCurve, path } per animated transform, and every keyframe carries time plus value,
    /// inSlope and outSlope. Each quaternion or vector curve is split into one float curve per component so the
    /// shim's property evaluator (m_LocalRotation.x ... , m_LocalPosition.x ...) can consume it.
    /// m_FloatCurves (non-transform properties) are not decoded.
    /// </summary>
    private static void PopulateAnimationClip(UE.AnimationClip clip, TypeTreeObject raw)
    {
        float rate = TreeValues.Float(TreeValues.Get(raw, "m_SampleRate"), 30f);
        if (rate > 0f)
        {
            clip.frameRate = rate;
        }

        if (TreeValues.Get(raw, "m_WrapMode") is { } wrap)
        {
            clip.wrapMode = (UE.WrapMode)TreeValues.Int(wrap);
        }

        ReadTransformCurves(clip, TreeValues.Items(TreeValues.Get(raw, "m_RotationCurves")), "m_LocalRotation", 4);
        ReadTransformCurves(clip, TreeValues.Items(TreeValues.Get(raw, "m_PositionCurves")), "m_LocalPosition", 3);
        ReadTransformCurves(clip, TreeValues.Items(TreeValues.Get(raw, "m_ScaleCurves")), "m_LocalScale", 3);
    }

    private static readonly string[] s_xyz = { "x", "y", "z", "w" };

    /// <summary>One curve entry per animated transform; <paramref name="components"/> is 3 for vectors, 4 for quaternions.</summary>
    private static void ReadTransformCurves(UE.AnimationClip clip, List<object?> entries, string propertyPrefix, int components)
    {
        foreach (object? entry in entries)
        {
            if (entry is not IDictionary<string, object?> curveEntry)
            {
                continue;
            }

            string path = TreeValues.Str(TreeValues.Get(curveEntry, "path"));
            object? curveNode = TreeValues.Get(curveEntry, "curve");
            if (curveNode is not IDictionary<string, object?> curve)
            {
                continue;
            }

            List<object?> keys = TreeValues.Items(TreeValues.Get(curve, "m_Curve"));
            if (keys.Count == 0)
            {
                continue;
            }

            for (int c = 0; c < components; c++)
            {
                var componentAxis = new UE.AnimationCurve();
                foreach (object? key in keys)
                {
                    if (key is not IDictionary<string, object?> kf)
                    {
                        continue;
                    }

                    float time = TreeValues.Float(TreeValues.Get(kf, "time"));
                    float value = Component(TreeValues.Get(kf, "value"), c);
                    float inTangent = Component(TreeValues.Get(kf, "inSlope"), c);
                    float outTangent = Component(TreeValues.Get(kf, "outSlope"), c);
                    componentAxis.AddKey(new UE.Keyframe(time, value, inTangent, outTangent));
                }

                clip.SetCurve(path, typeof(UE.Transform), $"{propertyPrefix}.{s_xyz[c]}", componentAxis);
            }
        }
    }

    private static float Component(object? v, int index) =>
        v is IDictionary<string, object?> d ? TreeValues.Float(TreeValues.Get(d, s_xyz[index])) : 0f;

    private static UE.Vector3[] ToVector3(float[] f)
    {
        var v = new UE.Vector3[f.Length / 3];
        for (int i = 0; i < v.Length; i++)
        {
            v[i] = new UE.Vector3(f[i * 3], f[i * 3 + 1], f[i * 3 + 2]);
        }

        return v;
    }

    private static UE.Vector4[] ToVector4(float[] f)
    {
        var v = new UE.Vector4[f.Length / 4];
        for (int i = 0; i < v.Length; i++)
        {
            v[i] = new UE.Vector4(f[i * 4], f[i * 4 + 1], f[i * 4 + 2], f[i * 4 + 3]);
        }

        return v;
    }

    private static UE.Vector2[] ToVector2(float[] f)
    {
        var v = new UE.Vector2[f.Length / 2];
        for (int i = 0; i < v.Length; i++)
        {
            v[i] = new UE.Vector2(f[i * 2], f[i * 2 + 1]);
        }

        return v;
    }
}
