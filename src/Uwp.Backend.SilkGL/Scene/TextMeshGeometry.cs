// CPU-only geometry for UnityEngine.TextMesh (3D text). One textured quad per visible glyph, built in the
// TextMesh's local space from the same FontAtlas and GuiTextLayout that the 2D GUIText pass uses, so line
// breaks, kerning, tabs, lineSpacing and alignment match between the two. No GL calls here, so it is unit-testable.

#nullable enable

using System;
using System.Collections.Generic;
using Uwp.Backend.SilkGL.Gui;
using UnityEngine;

namespace Uwp.Backend.SilkGL;

/// <summary>The TextMesh properties that determine its geometry.</summary>
internal readonly struct TextMeshSpec
{
    public TextMeshSpec(string text, int fontSize, FontStyle fontStyle, float characterSize, float lineSpacing,
                        float tabSize, float offsetZ, TextAnchor anchor, TextAlignment alignment,
                        Color color, bool richText)
    {
        Text = text;
        FontSize = fontSize;
        FontStyle = fontStyle;
        CharacterSize = characterSize;
        LineSpacing = lineSpacing;
        TabSize = tabSize;
        OffsetZ = offsetZ;
        Anchor = anchor;
        Alignment = alignment;
        Color = color;
        RichText = richText;
    }

    public string Text { get; }
    public int FontSize { get; }
    public FontStyle FontStyle { get; }
    public float CharacterSize { get; }
    public float LineSpacing { get; }
    public float TabSize { get; }
    public float OffsetZ { get; }
    public TextAnchor Anchor { get; }
    public TextAlignment Alignment { get; }
    public Color Color { get; }
    public bool RichText { get; }
}

/// <summary>Interleaved triangle list: x, y, z, u, v, r, g, b, a per vertex, six vertices per glyph quad.</summary>
internal sealed class TextMeshGeometryResult
{
    public TextMeshGeometryResult(float[] vertices)
    {
        Vertices = vertices ?? throw new ArgumentNullException(nameof(vertices));
    }

    public float[] Vertices { get; }

    /// <summary>Number of glyph quads, one per visible character (spaces, tabs and newlines add none).</summary>
    public int QuadCount => Vertices.Length / (TextMeshGeometry.FloatsPerVertex * TextMeshGeometry.VerticesPerQuad);
}

internal static class TextMeshGeometry
{
    public const int FloatsPerVertex = 9;
    public const int VerticesPerQuad = 6;

    /// <summary>
    /// World units per font pixel, times characterSize. The em height of the text is
    /// characterSize * WorldScale * fontSize. [verify] Unity's exact scale is not confirmed by any bundle here;
    /// this follows the common "characterSize 0.1 with fontSize 100 gives normal text" convention.
    /// </summary>
    public const float WorldScale = 0.1f;

    /// <summary>Pixel size used for layout when fontSize is 0 (the same default as the GUIText pass).</summary>
    public static int EffectivePixelSize(int fontSize) => fontSize > 0 ? fontSize : FontAtlasCache.DefaultPixelSize;

    /// <summary>Horizontal position of the lines inside the block: 0 left, 0.5 center, 1 right.</summary>
    public static float AlignmentFactor(TextAlignment alignment)
    {
        switch (alignment)
        {
            case TextAlignment.Center: return 0.5f;
            case TextAlignment.Right: return 1f;
            default: return 0f;
        }
    }

    /// <summary>
    /// Builds the glyph quads of a TextMesh in its local space: x to the right, y up, text reading along +x and
    /// the glyph faces at z = offsetZ. Returns an empty result when there is nothing to draw (no text, zero
    /// characterSize, or fully transparent color).
    /// </summary>
    public static TextMeshGeometryResult Build(FontAtlas atlas, TextMeshSpec spec)
    {
        if (atlas == null) throw new ArgumentNullException(nameof(atlas));
        if (!(spec.CharacterSize > 0f) || spec.Color.a <= 0f || string.IsNullOrEmpty(spec.Text))
            return new TextMeshGeometryResult(Array.Empty<float>());

        string text = spec.RichText ? GuiRichText.StripTags(spec.Text) : spec.Text;
        if (string.IsNullOrEmpty(text)) return new TextMeshGeometryResult(Array.Empty<float>());

        float lineSpacing = spec.LineSpacing > 0f ? spec.LineSpacing : 1f;
        float tabSize = spec.TabSize >= 0f ? spec.TabSize : GuiTextLayout.TabSpaces;

        // The atlas may be baked at a clamped size; scale so that the em height is the requested one.
        float requestedPx = EffectivePixelSize(spec.FontSize);
        float s = spec.CharacterSize * WorldScale * requestedPx / atlas.PixelSize;

        TextLayoutResult layout = GuiTextLayout.Layout(atlas, text, 0f, AlignmentFactor(spec.Alignment),
                                                       lineSpacing, tabSize);
        // Anchor: the point of the text block (in atlas pixels, y down from the block top) placed at the origin.
        float ax = GuiTextLayout.HorizontalFactor(spec.Anchor) * layout.Width;
        float ay = GuiTextLayout.VerticalFactor(spec.Anchor) * layout.Height;

        float aw = atlas.Width, ah = atlas.Height;
        var v = new List<float>(layout.Glyphs.Count * VerticesPerQuad * FloatsPerVertex);
        Color c = spec.Color;
        foreach (LaidOutGlyph g in layout.Glyphs)
        {
            GlyphMetrics m = atlas.Glyph(g.Codepoint);
            float w = m.X1 - m.X0, h = m.Y1 - m.Y0;
            if (!(w > 0f) || !(h > 0f)) continue;

            float left = g.X + m.XOff, top = g.BaselineY + m.YOff;
            float right = left + w, bottom = top + h;
            // Layout y grows down; local y grows up, so the top edge is the larger y.
            float x0 = (left - ax) * s, x1 = (right - ax) * s;
            float yTop = -(top - ay) * s, yBottom = -(bottom - ay) * s;
            float u0 = m.X0 / aw, u1 = m.X1 / aw;
            float vTop = m.Y0 / ah, vBottom = m.Y1 / ah;

            // Two triangles, counter-clockwise seen from -z; text is drawn double-sided so winding is not critical.
            AddVertex(v, x0, yTop, spec.OffsetZ, u0, vTop, c);
            AddVertex(v, x1, yTop, spec.OffsetZ, u1, vTop, c);
            AddVertex(v, x1, yBottom, spec.OffsetZ, u1, vBottom, c);
            AddVertex(v, x0, yTop, spec.OffsetZ, u0, vTop, c);
            AddVertex(v, x1, yBottom, spec.OffsetZ, u1, vBottom, c);
            AddVertex(v, x0, yBottom, spec.OffsetZ, u0, vBottom, c);
        }
        return new TextMeshGeometryResult(v.ToArray());
    }

    private static void AddVertex(List<float> v, float x, float y, float z, float u, float vCoord, Color c)
    {
        v.Add(x); v.Add(y); v.Add(z);
        v.Add(u); v.Add(vCoord);
        v.Add(c.r); v.Add(c.g); v.Add(c.b); v.Add(c.a);
    }
}

/// <summary>One TextMesh ready to draw: its model matrix, geometry, and the atlas its texture comes from.</summary>
internal sealed class TextMeshDrawItem
{
    public TextMeshDrawItem(float[] model, FontAtlas atlas, TextMeshGeometryResult geometry, float cameraDepth)
    {
        Model = model ?? throw new ArgumentNullException(nameof(model));
        Atlas = atlas ?? throw new ArgumentNullException(nameof(atlas));
        Geometry = geometry ?? throw new ArgumentNullException(nameof(geometry));
        CameraDepth = cameraDepth;
    }

    /// <summary>Row-major 4x4 local-to-world matrix (see SceneMath.FromShim).</summary>
    public float[] Model { get; }
    public FontAtlas Atlas { get; }
    public TextMeshGeometryResult Geometry { get; }
    public float CameraDepth { get; }
    public int QuadCount => Geometry.QuadCount;
}

/// <summary>Collects the drawable TextMeshes of a scene: enabled, active, on the camera's layers, with text.</summary>
internal static class TextMeshDrawList
{
    public static List<TextMeshDrawItem> Build(IEnumerable<TextMesh> meshes, FontAtlasCache fonts,
                                               Camera? camera, float[]? shimView)
    {
        if (meshes == null) throw new ArgumentNullException(nameof(meshes));
        if (fonts == null) throw new ArgumentNullException(nameof(fonts));

        var items = new List<TextMeshDrawItem>();
        foreach (TextMesh tm in meshes)
        {
            if (tm == null || tm.gameObject == null || !tm.gameObject.activeInHierarchy) continue;
            // Unity's TextMesh draws through its MeshRenderer. A missing renderer is treated as enabled.
            MeshRenderer? renderer = tm.GetComponent<MeshRenderer>();
            if (renderer != null && !renderer.enabled) continue;
            if (camera != null && !LayerIncluded(camera, tm.gameObject)) continue;

            var spec = new TextMeshSpec(tm.text ?? string.Empty, tm.fontSize, tm.fontStyle, tm.characterSize,
                                        tm.lineSpacing, tm.tabSize, tm.offsetZ, tm.anchor, tm.alignment,
                                        tm.color, tm.richText);
            if (string.IsNullOrEmpty(spec.Text)) continue;

            // Shim Font objects carry no font data, so every TextMesh uses the bundled face (see FontAtlasCache).
            FontAtlas atlas = fonts.Get(spec.FontStyle, TextMeshGeometry.EffectivePixelSize(spec.FontSize));
            TextMeshGeometryResult geometry = TextMeshGeometry.Build(atlas, spec);
            if (geometry.QuadCount == 0) continue;

            Vector3 p = tm.transform.position;
            float depth = shimView == null ? 0f
                : shimView[8] * p.x + shimView[9] * p.y + shimView[10] * p.z + shimView[11];
            items.Add(new TextMeshDrawItem(SceneMath.FromShim(tm.transform.localToWorldMatrix), atlas, geometry, depth));
        }
        return items;
    }

    private static bool LayerIncluded(Camera camera, GameObject go)
    {
        int layer = go.layer;
        if (layer < 0 || layer > 31) return false;
        return ((camera.cullingMask >> layer) & 1) != 0;
    }
}
