// Tests for the legacy particle simulation (issue #112 PR 1): emitter shim surface, emission, lifetime, ParticleAnimator
// forces, colour animation, oneShot, autodestruct, prefab/disabled gating and clone state.
//
// Ranges are fixed (min == max) wherever a count or value is asserted, so the results do not depend on the shared
// seeded Random stream, which other test classes reseed.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine.Internal;
using Xunit;

namespace UnityEngine.Tests
{
    public class ParticleSimulationTests : IDisposable
    {
        private const float Tolerance = 1e-4f;

        // Every GameObject this instance created. xunit makes a new instance per test, so Dispose runs after each
        // test and leaves ParticleRuntime with no emitters from this test. The assembly is serial (see
        // PhysicsAudioAnimTests), so the process-wide runtime is never shared with a concurrent test.
        private readonly List<GameObject> _created = new List<GameObject>();

        public void Dispose()
        {
            foreach (GameObject go in _created)
            {
                if (!go.m_IsDestroyed)
                {
                    Object.DestroyImmediate(go);
                }
            }

            _created.Clear();
            ParticleRuntime.Reset();
        }

        /// <summary>Emitter at the origin that spawns every particle at its own position (ellipsoid collapsed to zero).</summary>
        private EllipsoidParticleEmitter PointEmitter(out ParticleAnimator animator, bool withAnimator = false)
        {
            var go = new GameObject("particle-test");
            _created.Add(go);
            var emitter = go.AddComponent<EllipsoidParticleEmitter>();
            emitter.ellipsoid = Vector3.zero;
            animator = withAnimator ? go.AddComponent<ParticleAnimator>() : null;
            return emitter;
        }

        private static void AssertNear(Vector3 expected, Vector3 actual)
        {
            Assert.True(
                Math.Abs(expected.x - actual.x) < Tolerance &&
                Math.Abs(expected.y - actual.y) < Tolerance &&
                Math.Abs(expected.z - actual.z) < Tolerance,
                $"expected {expected} but was {actual}");
        }

        private static void AssertNear(Color expected, Color actual)
        {
            Assert.True(
                Math.Abs(expected.r - actual.r) < Tolerance &&
                Math.Abs(expected.g - actual.g) < Tolerance &&
                Math.Abs(expected.b - actual.b) < Tolerance &&
                Math.Abs(expected.a - actual.a) < Tolerance,
                $"expected {expected} but was {actual}");
        }

        // ---- shim surface ----------------------------------------------------------------------------------

        [Fact]
        public void EllipsoidParticleEmitter_IsALegacyParticleEmitterComponent()
        {
            Assert.Equal(typeof(ParticleEmitter), typeof(EllipsoidParticleEmitter).BaseType);
            Assert.Equal(typeof(Component), typeof(ParticleEmitter).BaseType);
        }

        [Fact]
        public void ParticleRenderer_IsARenderer()
        {
            Assert.Equal(typeof(Renderer), typeof(ParticleRenderer).BaseType);
        }

        [Fact]
        public void EmitterSurface_MatchesTheDocumentedLegacyMembers()
        {
            (string Name, Type Type)[] expected =
            {
                ("emit", typeof(bool)), ("minSize", typeof(float)), ("maxSize", typeof(float)),
                ("minEnergy", typeof(float)), ("maxEnergy", typeof(float)),
                ("minEmission", typeof(float)), ("maxEmission", typeof(float)),
                ("worldVelocity", typeof(Vector3)), ("localVelocity", typeof(Vector3)), ("rndVelocity", typeof(Vector3)),
                ("emitterVelocityScale", typeof(float)), ("tangentVelocity", typeof(Vector3)),
                ("angularVelocity", typeof(float)), ("rndAngularVelocity", typeof(float)), ("rndRotation", typeof(bool)),
                ("useWorldSpace", typeof(bool)), ("oneShot", typeof(bool)),
                ("particleCount", typeof(int)), ("particles", typeof(Particle[])), ("enabled", typeof(bool)),
            };
            foreach ((string name, Type type) in expected)
            {
                PropertyInfo p = typeof(ParticleEmitter).GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                Assert.NotNull(p);
                Assert.Equal(type, p!.PropertyType);
            }

            PropertyInfo ellipsoid = typeof(EllipsoidParticleEmitter).GetProperty("ellipsoid")!;
            Assert.Equal(typeof(Vector3), ellipsoid.PropertyType);
            Assert.Equal(typeof(float), typeof(EllipsoidParticleEmitter).GetProperty("minEmitterRange")!.PropertyType);

            Assert.NotNull(typeof(ParticleEmitter).GetMethod("Emit", Type.EmptyTypes));
            Assert.NotNull(typeof(ParticleEmitter).GetMethod("Emit", new[] { typeof(Vector3), typeof(Vector3), typeof(float), typeof(float), typeof(Color) }));
            Assert.NotNull(typeof(ParticleEmitter).GetMethod("Simulate", new[] { typeof(float) }));
            Assert.NotNull(typeof(ParticleEmitter).GetMethod("ClearParticles", Type.EmptyTypes));
        }

        [Fact]
        public void ParticleRendererSurface_MatchesTheDocumentedLegacyMembers()
        {
            Assert.Equal(typeof(ParticleRenderMode), typeof(ParticleRenderer).GetProperty("particleRenderMode")!.PropertyType);
            Assert.Equal(typeof(float), typeof(ParticleRenderer).GetProperty("cameraVelocityScale")!.PropertyType);
            Assert.Equal(typeof(float), typeof(ParticleRenderer).GetProperty("lengthScale")!.PropertyType);
            Assert.Equal(typeof(float), typeof(ParticleRenderer).GetProperty("velocityScale")!.PropertyType);
            Assert.Equal(typeof(float), typeof(ParticleRenderer).GetProperty("maxParticleSize")!.PropertyType);
            Assert.Equal(typeof(int), typeof(ParticleRenderer).GetProperty("uvAnimationXTile")!.PropertyType);
            Assert.Equal(typeof(int), typeof(ParticleRenderer).GetProperty("uvAnimationYTile")!.PropertyType);
            Assert.Equal(typeof(float), typeof(ParticleRenderer).GetProperty("uvAnimationCycles")!.PropertyType);
            Assert.NotNull(typeof(ParticleRenderer).GetProperty("materials"));
        }

        [Fact]
        public void ParticleRenderer_DefaultsAndRoundTrip()
        {
            var r = new ParticleRenderer();
            Assert.Equal(ParticleRenderMode.Billboard, r.particleRenderMode);
            Assert.Equal(1, r.uvAnimationXTile);
            Assert.Equal(1, r.uvAnimationYTile);

            r.particleRenderMode = ParticleRenderMode.Stretch;
            r.lengthScale = 3f;
            r.maxParticleSize = 0.5f;
            r.uvAnimationXTile = 4;
            r.uvAnimationCycles = 2.5f;
            Assert.Equal(ParticleRenderMode.Stretch, r.particleRenderMode);
            Assert.Equal(3f, r.lengthScale);
            Assert.Equal(0.5f, r.maxParticleSize);
            Assert.Equal(4, r.uvAnimationXTile);
            Assert.Equal(2.5f, r.uvAnimationCycles);
        }

        [Fact]
        public void ParticleStruct_HasTheLegacyFields()
        {
            foreach (string name in new[] { "position", "velocity", "energy", "startEnergy", "size", "rotation", "angularVelocity", "color" })
            {
                Assert.NotNull(typeof(Particle).GetField(name, BindingFlags.Public | BindingFlags.Instance));
            }
        }

        [Fact]
        public void Emit_WithArguments_AddsOneParticleWithThoseValues()
        {
            var emitter = PointEmitter(out _);
            emitter.Emit(new Vector3(1f, 2f, 3f), Vector3.up, 0.5f, 2f, new Color(1f, 0f, 0f, 1f));

            Assert.Equal(1, emitter.particleCount);
            Particle p = emitter.particles[0];
            AssertNear(new Vector3(1f, 2f, 3f), p.position);
            AssertNear(Vector3.up, p.velocity);
            Assert.Equal(0.5f, p.size);
            Assert.Equal(2f, p.energy);
            Assert.Equal(2f, p.startEnergy);
            AssertNear(new Color(1f, 0f, 0f, 1f), p.color);
        }

        [Fact]
        public void Emit_NoArguments_BurstsTheEmissionCount()
        {
            var emitter = PointEmitter(out _);
            emitter.minEmission = 3f;
            emitter.maxEmission = 3f;
            emitter.Emit();
            Assert.Equal(3, emitter.particleCount);
        }

        [Fact]
        public void Emit_NoArguments_DrawsTheCountFromTheEmissionRange()
        {
            var emitter = PointEmitter(out _);
            emitter.minEmission = 2f;
            emitter.maxEmission = 4f;

            for (int i = 0; i < 20; i++)
            {
                emitter.Emit();
                Assert.InRange(emitter.particleCount, 2, 4);
                emitter.ClearParticles();
            }
        }

        [Fact]
        public void Emit_Count_SpawnsExactlyThatManyIgnoringTheEmissionRange()
        {
            var emitter = PointEmitter(out _);
            emitter.minEmission = 50f;
            emitter.maxEmission = 50f;

            emitter.Emit(7);
            Assert.Equal(7, emitter.particleCount);

            emitter.Emit(0);
            Assert.Equal(7, emitter.particleCount);
        }

        [Fact]
        public void Emit_Count_NegativeSpawnsNothing()
        {
            var emitter = PointEmitter(out _);
            emitter.Emit(-3);
            Assert.Equal(0, emitter.particleCount);
        }

        [Fact]
        public void Emit_SevenArgs_SetsRotationAndAngularVelocity()
        {
            var emitter = PointEmitter(out _);
            emitter.Emit(new Vector3(1f, 2f, 3f), new Vector3(0f, 4f, 0f), 0.75f, 2.5f, new Color(0f, 1f, 0f, 0.5f), 30f, 90f);

            Assert.Equal(1, emitter.particleCount);
            Particle p = emitter.particles[0];
            AssertNear(new Vector3(1f, 2f, 3f), p.position);
            AssertNear(new Vector3(0f, 4f, 0f), p.velocity);
            Assert.Equal(0.75f, p.size);
            Assert.Equal(2.5f, p.energy);
            Assert.Equal(2.5f, p.startEnergy);
            Assert.Equal(30f, p.rotation);
            Assert.Equal(90f, p.angularVelocity);
            AssertNear(new Color(0f, 1f, 0f, 0.5f), p.color);
        }

        [Fact]
        public void Emit_FiveArgs_MatchesSevenArgsWithZeroRotation()
        {
            var emitter = PointEmitter(out _);
            emitter.Emit(Vector3.zero, Vector3.up, 1f, 3f, Color.white);

            Particle p = emitter.particles[0];
            Assert.Equal(0f, p.rotation);
            Assert.Equal(0f, p.angularVelocity);
        }

        [Fact]
        public void Emit_SevenArgs_RotationAdvancesWithAngularVelocity()
        {
            var emitter = PointEmitter(out _);
            emitter.emit = false;
            emitter.Emit(Vector3.zero, Vector3.zero, 1f, 10f, Color.white, 30f, 90f);

            emitter.Simulate(0.5f);

            Assert.Equal(75f, emitter.particles[0].rotation, 3); // 30 + 90 * 0.5
        }

        [Fact]
        public void ClearParticles_RemovesEverything_AndParticlesSetterRoundTrips()
        {
            var emitter = PointEmitter(out _);
            emitter.particles = new[]
            {
                new Particle { position = new Vector3(1f, 0f, 0f), energy = 1f, startEnergy = 1f, size = 1f, color = Color.white },
                new Particle { position = new Vector3(2f, 0f, 0f), energy = 1f, startEnergy = 1f, size = 1f, color = Color.white },
            };
            Assert.Equal(2, emitter.particleCount);
            AssertNear(new Vector3(2f, 0f, 0f), emitter.particles[1].position);

            emitter.ClearParticles();
            Assert.Equal(0, emitter.particleCount);
        }

        // ---- emission ----------------------------------------------------------------------------------------

        [Fact]
        public void ContinuousEmission_SpawnsRateTimesTime()
        {
            var emitter = PointEmitter(out _);
            emitter.minEmission = 8f;
            emitter.maxEmission = 8f;
            emitter.minEnergy = 100f;
            emitter.maxEnergy = 100f;

            for (int i = 0; i < 10; i++)
            {
                emitter.Simulate(0.25f);
            }

            Assert.Equal(20, emitter.particleCount);
        }

        [Fact]
        public void ContinuousEmission_CarriesFractionalParticlesBetweenSteps()
        {
            var emitter = PointEmitter(out _);
            emitter.minEmission = 3f;
            emitter.maxEmission = 3f;
            emitter.minEnergy = 100f;
            emitter.maxEnergy = 100f;

            // 3/s over 0.5 s steps is 1.5 per step: 1, 3, 4, 6 particles after each step.
            int[] expected = { 1, 3, 4, 6 };
            for (int i = 0; i < expected.Length; i++)
            {
                emitter.Simulate(0.5f);
                Assert.Equal(expected[i], emitter.particleCount);
            }
        }

        [Fact]
        public void Emit_False_SpawnsNothing()
        {
            var emitter = PointEmitter(out _);
            emitter.emit = false;
            emitter.minEmission = 10f;
            emitter.maxEmission = 10f;

            for (int i = 0; i < 4; i++)
            {
                emitter.Simulate(0.5f);
            }

            Assert.Equal(0, emitter.particleCount);
        }

        [Fact]
        public void OneShot_EmitsOneBurstPerEmitOnPeriod()
        {
            var emitter = PointEmitter(out _);
            emitter.oneShot = true;
            emitter.minEmission = 5f;
            emitter.maxEmission = 5f;
            emitter.minEnergy = 100f;
            emitter.maxEnergy = 100f;

            for (int i = 0; i < 10; i++)
            {
                emitter.Simulate(0.25f);
            }

            Assert.Equal(5, emitter.particleCount);

            // Turning emit off re-arms the burst; turning it back on fires one more burst.
            emitter.emit = false;
            emitter.Simulate(0.25f);
            emitter.emit = true;
            emitter.Simulate(0.25f);
            emitter.Simulate(0.25f);
            Assert.Equal(10, emitter.particleCount);
        }

        [Fact]
        public void Lifetime_ParticlesExpireWhenEnergyRunsOut()
        {
            var emitter = PointEmitter(out _);
            emitter.oneShot = true;
            emitter.minEmission = 4f;
            emitter.maxEmission = 4f;
            emitter.minEnergy = 1.5f;
            emitter.maxEnergy = 1.5f;

            emitter.Simulate(1f);
            Assert.Equal(4, emitter.particleCount);

            emitter.emit = false;
            emitter.Simulate(1f); // energy 0.5 - 1 < 0
            Assert.Equal(0, emitter.particleCount);
        }

        [Fact]
        public void Spawn_OnlyStartsParticlesWithinTheirEnergyRange()
        {
            var emitter = PointEmitter(out _);
            emitter.minEnergy = 2f;
            emitter.maxEnergy = 3f;
            emitter.minSize = 0.25f;
            emitter.maxSize = 0.25f;
            emitter.oneShot = true;
            emitter.minEmission = 20f;
            emitter.maxEmission = 20f;
            emitter.Simulate(0.1f);

            Assert.All(emitter.particles, p =>
            {
                Assert.InRange(p.startEnergy, 2f, 3f);
                Assert.Equal(0.25f, p.size);
                Assert.Equal(p.startEnergy - 0.1f, p.energy, 4);
            });
        }

        // ---- spawn shape and velocities ------------------------------------------------------------------------

        [Fact]
        public void Ellipsoid_SpawnsInsideTheScaledSphere()
        {
            var emitter = PointEmitter(out _);
            emitter.ellipsoid = new Vector3(2f, 1f, 0.5f);
            emitter.minEmitterRange = 0f;
            emitter.oneShot = true;
            emitter.minEmission = 200f;
            emitter.maxEmission = 200f;
            emitter.minEnergy = 100f;
            emitter.maxEnergy = 100f;
            emitter.Simulate(0.1f);

            Assert.Equal(200, emitter.particleCount);
            foreach (Particle p in emitter.particles)
            {
                double norm = Math.Pow(p.position.x / 2f, 2) + Math.Pow(p.position.y, 2) + Math.Pow(p.position.z / 0.5f, 2);
                Assert.True(norm <= 1.0 + 1e-4, $"particle outside the ellipsoid: {p.position}");
            }

            Assert.True(emitter.particles.Any(p => p.position.magnitude > 0.5f), "particles should spread through the volume");
        }

        [Fact]
        public void Ellipsoid_MinEmitterRangeOfOne_SpawnsOnTheSurface()
        {
            var emitter = PointEmitter(out _);
            emitter.ellipsoid = new Vector3(2f, 1f, 0.5f);
            emitter.minEmitterRange = 1f;
            emitter.oneShot = true;
            emitter.minEmission = 100f;
            emitter.maxEmission = 100f;
            emitter.minEnergy = 100f;
            emitter.maxEnergy = 100f;
            emitter.Simulate(0.1f);

            foreach (Particle p in emitter.particles)
            {
                double norm = Math.Pow(p.position.x / 2f, 2) + Math.Pow(p.position.y, 2) + Math.Pow(p.position.z / 0.5f, 2);
                Assert.True(Math.Abs(norm - 1.0) < 1e-3, $"particle not on the surface: norm {norm}");
            }
        }

        [Fact]
        public void WorldVelocity_MovesParticlesEachStep()
        {
            var emitter = PointEmitter(out _);
            emitter.worldVelocity = new Vector3(10f, 0f, 0f);
            emitter.oneShot = true;
            emitter.minEmission = 1f;
            emitter.maxEmission = 1f;
            emitter.minEnergy = 100f;
            emitter.maxEnergy = 100f;
            emitter.Simulate(0.5f);

            AssertNear(new Vector3(5f, 0f, 0f), emitter.particles[0].position);
        }

        [Fact]
        public void FollowsEmitter_OnlyWhenNotInWorldSpace()
        {
            var local = PointEmitter(out _);
            local.oneShot = true;
            local.minEmission = 1f;
            local.maxEmission = 1f;
            local.minEnergy = 100f;
            local.maxEnergy = 100f;
            local.Simulate(0.5f);
            local.transform.position = new Vector3(3f, 0f, 0f);
            local.Simulate(0.5f);
            AssertNear(new Vector3(3f, 0f, 0f), local.particles[0].position);

            var world = PointEmitter(out _);
            world.useWorldSpace = true;
            world.oneShot = true;
            world.minEmission = 1f;
            world.maxEmission = 1f;
            world.minEnergy = 100f;
            world.maxEnergy = 100f;
            world.Simulate(0.5f);
            world.transform.position = new Vector3(3f, 0f, 0f);
            world.Simulate(0.5f);
            AssertNear(Vector3.zero, world.particles[0].position);
        }

        // ---- ParticleAnimator forces ----------------------------------------------------------------------------

        [Fact]
        public void Force_AcceleratesParticles()
        {
            var emitter = PointEmitter(out ParticleAnimator animator, withAnimator: true);
            animator.force = new Vector3(0f, 10f, 0f);
            emitter.oneShot = true;
            emitter.minEmission = 1f;
            emitter.maxEmission = 1f;
            emitter.minEnergy = 100f;
            emitter.maxEnergy = 100f;
            emitter.Simulate(0.5f);

            // velocity += force * dt = (0, 5, 0); position += velocity * dt = (0, 2.5, 0)
            AssertNear(new Vector3(0f, 5f, 0f), emitter.particles[0].velocity);
            AssertNear(new Vector3(0f, 2.5f, 0f), emitter.particles[0].position);
        }

        [Fact]
        public void Damping_ScalesVelocityEachStep()
        {
            var emitter = PointEmitter(out ParticleAnimator animator, withAnimator: true);
            animator.damping = 1f;
            emitter.worldVelocity = new Vector3(10f, 0f, 0f);
            emitter.oneShot = true;
            emitter.minEmission = 1f;
            emitter.maxEmission = 1f;
            emitter.minEnergy = 100f;
            emitter.maxEnergy = 100f;
            emitter.Simulate(0.5f);

            // velocity *= max(0, 1 - damping * dt) = 0.5 -> 5; position = 5 * 0.5
            AssertNear(new Vector3(5f, 0f, 0f), emitter.particles[0].velocity);
            AssertNear(new Vector3(2.5f, 0f, 0f), emitter.particles[0].position);
        }

        [Fact]
        public void SizeGrow_IncreasesSizeEachStep()
        {
            var emitter = PointEmitter(out ParticleAnimator animator, withAnimator: true);
            animator.sizeGrow = 1f;
            emitter.oneShot = true;
            emitter.minEmission = 1f;
            emitter.maxEmission = 1f;
            emitter.minSize = 1f;
            emitter.maxSize = 1f;
            emitter.minEnergy = 100f;
            emitter.maxEnergy = 100f;
            emitter.Simulate(0.5f);

            // size *= 1 + sizeGrow * dt
            Assert.Equal(1.5f, emitter.particles[0].size, 4);
        }

        [Fact]
        public void ColourAnimation_SamplesTheKeysAcrossLifetime()
        {
            var emitter = PointEmitter(out ParticleAnimator animator, withAnimator: true);
            var red = new Color(1f, 0f, 0f, 1f);
            var green = new Color(0f, 1f, 0f, 1f);
            var yellow = new Color(1f, 1f, 0f, 1f);
            animator.colorAnimation = new[] { red, red, green, yellow, red };
            animator.doesAnimateColor = true;

            emitter.oneShot = true;
            emitter.minEmission = 1f;
            emitter.maxEmission = 1f;
            emitter.minEnergy = 1f;
            emitter.maxEnergy = 1f;

            // Half of the lifetime is spent: key 2 (green).
            emitter.Simulate(0.5f);
            AssertNear(green, emitter.particles[0].color);
        }

        [Fact]
        public void ColourAnimation_ThreeQuartersThroughLife_ReadsKeyThree()
        {
            var emitter = PointEmitter(out ParticleAnimator animator, withAnimator: true);
            var yellow = new Color(1f, 1f, 0f, 1f);
            animator.colorAnimation = new[] { Color.white, Color.white, Color.white, yellow, Color.white };
            animator.doesAnimateColor = true;

            emitter.oneShot = true;
            emitter.minEmission = 1f;
            emitter.maxEmission = 1f;
            emitter.minEnergy = 1f;
            emitter.maxEnergy = 1f;
            emitter.Simulate(0.75f);

            AssertNear(yellow, emitter.particles[0].color);
        }

        [Fact]
        public void ColourAnimation_OffLeavesParticleColourAlone()
        {
            var emitter = PointEmitter(out ParticleAnimator animator, withAnimator: true);
            animator.colorAnimation = new[] { new Color(1f, 0f, 0f, 1f), new Color(1f, 0f, 0f, 1f), new Color(1f, 0f, 0f, 1f), new Color(1f, 0f, 0f, 1f), new Color(1f, 0f, 0f, 1f) };
            animator.doesAnimateColor = false;

            emitter.oneShot = true;
            emitter.minEmission = 1f;
            emitter.maxEmission = 1f;
            emitter.minEnergy = 1f;
            emitter.maxEnergy = 1f;
            emitter.Simulate(0.5f);

            AssertNear(Color.white, emitter.particles[0].color);
        }

        // ---- per-frame hook (ParticleRuntime) -------------------------------------------------------------------

        [Fact]
        public void Runtime_EmitsOnlyWhileEnabledAndActive()
        {
            var emitter = PointEmitter(out _);
            emitter.minEmission = 10f;
            emitter.maxEmission = 10f;
            emitter.minEnergy = 100f;
            emitter.maxEnergy = 100f;

            emitter.enabled = false;
            ParticleRuntime.Tick(0.5f);
            Assert.Equal(0, emitter.particleCount);

            emitter.enabled = true;
            emitter.gameObject.SetActive(false);
            ParticleRuntime.Tick(0.5f);
            Assert.Equal(0, emitter.particleCount);

            emitter.gameObject.SetActive(true);
            ParticleRuntime.Tick(0.5f);
            Assert.Equal(5, emitter.particleCount);
        }

        [Fact]
        public void Runtime_SkipsPrefabAssets()
        {
            var emitter = PointEmitter(out _);
            emitter.minEmission = 10f;
            emitter.maxEmission = 10f;
            emitter.minEnergy = 100f;
            emitter.maxEnergy = 100f;
            emitter.m_IsAsset = true;

            ParticleRuntime.Tick(0.5f);
            Assert.Equal(0, emitter.particleCount);
        }

        [Fact]
        public void Autodestruct_DestroysTheObjectOnceEmittingStopsAndParticlesAreGone()
        {
            var emitter = PointEmitter(out ParticleAnimator animator, withAnimator: true);
            animator.autodestruct = true;
            emitter.oneShot = true;
            emitter.minEmission = 1f;
            emitter.maxEmission = 1f;
            emitter.minEnergy = 1f;
            emitter.maxEnergy = 1f;

            ParticleRuntime.Tick(0.5f); // burst fires, emit still on
            Assert.False(emitter.gameObject.m_IsDestroyed);

            emitter.emit = false;
            ParticleRuntime.Tick(0.5f); // last particle expires
            Assert.Equal(0, emitter.particleCount);

            Scheduler.Tick(0f); // runs the destroy queue
            Assert.True(emitter.gameObject.m_IsDestroyed);
        }

        [Fact]
        public void Autodestruct_Off_KeepsTheObject()
        {
            var emitter = PointEmitter(out ParticleAnimator animator, withAnimator: true);
            animator.autodestruct = false;
            emitter.oneShot = true;
            emitter.minEmission = 1f;
            emitter.maxEmission = 1f;
            emitter.minEnergy = 0.5f;
            emitter.maxEnergy = 0.5f;

            ParticleRuntime.Tick(0.5f);
            emitter.emit = false;
            ParticleRuntime.Tick(0.5f);
            Scheduler.Tick(0f);

            Assert.False(emitter.gameObject.m_IsDestroyed);
        }

        [Fact]
        public void Instantiate_GivesTheCloneItsOwnEmptyParticleState()
        {
            var emitter = PointEmitter(out _);
            emitter.minEnergy = 100f;
            emitter.maxEnergy = 100f;
            emitter.emit = false;
            for (int i = 0; i < 3; i++)
            {
                emitter.Emit(Vector3.zero, Vector3.zero, 1f, 100f, Color.white);
            }

            var clone = (GameObject)Object.Instantiate(emitter.gameObject);
            _created.Add(clone);
            var cloneEmitter = clone.GetComponent<EllipsoidParticleEmitter>();
            Assert.NotNull(cloneEmitter);
            Assert.Equal(0, cloneEmitter.particleCount);
            Assert.Equal(3, emitter.particleCount);

            // The clone is registered with the runtime: it simulates on its own, the original does not change.
            cloneEmitter.emit = true;
            cloneEmitter.minEmission = 10f;
            cloneEmitter.maxEmission = 10f;
            cloneEmitter.minEnergy = 100f;
            cloneEmitter.maxEnergy = 100f;
            ParticleRuntime.Tick(0.5f);

            Assert.Equal(5, cloneEmitter.particleCount);
            Assert.Equal(3, emitter.particleCount);
        }
    }
}
