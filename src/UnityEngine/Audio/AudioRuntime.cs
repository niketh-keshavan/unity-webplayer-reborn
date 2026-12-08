// UnityEngine shim: audio runtime hook (M2). Output is delegated to IAudioBackend;
// the default backend is silent. Tick(dt) advances playback state for isPlaying/time.
using System;
using System.Collections.Generic;

namespace UnityEngine
{
    /// <summary>Output hook. M5 installs a real mixer via AudioRuntime.Backend.</summary>
    internal interface IAudioBackend
    {
        void Start(AudioSource source);
        void Stop(AudioSource source);
        void Pause(AudioSource source);
        void Resume(AudioSource source);
        void PlayOneShot(AudioClip clip, float volume, Vector3 position, bool hasPosition);
        void UpdateSource(AudioSource source);
        void UpdateListener(Vector3 position, Vector3 forward, Vector3 up, float volume, bool pause);
        void Tick(float dt);
    }

    internal sealed class NullAudioBackend : IAudioBackend
    {
        public void Start(AudioSource source) { }
        public void Stop(AudioSource source) { }
        public void Pause(AudioSource source) { }
        public void Resume(AudioSource source) { }
        public void PlayOneShot(AudioClip clip, float volume, Vector3 position, bool hasPosition) { }
        public void UpdateSource(AudioSource source) { }
        public void UpdateListener(Vector3 position, Vector3 forward, Vector3 up, float volume, bool pause) { }
        public void Tick(float dt) { }
    }

    internal static class AudioRuntime
    {
        private sealed class OneShot
        {
            public AudioClip Clip;
            public float Remaining;
        }

        private static IAudioBackend _backend = new NullAudioBackend();
        private static readonly List<AudioSource> Sources = new List<AudioSource>();
        private static readonly List<OneShot> OneShots = new List<OneShot>();
        private static AudioListener _listener;

        internal static IAudioBackend Backend
        {
            get { return _backend; }
            set { _backend = value ?? new NullAudioBackend(); }
        }

        internal static void Register(AudioSource s)
        {
            Sources.Add(s);
        }

        internal static void RegisterListener(AudioListener listener)
        {
            _listener = listener;
        }

        internal static AudioListener ActiveListener
        {
            get { return _listener; }
        }

        internal static void PlayOneShot(AudioClip clip, float volume, AudioSource source, Vector3 position)
        {
            OneShots.Add(new OneShot { Clip = clip, Remaining = clip.length });
            _backend.PlayOneShot(clip, volume, position, source == null);
        }

        internal static void PlayOneShot(AudioClip clip, float volume, AudioSource source)
        {
            OneShots.Add(new OneShot { Clip = clip, Remaining = clip.length });
            _backend.PlayOneShot(clip, volume, Vector3.zero, false);
        }

        /// <summary>Per-frame update: advances every source and one-shot by dt seconds.</summary>
        internal static void Tick(float dt)
        {
            Vector3 lPos = Vector3.zero;
            Vector3 lFwd = Vector3.forward;
            Vector3 lUp = Vector3.up;
            if (_listener != null && _listener.transform != null)
            {
                lPos = _listener.transform.position;
                lFwd = _listener.transform.forward;
                lUp = _listener.transform.up;
            }
            _backend.UpdateListener(lPos, lFwd, lUp, AudioListener.volume, AudioListener.pause);

            if (AudioListener.pause || dt <= 0f) return;
            foreach (AudioSource s in Sources)
            {
                s.Advance(dt);
                if (s.isPlaying) _backend.UpdateSource(s);
            }
            for (int i = OneShots.Count - 1; i >= 0; i--)
            {
                OneShots[i].Remaining -= dt;
                if (OneShots[i].Remaining <= 0f) OneShots.RemoveAt(i);
            }
            _backend.Tick(dt);
        }

        /// <summary>Number of one-shots still playing (diagnostics/tests).</summary>
        internal static int ActiveOneShotCount
        {
            get { return OneShots.Count; }
        }
    }
}
