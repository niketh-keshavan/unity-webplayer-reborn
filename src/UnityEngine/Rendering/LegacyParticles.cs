// UnityEngine shim: ParticleAnimator from the legacy (Unity 2.x-3.x) particle system.
//
// Stored state only. The shim does not simulate or draw legacy particles, so values a game sets are kept and read
// back but do not move anything. Member names and types come from the ParticleAnimator TypeTree (class 12) of
// testdata/www.kongregate.com__boxgame.unity3d (Unity 3.2.0f4); see docs/format-notes.md, section 9d.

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

        public Vector3 worldRotationAxis { get; set; }

        public Vector3 localRotationAxis { get; set; }

        public float sizeGrow { get; set; }

        public Vector3 rndForce { get; set; }

        public Vector3 force { get; set; }

        public float damping { get; set; }

        /// <summary>Destroy the GameObject when its particles are gone. Stored only; nothing is emitted in this shim.</summary>
        public bool autodestruct { get; set; }
    }
}
