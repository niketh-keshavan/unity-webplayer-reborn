// UnityEngine shim: AudioClip (in-memory PCM float samples; no decoding here).
using System;

namespace UnityEngine
{
    public enum AudioRolloffMode
    {
        Logarithmic = 0,
        Linear = 1,
        Custom = 2
    }

    public partial class AudioClip
    {
        private float[] _data = new float[0];
        private int _samples;      // frames per channel
        private int _channels = 1;
        private int _frequency = 44100;

        public AudioClip() { }

        /// <summary>Creates an empty (silent) clip of lengthSamples frames per channel.</summary>
        public static AudioClip Create(string name, int lengthSamples, int channels, int frequency, bool stream)
        {
            if (lengthSamples < 0) throw new ArgumentOutOfRangeException("lengthSamples");
            if (channels < 1) throw new ArgumentOutOfRangeException("channels");
            if (frequency < 1) throw new ArgumentOutOfRangeException("frequency");
            AudioClip c = new AudioClip();
            c._samples = lengthSamples;
            c._channels = channels;
            c._frequency = frequency;
            c._data = new float[lengthSamples * channels];
            return c;
        }

        /// <summary>Creates an AudioClip from already-decoded interleaved float samples.</summary>
        internal static AudioClip CreateFromSamples(string name, float[] interleavedSamples, int channels, int frequency)
        {
            if (interleavedSamples == null) throw new ArgumentNullException("interleavedSamples");
            if (channels < 1) throw new ArgumentOutOfRangeException("channels");
            if (frequency < 1) throw new ArgumentOutOfRangeException("frequency");
            AudioClip c = new AudioClip();
            c._samples = interleavedSamples.Length / channels;
            c._channels = channels;
            c._frequency = frequency;
            c._data = interleavedSamples;
            c.name = name;
            return c;
        }

        internal float[] RawData
        {
            get { return _data; }
        }

        /// <summary>Length of the clip in seconds.</summary>
        public float length
        {
            get { return _frequency > 0 ? (float)_samples / _frequency : 0f; }
        }

        /// <summary>Number of sample frames per channel.</summary>
        public int samples
        {
            get { return _samples; }
        }

        public int channels
        {
            get { return _channels; }
        }

        public int frequency
        {
            get { return _frequency; }
        }

        public bool isReadyToPlay
        {
            get { return true; }
        }

        /// <summary>Copies interleaved samples starting at offsetSamples (in floats) into data.</summary>
        public bool GetData(float[] data, int offsetSamples)
        {
            if (data == null) throw new ArgumentNullException("data");
            if (offsetSamples < 0 || offsetSamples + data.Length > _data.Length) return false;
            Array.Copy(_data, offsetSamples, data, 0, data.Length);
            return true;
        }

        /// <summary>Writes interleaved samples starting at offsetSamples (in floats).</summary>
        public bool SetData(float[] data, int offsetSamples)
        {
            if (data == null) throw new ArgumentNullException("data");
            if (offsetSamples < 0 || offsetSamples + data.Length > _data.Length) return false;
            Array.Copy(data, 0, _data, offsetSamples, data.Length);
            return true;
        }
    }

    public partial class AudioListener
    {
        private static float _volume = 1f;
        private static bool _pause;

        public AudioListener()
        {
            AudioRuntime.RegisterListener(this);
        }

        public static float volume
        {
            get { return _volume; }
            set { _volume = value < 0f ? 0f : (value > 1f ? 1f : value); }
        }

        public static bool pause
        {
            get { return _pause; }
            set { _pause = value; }
        }
    }
}
