using System;
using System.Linq;
using UnityEngine;
using UnityEngine.Internal;
using Uwp.Runtime.Player;

namespace Uwp.Formats.Tests
{
    /// <summary>
    /// Camera's static registry (#108): a destroyed camera must leave it, so the registry stops growing and
    /// Camera.main / Camera.allCameras cannot see a destroyed camera. Counts are taken relative to a baseline
    /// because the shim statics are process-wide; the assembly already runs tests one at a time.
    /// </summary>
    [Collection("PlayerLoop")]
    public class CameraRegistryTests
    {
        private sealed class CameraLevelLoader : ISceneLoader
        {
            private readonly Func<int, LoadedScene> _load;

            public CameraLevelLoader(Func<int, LoadedScene> load)
            {
                _load = load;
            }

            public int LevelCount => 1;

            public LoadedScene LoadLevel(int index) => _load(index);
        }

        /// <summary>Destroys every shim object left alive by earlier tests so baselines start clean.</summary>
        private static void Isolate()
        {
            foreach (UnityEngine.Object o in ObjectRegistry.Snapshot())
            {
                if (!o.m_IsDestroyed) ObjectLifetime.DestroyNow(o);
            }

            Scheduler.Reset();
        }

        private static Camera AddCamera(string name)
        {
            var go = new GameObject(name);
            return go.AddComponent<Camera>();
        }

        [Fact]
        public void DestroyedCamera_LeavesRegistry_AndIsNotMainOrInAllCameras()
        {
            Isolate();
            int before = Camera.RegistryCount;

            Camera cam = AddCamera("Cam");
            Assert.Equal(before + 1, Camera.RegistryCount);
            Assert.Equal(new[] { cam }, Camera.allCameras);

            UnityEngine.Object.DestroyImmediate(cam);

            Assert.True(cam.m_IsDestroyed);
            Assert.Equal(before, Camera.RegistryCount);
            Assert.Empty(Camera.allCameras);
            Assert.Null(Camera.main);
        }

        [Fact]
        public void DestroyingCameraGameObject_RemovesItsCameraFromRegistry()
        {
            Isolate();
            int before = Camera.RegistryCount;

            var host = new GameObject("CamHost");
            Camera cam = host.AddComponent<Camera>();
            Assert.Equal(before + 1, Camera.RegistryCount);

            UnityEngine.Object.DestroyImmediate(host);

            Assert.True(cam.m_IsDestroyed);
            Assert.Equal(before, Camera.RegistryCount);
        }

        [Fact]
        public void DoubleDestroy_IsHarmless_AndCountStaysAtPriorValue()
        {
            Isolate();
            int before = Camera.RegistryCount;

            Camera cam = AddCamera("Twice");
            UnityEngine.Object.DestroyImmediate(cam);
            UnityEngine.Object.DestroyImmediate(cam);

            Assert.Equal(before, Camera.RegistryCount);
            Assert.Empty(Camera.allCameras);
        }

        [Fact]
        public void DestroyingOneCamera_KeepsLiveSiblingRegistered()
        {
            Isolate();
            int before = Camera.RegistryCount;

            Camera doomed = AddCamera("Doomed");
            Camera live = AddCamera("Live");
            UnityEngine.Object.DestroyImmediate(doomed);

            Assert.Equal(before + 1, Camera.RegistryCount);
            Assert.Equal(new[] { live }, Camera.allCameras);
            Assert.Same(live, Camera.main);
        }

        [Fact]
        public void Repro_DestroyedUntaggedCamera_IsNotReturnedByMain_WhenAnotherCameraExists()
        {
            Isolate();

            Camera first = AddCamera("First");
            UnityEngine.Object.DestroyImmediate(first);
            Camera second = AddCamera("Second");

            Assert.Same(second, Camera.main);
            Assert.Equal(new[] { second }, Camera.allCameras);
        }

        [Fact]
        public void InstantiatedCamera_JoinsRegistry_AndLeavesOnDestroy()
        {
            Isolate();
            int before = Camera.RegistryCount;

            var host = new GameObject("CamHost");
            Camera original = host.AddComponent<Camera>();

            // Clones skip the Camera constructor; they must still register, or Camera.main misses them.
            var clone = (GameObject)UnityEngine.Object.Instantiate(host);
            Camera copy = clone.GetComponent<Camera>();
            Assert.NotNull(copy);
            Assert.Equal(before + 2, Camera.RegistryCount);
            Assert.Equal(2, Camera.allCameras.Length);

            UnityEngine.Object.DestroyImmediate(clone);

            Assert.True(copy.m_IsDestroyed);
            Assert.Equal(before + 1, Camera.RegistryCount);
            Assert.Equal(new[] { original }, Camera.allCameras);
        }

        [Fact]
        public void LoadingSameLevelRepeatedly_DoesNotGrowCameraRegistry()
        {
            Isolate();
            int before = Camera.RegistryCount;

            Camera? loaded = null;
            var loader = new CameraLevelLoader(_ =>
            {
                var go = new GameObject("MainCamera") { tag = "MainCamera" };
                loaded = go.AddComponent<Camera>();
                return new LoadedScene("mainData", new[] { go }, Array.Empty<MonoBehaviour>(), Array.Empty<string>());
            });

            var loop = new PlayerLoop();
            loop.Boot(loader, 0);
            Assert.Equal(before + 1, Camera.RegistryCount);

            for (int i = 0; i < 3; i++)
            {
                // Non-additive load: the previous level's root objects, camera included, are destroyed first.
                Application.LoadLevel("mainData");
                loop.Step();

                Assert.Equal(before + 1, Camera.RegistryCount);
                Assert.Single(Camera.allCameras);
                Assert.Same(loaded, Camera.main);
            }

            Assert.Equal(0, loop.Report().ExceptionTotal);
        }
    }
}
