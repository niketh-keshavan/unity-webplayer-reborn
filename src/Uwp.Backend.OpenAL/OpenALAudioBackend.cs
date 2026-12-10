using System;
using System.Collections.Generic;
using Silk.NET.OpenAL;
using Uwp.Formats.Audio;
using UnityEngine;

namespace Uwp.Backend.OpenAL
{
    public sealed unsafe class OpenALAudioBackend : IAudioBackend, IDisposable
    {
        private ALContext? _alc;
        private AL? _al;
        private Device* _device;
        private Context* _context;
        private bool _disposed;
        private IAudioBackend? _previousBackend;

        private readonly Dictionary<AudioClip, uint> _buffers = new Dictionary<AudioClip, uint>();
        private readonly Dictionary<AudioSource, uint> _sources = new Dictionary<AudioSource, uint>();
        private readonly List<uint> _oneShotSources = new List<uint>();

        // Sources to start or resume once global listener pause is lifted.
        private readonly HashSet<uint> _pendingResume = new HashSet<uint>();
        private bool _globalPaused;

        private readonly Action<string>? _trace;
        private int _voicesStarted;

        public bool IsAvailable { get; }
        public string? FailureReason { get; }

        public OpenALAudioBackend() : this(null) { }

        public OpenALAudioBackend(Action<string>? trace)
        {
            _trace = trace;
            try
            {
                _alc = ALContext.GetApi(true);
                _al = AL.GetApi(true);

                _device = _alc.OpenDevice(null);
                if (_device == null)
                {
                    FailureReason = "could not open the default OpenAL device";
                    CleanupContext();
                    return;
                }

                _context = _alc.CreateContext(_device, null);
                if (_context == null || !_alc.MakeContextCurrent(_context))
                {
                    FailureReason = "could not create or activate an OpenAL context";
                    CleanupContext();
                    return;
                }

                IsAvailable = true;
            }
            catch (Exception ex)
            {
                FailureReason = $"{ex.GetType().Name}: {ex.Message}";
                CleanupContext();
            }
        }

        public void Install()
        {
            _previousBackend = AudioRuntime.Backend;
            AudioRuntime.Backend = this;
        }

        public void Start(AudioSource source)
        {
            if (!IsAvailable || _al == null || source == null || source.clip == null) return;

            uint buffer = GetOrCreateBuffer(source.clip);
            if (buffer == 0) return;
            uint alSource = GetOrCreateSource(source);
            if (alSource == 0) return;

            // Fresh start only (resume goes through Resume). Stop first: OpenAL rejects buffer changes on playing/paused sources.
            _al!.SourceStop(alSource);
            _pendingResume.Remove(alSource);
            _al.SetSourceProperty(alSource, SourceInteger.Buffer, (int)buffer);
            ApplySourceProperties(alSource, source);

            if (_globalPaused) _pendingResume.Add(alSource);
            else PlayVoice(alSource, source.clip.name);
        }

        /// <summary>Continues a paused source from its current offset without rebinding its buffer.</summary>
        public void Resume(AudioSource source)
        {
            if (!IsAvailable || _al == null || source == null) return;
            if (!_sources.TryGetValue(source, out uint alSource) || alSource == 0) return;

            ApplySourceProperties(alSource, source);
            if (GetState(alSource) != SourceState.Paused) return;

            if (_globalPaused) _pendingResume.Add(alSource);
            else _al.SourcePlay(alSource);
        }

        public void Stop(AudioSource source)
        {
            if (!IsAvailable || _al == null || source == null) return;
            if (_sources.TryGetValue(source, out uint alSource))
            {
                _pendingResume.Remove(alSource);
                _al.SourceStop(alSource);
            }
        }

        public void Pause(AudioSource source)
        {
            if (!IsAvailable || _al == null || source == null) return;
            if (_sources.TryGetValue(source, out uint alSource))
            {
                _pendingResume.Remove(alSource);
                _al.SourcePause(alSource);
            }
        }

        public void PlayOneShot(AudioClip clip, float volume, UnityEngine.Vector3 position, bool hasPosition)
        {
            if (!IsAvailable || _al == null || clip == null) return;

            uint buffer = GetOrCreateBuffer(clip);
            if (buffer == 0) return;

            uint alSource = _al.GenSource();
            if (alSource == 0) return; // voice limit reached or allocation failed

            _al.SetSourceProperty(alSource, SourceInteger.Buffer, (int)buffer);
            _al.SetSourceProperty(alSource, SourceFloat.Gain, Math.Clamp(volume, 0f, 1f));
            _al.SetSourceProperty(alSource, SourceBoolean.Looping, false);
            if (hasPosition)
            {
                _al.SetSourceProperty(alSource, SourceBoolean.SourceRelative, false);
                _al.SetSourceProperty(alSource, SourceVector3.Position, OpenALCoordinates.ToOpenAL(position));
            }
            else
            {
                _al.SetSourceProperty(alSource, SourceBoolean.SourceRelative, true);
                _al.SetSourceProperty(alSource, SourceVector3.Position, System.Numerics.Vector3.Zero);
            }

            _oneShotSources.Add(alSource);
            if (_globalPaused) _pendingResume.Add(alSource);
            else PlayVoice(alSource, clip.name);
        }

        public void UpdateSource(AudioSource source)
        {
            if (!IsAvailable || _al == null || source == null) return;
            if (_sources.TryGetValue(source, out uint alSource))
            {
                ApplySourceProperties(alSource, source);
            }
        }

        public void UpdateListener(UnityEngine.Vector3 position, UnityEngine.Vector3 forward, UnityEngine.Vector3 up, float volume, bool pause)
        {
            if (!IsAvailable || _al == null) return;

            _al.SetListenerProperty(ListenerFloat.Gain, Math.Clamp(volume, 0f, 1f));
            _al.SetListenerProperty(ListenerVector3.Position, OpenALCoordinates.ToOpenAL(position));

            System.Numerics.Vector3 fwd = OpenALCoordinates.ToOpenAL(forward);
            System.Numerics.Vector3 upVec = OpenALCoordinates.ToOpenAL(up);
            float* orientation = stackalloc float[6];
            orientation[0] = fwd.X;
            orientation[1] = fwd.Y;
            orientation[2] = fwd.Z;
            orientation[3] = upVec.X;
            orientation[4] = upVec.Y;
            orientation[5] = upVec.Z;
            _al.SetListenerProperty(ListenerFloatArray.Orientation, orientation);

            SetGlobalPause(pause);
        }

        public void Tick(float dt)
        {
            if (!IsAvailable || _al == null) return;

            for (int i = _oneShotSources.Count - 1; i >= 0; i--)
            {
                uint alSource = _oneShotSources[i];
                if (GetState(alSource) == SourceState.Stopped)
                {
                    _pendingResume.Remove(alSource);
                    _al.DeleteSource(alSource);
                    _oneShotSources.RemoveAt(i);
                }
            }

            if (_trace is not null)
            {
                int playing = 0;
                foreach (uint source in _sources.Values)
                    if (GetState(source) == SourceState.Playing) playing++;
                foreach (uint source in _oneShotSources)
                    if (GetState(source) == SourceState.Playing) playing++;
                _trace($"frame {Time.frameCount}: OpenAL voices playing={playing}, started={_voicesStarted} total");
            }
        }

        private void PlayVoice(uint alSource, string clip)
        {
            _al!.SourcePlay(alSource);
            if (_trace is not null && GetState(alSource) == SourceState.Playing)
            {
                _voicesStarted++;
                _trace($"frame {Time.frameCount}: started clip '{clip}'");
            }
        }

        private SourceState GetState(uint alSource)
        {
            _al!.GetSourceProperty(alSource, GetSourceInteger.SourceState, out int state);
            return (SourceState)state;
        }

        /// <summary>Pauses playing sources (freezing their offsets) on pause, and restarts them on unpause.</summary>
        private void SetGlobalPause(bool pause)
        {
            if (pause == _globalPaused) return;
            _globalPaused = pause;

            if (pause)
            {
                var all = new List<uint>(_sources.Values);
                all.AddRange(_oneShotSources);
                foreach (uint s in all)
                {
                    if (GetState(s) == SourceState.Playing)
                    {
                        _al!.SourcePause(s);
                        _pendingResume.Add(s);
                    }
                }
            }
            else
            {
                foreach (uint s in _pendingResume)
                {
                    if (GetState(s) != SourceState.Playing) _al!.SourcePlay(s);
                }
                _pendingResume.Clear();
            }
        }

        private uint GetOrCreateSource(AudioSource source)
        {
            if (_sources.TryGetValue(source, out uint existing))
                return existing;

            uint created = _al!.GenSource();
            if (created == 0) return 0; // voice limit reached or allocation failed
            _sources[source] = created;
            return created;
        }

        private uint GetOrCreateBuffer(AudioClip clip)
        {
            if (_buffers.TryGetValue(clip, out uint existing))
                return existing;

            float[] raw = clip.RawData;
            if (raw == null || raw.Length == 0)
                return 0;

            int channels = clip.channels;
            if (channels > 2)
            {
                raw = AudioDecoder.DownmixToStereo(raw, channels);
                channels = 2;
            }

            short[] pcm16 = AudioDecoder.FloatToPcm16(raw);
            BufferFormat format = channels == 1 ? BufferFormat.Mono16 : BufferFormat.Stereo16;

            uint buffer = _al!.GenBuffer();
            if (buffer == 0) return 0;
            fixed (short* ptr = pcm16)
            {
                _al.BufferData(buffer, format, ptr, pcm16.Length * sizeof(short), clip.frequency);
            }

            _buffers[clip] = buffer;
            return buffer;
        }

        private void ApplySourceProperties(uint alSource, AudioSource source)
        {
            float gain = source.mute ? 0f : Math.Clamp(source.volume, 0f, 1f);
            _al!.SetSourceProperty(alSource, SourceFloat.Gain, gain);
            _al.SetSourceProperty(alSource, SourceFloat.Pitch, Math.Max(0.01f, Math.Abs(source.pitch)));
            _al.SetSourceProperty(alSource, SourceBoolean.Looping, source.loop);
            _al.SetSourceProperty(alSource, SourceFloat.ReferenceDistance, Math.Max(0.01f, source.minDistance));
            _al.SetSourceProperty(alSource, SourceFloat.MaxDistance, Math.Max(source.minDistance, source.maxDistance));

            if (source.transform != null)
            {
                _al.SetSourceProperty(alSource, SourceVector3.Position, OpenALCoordinates.ToOpenAL(source.transform.position));
            }
        }

        private void CleanupContext()
        {
            if (_alc != null)
            {
                if (_context != null)
                {
                    _alc.MakeContextCurrent(null);
                    _alc.DestroyContext(_context);
                    _context = null;
                }
                if (_device != null)
                {
                    _alc.CloseDevice(_device);
                    _device = null;
                }
                _alc.Dispose();
                _alc = null;
            }
            if (_al != null)
            {
                _al.Dispose();
                _al = null;
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;

            if (AudioRuntime.Backend == this)
            {
                AudioRuntime.Backend = _previousBackend ?? new NullAudioBackend();
            }

            if (IsAvailable && _al != null)
            {
                // AL objects belong to this context; make it current so deletes succeed from any thread.
                if (_alc != null && _context != null)
                {
                    _alc.MakeContextCurrent(_context);
                }

                foreach (uint s in _sources.Values)
                {
                    _al.SourceStop(s);
                    _al.DeleteSource(s);
                }
                _sources.Clear();

                foreach (uint s in _oneShotSources)
                {
                    _al.SourceStop(s);
                    _al.DeleteSource(s);
                }
                _oneShotSources.Clear();
                _pendingResume.Clear();

                foreach (uint b in _buffers.Values)
                {
                    _al.DeleteBuffer(b);
                }
                _buffers.Clear();
            }

            CleanupContext();
        }
    }
}
