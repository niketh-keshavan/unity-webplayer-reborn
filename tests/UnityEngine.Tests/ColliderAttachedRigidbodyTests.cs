// Collider.attachedRigidbody: Unity resolves the owning Rigidbody on the collider's GameObject or,
// failing that, on the closest ancestor (characters, vehicles and ragdolls in 2010 era content put
// colliders on children of a Rigidbody).
using System;
using Xunit;

namespace UnityEngine.Tests
{
    public class ColliderAttachedRigidbodyTests : IDisposable
    {
        private readonly PhysicsTestCleanup _cleanup = new PhysicsTestCleanup();

        public void Dispose() => _cleanup.Dispose();

        [Fact]
        public void ColliderOnRigidbodyGameObject_AttachesToIt()
        {
            GameObject go = new GameObject("rb-owner");
            go.transform.position = new Vector3(50000f, 100f, 0f);
            Rigidbody rb = go.AddComponent<Rigidbody>();
            BoxCollider box = go.AddComponent<BoxCollider>();
            Assert.Same(rb, box.attachedRigidbody);
        }

        [Fact]
        public void ChildCollider_AttachesToParentRigidbody()
        {
            GameObject parent = new GameObject("rb-parent");
            parent.transform.position = new Vector3(50010f, 100f, 0f);
            Rigidbody rb = parent.AddComponent<Rigidbody>();
            GameObject child = new GameObject("collider-child");
            child.transform.SetParent(parent.transform);
            BoxCollider box = child.AddComponent<BoxCollider>();
            Assert.Same(rb, box.attachedRigidbody);
        }

        [Fact]
        public void GrandchildCollider_AttachesToAncestorRigidbody()
        {
            GameObject parent = new GameObject("rb-grandparent");
            parent.transform.position = new Vector3(50020f, 100f, 0f);
            Rigidbody rb = parent.AddComponent<Rigidbody>();
            GameObject mid = new GameObject("mid");
            mid.transform.SetParent(parent.transform);
            GameObject leaf = new GameObject("leaf");
            leaf.transform.SetParent(mid.transform);
            BoxCollider box = leaf.AddComponent<BoxCollider>();
            Assert.Same(rb, box.attachedRigidbody);
        }

        [Fact]
        public void ColliderWithoutRigidbodyAncestor_AttachesToNull()
        {
            GameObject go = new GameObject("no-rb");
            go.transform.position = new Vector3(50030f, 100f, 0f);
            BoxCollider box = go.AddComponent<BoxCollider>();
            Assert.Null(box.attachedRigidbody);
        }

        [Fact]
        public void NearestRigidbodyWins_OverAncestorRigidbody()
        {
            GameObject outer = new GameObject("rb-outer");
            outer.transform.position = new Vector3(50040f, 100f, 0f);
            outer.AddComponent<Rigidbody>();
            GameObject inner = new GameObject("rb-inner");
            inner.transform.SetParent(outer.transform);
            Rigidbody innerRb = inner.AddComponent<Rigidbody>();
            BoxCollider box = inner.AddComponent<BoxCollider>();
            Assert.Same(innerRb, box.attachedRigidbody);
        }
    }
}
