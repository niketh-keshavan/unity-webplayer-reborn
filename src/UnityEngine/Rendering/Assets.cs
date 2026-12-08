// UnityEngine shim: Font, TextAsset, and the legacy/particle components used by the test games.

using System;
using System.Text;

namespace UnityEngine
{
    public partial class Font : Object
    {
        public Font()
        {
            fontSize = 0;
        }

        /// <summary>Point size used when a text style leaves fontSize at 0. 0 means "use the default".</summary>
        public int fontSize { get; set; }

        public float lineHeight
        {
            get { return fontSize > 0 ? fontSize * 1.2f : 14.4f; }
        }

        public Material material { get; set; }
    }

    public partial class TextAsset : Object
    {
        private string _text = string.Empty;

        public TextAsset()
        {
        }

        public TextAsset(string text)
        {
            _text = text ?? string.Empty;
        }

        public string text
        {
            get { return _text; }
            internal set { _text = value ?? string.Empty; }
        }

        public byte[] bytes
        {
            get { return Encoding.UTF8.GetBytes(_text); }
        }
    }

    public partial class ParticleEmitter : Component
    {
        private int _emitted;

        public ParticleEmitter()
        {
            enabled = true;
            emit = true;
            minSize = 1f;
            maxSize = 1f;
            minEnergy = 1f;
            maxEnergy = 1f;
        }

        public bool enabled { get; set; }

        public bool emit { get; set; }

        public float minSize { get; set; }

        public float maxSize { get; set; }

        public float minEnergy { get; set; }

        public float maxEnergy { get; set; }

        public float minEmission { get; set; }

        public float maxEmission { get; set; }

        /// <summary>Number of Emit() calls so far (no particle simulation in M2).</summary>
        public int emittedCount
        {
            get { return _emitted; }
        }

        public void Emit()
        {
            _emitted++;
        }
    }

    public partial class ParticleSystem : Component
    {
        public ParticleSystem()
        {
            enableEmission = true;
            emissionRate = 10f;
        }

        public bool enableEmission { get; set; }

        public float emissionRate { get; set; }

        public bool isPlaying { get; private set; }

        public bool isEmitting
        {
            get { return isPlaying && enableEmission; }
        }

        public void Play()
        {
            isPlaying = true;
        }

        public void Stop()
        {
            isPlaying = false;
        }

        public void Pause()
        {
            isPlaying = false;
        }

        /// <summary>
        /// One particle of the legacy particle system. Properties mirror the documented Unity 4 accessors; the shim
        /// does not simulate particles, so instances only carry the values the game writes and reads back.
        /// </summary>
        public struct Particle
        {
            private Vector3 m_Position;
            private Vector3 m_Velocity;
            private Vector3 m_AxisOfRotation;
            private float m_Rotation;
            private float m_AngularVelocity;
            private float m_Size;
            private float m_Lifetime;
            private float m_StartLifetime;
            private Color32 m_Color;
            private uint m_RandomSeed;

            public Vector3 position { get { return m_Position; } set { m_Position = value; } }
            public Vector3 velocity { get { return m_Velocity; } set { m_Velocity = value; } }
            public Vector3 axisOfRotation { get { return m_AxisOfRotation; } set { m_AxisOfRotation = value; } }
            public float rotation { get { return m_Rotation; } set { m_Rotation = value; } }
            public float angularVelocity { get { return m_AngularVelocity; } set { m_AngularVelocity = value; } }
            public float size { get { return m_Size; } set { m_Size = value; } }
            public float lifetime { get { return m_Lifetime; } set { m_Lifetime = value; } }
            public float startLifetime { get { return m_StartLifetime; } set { m_StartLifetime = value; } }
            public Color32 color { get { return m_Color; } set { m_Color = value; } }
            public uint randomSeed { get { return m_RandomSeed; } set { m_RandomSeed = value; } }
        }
    }
}
