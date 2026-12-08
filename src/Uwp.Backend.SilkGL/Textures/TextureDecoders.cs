#nullable enable

using System;

namespace Uwp.Backend.SilkGL.Textures;

/// <summary>
/// Pure CPU decoders. They turn Unity texture bytes into RGBA8 (4 bytes per texel, same row order as the
/// input) so they can run as the fallback when S3TC is unavailable, and they are what the tests check
/// against hand-computed blocks. No GL calls here.
/// </summary>
internal static class TextureDecoders
{
    /// <summary>
    /// Converts an uncompressed Unity level to RGBA8. Returns null for unsupported formats.
    /// Throws ArgumentException when the source is shorter than width*height*bpp.
    /// </summary>
    public static byte[]? ToRgba8(int unityFormat, int width, int height, byte[] src)
    {
        int bpp = UnityTextureFormat.BytesPerPixel(unityFormat);
        if (bpp == 0) return null;
        int count = checked(width * height);
        if (src.Length < count * bpp)
            throw new ArgumentException("Texture level data is shorter than width*height*bpp.");

        byte[] rgba = new byte[count * 4];
        for (int i = 0; i < count; i++)
        {
            int s = i * bpp;
            int d = i * 4;
            switch (unityFormat)
            {
                case UnityTextureFormat.RGBA32:
                    rgba[d] = src[s]; rgba[d + 1] = src[s + 1]; rgba[d + 2] = src[s + 2]; rgba[d + 3] = src[s + 3];
                    break;
                case UnityTextureFormat.ARGB32:
                    rgba[d] = src[s + 1]; rgba[d + 1] = src[s + 2]; rgba[d + 2] = src[s + 3]; rgba[d + 3] = src[s];
                    break;
                case UnityTextureFormat.RGB24:
                    rgba[d] = src[s]; rgba[d + 1] = src[s + 1]; rgba[d + 2] = src[s + 2]; rgba[d + 3] = 255;
                    break;
                case UnityTextureFormat.Alpha8:
                    rgba[d] = 255; rgba[d + 1] = 255; rgba[d + 2] = 255; rgba[d + 3] = src[s];
                    break;
                case UnityTextureFormat.RGB565:
                {
                    int v = Word16(src, s);
                    rgba[d] = Expand5((v >> 11) & 31);
                    rgba[d + 1] = Expand6((v >> 5) & 63);
                    rgba[d + 2] = Expand5(v & 31);
                    rgba[d + 3] = 255;
                    break;
                }
                case UnityTextureFormat.ARGB4444:
                {
                    int v = Word16(src, s);
                    rgba[d + 3] = Expand4((v >> 12) & 15);
                    rgba[d] = Expand4((v >> 8) & 15);
                    rgba[d + 1] = Expand4((v >> 4) & 15);
                    rgba[d + 2] = Expand4(v & 15);
                    break;
                }
                case UnityTextureFormat.RGBA4444:
                {
                    int v = Word16(src, s);
                    rgba[d] = Expand4((v >> 12) & 15);
                    rgba[d + 1] = Expand4((v >> 8) & 15);
                    rgba[d + 2] = Expand4((v >> 4) & 15);
                    rgba[d + 3] = Expand4(v & 15);
                    break;
                }
            }
        }
        return rgba;
    }

    /// <summary>Decodes one compressed level (DXT1 or DXT5) to RGBA8. Null for non-DXT formats.</summary>
    public static byte[]? DecodeCompressed(int unityFormat, int width, int height, byte[] src) => unityFormat switch
    {
        UnityTextureFormat.DXT1 => DecodeDxt1(src, width, height),
        UnityTextureFormat.DXT5 => DecodeDxt5(src, width, height),
        _ => null,
    };

    /// <summary>
    /// DXT1 as used by Unity's RGB DXT1 format (GL_COMPRESSED_RGB_S3TC_DXT1_EXT): uses the 4-colour palette
    /// when c0 &gt; c1, and the 3-colour + black palette (index 3 = black) when c0 &lt;= c1, with alpha 255.
    /// </summary>
    public static byte[] DecodeDxt1(byte[] src, int width, int height) =>
        DecodeBlocks(src, width, height, 8, (block, outRgba, o) => DecodeColorBlock(src, block, outRgba, o, false));

    /// <summary>DXT5: interpolated 8-bit alpha (3-bit indices), then the colour block.</summary>
    public static byte[] DecodeDxt5(byte[] src, int width, int height) =>
        DecodeBlocks(src, width, height, 16, (block, outRgba, o) =>
        {
            DecodeColorBlock(src, block + 8, outRgba, o, true);
            int a0 = src[block], a1 = src[block + 1];
            Span<int> pal = stackalloc int[8];
            pal[0] = a0;
            pal[1] = a1;
            if (a0 > a1)
            {
                pal[2] = (6 * a0 + 1 * a1) / 7;
                pal[3] = (5 * a0 + 2 * a1) / 7;
                pal[4] = (4 * a0 + 3 * a1) / 7;
                pal[5] = (3 * a0 + 4 * a1) / 7;
                pal[6] = (2 * a0 + 5 * a1) / 7;
                pal[7] = (1 * a0 + 6 * a1) / 7;
            }
            else
            {
                pal[2] = (4 * a0 + 1 * a1) / 5;
                pal[3] = (3 * a0 + 2 * a1) / 5;
                pal[4] = (2 * a0 + 3 * a1) / 5;
                pal[5] = (1 * a0 + 4 * a1) / 5;
                pal[6] = 0;
                pal[7] = 255;
            }
            ulong bits = 0;
            for (int i = 0; i < 6; i++) bits |= (ulong)src[block + 2 + i] << (8 * i);
            for (int i = 0; i < 16; i++)
            {
                int idx = (int)((bits >> (3 * i)) & 7);
                outRgba[o + i * 4 + 3] = (byte)pal[idx];
            }
        });

    /// <summary>
    /// Shared block walker. Blocks are row-major; texels outside the image (partial edge blocks) are dropped.
    /// The callback fills a 64-byte scratch slice of the 4x4 tile at <paramref name="tile"/> offset.
    /// </summary>
    private static byte[] DecodeBlocks(byte[] src, int width, int height, int blockBytes, Action<int, byte[], int> decodeBlock)
    {
        if (width <= 0 || height <= 0) throw new ArgumentException("Texture size must be positive.");
        int bw = (width + 3) / 4, bh = (height + 3) / 4;
        if (src.Length < bw * bh * blockBytes)
            throw new ArgumentException("Compressed texture level is shorter than its block count.");

        byte[] outRgba = new byte[width * height * 4];
        byte[] tile = new byte[64];
        for (int by = 0; by < bh; by++)
        {
            for (int bx = 0; bx < bw; bx++)
            {
                int blockOffset = (by * bw + bx) * blockBytes;
                // Decode into the 4x4 tile first, then scatter the visible texels.
                Array.Clear(tile);
                decodeBlock(blockOffset, tile, 0);
                for (int py = 0; py < 4; py++)
                {
                    int y = by * 4 + py;
                    if (y >= height) break;
                    for (int px = 0; px < 4; px++)
                    {
                        int x = bx * 4 + px;
                        if (x >= width) break;
                        Array.Copy(tile, (py * 4 + px) * 4, outRgba, (y * width + x) * 4, 4);
                    }
                }
            }
        }
        return outRgba;
    }

    /// <summary>
    /// Decodes the 8-byte BC1 colour block at <paramref name="block"/> into 16 RGBA texels at
    /// <paramref name="dst"/>+<paramref name="dstOffset"/> (row-major within the tile).
    /// <paramref name="alphaFromTile"/> = true leaves alpha to the caller (DXT3/5); false sets it to 255.
    /// </summary>
    private static void DecodeColorBlock(byte[] src, int block, byte[] dst, int dstOffset, bool alphaFromTile)
    {
        int c0 = Word16(src, block), c1 = Word16(src, block + 2);
        int r0 = Expand5((c0 >> 11) & 31), g0 = Expand6((c0 >> 5) & 63), b0 = Expand5(c0 & 31);
        int r1 = Expand5((c1 >> 11) & 31), g1 = Expand6((c1 >> 5) & 63), b1 = Expand5(c1 & 31);

        Span<int> r = stackalloc int[4], g = stackalloc int[4], b = stackalloc int[4];
        r[0] = r0; g[0] = g0; b[0] = b0;
        r[1] = r1; g[1] = g1; b[1] = b1;
        if (alphaFromTile || c0 > c1)
        {
            // DXT5 colour blocks always use the 4-colour palette; DXT1 uses it when c0 > c1.
            r[2] = (2 * r0 + r1) / 3; g[2] = (2 * g0 + g1) / 3; b[2] = (2 * b0 + b1) / 3;
            r[3] = (r0 + 2 * r1) / 3; g[3] = (g0 + 2 * g1) / 3; b[3] = (b0 + 2 * b1) / 3;
        }
        else
        {
            // DXT1 3-colour + black mode (GL_COMPRESSED_RGB_S3TC_DXT1_EXT when c0 <= c1): index 3 is black.
            r[2] = (r0 + r1) / 2; g[2] = (g0 + g1) / 2; b[2] = (b0 + b1) / 2;
            r[3] = 0; g[3] = 0; b[3] = 0;
        }

        uint bits = (uint)(src[block + 4] | (src[block + 5] << 8) | (src[block + 6] << 16) | (src[block + 7] << 24));
        for (int i = 0; i < 16; i++)
        {
            int idx = (int)((bits >> (2 * i)) & 3);
            int d = dstOffset + i * 4;
            dst[d] = (byte)r[idx];
            dst[d + 1] = (byte)g[idx];
            dst[d + 2] = (byte)b[idx];
            if (!alphaFromTile) dst[d + 3] = 255;
        }
    }

    private static int Word16(byte[] s, int o) => s[o] | (s[o + 1] << 8);

    private static byte Expand4(int v) => (byte)(v * 17);

    private static byte Expand5(int v) => (byte)((v << 3) | (v >> 2));

    private static byte Expand6(int v) => (byte)((v << 2) | (v >> 4));
}
