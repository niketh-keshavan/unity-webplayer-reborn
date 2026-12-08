#nullable enable

using System;
using UE = UnityEngine;

namespace Uwp.Backend.SilkGL.Textures;

/// <summary>
/// One texture's upload description, independent of GL and of the shim.
/// <see cref="Levels"/>[i] holds mip level i in the Unity layout for <see cref="UnityFormat"/>
/// (uncompressed: raw texels; compressed: DXT block data). Level 0 is the base image; rows are bottom first.
/// </summary>
public sealed class TextureImage
{
    public TextureImage(int width, int height, int unityFormat, int mipCount,
        UE.TextureWrapMode wrap, UE.FilterMode filter, byte[][] levels)
    {
        if (width <= 0 || height <= 0) throw new ArgumentException("Texture size must be positive.");
        if (mipCount < 1) throw new ArgumentException("mipCount must be at least 1.");
        if (levels is null) throw new ArgumentNullException(nameof(levels));
        if (levels.Length < 1) throw new ArgumentException("At least the base level is required.");
        if (UnityTextureFormat.IsCompressed(unityFormat) && levels.Length < mipCount)
            throw new ArgumentException($"Compressed texture declared {mipCount} mip levels but only {levels.Length} were provided.");
        Width = width;
        Height = height;
        UnityFormat = unityFormat;
        MipCount = mipCount;
        Wrap = wrap;
        Filter = filter;
        Levels = levels;
    }

    public int Width { get; }
    public int Height { get; }
    public int UnityFormat { get; }
    public int MipCount { get; }
    public UE.TextureWrapMode Wrap { get; }
    public UE.FilterMode Filter { get; }
    public byte[][] Levels { get; }
}

/// <summary>
/// Supplies texture data to <see cref="GlTextureCache"/>. Implementations must not touch GL.
/// Return null when the texture cannot be uploaded (the cache then binds the 1x1 white texture).
/// </summary>
public interface ITextureDataSource
{
    TextureImage? Resolve(UE.Texture texture);
}

/// <summary>
/// Default source for shim textures. Consumes <see cref="UE.Texture2D.RawData"/> /
/// <see cref="UE.Texture2D.RawFormat"/> directly when populated by the asset loader (e.g. DXT1/DXT5 top mip),
/// otherwise reads <see cref="UE.Texture2D.GetPixels()"/> (Color floats, row 0 = bottom) as RGBA32.
/// </summary>
/// <remarks>
/// Hook point for custom raw data: set <see cref="RawProvider"/> to supply <see cref="TextureImage"/> values
/// (for example multi-mip chains or custom formats); it is consulted before the shim texture fields.
/// </remarks>
public sealed class ShimTextureDataSource : ITextureDataSource
{
    public Func<UE.Texture, TextureImage?>? RawProvider { get; set; }

    public TextureImage? Resolve(UE.Texture texture)
    {
        if (texture is null) return null;

        TextureImage? raw = RawProvider?.Invoke(texture);
        if (raw is not null) return raw;

        if (texture is not UE.Texture2D tex) return null;
        if (tex.width <= 0 || tex.height <= 0) return null;

        if (tex.RawData is { Length: > 0 } rawData && tex.RawFormat != 0)
        {
            return new TextureImage(tex.width, tex.height, tex.RawFormat, 1,
                tex.wrapMode, tex.filterMode, new[] { rawData });
        }

        byte[] rgba = FromColors(tex.GetPixels());
        return new TextureImage(tex.width, tex.height, UnityTextureFormat.RGBA32, 1,
            tex.wrapMode, tex.filterMode, new[] { rgba });
    }

    private static byte[] FromColors(UE.Color[] colors)
    {
        byte[] rgba = new byte[colors.Length * 4];
        for (int i = 0; i < colors.Length; i++)
        {
            UE.Color c = colors[i];
            int d = i * 4;
            rgba[d] = ToByte(c.r);
            rgba[d + 1] = ToByte(c.g);
            rgba[d + 2] = ToByte(c.b);
            rgba[d + 3] = ToByte(c.a);
        }
        return rgba;
    }

    private static byte ToByte(float v)
    {
        float scaled = MathF.Round(v * 255f);
        if (float.IsNaN(scaled) || scaled <= 0f) return 0;
        return scaled >= 255f ? (byte)255 : (byte)scaled;
    }
}
