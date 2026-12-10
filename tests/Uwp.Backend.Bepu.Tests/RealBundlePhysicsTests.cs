// Real-bundle smoke tests for the Bepu backend. Each runs the same path as `uwp run-headless` (in-process) and checks
// that the Bepu backend is the installed one, that it mirrored scene objects, and that no exception was raised from
// the physics phase. Skipped when testdata/ is absent.
using System;
using System.IO;
using System.Text.Json;
using Uwp.Cli;
using UnityEngine;
using Xunit;

namespace Uwp.Backend.Bepu.Tests
{
    public class RealBundlePhysicsTests
    {
        // angry-bots.unity3d: 4 assemblies, Rigidbody + SphereCollider + MeshCollider usage (from `uwp api-audit`).
        private const string RigidbodyBundle = "angry-bots.unity3d";

        [SkippableFact]
        public void RealBundle_WithRigidbodies_RunsOnBepu_WithoutPhysicsExceptions()
        {
            string path = BundleFixtures.Require(RigidbodyBundle);
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            IPhysicsBackend previous = PhysicsRuntime.Backend;

            try
            {
                int rc = RunHeadlessCommand.Run(new[] { "run-headless", path, "--frames", "120", "--json" }, stdout, stderr);

                Assert.Equal(0, rc);
                var backend = Assert.IsType<BepuPhysicsBackend>(PhysicsRuntime.Backend);
                Assert.True(backend.MirroredObjectCount > 0, "the scene's colliders and rigidbodies were not mirrored");
                // The simulation must actually have stepped and moved bodies, not just mirrored them.
                Assert.True(backend.StepCount > 0, "the Bepu simulation never stepped");
                Assert.True(backend.MovedBodyCount > 0, "no mirrored body ever moved");
                AssertNoPhysicsExceptions(stdout.ToString());
            }
            finally
            {
                // RunHeadless leaves the backend it installed in place; restore so no mirror leaks past this test.
                (PhysicsRuntime.Backend as IDisposable)?.Dispose();
                PhysicsRuntime.Backend = previous;
            }
        }

        [SkippableFact]
        public void RealBundle_KinematicOptOut_KeepsTheShimBackend()
        {
            string path = BundleFixtures.Require(RigidbodyBundle);
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            // A fresh process starts on the shim backend; the CLI only installs Bepu for "--physics bepu".
            // Reset here because an earlier test in this process may have installed it.
            PhysicsRuntime.Backend = new KinematicPhysicsBackend();

            int rc = RunHeadlessCommand.Run(new[] { "run-headless", path, "--frames", "30", "--json", "--physics", "kinematic" }, stdout, stderr);

            Assert.Equal(0, rc);
            Assert.IsNotType<BepuPhysicsBackend>(PhysicsRuntime.Backend);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            Assert.Equal(JsonValueKind.Object, doc.RootElement.GetProperty("stubHits").ValueKind);
        }

        private static void AssertNoPhysicsExceptions(string json)
        {
            // Fails on exceptions raised by the physics engine itself (no game frame on the stack). Game scripts
            // throwing inside their own OnCollision*/OnTrigger* handlers also report origin "Physics" since
            // messages are dispatched in the physics step; those are game-side and do not fail this test.
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement report = doc.RootElement.GetProperty("Report");
            foreach (JsonElement ex in report.GetProperty("Exceptions").EnumerateArray())
            {
                string origin = ex.GetProperty("Origin").GetString() ?? string.Empty;
                string gameFrame = ex.TryGetProperty("GameFrame", out JsonElement gf) ? gf.GetString() ?? string.Empty : string.Empty;
                bool engineSide = gameFrame.Length == 0 || gameFrame.StartsWith("(engine)", StringComparison.Ordinal);
                Assert.False(origin == "Physics" && engineSide,
                    $"physics engine exception: {ex.GetProperty("ExceptionType").GetString()}: {ex.GetProperty("Message").GetString()} at {gameFrame}");
            }
        }
    }

    internal static class BundleFixtures
    {
        public static string Require(string name)
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "testdata", name);
                if (File.Exists(candidate)) return candidate;
            }
            throw new Xunit.SkipException($"Missing real bundle: testdata/{name}");
        }
    }
}
