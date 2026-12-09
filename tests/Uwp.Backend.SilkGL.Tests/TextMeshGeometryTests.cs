using System;
using Uwp.Backend.SilkGL.Assets;
using Uwp.Backend.SilkGL.Gui;
using UnityEngine;
using Xunit;

namespace Uwp.Backend.SilkGL.Tests
{
    /// <summary>Issue #113: the CPU geometry of TextMesh glyph quads (no GL).</summary>
    public class TextMeshGeometryTests
    {
        private const int Stride = TextMeshGeometry.FloatsPerVertex;
        private const float Eps = 1e-4f;

        private static FontAtlas Atlas() => FontAtlas.Create(DefaultAssets.RegularFontBytes, 16, false);

        private static TextMeshSpec Spec(string text, float characterSize = 1f,
                                         TextAnchor anchor = TextAnchor.UpperLeft,
                                         TextAlignment alignment = TextAlignment.Left,
                                         float lineSpacing = 1f, float offsetZ = 0f,
                                         Color? color = null, bool richText = false) =>
            new TextMeshSpec(text, 16, FontStyle.Normal, characterSize, lineSpacing, 4f, offsetZ,
                             anchor, alignment, color ?? new Color(1f, 1f, 1f, 1f), richText);

        private static float X(float[] v, int i) => v[i * Stride];
        private static float Y(float[] v, int i) => v[i * Stride + 1];
        private static float Z(float[] v, int i) => v[i * Stride + 2];

        [Fact]
        public void QuadCount_EqualsVisibleCharacters()
        {
            // Spaces, the tab and the newline produce no glyph quads.
            TextMeshGeometryResult r = TextMeshGeometry.Build(Atlas(), Spec("A B\tC\nD"));
            Assert.Equal(4, r.QuadCount);
            Assert.Equal(4 * TextMeshGeometry.VerticesPerQuad * Stride, r.Vertices.Length);
        }

        [Fact]
        public void NothingToDraw_ProducesNoQuads()
        {
            FontAtlas a = Atlas();
            Assert.Equal(0, TextMeshGeometry.Build(a, Spec(string.Empty)).QuadCount);
            Assert.Equal(0, TextMeshGeometry.Build(a, Spec("   ")).QuadCount);
            Assert.Equal(0, TextMeshGeometry.Build(a, Spec("A", characterSize: 0f)).QuadCount);
            Assert.Equal(0, TextMeshGeometry.Build(a, Spec("A", color: new Color(1f, 1f, 1f, 0f))).QuadCount);
        }

        [Fact]
        public void UpperLeftAnchor_PlacesTopOfTextAtOrigin()
        {
            float[] v = TextMeshGeometry.Build(Atlas(), Spec("Hello\nWorld")).Vertices;
            float maxY = float.MinValue, minY = float.MaxValue;
            for (int i = 0; i < v.Length / Stride; i++)
            {
                maxY = Math.Max(maxY, Y(v, i));
                minY = Math.Min(minY, Y(v, i));
            }
            Assert.True(maxY <= Eps, $"top edge should not be above the origin, was {maxY}");
            Assert.True(minY < -0.01f, "two lines should extend below the origin");
        }

        [Fact]
        public void Anchors_ShiftByBlockSizeFromUpperLeft()
        {
            // For each anchor, the block is moved by (-hf * W, +vf * H) relative to UpperLeft, scaled by the
            // world size of one atlas pixel (characterSize * WorldScale for a 16 px atlas).
            FontAtlas a = Atlas();
            const string text = "Hello\nWo";
            var (w, h) = GuiTextLayout.Measure(a, text);
            float s = 1f * TextMeshGeometry.WorldScale;
            float[] reference = TextMeshGeometry.Build(a, Spec(text)).Vertices;

            foreach (TextAnchor anchor in (TextAnchor[])Enum.GetValues(typeof(TextAnchor)))
            {
                float[] v = TextMeshGeometry.Build(a, Spec(text, anchor: anchor)).Vertices;
                float hf = GuiTextLayout.HorizontalFactor(anchor), vf = GuiTextLayout.VerticalFactor(anchor);
                Assert.Equal(reference.Length, v.Length);
                for (int i = 0; i < v.Length / Stride; i++)
                {
                    Assert.True(Math.Abs((X(v, i) - X(reference, i)) - (-hf * w * s)) < Eps, $"x shift for {anchor}");
                    Assert.True(Math.Abs((Y(v, i) - Y(reference, i)) - (vf * h * s)) < Eps, $"y shift for {anchor}");
                }
            }
        }

        [Fact]
        public void Alignment_OffsetsShorterLinesWithinTheBlock()
        {
            FontAtlas a = Atlas();
            // Line 1 is "I" (narrow), line 2 "WWWW" sets the block width.
            float blockW = GuiTextLayout.Measure(a, "I\nWWWW").Width;
            float narrowW = GuiTextLayout.Measure(a, "I").Width;
            float s = TextMeshGeometry.WorldScale;

            float left = X(TextMeshGeometry.Build(a, Spec("I\nWWWW", alignment: TextAlignment.Left)).Vertices, 0);
            float center = X(TextMeshGeometry.Build(a, Spec("I\nWWWW", alignment: TextAlignment.Center)).Vertices, 0);
            float right = X(TextMeshGeometry.Build(a, Spec("I\nWWWW", alignment: TextAlignment.Right)).Vertices, 0);

            Assert.True(Math.Abs((center - left) - (blockW - narrowW) * 0.5f * s) < Eps, "center alignment");
            Assert.True(Math.Abs((right - left) - (blockW - narrowW) * s) < Eps, "right alignment");
        }

        [Fact]
        public void LineSpacing_ScalesTheDistanceBetweenBaselines()
        {
            FontAtlas a = Atlas();
            float s = TextMeshGeometry.WorldScale;
            float[] one = TextMeshGeometry.Build(a, Spec("A\nA", lineSpacing: 1f)).Vertices;
            float[] two = TextMeshGeometry.Build(a, Spec("A\nA", lineSpacing: 2f)).Vertices;

            // Vertex 0 is the top-left of line 1's quad; vertex 6 is the top-left of line 2's quad.
            float gap1 = Y(one, 0) - Y(one, 6);
            float gap2 = Y(two, 0) - Y(two, 6);
            Assert.True(Math.Abs(gap1 - a.LineHeight * s) < Eps, $"gap at lineSpacing 1 was {gap1}");
            Assert.True(Math.Abs(gap2 - 2f * a.LineHeight * s) < Eps, $"gap at lineSpacing 2 was {gap2}");
        }

        [Fact]
        public void CharacterSize_ScalesEveryPositionLinearly()
        {
            FontAtlas a = Atlas();
            float[] small = TextMeshGeometry.Build(a, Spec("AB", characterSize: 1f)).Vertices;
            float[] big = TextMeshGeometry.Build(a, Spec("AB", characterSize: 2f)).Vertices;
            Assert.Equal(small.Length, big.Length);
            for (int i = 0; i < small.Length / Stride; i++)
            {
                Assert.True(Math.Abs(X(big, i) - 2f * X(small, i)) < Eps);
                Assert.True(Math.Abs(Y(big, i) - 2f * Y(small, i)) < Eps);
            }
        }

        [Fact]
        public void OffsetZ_MovesOnlyAlongLocalZ()
        {
            FontAtlas a = Atlas();
            float[] flat = TextMeshGeometry.Build(a, Spec("AB")).Vertices;
            float[] pushed = TextMeshGeometry.Build(a, Spec("AB", offsetZ: 0.75f)).Vertices;
            for (int i = 0; i < flat.Length / Stride; i++)
            {
                Assert.Equal(X(flat, i), X(pushed, i));
                Assert.Equal(Y(flat, i), Y(pushed, i));
                Assert.True(Math.Abs(Z(pushed, i) - 0.75f) < Eps);
            }
        }

        [Fact]
        public void EveryVertex_CarriesTheColorAndUvsStayInAtlas()
        {
            var color = new Color(0.25f, 0.5f, 0.75f, 0.5f);
            float[] v = TextMeshGeometry.Build(Atlas(), Spec("Hi!", color: color)).Vertices;
            for (int i = 0; i < v.Length / Stride; i++)
            {
                int o = i * Stride;
                Assert.Equal(0.25f, v[o + 5], 4);
                Assert.Equal(0.5f, v[o + 6], 4);
                Assert.Equal(0.75f, v[o + 7], 4);
                Assert.Equal(0.5f, v[o + 8], 4);
                Assert.InRange(v[o + 3], 0f, 1f);
                Assert.InRange(v[o + 4], 0f, 1f);
            }
        }

        [Fact]
        public void RichText_StripsTagsBeforeLayout()
        {
            FontAtlas a = Atlas();
            Assert.Equal(1, TextMeshGeometry.Build(a, Spec("<b>A</b>", richText: true)).QuadCount);
            // Without richText the markup is laid out as literal characters: <, b, >, A, <, /, b, > (8 glyphs).
            Assert.Equal(8, TextMeshGeometry.Build(a, Spec("<b>A</b>", richText: false)).QuadCount);
        }

        [Fact]
        public void DrawList_SkipsInactiveAndDisabledTextMeshes()
        {
            var fonts = new FontAtlasCache(DefaultAssets.RegularFontBytes, DefaultAssets.BoldFontBytes);

            var go = new GameObject("TextMeshGeometryTests.Active");
            var active = go.AddComponent<TextMesh>();
            active.text = "Hi";
            active.characterSize = 0.2f;
            Assert.Single(TextMeshDrawList.Build(new[] { active }, fonts, null, null));

            var renderer = go.AddComponent<MeshRenderer>();
            renderer.enabled = false;
            Assert.Empty(TextMeshDrawList.Build(new[] { active }, fonts, null, null));

            renderer.enabled = true;
            go.SetActive(false);
            Assert.Empty(TextMeshDrawList.Build(new[] { active }, fonts, null, null));
        }
    }
}
