using System;
using System.Collections.Generic;
using System.IO;
using NLayer;
using NVorbis;
using UnityEngine;

namespace Uwp.Backend.OpenAL
{
    public enum AudioFormat
    {
        Auto = 0,
        Wav = 1,
        OggVorbis = 2,
        Mp3 = 3
    }

    public sealed class DecodedAudio
    {
        public float[] Samples { get; }
        public int Channels { get; }
        public int SampleRate { get; }

        public DecodedAudio(float[] samples, int channels, int sampleRate)
        {
            Samples = samples ?? throw new ArgumentNullException(nameof(samples));
            if (channels < 1) throw new ArgumentOutOfRangeException(nameof(channels));
            if (sampleRate < 1) throw new ArgumentOutOfRangeException(nameof(sampleRate));
            Channels = channels;
            SampleRate = sampleRate;
        }
    }

    public static class AudioDecoder
    {
        public static DecodedAudio Decode(byte[] data, AudioFormat format = AudioFormat.Auto)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));
            using var ms = new MemoryStream(data, writable: false);
            return Decode(ms, format);
        }

        public static DecodedAudio Decode(Stream stream, AudioFormat format = AudioFormat.Auto)
        {
            if (stream == null) throw new ArgumentNullException(nameof(stream));

            if (format == AudioFormat.Auto)
            {
                format = DetectFormat(stream);
            }

            return format switch
            {
                AudioFormat.Wav => DecodeWav(stream),
                AudioFormat.OggVorbis => DecodeOggVorbis(stream),
                AudioFormat.Mp3 => DecodeMp3(stream),
                _ => throw new NotSupportedException($"Unsupported or unrecognized audio format: {format}")
            };
        }

        public static AudioClip DecodeToClip(string name, byte[] data, AudioFormat format = AudioFormat.Auto)
        {
            DecodedAudio decoded = Decode(data, format);
            return AudioClip.CreateFromSamples(name ?? string.Empty, decoded.Samples, decoded.Channels, decoded.SampleRate);
        }

        public static short[] FloatToPcm16(float[] samples)
        {
            if (samples == null) throw new ArgumentNullException(nameof(samples));
            var pcm = new short[samples.Length];
            for (int i = 0; i < samples.Length; i++)
            {
                float s = samples[i];
                if (float.IsNaN(s)) s = 0f; // NaN has no defined int conversion; treat as silence
                else if (s > 1f) s = 1f;
                else if (s < -1f) s = -1f;
                pcm[i] = (short)(s * 32767f);
            }
            return pcm;
        }

        public static AudioFormat DetectFormat(Stream stream)
        {
            if (!stream.CanSeek)
                throw new ArgumentException("Stream must be seekable for format auto-detection.", nameof(stream));

            long pos = stream.Position;
            Span<byte> header = stackalloc byte[12];
            int read = stream.Read(header);
            stream.Position = pos;

            if (read >= 12 &&
                header[0] == (byte)'R' && header[1] == (byte)'I' && header[2] == (byte)'F' && header[3] == (byte)'F' &&
                header[8] == (byte)'W' && header[9] == (byte)'A' && header[10] == (byte)'V' && header[11] == (byte)'E')
            {
                return AudioFormat.Wav;
            }

            if (read >= 4 &&
                header[0] == (byte)'O' && header[1] == (byte)'g' && header[2] == (byte)'g' && header[3] == (byte)'S')
            {
                return AudioFormat.OggVorbis;
            }

            if (read >= 3 && header[0] == (byte)'I' && header[1] == (byte)'D' && header[2] == (byte)'3')
            {
                return AudioFormat.Mp3;
            }

            if (read >= 2 && header[0] == 0xFF && (header[1] & 0xE0) == 0xE0)
            {
                return AudioFormat.Mp3;
            }

            throw new NotSupportedException("Unable to detect audio format from stream header.");
        }

        public static DecodedAudio DecodeWav(Stream stream)
        {
            using var reader = new BinaryReader(stream, System.Text.Encoding.ASCII, leaveOpen: true);

            string riff = new string(reader.ReadChars(4));
            if (riff != "RIFF") throw new InvalidDataException("Invalid WAV: missing RIFF header.");
            reader.ReadInt32(); // file size
            string wave = new string(reader.ReadChars(4));
            if (wave != "WAVE") throw new InvalidDataException("Invalid WAV: missing WAVE header.");

            ushort audioFormat = 0;
            ushort channels = 0;
            int sampleRate = 0;
            ushort bitsPerSample = 0;
            byte[]? pcmData = null;

            while (stream.Position + 8 <= stream.Length)
            {
                string chunkId = new string(reader.ReadChars(4));
                int chunkSize = reader.ReadInt32();
                if (chunkSize < 0) throw new InvalidDataException("Invalid WAV chunk size.");

                if (chunkId == "fmt ")
                {
                    if (chunkSize < 16) throw new InvalidDataException("Invalid WAV fmt chunk.");
                    audioFormat = reader.ReadUInt16();
                    channels = reader.ReadUInt16();
                    sampleRate = reader.ReadInt32();
                    reader.ReadInt32(); // byteRate
                    reader.ReadUInt16(); // blockAlign
                    bitsPerSample = reader.ReadUInt16();
                    if (chunkSize > 16)
                    {
                        reader.ReadBytes(chunkSize - 16);
                    }
                    if ((chunkSize & 1) != 0 && stream.Position < stream.Length)
                    {
                        reader.ReadByte(); // RIFF pad byte for odd-sized chunks
                    }
                }
                else if (chunkId == "data")
                {
                    pcmData = reader.ReadBytes(chunkSize);
                    break;
                }
                else
                {
                    long skip = chunkSize + (chunkSize & 1);
                    if (stream.Position + skip > stream.Length) break;
                    stream.Position += skip;
                }
            }

            if (pcmData == null || channels == 0 || sampleRate <= 0)
                throw new InvalidDataException("Invalid WAV: missing fmt or data chunk.");

            float[] samples = ConvertWavPcmToFloat(pcmData, audioFormat, bitsPerSample);
            return new DecodedAudio(samples, channels, sampleRate);
        }

        private static float[] ConvertWavPcmToFloat(byte[] data, ushort audioFormat, ushort bitsPerSample)
        {
            // 1 = PCM, 3 = IEEE Float
            if (audioFormat == 3 && bitsPerSample == 32)
            {
                int count = data.Length / 4;
                var samples = new float[count];
                Buffer.BlockCopy(data, 0, samples, 0, count * 4);
                return samples;
            }

            if (audioFormat != 1)
                throw new NotSupportedException($"Unsupported WAV audio format tag: {audioFormat}");

            switch (bitsPerSample)
            {
                case 8:
                {
                    var samples = new float[data.Length];
                    for (int i = 0; i < data.Length; i++)
                    {
                        samples[i] = (data[i] - 128) / 128f;
                    }
                    return samples;
                }
                case 16:
                {
                    int count = data.Length / 2;
                    var samples = new float[count];
                    for (int i = 0; i < count; i++)
                    {
                        short s = (short)(data[i * 2] | (data[i * 2 + 1] << 8));
                        samples[i] = s / 32768f;
                    }
                    return samples;
                }
                case 24:
                {
                    int count = data.Length / 3;
                    var samples = new float[count];
                    for (int i = 0; i < count; i++)
                    {
                        int b0 = data[i * 3];
                        int b1 = data[i * 3 + 1];
                        int b2 = (sbyte)data[i * 3 + 2];
                        int val = b0 | (b1 << 8) | (b2 << 16);
                        samples[i] = val / 8388608f;
                    }
                    return samples;
                }
                case 32:
                {
                    int count = data.Length / 4;
                    var samples = new float[count];
                    for (int i = 0; i < count; i++)
                    {
                        int val = data[i * 4] | (data[i * 4 + 1] << 8) | (data[i * 4 + 2] << 16) | (data[i * 4 + 3] << 24);
                        samples[i] = val / 2147483648f;
                    }
                    return samples;
                }
                default:
                    throw new NotSupportedException($"Unsupported WAV bits per sample: {bitsPerSample}");
            }
        }

        public static DecodedAudio DecodeOggVorbis(Stream stream)
        {
            using var vorbis = new VorbisReader(stream, closeOnDispose: false);
            int channels = vorbis.Channels;
            int sampleRate = vorbis.SampleRate;
            var allSamples = new List<float>();
            var buffer = new float[4096 * channels];
            int read;
            while ((read = vorbis.ReadSamples(buffer, 0, buffer.Length)) > 0)
            {
                for (int i = 0; i < read; i++)
                {
                    allSamples.Add(buffer[i]);
                }
            }
            return new DecodedAudio(allSamples.ToArray(), channels, sampleRate);
        }

        public static DecodedAudio DecodeMp3(Stream stream)
        {
            // NLayer's MpegFile disposes the stream it wraps; keep the caller's stream open.
            using var mpeg = new MpegFile(new NonClosingStream(stream));
            int channels = mpeg.Channels;
            int sampleRate = mpeg.SampleRate;
            var allSamples = new List<float>();
            var buffer = new float[4096 * channels];
            int read;
            while ((read = mpeg.ReadSamples(buffer, 0, buffer.Length)) > 0)
            {
                for (int i = 0; i < read; i++)
                {
                    allSamples.Add(buffer[i]);
                }
            }
            return new DecodedAudio(allSamples.ToArray(), channels, sampleRate);
        }

        /// <summary>
        /// Downmixes interleaved samples to stereo. Channels fold by index parity (even to left, odd to right)
        /// with power-preserving normalization (1/sqrt(n) per side). Clip channel layout is not tracked, so this
        /// is a generic fold-down, not a layout-aware mix.
        /// </summary>
        public static float[] DownmixToStereo(float[] interleaved, int channels)
        {
            if (interleaved == null) throw new ArgumentNullException(nameof(interleaved));
            if (channels < 1) throw new ArgumentOutOfRangeException(nameof(channels));

            if (channels == 1)
            {
                var dup = new float[interleaved.Length * 2];
                for (int i = 0; i < interleaved.Length; i++)
                {
                    dup[i * 2] = interleaved[i];
                    dup[i * 2 + 1] = interleaved[i];
                }
                return dup;
            }
            if (channels == 2) return (float[])interleaved.Clone();

            int frames = interleaved.Length / channels;
            float leftGain = 1f / (float)Math.Sqrt((channels + 1) / 2);
            float rightGain = 1f / (float)Math.Sqrt(channels / 2);

            var stereo = new float[frames * 2];
            for (int f = 0; f < frames; f++)
            {
                float left = 0f;
                float right = 0f;
                int baseIndex = f * channels;
                for (int c = 0; c < channels; c++)
                {
                    if ((c & 1) == 0) left += interleaved[baseIndex + c];
                    else right += interleaved[baseIndex + c];
                }
                stereo[f * 2] = left * leftGain;
                stereo[f * 2 + 1] = right * rightGain;
            }
            return stereo;
        }

        /// <summary>Forwards to an inner stream but ignores Dispose, so the caller's stream stays open.</summary>
        private sealed class NonClosingStream : Stream
        {
            private readonly Stream _inner;

            public NonClosingStream(Stream inner)
            {
                _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            }

            public override bool CanRead => _inner.CanRead;
            public override bool CanSeek => _inner.CanSeek;
            public override bool CanWrite => _inner.CanWrite;
            public override long Length => _inner.Length;

            public override long Position
            {
                get => _inner.Position;
                set => _inner.Position = value;
            }

            public override void Flush() => _inner.Flush();
            public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
            public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
            public override void SetLength(long value) => _inner.SetLength(value);
            public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);

            protected override void Dispose(bool disposing)
            {
                // Intentionally does not dispose the inner stream.
            }
        }
    }
}
