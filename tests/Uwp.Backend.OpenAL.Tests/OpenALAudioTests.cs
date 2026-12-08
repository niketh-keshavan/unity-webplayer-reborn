using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Xunit;

namespace Uwp.Backend.OpenAL.Tests
{
    public class OpenALAudioTests
    {
        private sealed class FakeAudioBackend : IAudioBackend
        {
            public readonly List<string> Events = new List<string>();
            public Vector3 LastListenerPosition;
            public Vector3 LastListenerForward;
            public Vector3 LastListenerUp;
            public float LastListenerVolume;
            public bool LastListenerPause;

            public void Start(AudioSource source) => Events.Add($"Start:{source.clip?.samples}");
            public void Stop(AudioSource source) => Events.Add("Stop");
            public void Pause(AudioSource source) => Events.Add("Pause");
            public void PlayOneShot(AudioClip clip, float volume, Vector3 position, bool hasPosition)
                => Events.Add($"PlayOneShot:{volume:F2}:pos={hasPosition}");
            public void UpdateSource(AudioSource source) => Events.Add($"UpdateSource:{source.volume:F2}");
            public void UpdateListener(Vector3 position, Vector3 forward, UnityEngine.Vector3 up, float volume, bool pause)
            {
                LastListenerPosition = position;
                LastListenerForward = forward;
                LastListenerUp = up;
                LastListenerVolume = volume;
                LastListenerPause = pause;
            }
            public void Tick(float dt) => Events.Add($"Tick:{dt:F2}");
        }

        private static byte[] BuildWav(ushort audioFormat, ushort channels, int sampleRate, ushort bitsPerSample, byte[] payload)
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            int byteRate = sampleRate * channels * (bitsPerSample / 8);
            ushort blockAlign = (ushort)(channels * (bitsPerSample / 8));

            bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(36 + payload.Length);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
            bw.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
            bw.Write(16);
            bw.Write(audioFormat);
            bw.Write(channels);
            bw.Write(sampleRate);
            bw.Write(byteRate);
            bw.Write(blockAlign);
            bw.Write(bitsPerSample);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            bw.Write(payload.Length);
            bw.Write(payload);
            bw.Flush();
            return ms.ToArray();
        }

        [Fact]
        public void DecodeWav_Pcm16_Mono_DecodesNormalizedSamples()
        {
            byte[] payload = new byte[]
            {
                0x00, 0x00,       // 0
                0xFF, 0x7F,       // +32767
                0x00, 0x80        // -32768
            };
            byte[] wav = BuildWav(1, 1, 44100, 16, payload);

            DecodedAudio decoded = AudioDecoder.Decode(wav);
            Assert.Equal(1, decoded.Channels);
            Assert.Equal(44100, decoded.SampleRate);
            Assert.Equal(3, decoded.Samples.Length);
            Assert.Equal(0f, decoded.Samples[0], 4);
            Assert.True(decoded.Samples[1] > 0.999f);
            Assert.Equal(-1f, decoded.Samples[2], 4);
        }

        [Fact]
        public void DecodeWav_Pcm8_And_IeeeFloat32_DecodeCorrectly()
        {
            // 8-bit unsigned: 128 = 0.0, 255 ~= +0.992, 0 = -1.0
            byte[] wav8 = BuildWav(1, 1, 22050, 8, new byte[] { 128, 255, 0 });
            DecodedAudio d8 = AudioDecoder.Decode(wav8);
            Assert.Equal(22050, d8.SampleRate);
            Assert.Equal(0f, d8.Samples[0], 4);
            Assert.True(d8.Samples[1] > 0.99f);
            Assert.Equal(-1f, d8.Samples[2], 4);

            // 32-bit IEEE float
            float[] floats = new[] { 0.5f, -0.25f };
            byte[] floatBytes = new byte[8];
            Buffer.BlockCopy(floats, 0, floatBytes, 0, 8);
            byte[] wavF = BuildWav(3, 2, 48000, 32, floatBytes);
            DecodedAudio dF = AudioDecoder.Decode(wavF);
            Assert.Equal(2, dF.Channels);
            Assert.Equal(48000, dF.SampleRate);
            Assert.Equal(0.5f, dF.Samples[0], 5);
            Assert.Equal(-0.25f, dF.Samples[1], 5);
        }

        [Fact]
        public void DecodeToClip_And_FloatToPcm16_ClampCorrectly()
        {
            byte[] payload = new byte[] { 0x00, 0x40, 0x00, 0xC0 }; // +16384, -16384
            byte[] wav = BuildWav(1, 1, 44100, 16, payload);

            AudioClip clip = AudioDecoder.DecodeToClip("test", wav);
            Assert.Equal(2, clip.samples);
            Assert.Equal(1, clip.channels);
            Assert.Equal(44100, clip.frequency);

            short[] pcm = AudioDecoder.FloatToPcm16(new[] { 2.0f, -2.0f, 0f });
            Assert.Equal(32767, pcm[0]);
            Assert.Equal(-32767, pcm[1]);
            Assert.Equal(0, pcm[2]);
        }

        [Fact]
        public void AudioSource_And_AudioListener_DispatchToBackend()
        {
            var fake = new FakeAudioBackend();
            IAudioBackend prev = AudioRuntime.Backend;
            AudioRuntime.Backend = fake;
            try
            {
                var listenerGo = new GameObject("Listener");
                listenerGo.transform.position = new Vector3(1f, 2f, 3f);
                listenerGo.AddComponent<AudioListener>();
                AudioListener.volume = 0.75f;

                var srcGo = new GameObject("Source");
                AudioSource src = srcGo.AddComponent<AudioSource>();
                src.clip = AudioClip.Create("beep", 4410, 1, 44100, false);
                src.volume = 0.6f;

                src.Play();
                AudioRuntime.Tick(0.05f);
                src.Pause();
                src.UnPause();
                src.Stop();
                src.PlayOneShot(src.clip, 0.5f);

                Assert.Contains("Start:4410", fake.Events);
                Assert.Contains("UpdateSource:0.60", fake.Events);
                Assert.Contains("Pause", fake.Events);
                Assert.Contains("Stop", fake.Events);
                Assert.Contains("PlayOneShot:0.30:pos=False", fake.Events);
                Assert.Equal(new Vector3(1f, 2f, 3f), fake.LastListenerPosition);
                Assert.Equal(0.75f, fake.LastListenerVolume, 3);
            }
            finally
            {
                AudioRuntime.Backend = prev;
                AudioListener.volume = 1f;
            }
        }

        [SkippableFact]
        public void OpenALBackend_PlaysClipWhenDeviceAvailable()
        {
            using var backend = new OpenALAudioBackend();
            Skip.IfNot(backend.IsAvailable, "No OpenAL audio device available in this environment.");

            backend.Install();
            var go = new GameObject("ALSource");
            AudioSource src = go.AddComponent<AudioSource>();
            src.clip = AudioClip.Create("silence", 2205, 1, 44100, false);
            src.Play();
            AudioRuntime.Tick(0.02f);
            src.Stop();
        }
    }
}
