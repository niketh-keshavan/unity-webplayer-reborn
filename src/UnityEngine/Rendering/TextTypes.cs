// UnityEngine shim: CharacterInfo, the glyph metrics struct returned by Font.GetCharacterInfo.
// Unity 3.x exposes these as public fields, and the test bundles bind them as fields (not properties):
// shim-check reports Field refs for index, uv, vert, width, size, style and flipped.
namespace UnityEngine
{
    public struct CharacterInfo
    {
        /// <summary>Index of the character in the font's character table.</summary>
        public int index;

        /// <summary>UV rectangle of the glyph in the font texture.</summary>
        public Rect uv;

        /// <summary>Vertex rectangle of the glyph, in pixels.</summary>
        public Rect vert;

        /// <summary>Horizontal advance of the glyph, in pixels.</summary>
        public float width;

        /// <summary>Font size the metrics were measured at.</summary>
        public int size;

        /// <summary>Style the metrics were measured with.</summary>
        public FontStyle style;

        /// <summary>True when the glyph is mirrored horizontally.</summary>
        public bool flipped;
    }
}
