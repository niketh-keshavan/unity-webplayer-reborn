// UnityEngine shim: TextMesh component (3D text). Stores the state; the renderer lays out and draws it
// (Uwp.Backend.SilkGL TextMeshGeometry / GlTextMeshRenderer, issue #113). The font asset is not used for
// glyphs: the shim's Font carries no data, so the bundled face is used. The members are the ones the
// test bundles bind (text, font, fontSize, fontStyle, characterSize, lineSpacing, tabSize, offsetZ, anchor,
// alignment, color, richText). The serialized fields have the same names with an m_ prefix (see
// BuiltinComponentFactory), so hydration writes these properties directly.
//
// Default values: the initial state mirrors the GUIText shim (white color, line spacing 1, tab size 4).
// [verify] Unity's own defaults for the other members are unconfirmed. characterSize is 0 and richText is false
// here as placeholders, not known values: characterSize 0 would draw nothing, and Unity's default may be 1.
// No bundle shows the default, because every bundle serializes these fields with explicit values (see
// docs/format-notes.md, section 9c). Change them only with evidence (a runtime-created TextMesh, or a bundle
// that omits the field). The serialized values overwrite these on load.

namespace UnityEngine
{
    public partial class TextMesh
    {
        public TextMesh()
        {
            text = string.Empty;
            color = new Color(1f, 1f, 1f, 1f);
            lineSpacing = 1f;
            tabSize = 4f;
        }

        /// <summary>The string shown by the text mesh. Stored as set; no layout is performed.</summary>
        public string text { get; set; }

        /// <summary>Font used to lay out the text. Null when the bundle does not reference one.</summary>
        public Font font { get; set; }

        /// <summary>Font size in points. 0 means the font's own default size.</summary>
        public int fontSize { get; set; }

        /// <summary>Style applied to the font (normal, bold, italic, bold and italic).</summary>
        public FontStyle fontStyle { get; set; }

        /// <summary>Scale of the characters in world units.</summary>
        public float characterSize { get; set; }

        /// <summary>Multiplier applied to the distance between lines.</summary>
        public float lineSpacing { get; set; }

        /// <summary>Width of a tab character, in characters.</summary>
        public float tabSize { get; set; }

        /// <summary>Offset of the text along the local Z axis.</summary>
        public float offsetZ { get; set; }

        /// <summary>Which point of the text is placed at the transform position (vertical and horizontal).</summary>
        public TextAnchor anchor { get; set; }

        /// <summary>Alignment of the lines relative to each other.</summary>
        public TextAlignment alignment { get; set; }

        /// <summary>Tint applied to the characters.</summary>
        public Color color { get; set; }

        /// <summary>True when the text parses the rich text markup.</summary>
        public bool richText { get; set; }
    }
}
