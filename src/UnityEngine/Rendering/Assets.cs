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
    }
}
