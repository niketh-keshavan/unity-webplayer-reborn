// UnityEngine shim: AudioSettings (issue #181). The player has no audio device in headless runs; these
// members hold the values a game reads and writes. Values without a documented default are UNVERIFIED.

using System.Diagnostics;

namespace UnityEngine
{
    public static class AudioSettings
    {
        // Started on first use of the type. UNVERIFIED: Unity's DSP clock origin.
        private static readonly Stopwatch s_dspClock = Stopwatch.StartNew();
        private static int s_outputSampleRate = 48000; // UNVERIFIED default
        private static AudioSpeakerMode s_speakerMode = AudioSpeakerMode.Stereo; // UNVERIFIED default

        /// <summary>Seconds on the audio DSP clock. Headless: wall time since the shim's audio settings started.</summary>
        public static double dspTime { get { return s_dspClock.Elapsed.TotalSeconds; } }

        /// <summary>Sample rate of the audio output in Hz. Stored; no audio device is opened.</summary>
        public static int outputSampleRate
        {
            get { return s_outputSampleRate; }
            set { s_outputSampleRate = value; }
        }

        /// <summary>Speaker layout of the audio output. Stored only.</summary>
        public static AudioSpeakerMode speakerMode
        {
            get { return s_speakerMode; }
            set { s_speakerMode = value; }
        }

        /// <summary>Size of one DSP buffer and how many are used. Headless values are UNVERIFIED.</summary>
        public static void GetDSPBufferSize(out int bufferLength, out int numBuffers)
        {
            bufferLength = 1024;
            numBuffers = 4;
        }
    }
}
