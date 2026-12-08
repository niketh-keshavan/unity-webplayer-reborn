// PNG decoder for Texture2D.LoadImage (8-bit, non-interlaced; gray, gray+alpha, RGB, RGBA, palette).
// Built from the public PNG specification (chunk layout + scanline filters). Uses System.IO.Compression for zlib.

using System;
using System.IO;
using System.IO.Compression;

namespace UnityEngine
{
    internal static class PngDecoder
    {
        private static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };

        /// <summary>Decodes to row-major Colors, top row first (PNG order).</summary>
        internal static bool TryDecode(byte[] data, out int width, out int height, out Color[] pixels)
        {
            width = 0; height = 0; pixels = null;
            if (data == null || data.Length < 8) return false;
            for (int i = 0; i < Signature.Length; i++)
                if (data[i] != Signature[i]) return false;

            int pos = 8;
            int bitDepth = 0, colorType = 0, interlace = 0;
            byte[] palette = null;
            MemoryStream idat = new MemoryStream();
            bool sawHeader = false;

            while (pos + 8 <= data.Length)
            {
                int length = ReadBE32(data, pos);
                string type = System.Text.Encoding.ASCII.GetString(data, pos + 4, 4);
                int body = pos + 8;
                if (length < 0 || body + length > data.Length) return false;

                if (type == "IHDR")
                {
                    if (length < 13) return false;
                    width = ReadBE32(data, body);
                    height = ReadBE32(data, body + 4);
                    bitDepth = data[body + 8];
                    colorType = data[body + 9];
                    interlace = data[body + 12];
                    sawHeader = true;
                }
                else if (type == "PLTE")
                {
                    palette = new byte[length];
                    Array.Copy(data, body, palette, 0, length);
                }
                else if (type == "IDAT")
                {
                    idat.Write(data, body, length);
                }
                else if (type == "IEND")
                {
                    break;
                }
                pos = body + length + 4; // skip CRC
            }

            if (!sawHeader || width <= 0 || height <= 0) return false;
            if (bitDepth != 8 || interlace != 0) return false;

            int channels;
            switch (colorType)
            {
                case 0: channels = 1; break;   // gray
                case 2: channels = 3; break;   // RGB
                case 3: channels = 1; break;   // palette index
                case 4: channels = 2; break;   // gray + alpha
                case 6: channels = 4; break;   // RGBA
                default: return false;
            }
            if (colorType == 3 && palette == null) return false;

            byte[] raw;
            try
            {
                idat.Position = 0;
                using (ZLibStream z = new ZLibStream(idat, CompressionMode.Decompress))
                using (MemoryStream output = new MemoryStream())
                {
                    z.CopyTo(output);
                    raw = output.ToArray();
                }
            }
            catch (InvalidDataException)
            {
                return false;
            }

            int stride = width * channels;
            if (raw.Length < height * (stride + 1)) return false;

            byte[] recon = new byte[height * stride];
            for (int y = 0; y < height; y++)
            {
                int rowStart = y * (stride + 1);
                byte filter = raw[rowStart];
                for (int x = 0; x < stride; x++)
                {
                    int cur = raw[rowStart + 1 + x];
                    int a = x >= channels ? recon[y * stride + x - channels] : 0;
                    int b = y > 0 ? recon[(y - 1) * stride + x] : 0;
                    int c = (x >= channels && y > 0) ? recon[(y - 1) * stride + x - channels] : 0;
                    int value;
                    switch (filter)
                    {
                        case 0: value = cur; break;
                        case 1: value = cur + a; break;
                        case 2: value = cur + b; break;
                        case 3: value = cur + ((a + b) >> 1); break;
                        case 4: value = cur + Paeth(a, b, c); break;
                        default: return false;
                    }
                    recon[y * stride + x] = (byte)(value & 0xFF);
                }
            }

            pixels = new Color[width * height];
            for (int i = 0; i < width * height; i++)
            {
                int p = i * channels;
                Color col;
                switch (colorType)
                {
                    case 0:
                        {
                            float g = recon[p] / 255f;
                            col = new Color(g, g, g, 1f);
                            break;
                        }
                    case 2:
                        col = new Color(recon[p] / 255f, recon[p + 1] / 255f, recon[p + 2] / 255f, 1f);
                        break;
                    case 3:
                        {
                            int idx = recon[p] * 3;
                            if (idx + 2 >= palette.Length) return false;
                            col = new Color(palette[idx] / 255f, palette[idx + 1] / 255f, palette[idx + 2] / 255f, 1f);
                            break;
                        }
                    case 4:
                        {
                            float g = recon[p] / 255f;
                            col = new Color(g, g, g, recon[p + 1] / 255f);
                            break;
                        }
                    default:
                        col = new Color(recon[p] / 255f, recon[p + 1] / 255f, recon[p + 2] / 255f, recon[p + 3] / 255f);
                        break;
                }
                pixels[i] = col;
            }
            return true;
        }

        private static int Paeth(int a, int b, int c)
        {
            int p = a + b - c;
            int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
            if (pa <= pb && pa <= pc) return a;
            if (pb <= pc) return b;
            return c;
        }

        private static int ReadBE32(byte[] d, int at)
        {
            return (d[at] << 24) | (d[at + 1] << 16) | (d[at + 2] << 8) | d[at + 3];
        }
    }
}
