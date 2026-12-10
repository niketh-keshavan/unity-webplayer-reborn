#nullable enable

using System;

namespace Uwp.Formats.Assets;

/// <summary>
/// Pixel decoding for Unity Texture2D formats: byte sizes of the top mip level and conversion to RGBA8.
/// Rows are returned in stored order (row 0 is the first row in the bundle data), matching the loader's convention.
/// </summary>
public static class TextureCodec
{
    public const int Alpha8 = 1;
    public const int ARGB4444 = 2;
    public const int RGB24 = 3;
    public const int RGBA32 = 4;
    public const int ARGB32 = 5;
    public const int RGB565 = 7;
    public const int DXT1 = 10;
    public const int DXT5 = 12;
    public const int RGBA4444 = 13;
    public const int BGRA32 = 14;

    /// <summary>True when <see cref="DecodeRgba"/> understands the format.</summary>
    public static bool IsSupported(int format) => format is Alpha8 or ARGB4444 or RGB24 or RGBA32 or ARGB32 or RGB565 or DXT1 or DXT5 or RGBA4444 or BGRA32;

    /// <summary>True for the block-compressed formats the renderer can upload directly.</summary>
    public static bool IsBlockCompressed(int format) => format is DXT1 or DXT5;

    /// <summary>Bytes occupied by the top mip level, or -1 when the format is unknown.</summary>
    public static int LevelByteSize(int format, int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return -1;
        }

        long blocks = ((width + 3L) / 4) * ((height + 3L) / 4);
        long size = format switch
        {
            Alpha8 => (long)width * height,
            ARGB4444 or RGB565 or RGBA4444 => (long)width * height * 2,
            RGB24 => (long)width * height * 3,
            RGBA32 or ARGB32 or BGRA32 => (long)width * height * 4,
            DXT1 => blocks * 8,
            DXT5 => blocks * 16,
            _ => -1,
        };
        return size <= 0 || size > int.MaxValue ? -1 : (int)size;
    }

    /// <summary>Decodes the top mip level to RGBA8 (4 bytes per texel). Null when the format or data is unusable.</summary>
    public static byte[]? DecodeRgba(int format, int width, int height, byte[] data)
    {
        int need = LevelByteSize(format, width, height);
        long rgbaLen = (long)width * height * 4;
        // Bounding rgbaLen by Array.MaxLength ensures width * height * 4 fits in int, so i * 4 indexing below cannot overflow.
        if (need <= 0 || rgbaLen <= 0 || rgbaLen > Array.MaxLength || !IsSupported(format) || data.Length < need)
        {
            return null;
        }

        var rgba = new byte[(int)rgbaLen];
        switch (format)
        {
            case Alpha8:
                for (int i = 0; i < width * height; i++)
                {
                    rgba[i * 4] = 255;
                    rgba[i * 4 + 1] = 255;
                    rgba[i * 4 + 2] = 255;
                    rgba[i * 4 + 3] = data[i];
                }

                break;
            case ARGB4444:
                for (int i = 0; i < width * height; i++)
                {
                    int v = data[i * 2] | (data[i * 2 + 1] << 8);
                    rgba[i * 4] = (byte)(((v >> 8) & 15) * 17);
                    rgba[i * 4 + 1] = (byte)(((v >> 4) & 15) * 17);
                    rgba[i * 4 + 2] = (byte)((v & 15) * 17);
                    rgba[i * 4 + 3] = (byte)(((v >> 12) & 15) * 17);
                }

                break;
            case RGBA4444:
                for (int i = 0; i < width * height; i++)
                {
                    int v = data[i * 2] | (data[i * 2 + 1] << 8);
                    rgba[i * 4] = (byte)(((v >> 12) & 15) * 17);
                    rgba[i * 4 + 1] = (byte)(((v >> 8) & 15) * 17);
                    rgba[i * 4 + 2] = (byte)(((v >> 4) & 15) * 17);
                    rgba[i * 4 + 3] = (byte)((v & 15) * 17);
                }

                break;
            case RGB24:
                for (int i = 0; i < width * height; i++)
                {
                    rgba[i * 4] = data[i * 3];
                    rgba[i * 4 + 1] = data[i * 3 + 1];
                    rgba[i * 4 + 2] = data[i * 3 + 2];
                    rgba[i * 4 + 3] = 255;
                }

                break;
            case RGBA32:
                Buffer.BlockCopy(data, 0, rgba, 0, rgba.Length);
                break;
            case ARGB32:
                for (int i = 0; i < width * height; i++)
                {
                    int o = i * 4;
                    rgba[o] = data[o + 1];
                    rgba[o + 1] = data[o + 2];
                    rgba[o + 2] = data[o + 3];
                    rgba[o + 3] = data[o];
                }

                break;
            case BGRA32:
                for (int i = 0; i < width * height; i++)
                {
                    int o = i * 4;
                    rgba[o] = data[o + 2];
                    rgba[o + 1] = data[o + 1];
                    rgba[o + 2] = data[o];
                    rgba[o + 3] = data[o + 3];
                }

                break;
            case RGB565:
                for (int i = 0; i < width * height; i++)
                {
                    int v = data[i * 2] | (data[i * 2 + 1] << 8);
                    rgba[i * 4] = Expand((v >> 11) & 31, 5);
                    rgba[i * 4 + 1] = Expand((v >> 5) & 63, 6);
                    rgba[i * 4 + 2] = Expand(v & 31, 5);
                    rgba[i * 4 + 3] = 255;
                }

                break;
            case DXT1:
                DecodeBlocks(width, height, data, rgba, alphaBlockSize: 0);
                break;
            case DXT5:
                DecodeBlocks(width, height, data, rgba, alphaBlockSize: 8);
                break;
            default:
                return null;
        }

        return rgba;
    }

    private static byte Expand(int value, int bits) => bits == 5
        ? (byte)((value << 3) | (value >> 2))
        : (byte)((value << 2) | (value >> 4));

    /// <summary>BC1 (DXT1, alphaBlockSize 0) and BC3 (DXT5, alphaBlockSize 8) block decoding.</summary>
    private static void DecodeBlocks(int width, int height, byte[] data, byte[] rgba, int alphaBlockSize)
    {
        int blockSize = 8 + alphaBlockSize;
        int blocksX = (width + 3) / 4;
        int blocksY = (height + 3) / 4;
        Span<byte> texelAlpha = stackalloc byte[16];
        Span<byte> alphas = stackalloc byte[8];

        for (int by = 0; by < blocksY; by++)
        {
            for (int bx = 0; bx < blocksX; bx++)
            {
                int p = (by * blocksX + bx) * blockSize;

                // Alpha (BC3): two endpoints and sixteen 3-bit indices in six bytes.
                if (alphaBlockSize > 0)
                {
                    byte a0 = data[p], a1 = data[p + 1];
                    alphas[0] = a0;
                    alphas[1] = a1;
                    if (a0 > a1)
                    {
                        for (int k = 1; k <= 6; k++) alphas[1 + k] = (byte)(((7 - k) * a0 + k * a1) / 7);
                    }
                    else
                    {
                        for (int k = 1; k <= 4; k++) alphas[1 + k] = (byte)(((5 - k) * a0 + k * a1) / 5);
                        alphas[6] = 0;
                        alphas[7] = 255;
                    }

                    ulong bits = 0;
                    for (int k = 0; k < 6; k++) bits |= (ulong)data[p + 2 + k] << (8 * k);
                    for (int i = 0; i < 16; i++)
                    {
                        int idx = (int)((bits >> (3 * i)) & 7);
                        texelAlpha[i] = alphas[idx];
                    }
                }

                // Color block (BC1 layout, at offset alphaBlockSize).
                int c = p + alphaBlockSize;
                int c0 = data[c] | (data[c + 1] << 8);
                int c1 = data[c + 2] | (data[c + 3] << 8);
                var pal = new int[4, 4];
                Rgb565(c0, pal, 0);
                Rgb565(c1, pal, 1);
                bool fourColor = alphaBlockSize > 0 || c0 > c1;
                for (int ch = 0; ch < 3; ch++)
                {
                    pal[2, ch] = fourColor ? (2 * pal[0, ch] + pal[1, ch]) / 3 : (pal[0, ch] + pal[1, ch]) / 2;
                    pal[3, ch] = fourColor ? (pal[0, ch] + 2 * pal[1, ch]) / 3 : 0;
                }

                pal[2, 3] = 255;
                pal[3, 3] = fourColor ? 255 : 0;
                uint indices = (uint)(data[c + 4] | (data[c + 5] << 8) | (data[c + 6] << 16) | (data[c + 7] << 24));

                for (int y = 0; y < 4; y++)
                {
                    for (int x = 0; x < 4; x++)
                    {
                        int px = bx * 4 + x, py = by * 4 + y;
                        if (px >= width || py >= height)
                        {
                            continue;
                        }

                        int idx = (int)((indices >> (2 * (4 * y + x))) & 3);
                        int o = (py * width + px) * 4;
                        rgba[o] = (byte)pal[idx, 0];
                        rgba[o + 1] = (byte)pal[idx, 1];
                        rgba[o + 2] = (byte)pal[idx, 2];
                        rgba[o + 3] = alphaBlockSize > 0 ? texelAlpha[4 * y + x] : (byte)pal[idx, 3];
                    }
                }
            }
        }
    }

    private static void Rgb565(int v, int[,] pal, int slot)
    {
        pal[slot, 0] = Expand((v >> 11) & 31, 5);
        pal[slot, 1] = Expand((v >> 5) & 63, 6);
        pal[slot, 2] = Expand(v & 31, 5);
        pal[slot, 3] = 255;
    }
}
