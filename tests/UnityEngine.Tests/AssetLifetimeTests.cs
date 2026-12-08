using System.Linq;
using UnityEngine.Internal;
using Xunit;

namespace UnityEngine.Tests
{
    /// <summary>Regression tests for prefab/asset lifetime: Resources-loaded prefabs must behave as assets, not scene objects.</summary>
    public class AssetLifetimeTests
    {
        public class AssetProbe : MonoBehaviour
        {
            public static int Awakes;

            void Awake() { Awakes++; }
        }

        public class DataAssetProbe : ScriptableObject { }

        [Fact]
        public void AssetGameObjectIsNeverActiveInHierarchy()
        {
            var go = new GameObject("prefab");
            go.m_IsAsset = true;

            Assert.False(go.activeInHierarchy);
        }

        [Fact]
        public void FindObjectsOfTypeSkipsAssetPrefabComponents()
        {
            var go = new GameObject("prefab_find");
            go.m_IsAsset = true;
            var probe = go.AddComponent<AssetProbe>();
            probe.m_IsAsset = true;

            Object[] found = Object.FindObjectsOfType(typeof(AssetProbe));

            Assert.DoesNotContain(probe, found);
        }

        [Fact]
        public void AssetComponentsDoNotRunLifecycle()
        {
            int before = AssetProbe.Awakes;
            var go = new GameObject("prefab_awake");
            go.m_IsAsset = true;
            var probe = go.AddComponent<AssetProbe>();
            probe.m_IsAsset = true;

            Lifecycle.Wake(probe);

            Assert.Equal(before, AssetProbe.Awakes);
        }

        [Fact]
        public void InstantiatedCopyOfAssetIsASceneObject()
        {
            var prefab = new GameObject("prefab_clone");
            prefab.m_IsAsset = true;
            prefab.AddComponent<AssetProbe>().m_IsAsset = true;

            var copy = (GameObject)Object.Instantiate(prefab);

            Assert.False(copy.m_IsAsset);
            Assert.True(copy.activeInHierarchy);
            Assert.False(copy.GetComponent<AssetProbe>().m_IsAsset);
            Assert.Contains(copy.GetComponent<AssetProbe>(), Object.FindObjectsOfType(typeof(AssetProbe)).Cast<Component>());
        }

        [Fact]
        public void ComponentWithoutOwnNameReportsGameObjectName()
        {
            var go = new GameObject("maquiFont");
            var probe = go.AddComponent<AssetProbe>();

            Assert.Equal("maquiFont", probe.name);

            probe.name = "explicit";
            Assert.Equal("explicit", probe.name);
        }

        [Fact]
        public void ChildParentedUnderAssetIsInactiveAndSkippedByFind()
        {
            int before = AssetProbe.Awakes;
            var assetParent = new GameObject("asset_parent");
            assetParent.m_IsAsset = true;

            var child = new GameObject("scene_child");
            child.transform.parent = assetParent.transform;
            var probe = child.AddComponent<AssetProbe>();

            Assert.False(child.activeInHierarchy);
            Assert.DoesNotContain(probe, Object.FindObjectsOfType(typeof(AssetProbe)));
            Assert.Equal(before, AssetProbe.Awakes);
        }

        [Fact]
        public void InstantiatedDataAssetPreservesAssetStatus()
        {
            var scriptable = ScriptableObject.CreateInstance<DataAssetProbe>();
            var scriptableClone = (DataAssetProbe)Object.Instantiate(scriptable);

            Assert.True(scriptableClone.m_IsAsset);
            Assert.DoesNotContain(scriptableClone, Object.FindSceneObjectsOfType(typeof(DataAssetProbe)));
            Assert.Contains(scriptableClone, Object.FindObjectsOfType(typeof(DataAssetProbe)));

            var meshAsset = new Mesh();
            meshAsset.m_IsAsset = true;
            var meshClone = (Mesh)Object.Instantiate(meshAsset);

            Assert.True(meshClone.m_IsAsset);
            Assert.DoesNotContain(meshClone, Object.FindSceneObjectsOfType(typeof(Mesh)));
            Assert.Contains(meshClone, Object.FindObjectsOfType(typeof(Mesh)));
        }

        // A MeshFilter holds one mesh reference: assigning through `mesh` replaces it, so `sharedMesh`
        // reads the assigned mesh back. Lego's GUI code relies on this (`mesh = new Mesh()` then
        // `sharedMesh.RecalculateBounds()`); with a null read-back that call aborted every GUI screen
        // (issue #30).
        [Fact]
        public void MeshFilterMeshAssignmentReplacesTheFilterMesh_SoSharedMeshReadsItBack()
        {
            var go = new GameObject("meshed");
            var filter = go.AddComponent<MeshFilter>();
            var renderer = go.AddComponent<MeshRenderer>();
            var shared = new Mesh();
            var instance = new Mesh();

            filter.sharedMesh = shared;
            Assert.Same(shared, renderer.BoundsMesh());

            filter.mesh = instance;
            Assert.Same(instance, filter.mesh);
            Assert.Same(instance, filter.sharedMesh);
            Assert.Same(instance, renderer.BoundsMesh());
        }
    }
}
