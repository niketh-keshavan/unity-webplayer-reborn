// Regression (#30): assigning MeshFilter.mesh must make it readable as sharedMesh (Unity keeps one
// mesh reference per filter). Lego's GUIObjectImageData assigns `mesh = new Mesh()` and then calls
// `sharedMesh.RecalculateBounds()`; a null there aborted every GUI screen's Update.
using Xunit;

namespace UnityEngine.Tests
{
    public class MeshFilterTests
    {
        [Fact]
        public void AssignedInstanceMesh_IsReadBackAsSharedMesh()
        {
            var go = new GameObject("meshfilter-mesh");
            MeshFilter filter = go.AddComponent<MeshFilter>();
            var mesh = new Mesh();

            filter.mesh = mesh;

            Assert.Same(mesh, filter.mesh);
            Assert.Same(mesh, filter.sharedMesh);
            filter.sharedMesh.RecalculateBounds(); // the exact call that threw before
        }

        [Fact]
        public void SharedMeshAssignment_InstanceGetterClonesWithoutReplacingTheSharedMesh()
        {
            var go = new GameObject("meshfilter-shared");
            MeshFilter filter = go.AddComponent<MeshFilter>();
            var shared = new Mesh();

            filter.sharedMesh = shared;
            Mesh instance = filter.mesh;

            Assert.NotSame(shared, instance);
            Assert.Same(shared, filter.sharedMesh);
        }

        [Fact]
        public void InstanceGetter_OnEmptyFilter_ReturnsAMeshAndLeavesSharedNull()
        {
            var go = new GameObject("meshfilter-empty");
            MeshFilter filter = go.AddComponent<MeshFilter>();

            Assert.NotNull(filter.mesh);
            Assert.Null(filter.sharedMesh);
        }

        [Fact]
        public void SharedMeshReassignment_ClearsPriorInstanceMesh()
        {
            var go = new GameObject("meshfilter-reassign-shared");
            MeshFilter filter = go.AddComponent<MeshFilter>();
            var m1 = new Mesh { vertices = new[] { new Vector3(1f, 0f, 0f) } };
            var m2 = new Mesh { vertices = new[] { new Vector3(2f, 0f, 0f), new Vector3(3f, 0f, 0f) } };

            filter.mesh = m1;
            filter.sharedMesh = m2;

            Assert.Same(m2, filter.sharedMesh);
            Assert.Same(m2, filter.EffectiveMesh);

            Mesh cloned = filter.mesh;
            Assert.NotSame(m1, cloned);
            Assert.NotSame(m2, cloned);
            Assert.Equal(2, cloned.vertexCount);
        }

        [Fact]
        public void SharedMeshSetNull_ClearsPriorInstanceMesh()
        {
            var go = new GameObject("meshfilter-clear-shared");
            MeshFilter filter = go.AddComponent<MeshFilter>();
            var m1 = new Mesh { vertices = new[] { new Vector3(1f, 0f, 0f) } };

            filter.mesh = m1;
            filter.sharedMesh = null;

            Assert.Null(filter.sharedMesh);
            Assert.Null(filter.EffectiveMesh);

            Mesh fresh = filter.mesh;
            Assert.NotNull(fresh);
            Assert.NotSame(m1, fresh);
            Assert.Equal(0, fresh.vertexCount);
        }

        [Fact]
        public void MeshSetNull_ClearsSharedAndEffectiveMesh()
        {
            var go = new GameObject("meshfilter-clear-mesh");
            MeshFilter filter = go.AddComponent<MeshFilter>();
            var m1 = new Mesh { vertices = new[] { new Vector3(1f, 0f, 0f) } };

            filter.mesh = m1;
            filter.mesh = null;

            Assert.Null(filter.sharedMesh);
            Assert.Null(filter.EffectiveMesh);

            Mesh fresh = filter.mesh;
            Assert.NotNull(fresh);
            Assert.NotSame(m1, fresh);
            Assert.Equal(0, fresh.vertexCount);
        }
    }
}
