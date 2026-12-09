// UnityEngine shim: ParticleAnimator from the legacy (Unity 2.x-4.x) particle system.
//
// Member names and types come from the ParticleAnimator TypeTree (class 12) of
// testdata/www.kongregate.com__boxgame.unity3d (Unity 3.2.0f4); see docs/format-notes.md, section 9.3.
// The animator does not move particles itself: ParticleEmitter.Simulate calls StepParticle for each live particle
// on the same GameObject, once per frame through ParticleRuntime. Rules are the public docs' descriptions; anything
// the docs do not pin down is marked UNVERIFIED next to the code that implements it.

using System;

namespace UnityEngine
{
    public partial class ParticleAnimator : Component
    {
        // The TypeTree stores the colour keys as five fixed slots (colorAnimation[0..4]).
        private const int ColorKeyCount = 5;

        private Color[] _colorAnimation = new Color[ColorKeyCount];

        /// <summary>Whether the colour keys in colorAnimation are applied to the particles.</summary>
        public bool doesAnimateColor { get; set; }

        /// <summary>
        /// Five colour keys. The getter returns a copy, so writing into the returned array does not change the stored keys.
        /// The setter copies up to five entries; missing entries stay default(Color). [verify] Unity's behaviour for
        /// other lengths and for null is not confirmed; null throws here.
        /// </summary>
        public Color[] colorAnimation
        {
            get { return (Color[])_colorAnimation.Clone(); }
            set
            {
                if (value is null)
                {
                    throw new ArgumentNullException(nameof(value));
                }

                var next = new Color[ColorKeyCount];
                Array.Copy(value, next, Math.Min(value.Length, ColorKeyCount));
                _colorAnimation = next;
            }
        }

        /// <summary>Axis particles rotate around, in world space. Used when non-zero; takes precedence over localRotationAxis.</summary>
        public Vector3 worldRotationAxis { get; set; }

        /// <summary>Axis particles rotate around, in the emitter's local space. Used when worldRotationAxis is zero.</summary>
        public Vector3 localRotationAxis { get; set; }

        /// <summary>Relative size growth per second: a particle's size is multiplied by (1 + sizeGrow * dt) each step.
        /// UNVERIFIED: the docs do not give the growth law.</summary>
        public float sizeGrow { get; set; }

        /// <summary>Random force per axis, drawn uniformly in [-rndForce, rndForce] for each particle each step.</summary>
        public Vector3 rndForce { get; set; }

        /// <summary>Constant acceleration applied to every particle each step (velocity += force * dt).</summary>
        public Vector3 force { get; set; }

        /// <summary>
        /// Velocity damping: each step velocity is multiplied by max(0, 1 - damping * dt). UNVERIFIED: the docs
        /// describe damping qualitatively; this is the shim's reading.
        /// </summary>
        public float damping { get; set; }

        /// <summary>
        /// Destroy the GameObject once the emitter has stopped (emit is false) and every particle is gone. Evaluated
        /// by ParticleRuntime. UNVERIFIED: whether an emitter that never emitted is destroyed; the shim waits for at
        /// least one emitted particle.
        /// </summary>
        public bool autodestruct { get; set; }

        /// <summary>
        /// Applies the animator to one particle for one step. Called after the lifetime countdown, so energy is
        /// the remaining energy. The axis is the particle's spin axis, written only when a rotation axis is set.
        /// </summary>
        internal void StepParticle(ref Particle p, ref Vector3 axis, Transform emitterTransform, float dt)
        {
            Vector3 accel = force + JitterForce();
            p.velocity = p.velocity + accel * dt;

            if (damping > 0f)
            {
                p.velocity = p.velocity * Math.Max(0f, 1f - damping * dt);
            }

            if (sizeGrow != 0f)
            {
                p.size = p.size * (1f + sizeGrow * dt);
            }

            if (worldRotationAxis.sqrMagnitude > 0f)
            {
                axis = Vector3.Normalize(worldRotationAxis);
            }
            else if (localRotationAxis.sqrMagnitude > 0f)
            {
                axis = Vector3.Normalize(emitterTransform.TransformDirection(localRotationAxis));
            }

            if (doesAnimateColor && p.startEnergy > 0f)
            {
                float life = 1f - Math.Max(0f, p.energy) / p.startEnergy;
                p.color = ColorAt(life);
            }
        }

        private Vector3 JitterForce()
        {
            if (rndForce.sqrMagnitude == 0f) return Vector3.zero;
            return new Vector3(
                Random.Range(-rndForce.x, rndForce.x),
                Random.Range(-rndForce.y, rndForce.y),
                Random.Range(-rndForce.z, rndForce.z));
        }

        /// <summary>
        /// Colour at a normalised lifetime t (0 = born, 1 = dead). The five keys are spaced evenly over [0, 1].
        /// UNVERIFIED: the key spacing; the docs describe the five-key ramp without the spacing.
        /// </summary>
        private Color ColorAt(float t)
        {
            float f = Mathf.Clamp01(t) * (ColorKeyCount - 1);
            int i = (int)Math.Floor(f);
            if (i >= ColorKeyCount - 1)
            {
                return _colorAnimation[ColorKeyCount - 1];
            }

            return Color.Lerp(_colorAnimation[i], _colorAnimation[i + 1], f - i);
        }
    }
}
