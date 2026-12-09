// UnityEngine shim: legacy (Unity 1.x-4.x) particle emitters, the Particle struct and ParticleRenderer.
//
// Public surface follows the Unity 3.x/4.x scripting docs (ParticleEmitter, EllipsoidParticleEmitter, Particle,
// ParticleRenderer). Serialized names come from the 3.2.0f4 TypeTrees of BOXGAME (docs/format-notes.md 9.3b, 9.3c).
// Simulation lives in ParticleRuntime (per frame) and ParticleAnimator.StepParticle (forces). Rendering is not
// implemented here: the billboard and stretch drawing is in Uwp.Backend.SilkGL (ParticleDrawList, #112 PR 2).
//
// Items marked UNVERIFIED are not confirmed by the public docs or the bundle data; they are the shim's reading.
using System;
using System.Collections.Generic;

namespace UnityEngine
{
    /// <summary>
    /// One legacy particle. Positions and velocities are world space; energy counts down from startEnergy to 0.
    /// UNVERIFIED: whether the original exposes these members as fields or as properties. The shim uses fields; a
    /// game bound to the other form would not resolve its member references against this type.
    /// </summary>
    public struct Particle
    {
        public Vector3 position;
        public Vector3 velocity;
        public float energy;
        public float startEnergy;
        public float size;
        public float rotation;
        public float angularVelocity;
        public Color color;
    }

    /// <summary>Legacy particle emitter base. Members follow the Unity 3/4 ParticleEmitter docs.</summary>
    public partial class ParticleEmitter : Component
    {
        private readonly List<Particle> _particles = new List<Particle>();

        // Per-particle spin axis written by ParticleAnimator (world space). Zero when no animator sets one.
        private readonly List<Vector3> _spinAxes = new List<Vector3>();

        private bool _hasLastPosition;
        private Vector3 _lastPosition;
        private float _emitRemainder;
        private bool _burstFired;
        private bool _hasEmitted;

        public ParticleEmitter()
        {
            enabled = true;
            emit = true;
            minSize = 1f;
            maxSize = 1f;
            minEnergy = 1f;
            maxEnergy = 1f;
            // UNVERIFIED default: the serialized value in the BOXGAME emitters is 0.05 and is hydrated over this.
            emitterVelocityScale = 0.05f;
            ParticleRuntime.Register(this);
        }

        /// <summary>Whether the component is enabled. Disabled emitters keep their particles and do not simulate.</summary>
        public bool enabled { get; set; }

        /// <summary>Whether particles are emitted automatically each frame.</summary>
        public bool emit { get; set; }

        public float minSize { get; set; }

        public float maxSize { get; set; }

        public float minEnergy { get; set; }

        public float maxEnergy { get; set; }

        /// <summary>Lower bound of the particles spawned every second (per burst when oneShot).</summary>
        public float minEmission { get; set; }

        public float maxEmission { get; set; }

        /// <summary>Starting speed in world space.</summary>
        public Vector3 worldVelocity { get; set; }

        /// <summary>Starting speed in the emitter's orientation.</summary>
        public Vector3 localVelocity { get; set; }

        /// <summary>Random speed added per axis, drawn uniformly in [-rndVelocity, rndVelocity].</summary>
        public Vector3 rndVelocity { get; set; }

        /// <summary>
        /// Fraction of the emitter's speed that new particles inherit. The shim applies it only when useWorldSpace is
        /// true. UNVERIFIED: the docs give no world-space qualifier for this member; the restriction is the shim's reading.
        /// </summary>
        public float emitterVelocityScale { get; set; }

        /// <summary>Starting speed across the emitter's surface (x and z tangents, y along the normal).</summary>
        public Vector3 tangentVelocity { get; set; }

        /// <summary>Angular velocity of new particles, degrees per second.</summary>
        public float angularVelocity { get; set; }

        /// <summary>Random angular velocity modifier, drawn uniformly in [-rndAngularVelocity, rndAngularVelocity].</summary>
        public float rndAngularVelocity { get; set; }

        /// <summary>When true, new particles start at a random rotation in [0, 360).</summary>
        public bool rndRotation { get; set; }

        /// <summary>
        /// When true, particles stay where they were spawned as the emitter moves. When false, they move with the
        /// emitter (the simulation shifts their positions by the emitter's displacement each step).
        /// </summary>
        public bool useWorldSpace { get; set; }

        /// <summary>
        /// When true, emit=true produces one burst (a count drawn from minEmission..maxEmission) per emit-on period
        /// instead of a continuous stream. UNVERIFIED: the exact trigger timing of the burst.
        /// </summary>
        public bool oneShot { get; set; }

        /// <summary>Number of live particles.</summary>
        public int particleCount
        {
            get { return _particles.Count; }
        }

        /// <summary>Copy of the live particles. Assigning replaces the live set (new particles get no spin axis).</summary>
        public Particle[] particles
        {
            get { return _particles.ToArray(); }
            set
            {
                _particles.Clear();
                _spinAxes.Clear();
                if (value == null) return;
                foreach (Particle p in value)
                {
                    _particles.Add(p);
                    _spinAxes.Add(Vector3.zero);
                }
            }
        }

        /// <summary>Removes every live particle.</summary>
        public void ClearParticles()
        {
            _particles.Clear();
            _spinAxes.Clear();
        }

        /// <summary>
        /// Makes the emitter spit out a random number of particles, as set by minEmission and maxEmission (Unity 4.0
        /// ParticleEmitter.Emit docs). The draw is Random.Range over that interval, rounded to an int.
        /// </summary>
        public void Emit()
        {
            int count = Math.Max(0, (int)Math.Round(Random.Range(minEmission, maxEmission)));
            SpawnBurst(count, Vector3.zero);
        }

        /// <summary>Emits count particles immediately (Unity 4.0 ParticleEmitter.Emit(int count) docs).</summary>
        public void Emit(int count)
        {
            SpawnBurst(Math.Max(0, count), Vector3.zero);
        }

        /// <summary>Emits one particle with the given world-space state and no rotation.</summary>
        public void Emit(Vector3 pos, Vector3 velocity, float size, float energy, Color color)
        {
            Emit(pos, velocity, size, energy, color, 0f, 0f);
        }

        /// <summary>
        /// Emits one particle with the given world-space state (Unity 4.0 ParticleEmitter.Emit overload with rotation
        /// and angularVelocity). Rotation is in degrees, angularVelocity in degrees per second.
        /// </summary>
        public void Emit(Vector3 pos, Vector3 velocity, float size, float energy, Color color, float rotation, float angularVelocity)
        {
            var p = new Particle
            {
                position = pos,
                velocity = velocity,
                energy = energy,
                startEnergy = energy,
                size = size,
                rotation = rotation,
                angularVelocity = angularVelocity,
                color = color,
            };
            AddParticle(p, Vector3.zero);
        }

        /// <summary>Advances the emitter and its particles by deltaSeconds: emission, then motion and lifetime.</summary>
        public void Simulate(float deltaTime)
        {
            Step(deltaTime, GetComponent<ParticleAnimator>());
        }

        /// <summary>
        /// One simulation step with the caller's ParticleAnimator lookup (ParticleRuntime resolves it once per tick).
        /// </summary>
        internal void Step(float deltaTime, ParticleAnimator animator)
        {
            if (!(deltaTime > 0f)) return;

            Vector3 position = transform.position;
            Vector3 displacement = _hasLastPosition ? position - _lastPosition : Vector3.zero;
            Vector3 emitterVelocity = displacement * (1f / deltaTime);
            _hasLastPosition = true;
            _lastPosition = position;

            if (!useWorldSpace && displacement.sqrMagnitude > 0f)
            {
                // Particles follow the emitter when they are not simulated in world space.
                for (int i = 0; i < _particles.Count; i++)
                {
                    Particle p = _particles[i];
                    p.position = p.position + displacement;
                    _particles[i] = p;
                }
            }

            if (emit)
            {
                if (oneShot)
                {
                    if (!_burstFired)
                    {
                        _burstFired = true;
                        SpawnBurst(Math.Max(0, (int)Math.Round(Random.Range(minEmission, maxEmission))), emitterVelocity);
                    }
                }
                else
                {
                    float rate = Math.Max(0f, Random.Range(minEmission, maxEmission));
                    _emitRemainder += rate * deltaTime;
                    int count = (int)Math.Floor(_emitRemainder);
                    _emitRemainder -= count;
                    SpawnBurst(count, emitterVelocity);
                }
            }
            else
            {
                _burstFired = false;
                _emitRemainder = 0f;
            }

            Advance(deltaTime, animator);
        }

        /// <summary>Live particles, read without copying (the renderer's per-frame path). Do not retain the view.</summary>
        internal IReadOnlyList<Particle> LiveParticles
        {
            get { return _particles; }
        }

        /// <summary>True once any particle has been spawned by this emitter (used by ParticleAnimator.autodestruct).</summary>
        internal bool HasEmitted
        {
            get { return _hasEmitted; }
        }

        /// <summary>
        /// Clone support. ObjectCloner deep-copies the particle lists before this runs; this clears the copy's
        /// simulation state (live particles, spin axes, emission carry, burst flag, last position, emitted flag) so the
        /// clone starts empty.
        /// </summary>
        internal void ResetSimulationState()
        {
            _particles.Clear();
            _spinAxes.Clear();
            _hasLastPosition = false;
            _lastPosition = Vector3.zero;
            _emitRemainder = 0f;
            _burstFired = false;
            _hasEmitted = false;
        }

        /// <summary>Spawn position in emitter-local space and the surface normal there. The base emitter spawns at its origin.</summary>
        protected virtual Vector3 SpawnLocal(out Vector3 normal)
        {
            normal = Vector3.up;
            return Vector3.zero;
        }

        private void SpawnBurst(int count, Vector3 emitterVelocity)
        {
            for (int i = 0; i < count; i++)
            {
                SpawnOne(emitterVelocity);
            }
        }

        private void SpawnOne(Vector3 emitterVelocity)
        {
            Vector3 local = SpawnLocal(out Vector3 normal);
            Vector3 world = transform.TransformPoint(local);

            Vector3 velocity = worldVelocity + transform.TransformDirection(localVelocity) + Jitter(rndVelocity);
            velocity = velocity + transform.TransformDirection(TangentOffset(normal));
            if (useWorldSpace)
            {
                velocity = velocity + emitterVelocity * emitterVelocityScale;
            }

            float energy = Random.Range(minEnergy, maxEnergy);
            var p = new Particle
            {
                position = world,
                velocity = velocity,
                energy = energy,
                startEnergy = energy,
                size = Random.Range(minSize, maxSize),
                rotation = rndRotation ? Random.Range(0f, 360f) : 0f,
                angularVelocity = angularVelocity + (rndAngularVelocity != 0f ? Random.Range(-rndAngularVelocity, rndAngularVelocity) : 0f),
                color = Color.white,
            };
            AddParticle(p, Vector3.zero);
        }

        /// <summary>
        /// UNVERIFIED: the docs describe tangentVelocity as speed across the emitter's surface. This builds a tangent
        /// frame at the spawn normal and applies x and z along the two tangents, y along the normal.
        /// </summary>
        private Vector3 TangentOffset(Vector3 normal)
        {
            if (tangentVelocity.sqrMagnitude == 0f) return Vector3.zero;
            Vector3 n = normal.sqrMagnitude > 0f ? Vector3.Normalize(normal) : Vector3.up;
            Vector3 t1 = Vector3.Cross(n, Vector3.up);
            if (t1.sqrMagnitude < 1e-6f) t1 = Vector3.Cross(n, Vector3.forward);
            t1 = Vector3.Normalize(t1);
            Vector3 t2 = Vector3.Cross(n, t1);
            return t1 * tangentVelocity.x + n * tangentVelocity.y + t2 * tangentVelocity.z;
        }

        private static Vector3 Jitter(Vector3 amplitude)
        {
            return new Vector3(
                Random.Range(-amplitude.x, amplitude.x),
                Random.Range(-amplitude.y, amplitude.y),
                Random.Range(-amplitude.z, amplitude.z));
        }

        private void AddParticle(Particle p, Vector3 axis)
        {
            _particles.Add(p);
            _spinAxes.Add(axis);
            _hasEmitted = true;
        }

        /// <summary>Per-particle step: lifetime, ParticleAnimator forces, motion, then removal of expired particles.</summary>
        private void Advance(float dt, ParticleAnimator animator)
        {
            int write = 0;
            for (int read = 0; read < _particles.Count; read++)
            {
                Particle p = _particles[read];
                Vector3 axis = _spinAxes[read];

                p.energy -= dt;
                if (animator != null)
                {
                    animator.StepParticle(ref p, ref axis, transform, dt);
                }

                p.position = p.position + p.velocity * dt;
                p.rotation += p.angularVelocity * dt;

                if (p.energy > 0f)
                {
                    _particles[write] = p;
                    _spinAxes[write] = axis;
                    write++;
                }
            }

            if (write < _particles.Count)
            {
                _particles.RemoveRange(write, _particles.Count - write);
                _spinAxes.RemoveRange(write, _spinAxes.Count - write);
            }
        }
    }

    /// <summary>Legacy emitter that spawns particles inside an ellipsoid (class 15 EllipsoidParticleEmitter).</summary>
    public partial class EllipsoidParticleEmitter : ParticleEmitter
    {
        public EllipsoidParticleEmitter()
        {
            ellipsoid = new Vector3(1f, 1f, 1f);
            minEmitterRange = 0f;
        }

        /// <summary>Scale along the emitter's local X, Y and Z of the sphere particles spawn inside.</summary>
        public Vector3 ellipsoid { get; set; }

        /// <summary>Fraction of the radius, 0..1, below which particles are not spawned (0 spawns anywhere inside, 1 on the surface).</summary>
        public float minEmitterRange { get; set; }

        /// <summary>
        /// Spawns uniformly on the unit sphere direction with a radius drawn from [minEmitterRange, 1], then scales by
        /// the ellipsoid. UNVERIFIED: the radial distribution (uniform in radius here, not in volume).
        /// </summary>
        protected override Vector3 SpawnLocal(out Vector3 normal)
        {
            Vector3 dir = Random.onUnitSphere;
            float range = Mathf.Clamp01(minEmitterRange);
            float r = Mathf.Lerp(range, 1f, Random.value);
            normal = dir;
            var unit = new Vector3(dir.x * r, dir.y * r, dir.z * r);
            return Vector3.Scale(unit, ellipsoid);
        }
    }

    /// <summary>Legacy particle rendering mode. Numeric values UNVERIFIED (see ParticleRenderer.particleRenderMode).</summary>
    public enum ParticleRenderMode
    {
        Billboard = 0,
        Stretch = 1,
        HorizontalBillboard = 2,
        VerticalBillboard = 3,
        Mesh = 4,
    }

    /// <summary>
    /// Legacy particle renderer (class 26). Drawn by the SilkGL scene pass (Billboard and Stretch modes). Field names follow
    /// the 3.2.0f4 TypeTree; m_StretchParticles is the serialized form of particleRenderMode (int to enum, UNVERIFIED
    /// mapping of the values beyond 0).
    /// </summary>
    public partial class ParticleRenderer : Renderer
    {
        public ParticleRenderer()
        {
            // UNVERIFIED default values; the bundle's values replace them on load.
            particleRenderMode = ParticleRenderMode.Billboard;
            cameraVelocityScale = 0f;
            lengthScale = 2f;
            velocityScale = 0f;
            maxParticleSize = 0.25f;
            uvAnimationXTile = 1;
            uvAnimationYTile = 1;
            uvAnimationCycles = 1f;
        }

        public ParticleRenderMode particleRenderMode { get; set; }

        public float cameraVelocityScale { get; set; }

        public float lengthScale { get; set; }

        public float velocityScale { get; set; }

        public float maxParticleSize { get; set; }

        /// <summary>Number of columns in the UV animation sheet.</summary>
        public int uvAnimationXTile { get; set; }

        /// <summary>Number of rows in the UV animation sheet.</summary>
        public int uvAnimationYTile { get; set; }

        /// <summary>Number of times the UV animation sheet plays over a particle's lifetime.</summary>
        public float uvAnimationCycles { get; set; }
    }
}
