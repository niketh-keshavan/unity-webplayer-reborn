// UnityEngine shim: AudioSource (time-based simulation; no output in M2).
using System;

namespace UnityEngine
{
    public partial class AudioSource
    {
        private AudioClip _clip;
        private float _volume = 1f;
        private float _pitch = 1f;
        private bool _loop;
        private bool _mute;
        private bool _playOnAwake = true;
        private bool _bypassEffects;
        private float _time;
        private float _minDistance = 1f;
        private float _maxDistance = 500f;
        private AudioRolloffMode _rolloffMode = AudioRolloffMode.Logarithmic;
        private int _priority = 128;

        private bool _playing;   // Play/PlayDelayed requested and not stopped
        private bool _paused;
        private float _delay;    // remaining PlayDelayed seconds

        public AudioSource()
        {
            AudioRuntime.Register(this);
        }

        public AudioClip clip
        {
            get { return _clip; }
            set { _clip = value; }
        }

        public float volume
        {
            get { return _volume; }
            set { _volume = Clamp01(value); }
        }

        public float pitch
        {
            get { return _pitch; }
            set { _pitch = value; }
        }

        public bool loop
        {
            get { return _loop; }
            set { _loop = value; }
        }

        public bool mute
        {
            get { return _mute; }
            set { _mute = value; }
        }

        public bool playOnAwake
        {
            get { return _playOnAwake; }
            set { _playOnAwake = value; }
        }

        public bool bypassEffects
        {
            get { return _bypassEffects; }
            set { _bypassEffects = value; }
        }

        public int priority
        {
            get { return _priority; }
            set { _priority = value < 0 ? 0 : (value > 256 ? 256 : value); }
        }

        public float minDistance
        {
            get { return _minDistance; }
            set { _minDistance = value; }
        }

        public float maxDistance
        {
            get { return _maxDistance; }
            set { _maxDistance = value; }
        }

        public AudioRolloffMode rolloffMode
        {
            get { return _rolloffMode; }
            set { _rolloffMode = value; }
        }

        public float time
        {
            get { return _time; }
            set
            {
                float len = _clip != null ? _clip.length : 0f;
                _time = Clamp(value, 0f, len);
            }
        }

        public bool isPlaying
        {
            get { return _playing && !_paused; }
        }

        public void Play()
        {
            StartPlayback(0f);
        }

        public void Play(ulong delay)
        {
            StartPlayback(delay > 0UL ? (float)delay / 44100f : 0f);
        }

        public void PlayDelayed(float delay)
        {
            StartPlayback(delay > 0f ? delay : 0f);
        }

        private void StartPlayback(float delaySeconds)
        {
            if (_clip == null) return;
            if (!_paused) _time = 0f;
            _paused = false;
            _playing = true;
            _delay = delaySeconds;
            AudioRuntime.Backend.Start(this);
        }

        public void PlayScheduled(double time)
        {
            StartPlayback(0f);
        }

        public void PlayOneShot(AudioClip clip, float volumeScale)
        {
            if (clip == null) return;
            AudioRuntime.PlayOneShot(clip, Clamp01(volumeScale) * _volume, this);
        }

        public void PlayOneShot(AudioClip clip)
        {
            PlayOneShot(clip, 1f);
        }

        public void Stop()
        {
            _playing = false;
            _paused = false;
            _time = 0f;
            _delay = 0f;
            AudioRuntime.Backend.Stop(this);
        }

        public void Pause()
        {
            if (!_playing) return;
            _paused = true;
            AudioRuntime.Backend.Pause(this);
        }

        public void UnPause()
        {
            if (!_playing) return;
            _paused = false;
            AudioRuntime.Backend.Resume(this);
        }

        /// <summary>Plays a clip at a world position with no source attached (static).</summary>
        public static void PlayClipAtPoint(AudioClip clip, Vector3 position, float volume)
        {
            if (clip == null) return;
            AudioRuntime.PlayOneShot(clip, Clamp01(volume), null, position);
        }

        public static void PlayClipAtPoint(AudioClip clip, Vector3 position)
        {
            PlayClipAtPoint(clip, position, 1f);
        }

        /// <summary>Advances this source by dt seconds (called from AudioRuntime.Tick).</summary>
        internal void Advance(float dt)
        {
            if (!_playing || _paused || dt <= 0f) return;

            if (_delay > 0f)
            {
                _delay -= dt;
                if (_delay > 0f) return;
                dt = -_delay;
                _delay = 0f;
            }

            if (_clip == null)
            {
                _playing = false;
                return;
            }

            float len = _clip.length;
            _time += dt * Math.Abs(_pitch);
            if (len <= 0f)
            {
                _playing = false;
                _time = 0f;
                return;
            }
            if (_time >= len)
            {
                if (_loop)
                {
                    _time = _time % len;
                }
                else
                {
                    _playing = false;
                    _time = 0f;
                    AudioRuntime.Backend.Stop(this);
                }
            }
        }

        private static float Clamp01(float v)
        {
            return v < 0f ? 0f : (v > 1f ? 1f : v);
        }

        private static float Clamp(float v, float lo, float hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }
    }
}
