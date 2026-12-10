#nullable enable

using Uwp.Formats.Serialized;

namespace Uwp.Formats.Assets;

/// <summary>Unity built-in class IDs (see UnityClassIDs; stable across 2.x-5.x).</summary>
public static class ClassId
{
    public const int GameObject = 1;
    public const int Transform = 4;
    public const int Camera = 20;
    public const int Material = 21;
    public const int MeshRenderer = 23;
    public const int Texture2D = 28;
    public const int MeshFilter = 33;
    public const int Mesh = 43;
    public const int Shader = 48;
    public const int TextAsset = 49;
    public const int AudioClip = 83;
    public const int Light = 108;
    public const int MonoBehaviour = 114;
    public const int MonoScript = 115;
    public const int Font = 128;
    public const int GUITexture = 131;
    public const int GUIText = 132;
    public const int Rigidbody2D = 50;
    public const int CircleCollider2D = 58;
    public const int PolygonCollider2D = 60;
    public const int BoxCollider2D = 61;
    public const int PhysicsMaterial2D = 62;
    public const int SpriteRenderer = 212;
    public const int Sprite = 213;
}

/// <summary>Dispatches a TypeTree object to its typed core-asset decoder.</summary>
public static class AssetDecoders
{
    /// <summary>
    /// Decodes <paramref name="o"/> as the built-in class <paramref name="classId"/>.
    /// Returns null for unsupported class IDs or a null object.
    /// </summary>
    public static object? TryDecode(int classId, TypeTreeObject o)
    {
        if (o is null) return null;
        return classId switch
        {
            ClassId.GameObject => GameObject.Decode(o),
            ClassId.Transform => Transform.Decode(o),
            ClassId.Camera => Camera.Decode(o),
            ClassId.Material => Material.Decode(o),
            ClassId.MeshRenderer => MeshRenderer.Decode(o),
            ClassId.Texture2D => Texture2D.Decode(o),
            ClassId.MeshFilter => MeshFilter.Decode(o),
            ClassId.Mesh => Mesh.Decode(o),
            ClassId.Shader => Shader.Decode(o),
            ClassId.TextAsset => TextAsset.Decode(o),
            ClassId.AudioClip => AudioClip.Decode(o),
            ClassId.Light => Light.Decode(o),
            ClassId.MonoBehaviour => MonoBehaviour.Decode(o),
            ClassId.MonoScript => MonoScript.Decode(o),
            ClassId.Font => Font.Decode(o),
            ClassId.GUITexture => GUITexture.Decode(o),
            ClassId.GUIText => GUIText.Decode(o),
            _ => null,
        };
    }
}
