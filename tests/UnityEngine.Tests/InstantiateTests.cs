using System;
using System.Collections.Generic;
using UnityEngine.Internal;
using Xunit;

namespace UnityEngine.Tests
{
    [Serializable]
    public class InstNested
    {
        public int[] Weights = { 1, 2 };
        public string Label = "n";
    }

    public class InstHolder : MonoBehaviour
    {
        public GameObject Internal;   // points inside the hierarchy being cloned
        public GameObject External;   // points outside it
        public Transform InternalTransform;
        public int[] Values = { 1, 2, 3 };
        public List<int> Items = new List<int> { 4, 5 };
        public InstNested Nested = new InstNested();
        [SerializeField] private InstNested secret = new InstNested();
        [NonSerialized] public int Transient = 7;
        public int Plain = 3;

        public InstNested Secret => secret;
        [NonSerialized] public int Constructed = 42; // not serialized: the clone gets the constructor's value
    }

    public class InstLog : MonoBehaviour
    {
        public static readonly List<string> Events = new List<string>();
        public string Tag;

        void Awake() { Events.Add("Awake:" + Tag); }
        void OnEnable() { Events.Add("OnEnable:" + Tag); }
        void Start() { Events.Add("Start:" + Tag); }
    }

    public class InstAsset : ScriptableObject
    {
        public int Value = 5;
    }

    public class InstanceTests
    {
        public InstanceTests()
        {
            Scheduler.Reset();
            InstLog.Events.Clear();
        }

        private static GameObject BuildHierarchy(out GameObject child, out GameObject outside)
        {
            outside = new GameObject("Outside");
            var root = new GameObject("Root");
            root.transform.localPosition = new Vector3(1f, 2f, 3f);
            root.layer = 4;
            root.tag = "Enemy";
            child = new GameObject("Child");
            child.transform.SetParent(root.transform);
            child.transform.localPosition = new Vector3(0f, 1f, 0f);
            child.SetActive(false);
            var holder = root.AddComponent<InstHolder>();
            holder.Internal = child;
            holder.External = outside;
            holder.InternalTransform = child.transform;
            return root;
        }

        [Fact]
        public void HierarchyCloneCopiesStructureAndState()
        {
            GameObject child, outside;
            GameObject root = BuildHierarchy(out child, out outside);

            var clone = (GameObject)Object.Instantiate(root);

            Assert.NotSame(root, clone);
            Assert.Equal("Root (Clone)", clone.name);
            Assert.Equal("Root", root.name);
            Assert.Equal(4, clone.layer);
            Assert.Equal("Enemy", clone.tag);
            Assert.Equal(new Vector3(1f, 2f, 3f), clone.transform.localPosition);
            Assert.Equal(1, clone.transform.childCount);

            Transform cloneChild = clone.transform.GetChild(0);
            Assert.Equal("Child", cloneChild.name); // suffix on the root only
            Assert.NotSame(child.transform, cloneChild);
            Assert.Equal(new Vector3(0f, 1f, 0f), cloneChild.localPosition);
            Assert.False(cloneChild.gameObject.activeSelf);
            Assert.NotNull(clone.GetComponent<InstHolder>());
            Assert.NotSame(root.GetComponent<InstHolder>(), clone.GetComponent<InstHolder>());
        }

        [Fact]
        public void InternalReferencesRemapToCloneAndExternalKept()
        {
            GameObject child, outside;
            GameObject root = BuildHierarchy(out child, out outside);
            GameObject clone = (GameObject)Object.Instantiate(root);

            var holder = clone.GetComponent<InstHolder>();
            Transform cloneChild = clone.transform.GetChild(0);

            Assert.Same(cloneChild.gameObject, holder.Internal);
            Assert.Same(cloneChild, holder.InternalTransform);
            Assert.Same(outside, holder.External);
            Assert.NotSame(child, holder.Internal);
        }

        [Fact]
        public void SerializedFieldsDeepCopiedAndNonSerializedNotCopied()
        {
            var root = new GameObject("Data");
            var holder = root.AddComponent<InstHolder>();
            holder.Plain = 9;
            holder.Transient = 99;
            holder.Constructed = 11;
            holder.Items.Add(6);
            holder.Nested.Weights[0] = 50;

            GameObject clone = (GameObject)Object.Instantiate(root);
            var copy = clone.GetComponent<InstHolder>();

            Assert.Equal(9, copy.Plain);
            Assert.Equal(7, copy.Transient);       // [NonSerialized]: constructor default, not the original's 99
            Assert.Equal(42, copy.Constructed);    // non-serialized field keeps its initializer
            Assert.Equal(new[] { 1, 2, 3 }, copy.Values);
            Assert.NotSame(holder.Values, copy.Values);
            Assert.Equal(new List<int> { 4, 5, 6 }, copy.Items);
            Assert.NotSame(holder.Items, copy.Items);
            Assert.NotSame(holder.Nested, copy.Nested);
            Assert.NotSame(holder.Nested.Weights, copy.Nested.Weights);
            Assert.Equal(50, copy.Nested.Weights[0]);
            Assert.NotSame(holder.Secret, copy.Secret); // [SerializeField] private class is deep-copied too

            // Mutating the clone must not leak into the original.
            copy.Values[0] = 100;
            copy.Items.Add(77);
            copy.Nested.Weights[1] = 200;
            Assert.Equal(1, holder.Values[0]);
            Assert.DoesNotContain(77, holder.Items);
            Assert.Equal(2, holder.Nested.Weights[1]);
        }

        [Fact]
        public void ComponentOverloadReturnsClonesMatchingComponent()
        {
            GameObject child, outside;
            GameObject root = BuildHierarchy(out child, out outside);
            var holder = root.GetComponent<InstHolder>();

            var clonedHolder = (InstHolder)Object.Instantiate(holder);

            Assert.NotSame(holder, clonedHolder);
            Assert.NotNull(clonedHolder.gameObject);
            Assert.NotSame(root, clonedHolder.gameObject);
            Assert.Equal("Root (Clone)", clonedHolder.gameObject.name);
            Assert.Same(clonedHolder.gameObject.transform.GetChild(0).gameObject, clonedHolder.Internal);
        }

        [Fact]
        public void PoseOverloadSetsRootWorldPose()
        {
            var root = new GameObject("Posed");
            root.transform.position = new Vector3(5f, 0f, 0f);

            var clone = (GameObject)Object.Instantiate(root, new Vector3(10f, 20f, 30f), Quaternion.identity);

            Assert.Equal(new Vector3(10f, 20f, 30f), clone.transform.position);
            Assert.Equal(new Vector3(5f, 0f, 0f), root.transform.position);
        }

        [Fact]
        public void AwakeAndOnEnableRunAfterWholeHierarchyStartNextTick()
        {
            var root = new GameObject("Root");
            var rootLog = root.AddComponent<InstLog>();
            rootLog.Tag = "root";
            var child = new GameObject("Child");
            child.transform.SetParent(root.transform);
            child.AddComponent<InstLog>().Tag = "child";

            // The original was never woken into the scene by the instantiate: count only the clone's events.
            InstLog.Events.Clear();
            var clone = (GameObject)Object.Instantiate(root);

            Assert.Equal(new[] { "Awake:root", "OnEnable:root", "Awake:child", "OnEnable:child" }, InstLog.Events.ToArray());

            InstLog.Events.Clear();
            Scheduler.Tick(0f);
            Assert.Contains("Start:root", InstLog.Events);
            Assert.Contains("Start:child", InstLog.Events);
            Assert.NotNull(clone);
        }

        [Fact]
        public void InactiveCloneDoesNotWake()
        {
            var root = new GameObject("Sleepy");
            root.AddComponent<InstLog>().Tag = "sleepy";
            root.SetActive(false);

            InstLog.Events.Clear();
            var clone = (GameObject)Object.Instantiate(root);
            Scheduler.Tick(0f);

            Assert.False(clone.activeSelf);
            Assert.Empty(InstLog.Events);
        }

        [Fact]
        public void AssetInstantiateIsShallowCopyNamedClone()
        {
            var asset = ScriptableObject.CreateInstance<InstAsset>();
            asset.name = "Config";
            asset.Value = 8;

            var copy = (InstAsset)Object.Instantiate(asset);

            Assert.NotSame(asset, copy);
            Assert.Equal("Config (Clone)", copy.name);
            Assert.Equal(8, copy.Value);
            Assert.True(copy.m_IsAsset);
        }

        [Fact]
        public void PrefabAssetInstantiatesAsSceneObjects()
        {
            var prefab = new GameObject("Prefab");
            prefab.AddComponent<InstLog>().Tag = "prefab";
            prefab.m_IsAsset = true;
            prefab.transform.m_IsAsset = true;

            InstLog.Events.Clear();
            var clone = (GameObject)Object.Instantiate(prefab);

            Assert.False(clone.m_IsAsset);
            Assert.False(clone.transform.m_IsAsset);
            Assert.True(clone.activeInHierarchy);
            Assert.Equal(new[] { "Awake:prefab", "OnEnable:prefab" }, InstLog.Events.ToArray());

            Scheduler.Tick(0f);
            Assert.Contains("Start:prefab", InstLog.Events);
        }

        [Fact]
        public void BuiltInRendererAndRigidbodyStateCopied()
        {
            var root = new GameObject("Physics");
            var rb = root.AddComponent<Rigidbody>();
            rb.mass = 3.5f;
            var mr = root.AddComponent<MeshRenderer>();
            var mat = new Material(new Shader());
            mr.sharedMaterials = new[] { mat };

            var clone = (GameObject)Object.Instantiate(root);
            var cloneRb = clone.GetComponent<Rigidbody>();
            var cloneMr = clone.GetComponent<MeshRenderer>();

            Assert.NotSame(rb, cloneRb);
            Assert.Equal(3.5f, cloneRb.mass);
            Assert.Same(mat, cloneMr.sharedMaterials[0]); // shared materials are referenced, not cloned
            Assert.NotSame(mr.sharedMaterials, cloneMr.sharedMaterials);
        }
    }
}
