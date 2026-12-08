#nullable enable

using System;

namespace Uwp.Backend.SilkGL.Textures;

/// <summary>
/// Unity TextureFormat ids as stored in Texture2D.m_TextureFormat, plus the byte-layout facts the texture
/// cache needs. Kept as plain ints so this layer does not depend on how the shim enum is populated.
/// </summary>
/// <remarks>
/// Layout conventions (all rows are stored bottom row first, the same order GL expects, so no vertical flip
/// is applied anywhere in this folder):
/// <list type="bullet">
/// <item>RGBA32: bytes R, G, B, A.</item>
/// <item>ARGB32: bytes A, R, G, B (matches the loader's decode in BuiltinComponentFactory).</item>
/// <item>RGB24: bytes R, G, B.</item>
/// <item>Alpha8: one byte alpha; expanded to (1, 1, 1, a) to match the loader's shim pixels.</item>
/// <item>RGB565: 16-bit little-endian word, R in bits 11-15, G in 5-10, B in 0-4.</item>
/// <item>ARGB4444 / RGBA4444: 16-bit little-endian word, channels in the order named, high nibble first.</item>
/// <item>DXT1 / DXT5: 4x4 blocks, row-major block order, first block row = first output row.</item>
/// </list>
/// </remarks>
public static class UnityTextureFormat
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

    public static bool IsCompressed(int id) => id == DXT1 || id == DXT5;

    /// <summary>Bytes per 4x4 block for a compressed format.</summary>
    public static int BlockBytes(int id) => id switch
    {
        DXT1 => 8,
        DXT5 => 16,
        _ => throw new ArgumentException($"Format {id} is not a block-compressed Unity format."),
    };

    /// <summary>Bytes per texel for an uncompressed format, or 0 when the format is not supported.</summary>
    public static int BytesPerPixel(int id) => id switch
    {
        Alpha8 => 1,
        RGB24 => 3,
        RGBA32 or ARGB32 => 4,
        RGB565 or ARGB4444 or RGBA4444 => 2,
        _ => 0,
    };

    public static bool IsSupported(int id) => IsCompressed(id) || BytesPerPixel(id) > 0;

    /// <summary>Byte size of one mip level's block data for a compressed format.</summary>
    public static int CompressedLevelBytes(int id, int width, int height) =>
        ((width + 3) / 4) * ((height + 3) / 4) * BlockBytes(id);

    /// <summary>Byte size of one mip level for an uncompressed format.</summary>
    public static int UncompressedLevelBytes(int id, int width, int height) =>
        width * height * BytesPerPixel(id);

    /// <summary>Size of the given mip level (level 0 is the base image).</summary>
    public static int MipDimension(int baseSize, int level) => Math.Max(1, baseSize >> level);
}
