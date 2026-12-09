// Test hygiene for the process-wide PhysicsRegistry: every collider/rigidbody a test class
// registers stays in the registry until its GameObject is destroyed, and the kinematic backend
// steps and pairs everything in it. A test that forgets to destroy its scene therefore keeps
// adding contacting bodies to later classes' TrackedPairCount (issue #139).
using System;
using System.Collections.Generic;

namespace UnityEngine.Tests
{
    /// <summary>
    /// Destroys the physics objects a test created: everything registered after this instance was
    /// constructed. Install one as a field, call Dispose from the class's IDisposable teardown, and
    /// the class leaves the registry as empty as it found it. Objects that were already live before
    /// the instance (none, when every class cleans up) are left alone.
    /// <para>
    /// Requires serial test execution. The snapshot is process-wide, so under parallel collections
    /// Dispose would destroy another collection's in-flight objects. The assembly is serial via
    /// [assembly: CollectionBehavior(DisableTestParallelization = true)] in PhysicsAudioAnimTests.cs;
    /// keep that attribute if parallelization is ever enabled, or redesign this helper first.
    /// </para>
    /// </summary>
    internal sealed class PhysicsTestCleanup : IDisposable
    {
        private readonly HashSet<Collider> _colliders = new HashSet<Collider>();
        private readonly HashSet<Rigidbody> _rigidbodies = new HashSet<Rigidbody>();

        public PhysicsTestCleanup()
        {
            foreach (Collider c in PhysicsRegistry.Colliders)
            {
                if ((object)c != null && !c.IsDestroyed) _colliders.Add(c);
            }
            foreach (Rigidbody r in PhysicsRegistry.Rigidbodies)
            {
                if ((object)r != null && !r.IsDestroyed) _rigidbodies.Add(r);
            }
        }

        public void Dispose()
        {
            // Destroyed entries are skipped before Contains: UnityEngine.Object.Equals is destroyed-aware
            // (src/UnityEngine/Core/Object.cs:87-94), so a destroyed member could compare equal to a live one.
            foreach (Collider c in PhysicsRegistry.Colliders.ToArray())
            {
                if ((object)c == null || c.IsDestroyed || _colliders.Contains(c)) continue;
                if ((object)c.gameObject != null) Object.DestroyImmediate(c.gameObject);
            }
            foreach (Rigidbody r in PhysicsRegistry.Rigidbodies.ToArray())
            {
                if ((object)r == null || r.IsDestroyed || _rigidbodies.Contains(r)) continue;
                if ((object)r.gameObject != null) Object.DestroyImmediate(r.gameObject);
            }
            PhysicsRuntime.ResetState();
        }
    }
}
