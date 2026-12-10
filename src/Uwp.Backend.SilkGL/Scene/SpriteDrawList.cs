#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Uwp.Backend.SilkGL;

internal readonly record struct SpriteDrawItem(SpriteRenderer Renderer, Texture2D Texture, int LayerRank,
                                               int Order, float Distance, int FirstVertex, int VertexCount);

/// <summary>Triangle stream shared in format (not storage) with the unlit particle shader.</summary>
internal sealed class SpriteDrawList
{
    private static readonly int[] s_quadIndices = { 0, 2, 1, 2, 3, 1 };
    private float[] _vertices = Array.Empty<float>();
    internal float[] Vertices => _vertices;
    internal int VertexCount { get; private set; }

    internal List<SpriteDrawItem> Build(IEnumerable<SpriteRenderer> renderers, Camera camera, float[] view)
    {
        VertexCount = 0;
        var items = new List<SpriteDrawItem>();
        Span<Vector3> quad = stackalloc Vector3[4];
        foreach (SpriteRenderer r in renderers)
        {
            if (!r.enabled || !r.gameObject.activeInHierarchy || (uint)r.gameObject.layer >= 32 ||
                (camera.cullingMask & (1 << r.gameObject.layer)) == 0) continue;
            Sprite sprite = r.sprite;
            if (sprite == null || sprite.texture == null || sprite.texture.width <= 0 || sprite.texture.height <= 0) continue;
            Rect texRect = sprite.textureRect;
            if (!(texRect.width > 0 && texRect.height > 0)) continue;

            bool mesh = sprite.RenderIndices.Length > 0;
            ReadOnlySpan<int> indices = mesh ? sprite.RenderIndices : s_quadIndices;
            scoped ReadOnlySpan<Vector3> positions = sprite.RenderVertices;
            float ppu = sprite.pixelsPerUnit;
            // Both values are pixel coordinates in the original untrimmed sprite. Subtracting the trim origin
            // expresses the original pivot relative to the trimmed rectangle, not relative to the atlas.
            Vector2 pivotInTrim = sprite.pivot - sprite.textureRectOffset;
            if (!mesh)
            {
                float x = -pivotInTrim.x / ppu, y = -pivotInTrim.y / ppu;
                float right = x + texRect.width / ppu, top = y + texRect.height / ppu;
                quad[0] = new Vector3(x, y, 0); quad[1] = new Vector3(right, y, 0);
                quad[2] = new Vector3(x, top, 0); quad[3] = new Vector3(right, top, 0);
                positions = quad;
            }

            // SpriteRenderData.uvTransform maps local x/y to atlas pixels. Without it, use the texture rect,
            // the original pivot and the trim offset. Both paths have bottom-left UVs (the texture upload's origin).
            Vector4 uv = sprite.UvTransform;
            if (!mesh || uv.x == 0f || uv.z == 0f)
                uv = new Vector4(ppu, texRect.x + pivotInTrim.x, ppu, texRect.y + pivotInTrim.y);
            Material? material = r.EffectiveMaterials.FirstOrDefault();
            Color tint = r.color * (material == null ? Color.white : material.color);
            Matrix4x4 model = r.transform.localToWorldMatrix;
            int first = VertexCount;
            int needed = (first + indices.Length) * ParticleDrawList.FloatsPerVertex;
            if (needed > _vertices.Length) Array.Resize(ref _vertices, Math.Max(needed, Math.Max(256, _vertices.Length * 2)));
            float invWidth = 1f / sprite.texture.width, invHeight = 1f / sprite.texture.height;
            foreach (int index in indices)
            {
                Vector3 local = positions[index];
                Vector3 world = model.MultiplyPoint3x4(local);
                int at = VertexCount++ * ParticleDrawList.FloatsPerVertex;
                _vertices[at] = world.x; _vertices[at + 1] = world.y; _vertices[at + 2] = world.z;
                _vertices[at + 3] = (uv.x * local.x + uv.y) * invWidth;
                _vertices[at + 4] = (uv.z * local.y + uv.w) * invHeight;
                _vertices[at + 5] = tint.r; _vertices[at + 6] = tint.g; _vertices[at + 7] = tint.b; _vertices[at + 8] = tint.a;
            }
            Vector3 center = model.MultiplyPoint3x4(sprite.bounds.center);
            float distance = camera.orthographic
                ? view[8] * center.x + view[9] * center.y + view[10] * center.z + view[11]
                : (center - camera.transform.position).magnitude;
            items.Add(new SpriteDrawItem(r, sprite.texture, SortingLayers.Rank(r.sortingLayerID), r.sortingOrder,
                                         distance, first, indices.Length));
        }
        return items;
    }
}
