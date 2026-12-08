using System;
using System.Collections.Generic;
using System.Numerics;
using Silk.NET.OpenAL;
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

        private readonly Dictionary<AudioClip, uint> _buffers = new Dictionary<AudioClip, uint>();
        private readonly Dictionary<AudioSource, uint> _sources = new Dictionary<AudioSource, uint>();
        private readonly List<uint> _oneShotSources = new List<uint>();

        public bool IsAvailable { get; }

        public OpenALAudioBackend()
        {
            try
            {
                _alc = ALContext.GetApi(true);
                _al = AL.GetApi(true);

                _device = _alc.OpenDevice(null);
                if (_device == null)
                {
                    CleanupContext();
                    IsAvailable = false;
                    return;
                }

                _context = _alc.CreateContext(_device, null);
                if (_context == null || !_alc.MakeContextCurrent(_context))
                {
                    CleanupContext();
                    IsAvailable = false;
                    return;
                }

                IsAvailable = true;
            }
            catch
            {
                CleanupContext();
                IsAvailable = false;
            }
        }

        public void Install()
        {
            AudioRuntime.Backend = this;
        }

        public void Start(AudioSource source)
        {
            if (!IsAvailable || _al == null || source == null || source.clip == null) return;

            uint alSource = GetOrCreateSource(source);
            uint buffer = GetOrCreateBuffer(source.clip);
            if (buffer == 0) return;

            _al.SetSourceProperty(alSource, SourceInteger.Buffer, (int)buffer);
            ApplySourceProperties(alSource, source);
            _al.SourcePlay(alSource);
        }

        public void Stop(AudioSource source)
        {
            if (!IsAvailable || _al == null || source == null) return;
            if (_sources.TryGetValue(source, out uint alSource))
            {
                _al.SourceStop(alSource);
            }
        }

        public void Pause(AudioSource source)
        {
            if (!IsAvailable || _al == null || source == null) return;
            if (_sources.TryGetValue(source, out uint alSource))
            {
                _al.SourcePause(alSource);
            }
        }

        public void PlayOneShot(AudioClip clip, float volume, UnityEngine.Vector3 position, bool hasPosition)
        {
            if (!IsAvailable || _al == null || clip == null) return;

            uint buffer = GetOrCreateBuffer(clip);
            if (buffer == 0) return;

            uint alSource = _al.GenSource();
            _al.SetSourceProperty(alSource, SourceInteger.Buffer, (int)buffer);
            _al.SetSourceProperty(alSource, SourceFloat.Gain, Math.Clamp(volume, 0f, 1f));
            _al.SetSourceProperty(alSource, SourceBoolean.Looping, false);
            if (hasPosition)
            {
                _al.SetSourceProperty(alSource, SourceBoolean.SourceRelative, false);
                _al.SetSourceProperty(alSource, SourceVector3.Position, new System.Numerics.Vector3(position.x, position.y, position.z));
            }
            else
            {
                _al.SetSourceProperty(alSource, SourceBoolean.SourceRelative, true);
                _al.SetSourceProperty(alSource, SourceVector3.Position, System.Numerics.Vector3.Zero);
            }

            _al.SourcePlay(alSource);
            _oneShotSources.Add(alSource);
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

            _al.SetListenerProperty(ListenerFloat.Gain, pause ? 0f : Math.Clamp(volume, 0f, 1f));
            _al.SetListenerProperty(ListenerVector3.Position, new System.Numerics.Vector3(position.x, position.y, position.z));

            float* orientation = stackalloc float[6];
            orientation[0] = forward.x;
            orientation[1] = forward.y;
            orientation[2] = forward.z;
            orientation[3] = up.x;
            orientation[4] = up.y;
            orientation[5] = up.z;
            _al.SetListenerProperty(ListenerFloatArray.Orientation, orientation);
        }

        public void Tick(float dt)
        {
            if (!IsAvailable || _al == null) return;

            for (int i = _oneShotSources.Count - 1; i >= 0; i--)
            {
                uint alSource = _oneShotSources[i];
                _al.GetSourceProperty(alSource, GetSourceInteger.SourceState, out int state);
                if (state == (int)SourceState.Stopped)
                {
                    _al.DeleteSource(alSource);
                    _oneShotSources.RemoveAt(i);
                }
            }
        }

        private uint GetOrCreateSource(AudioSource source)
        {
            if (_sources.TryGetValue(source, out uint existing))
                return existing;

            uint created = _al!.GenSource();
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

            short[] pcm16 = AudioDecoder.FloatToPcm16(raw);
            BufferFormat format = clip.channels == 1 ? BufferFormat.Mono16 : BufferFormat.Stereo16;

            uint buffer = _al!.GenBuffer();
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
                UnityEngine.Vector3 pos = source.transform.position;
                _al.SetSourceProperty(alSource, SourceVector3.Position, new System.Numerics.Vector3(pos.x, pos.y, pos.z));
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
                AudioRuntime.Backend = new NullAudioBackend();
            }

            if (IsAvailable && _al != null)
            {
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
