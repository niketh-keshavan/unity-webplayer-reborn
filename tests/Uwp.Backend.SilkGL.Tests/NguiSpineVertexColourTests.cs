// Issue #178: Mesh.colors / Mesh.colors32 must reach the GL vertex stream (NGUI and Spine tint and alpha ride on vertex
// colours). GlMeshCache.PackVertices is exactly what Upload writes into the VBO, so these assertions cover the draw path
// up to the GPU upload without needing a GL context.

using Uwp.Backend.SilkGL;
using UnityEngine;
using Xunit;

namespace Uwp.Backend.SilkGL.Tests
{
    public class NguiSpineVertexColourTests
    {
        private static Mesh ThreeVertexMesh()
        {
            return new Mesh
            {
                vertices = new[] { new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f) },
            };
        }

        private static void AssertColourSlot(float[] data, int vertex, float r, float g, float b, float a)
        {
            int o = vertex * GlMeshCache.FloatsPerVertex + 8;
            Assert.Equal(r, data[o + 0], 5);
            Assert.Equal(g, data[o + 1], 5);
            Assert.Equal(b, data[o + 2], 5);
            Assert.Equal(a, data[o + 3], 5);
        }

        [Fact]
        public void PackVertices_MeshColors_LandInColourSlotsPerVertex()
        {
            Mesh mesh = ThreeVertexMesh();
            mesh.colors = new[]
            {
                new Color(1f, 0f, 0f, 0.5f),
                new Color(0f, 1f, 0f, 1f),
                new Color(0f, 0f, 1f, 0.25f),
            };

            float[] data = GlMeshCache.PackVertices(mesh);

            Assert.Equal(3 * GlMeshCache.FloatsPerVertex, data.Length);
            AssertColourSlot(data, 0, 1f, 0f, 0f, 0.5f);
            AssertColourSlot(data, 1, 0f, 1f, 0f, 1f);
            AssertColourSlot(data, 2, 0f, 0f, 1f, 0.25f);
        }

        [Fact]
        public void PackVertices_Colors32_ProduceTheSameColourSlots()
        {
            Mesh mesh = ThreeVertexMesh();
            mesh.colors32 = new[]
            {
                new Color32(255, 0, 0, 128),
                new Color32(0, 255, 0, 255),
                new Color32(0, 0, 255, 64),
            };

            float[] data = GlMeshCache.PackVertices(mesh);

            AssertColourSlot(data, 0, 1f, 0f, 0f, 128f / 255f);
            AssertColourSlot(data, 1, 0f, 1f, 0f, 1f);
            AssertColourSlot(data, 2, 0f, 0f, 1f, 64f / 255f);
        }

        [Fact]
        public void PackVertices_WithoutColours_DefaultsToOpaqueWhite()
        {
            float[] data = GlMeshCache.PackVertices(ThreeVertexMesh());

            for (int v = 0; v < 3; v++) AssertColourSlot(data, v, 1f, 1f, 1f, 1f);
        }

        [Fact]
        public void Fingerprint_ChangesWhenColoursAreReassigned_SoTheCacheReuploads()
        {
            Mesh mesh = ThreeVertexMesh();
            mesh.colors = new[] { Color.white, Color.white, Color.white };
            var before = GlMeshCache.Fingerprint(mesh);

            mesh.colors32 = new[] { new Color32(10, 20, 30, 40), new Color32(0, 0, 0, 0), new Color32(1, 1, 1, 1) };
            var after = GlMeshCache.Fingerprint(mesh);

            Assert.False(GlMeshCache.Matches(before, after));
        }
    }
}
