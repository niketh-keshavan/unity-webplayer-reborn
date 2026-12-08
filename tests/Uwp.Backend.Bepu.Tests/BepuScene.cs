// Test scaffolding: each test gets a fresh Bepu backend over cleared shim registries, and the previous backend,
// gravity and layer/collision state are restored on dispose. The shim's physics state is static, so these tests run
// serially (see the assembly-level CollectionBehavior in BepuSceneTests).
using System;
using System.Collections.Generic;
using Uwp.Backend.Bepu;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Uwp.Backend.Bepu.Tests
{
    internal sealed class BepuScene : IDisposable
    {
        private readonly UnityEngine.IPhysicsBackend _previous;
        private readonly UnityEngine.Vector3 _previousGravity;

        public BepuPhysicsBackend Backend { get; }

        public BepuScene(UnityEngine.Vector3? gravity = null)
        {
            _previous = UnityEngine.PhysicsRuntime.Backend;
            _previousGravity = UnityEngine.Physics.gravity;
            UnityEngine.PhysicsRegistry.Colliders.Clear();
            UnityEngine.PhysicsRegistry.Rigidbodies.Clear();
            UnityEngine.Physics.gravity = gravity ?? new UnityEngine.Vector3(0f, -9.81f, 0f);
            Backend = new BepuPhysicsBackend();
            UnityEngine.PhysicsRuntime.Backend = Backend;
        }

        /// <summary>Advances the simulation by seconds at 60 Hz, like PlayerLoop's fixed step.</summary>
        public void Run(float seconds)
        {
            int frames = (int)Math.Round(seconds * 60f);
            for (int i = 0; i < frames; i++)
            {
                UnityEngine.PhysicsRuntime.Tick(1f / 60f);
            }
        }

        public void Dispose()
        {
            UnityEngine.PhysicsRuntime.Backend = _previous;
            Backend.Dispose();
            UnityEngine.Physics.gravity = _previousGravity;
        }
    }

    internal static class SceneBuild
    {
        public static UnityEngine.GameObject StaticBox(string name, UnityEngine.Vector3 center, UnityEngine.Vector3 size, int layer = 0)
        {
            var go = new UnityEngine.GameObject(name);
            go.transform.position = center;
            go.layer = layer;
            go.AddComponent<UnityEngine.BoxCollider>().size = size;
            return go;
        }

        public static UnityEngine.GameObject DynamicBox(string name, UnityEngine.Vector3 center, UnityEngine.Vector3 size, float mass = 1f, int layer = 0)
        {
            var go = new UnityEngine.GameObject(name);
            go.transform.position = center;
            go.layer = layer;
            go.AddComponent<UnityEngine.BoxCollider>().size = size;
            var rb = go.AddComponent<UnityEngine.Rigidbody>();
            rb.mass = mass;
            return go;
        }

        public static UnityEngine.GameObject DynamicSphere(string name, UnityEngine.Vector3 center, float radius, float mass = 1f)
        {
            var go = new UnityEngine.GameObject(name);
            go.transform.position = center;
            go.AddComponent<UnityEngine.SphereCollider>().radius = radius;
            var rb = go.AddComponent<UnityEngine.Rigidbody>();
            rb.mass = mass;
            return go;
        }
    }
}
