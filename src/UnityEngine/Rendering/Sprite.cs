using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public enum SpriteMeshType { FullRect = 0, Tight = 1 }

    public partial class Sprite : Object
    {
        public Texture2D texture { get; internal set; }
        public Rect rect { get; internal set; }
        public Rect textureRect { get; internal set; }
        public Vector2 textureRectOffset { get; internal set; }
        public Vector2 pivot { get; internal set; }
        public Vector4 border { get; internal set; }
        public float pixelsPerUnit { get; internal set; } = 100f;
        internal Vector3[] RenderVertices { get; set; } = Array.Empty<Vector3>();
        internal int[] RenderIndices { get; set; } = Array.Empty<int>();
        internal Vector4 UvTransform { get; set; }
        internal uint RenderSettingsRaw { get; set; }

        public Bounds bounds
        {
            get
            {
                Vector2 size = rect.size / pixelsPerUnit;
                Vector2 center = (rect.size * 0.5f - pivot) / pixelsPerUnit;
                return new Bounds(new Vector3(center.x, center.y, 0), new Vector3(size.x, size.y, 0));
            }
        }

        public static Sprite Create(Texture2D texture, Rect rect, Vector2 pivot) => Create(texture, rect, pivot, 100f);
        public static Sprite Create(Texture2D texture, Rect rect, Vector2 pivot, float pixelsPerUnit) =>
            Create(texture, rect, pivot, pixelsPerUnit, 0, SpriteMeshType.Tight);
        public static Sprite Create(Texture2D texture, Rect rect, Vector2 pivot, float pixelsPerUnit, uint extrude) =>
            Create(texture, rect, pivot, pixelsPerUnit, extrude, SpriteMeshType.Tight);
        public static Sprite Create(Texture2D texture, Rect rect, Vector2 pivot, float pixelsPerUnit, uint extrude, SpriteMeshType meshType) =>
            Create(texture, rect, pivot, pixelsPerUnit, extrude, meshType, Vector4.zero);
        public static Sprite Create(Texture2D texture, Rect rect, Vector2 pivot, float pixelsPerUnit, uint extrude, SpriteMeshType meshType, Vector4 border)
        {
            if (texture == null) return null;
            if (!float.IsFinite(pixelsPerUnit) || pixelsPerUnit <= 0f) throw new ArgumentOutOfRangeException(nameof(pixelsPerUnit));
            if (rect.xMin < 0 || rect.yMin < 0 || rect.xMax > texture.width || rect.yMax > texture.height || rect.width <= 0 || rect.height <= 0)
                throw new ArgumentException("Sprite rectangle must fit within the texture.", nameof(rect));
            // UNVERIFIED: runtime-created Tight sprites use the full rectangle; no outline extraction or extrusion.
            return new Sprite { texture = texture, rect = rect, textureRect = rect, pivot = new Vector2(rect.width * pivot.x, rect.height * pivot.y),
                                pixelsPerUnit = pixelsPerUnit, border = border };
        }
    }

    public sealed class SpriteRenderer : Renderer
    {
        public Sprite sprite { get; set; }
        public Color color { get; set; } = Color.white;
    }

    public partial class Renderer
    {
        public int sortingLayerID { get; set; }
        public string sortingLayerName
        {
            get => SortingLayers.Name(sortingLayerID);
            // UNVERIFIED: the era setter's unknown-name behavior is not part of its managed contract.
            set { if (SortingLayers.TryGetId(value, out int id)) sortingLayerID = id; }
        }
    }

    // A sorting layer's ID is an opaque key, not its sort priority. The TagManager stores the order.
    internal static class SortingLayers
    {
        private static readonly Dictionary<int, (string Name, int Rank)> s_layers = new();
        private static readonly Dictionary<string, int> s_ids = new(StringComparer.Ordinal);
        internal static void Clear() { s_layers.Clear(); s_ids.Clear(); }
        internal static void Register(int id, string name, int rank) { s_layers[id] = (name, rank); s_ids[name] = id; }
        internal static string Name(int id) => s_layers.TryGetValue(id, out var layer) ? layer.Name : id == 0 ? "Default" : "";
        internal static int Rank(int id) => s_layers.TryGetValue(id, out var layer) ? layer.Rank : s_layers.GetValueOrDefault(0).Rank;
        internal static bool TryGetId(string name, out int id)
        {
            id = 0;
            return name != null && (s_ids.TryGetValue(name, out id) || name == "Default");
        }
    }
}
