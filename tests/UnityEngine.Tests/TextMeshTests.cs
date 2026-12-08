// Tests for the UnityEngine.TextMesh shim (issue #99). The games bind text/font/fontSize/... through metadata,
// so the member shapes (property, value type, enum) are part of the contract.
using Xunit;

namespace UnityEngine.Tests
{
    public class TextMeshTests
    {
        [Fact]
        public void TextMesh_DerivesFromComponent()
        {
            Assert.True(typeof(Component).IsAssignableFrom(typeof(TextMesh)));
        }

        // The defaults below are a guess, not Unity's contract: characterSize 0 and richText false are [verify]
        // placeholders (see src/UnityEngine/Rendering/TextMesh.cs). Do not treat this test as proof of Unity's values.
        [Fact]
        public void TextMesh_DefaultState()
        {
            var mesh = new TextMesh();

            Assert.Equal(string.Empty, mesh.text);
            Assert.Null(mesh.font);
            Assert.Equal(0, mesh.fontSize);
            Assert.Equal(FontStyle.Normal, mesh.fontStyle);
            Assert.Equal(1f, mesh.lineSpacing);
            Assert.Equal(4f, mesh.tabSize);
            Assert.Equal(TextAnchor.UpperLeft, mesh.anchor);
            Assert.Equal(TextAlignment.Left, mesh.alignment);
            Assert.Equal(new Color(1f, 1f, 1f, 1f), mesh.color);
            Assert.False(mesh.richText);
        }

        [Fact]
        public void TextMesh_PropertiesRoundTrip()
        {
            var mesh = new TextMesh();
            var font = new Font();

            mesh.text = "MENU";
            mesh.font = font;
            mesh.fontSize = 24;
            mesh.fontStyle = FontStyle.BoldAndItalic;
            mesh.characterSize = 0.2f;
            mesh.lineSpacing = 1.5f;
            mesh.tabSize = 2f;
            mesh.offsetZ = -0.5f;
            mesh.anchor = TextAnchor.MiddleCenter;
            mesh.alignment = TextAlignment.Center;
            mesh.color = new Color(0.1f, 0.2f, 0.3f, 0.4f);
            mesh.richText = true;

            Assert.Equal("MENU", mesh.text);
            Assert.Same(font, mesh.font);
            Assert.Equal(24, mesh.fontSize);
            Assert.Equal(FontStyle.BoldAndItalic, mesh.fontStyle);
            Assert.Equal(0.2f, mesh.characterSize);
            Assert.Equal(1.5f, mesh.lineSpacing);
            Assert.Equal(2f, mesh.tabSize);
            Assert.Equal(-0.5f, mesh.offsetZ);
            Assert.Equal(TextAnchor.MiddleCenter, mesh.anchor);
            Assert.Equal(TextAlignment.Center, mesh.alignment);
            Assert.Equal(new Color(0.1f, 0.2f, 0.3f, 0.4f), mesh.color);
            Assert.True(mesh.richText);
        }
    }
}
