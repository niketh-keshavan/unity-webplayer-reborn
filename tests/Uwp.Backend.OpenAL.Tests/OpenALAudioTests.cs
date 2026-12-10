using System;
using System.Collections.Generic;
using System.IO;
using Uwp.Formats.Audio;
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
            public void Resume(AudioSource source) => Events.Add("Resume");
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
        public void DecodeWav_And_FloatToPcm16_ClampCorrectly()
        {
            byte[] payload = new byte[] { 0x00, 0x40, 0x00, 0xC0 }; // +16384, -16384
            byte[] wav = BuildWav(1, 1, 44100, 16, payload);

            DecodedAudio clip = AudioDecoder.Decode(wav);
            Assert.Equal(2, clip.Samples.Length);
            Assert.Equal(1, clip.Channels);
            Assert.Equal(44100, clip.SampleRate);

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
                Assert.Contains("Resume", fake.Events);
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

        /// <summary>Builds a RIFF/WAVE file with an arbitrary fmt chunk body (pad byte added when odd-sized).</summary>
        private static byte[] BuildWavWithFmtBody(byte[] fmtBody, byte[] payload)
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            bool oddFmt = (fmtBody.Length & 1) != 0;
            int fmtPadded = fmtBody.Length + (oddFmt ? 1 : 0);

            bw.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(4 + 8 + fmtPadded + 8 + payload.Length + (payload.Length & 1));
            bw.Write(System.Text.Encoding.ASCII.GetBytes("WAVE"));
            bw.Write(System.Text.Encoding.ASCII.GetBytes("fmt "));
            bw.Write(fmtBody.Length);
            bw.Write(fmtBody);
            if (oddFmt) bw.Write((byte)0);
            bw.Write(System.Text.Encoding.ASCII.GetBytes("data"));
            bw.Write(payload.Length);
            bw.Write(payload);
            bw.Flush();
            return ms.ToArray();
        }

        [Fact]
        public void DecodeWav_OddSizedFmtChunk_PadByteIsSkipped()
        {
            // 16-byte PCM fmt body plus one trailing byte makes the fmt chunk odd-sized (17).
            byte[] fmt = new byte[17];
            BitConverter.GetBytes((ushort)1).CopyTo(fmt, 0);     // PCM
            BitConverter.GetBytes((ushort)1).CopyTo(fmt, 2);     // mono
            BitConverter.GetBytes(8000).CopyTo(fmt, 4);          // sample rate
            BitConverter.GetBytes(16000).CopyTo(fmt, 8);         // byte rate
            BitConverter.GetBytes((ushort)2).CopyTo(fmt, 12);    // block align
            BitConverter.GetBytes((ushort)16).CopyTo(fmt, 14);   // bits per sample

            byte[] wav = BuildWavWithFmtBody(fmt, new byte[] { 0xFF, 0x7F, 0x00, 0x40 });
            DecodedAudio decoded = AudioDecoder.Decode(wav, AudioFormat.Wav);

            Assert.Equal(1, decoded.Channels);
            Assert.Equal(8000, decoded.SampleRate);
            Assert.Equal(2, decoded.Samples.Length);
            Assert.True(decoded.Samples[0] > 0.999f);
            Assert.Equal(0.5f, decoded.Samples[1], 4);
        }

        [Fact]
        public void FloatToPcm16_NaN_BecomesSilence()
        {
            short[] pcm = AudioDecoder.FloatToPcm16(new[] { float.NaN, 0.5f, float.NegativeInfinity });
            Assert.Equal(0, pcm[0]);
            Assert.Equal(16383, pcm[1]);
            Assert.Equal(-32767, pcm[2]);
        }

        [Fact]
        public void DownmixToStereo_FoldsEvenToLeftOddToRight_WithPowerNormalization()
        {
            // Quad frame: FL=0.5, FR=0.25, BL=0.5, BR=0.25 -> L = (0.5+0.5)/sqrt(2), R = (0.25+0.25)/sqrt(2)
            float[] quad = { 0.5f, 0.25f, 0.5f, 0.25f };
            float[] stereo = AudioDecoder.DownmixToStereo(quad, 4);
            Assert.Equal(2, stereo.Length);
            Assert.Equal(1f / MathF.Sqrt(2f), stereo[0], 4);
            Assert.Equal(0.5f / MathF.Sqrt(2f), stereo[1], 4);

            // Stereo passes through unchanged.
            float[] st = { 0.1f, -0.2f };
            Assert.Equal(st, AudioDecoder.DownmixToStereo(st, 2));

            // Mono duplicates to both sides.
            Assert.Equal(new[] { 0.3f, 0.3f }, AudioDecoder.DownmixToStereo(new[] { 0.3f }, 1));
        }

        [Fact]
        public void DownmixToStereo_SixChannel_ProducesTwoOutputsPerFrame()
        {
            float[] six = new float[6 * 3];
            for (int i = 0; i < six.Length; i++) six[i] = 0.1f;
            float[] stereo = AudioDecoder.DownmixToStereo(six, 6);
            Assert.Equal(3 * 2, stereo.Length);
        }

        [Fact]
        public void OpenALCoordinates_ReflectsZForPositionAndDirection()
        {
            System.Numerics.Vector3 pos = OpenALCoordinates.ToOpenAL(new Vector3(1f, 2f, 3f));
            Assert.Equal(1f, pos.X);
            Assert.Equal(2f, pos.Y);
            Assert.Equal(-3f, pos.Z);

            // Unity forward (+Z) must become OpenAL forward (-Z).
            System.Numerics.Vector3 fwd = OpenALCoordinates.ToOpenAL(Vector3.forward);
            Assert.Equal(-1f, fwd.Z);
        }

        /// <summary>Builds N silent MPEG-1 Layer III 128kbps 44.1kHz stereo frames (417 bytes each).</summary>
        private static byte[] BuildSilentMp3(int frames)
        {
            var bytes = new List<byte>();
            for (int i = 0; i < frames; i++)
            {
                bytes.AddRange(new byte[] { 0xFF, 0xFB, 0x90, 0x00 });
                bytes.AddRange(new byte[417 - 4]);
            }
            return bytes.ToArray();
        }

        [Fact]
        public void DecodeMp3_DoesNotDisposeCallerStream()
        {
            using var ms = new MemoryStream(BuildSilentMp3(8));
            DecodedAudio decoded = AudioDecoder.Decode(ms, AudioFormat.Mp3);

            Assert.Equal(2, decoded.Channels);
            Assert.Equal(44100, decoded.SampleRate);
            Assert.True(decoded.Samples.Length > 0);

            // Caller's stream must still be open and usable.
            ms.Position = 0;
            Assert.True(ms.CanRead);
        }

        [Fact]
        public void Dispose_RestoresBackendInstalledBeforeOpenAL()
        {
            IAudioBackend original = AudioRuntime.Backend;
            var prior = new FakeAudioBackend();
            try
            {
                AudioRuntime.Backend = prior;
                var backend = new OpenALAudioBackend();
                backend.Install();
                Assert.Same(backend, AudioRuntime.Backend);

                backend.Dispose();

                Assert.Same(prior, AudioRuntime.Backend);
            }
            finally
            {
                AudioRuntime.Backend = original;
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
