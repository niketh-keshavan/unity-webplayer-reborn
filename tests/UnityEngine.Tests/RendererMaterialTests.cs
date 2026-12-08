// Regression (#29): assigning Renderer.material must make it the sharedMaterial too (Unity semantics).
// ShaderDatabase sets renderer.material and then reads renderer.sharedMaterial; a null there threw an NRE.
using Xunit;

namespace UnityEngine.Tests
{
    public class RendererMaterialTests
    {
        [Fact]
        public void AssignedMaterial_IsReadBackAsSharedMaterial()
        {
            var go = new GameObject("renderer-material");
            MeshRenderer renderer = go.AddComponent<MeshRenderer>();
            var mat = new Material(new Shader());

            renderer.material = mat;

            Assert.Same(mat, renderer.sharedMaterial);
            Assert.Same(mat, renderer.material);
            Assert.Same(mat, renderer.sharedMaterials[0]);
        }

        [Fact]
        public void GameObjectRenderer_ReportsSharedMaterialAfterMaterialAssignment()
        {
            var go = new GameObject("cover");
            go.AddComponent<MeshRenderer>();
            var mat = new Material(new Shader());

            go.renderer.material = mat;

            Assert.NotNull(go.renderer.sharedMaterial);
            Assert.Same(mat, go.renderer.sharedMaterial);
        }
    }
}
