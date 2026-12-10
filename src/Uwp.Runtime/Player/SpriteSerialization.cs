#nullable enable

using Uwp.Formats.Serialized;
using UE = UnityEngine;

namespace Uwp.Runtime.Player;

internal static class SpriteSerialization
{
    internal static void Populate(UE.Sprite sprite, TypeTreeObject raw, ValueBinder binder)
    {
        binder.Set(sprite, nameof(sprite.rect), TreeValues.Get(raw, "m_Rect"));
        binder.Set(sprite, nameof(sprite.border), TreeValues.Get(raw, "m_Border"));
        float ppu = TreeValues.Float(TreeValues.Get(raw, "m_PixelsToUnits"), 100f);
        if (float.IsFinite(ppu) && ppu > 0f) sprite.pixelsPerUnit = ppu;
        // 4.5 stores the offset from the center in pixels, not a normalized pivot. For example,
        // 8bitdoves cloud_platfrom3 is 52x50 with (-26,25), and its mesh starts at the top left origin.
        binder.TryConvert(TreeValues.Get(raw, "m_Offset"), typeof(UE.Vector2), out object? offset);
        sprite.pivot = sprite.rect.size * 0.5f + (offset is UE.Vector2 value ? value : UE.Vector2.zero);
        if (TreeValues.Get(raw, "m_RD") is not TypeTreeObject data) return;

        binder.Set(sprite, nameof(sprite.texture), TreeValues.Get(data, "texture"));
        sprite.textureRect = sprite.rect;
        binder.Set(sprite, nameof(sprite.textureRect), TreeValues.Get(data, "textureRect"));
        binder.Set(sprite, nameof(sprite.textureRectOffset), TreeValues.Get(data, "textureRectOffset"));
        if (binder.TryConvert(TreeValues.Get(data, "uvTransform"), typeof(UE.Vector4), out object? uv))
            sprite.UvTransform = (UE.Vector4)uv!;
        if (TreeValues.Get(data, "settingsRaw") is uint settings) sprite.RenderSettingsRaw = settings;

        var vertices = TreeValues.Items(TreeValues.Get(data, "vertices"));
        var indices = TreeValues.Items(TreeValues.Get(data, "indices"));
        if (vertices.Count == 0 || indices.Count == 0 || indices.Count % 3 != 0) return;
        var positions = new UE.Vector3[vertices.Count];
        var triangles = new int[indices.Count];
        for (int i = 0; i < positions.Length; i++)
        {
            if (vertices[i] is not TypeTreeObject vertex ||
                !binder.TryConvert(TreeValues.Get(vertex, "pos"), typeof(UE.Vector3), out object? position)) return;
            positions[i] = (UE.Vector3)position!;
            if (!float.IsFinite(positions[i].x) || !float.IsFinite(positions[i].y) || !float.IsFinite(positions[i].z)) return;
        }
        for (int i = 0; i < triangles.Length; i++)
        {
            int index = TreeValues.Int(indices[i], -1);
            if ((uint)index >= (uint)positions.Length) return;
            triangles[i] = index;
        }
        sprite.RenderVertices = positions;
        sprite.RenderIndices = triangles;
    }

    internal static void PopulatePaths(UE.PolygonCollider2D polygon, TypeTreeObject raw, ValueBinder binder)
    {
        if (TreeValues.Get(raw, "m_Poly") is TypeTreeObject poly &&
            binder.TryConvert(TreeValues.Get(poly, "m_Paths"), typeof(UE.Vector2[][]), out object? paths) &&
            paths is UE.Vector2[][] converted)
            polygon.Paths = converted;
    }
}
