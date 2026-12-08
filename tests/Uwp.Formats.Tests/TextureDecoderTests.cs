using Uwp.Backend.SilkGL.Textures;
using UE = UnityEngine;

namespace Uwp.Formats.Tests;

/// <summary>CPU decoders and byte-layout conversions. No GL needed.</summary>
public class TextureDecoderTests
{
    private static byte[] Px(byte[] rgba, int x, int y, int width)
    {
        int o = (y * width + x) * 4;
        return new[] { rgba[o], rgba[o + 1], rgba[o + 2], rgba[o + 3] };
    }

    [Fact]
    public void Dxt1_FourColourPaletteMatchesHandComputedValues()
    {
        // c0 = pure red (0xF800), c1 = pure blue (0x001F). Row 0 indices: 0,1,2,3. Rows 1-3 index 0.
        // Palette: idx0 = red (255,0,0); idx1 = blue (0,0,255);
        //          idx2 = (2*c0+c1)/3 = (170,0,85); idx3 = (c0+2*c1)/3 = (85,0,170).
        byte[] block = { 0x00, 0xF8, 0x1F, 0x00, 0xE4, 0x00, 0x00, 0x00 };
        byte[] rgba = TextureDecoders.DecodeDxt1(block, 4, 4);

        Assert.Equal(new byte[] { 255, 0, 0, 255 }, Px(rgba, 0, 0, 4));
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, Px(rgba, 1, 0, 4));
        Assert.Equal(new byte[] { 170, 0, 85, 255 }, Px(rgba, 2, 0, 4));
        Assert.Equal(new byte[] { 85, 0, 170, 255 }, Px(rgba, 3, 0, 4));
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, Px(rgba, 0, 3, 4));
    }

    [Fact]
    public void Dxt1_PartialBlockCropsToImageSize()
    {
        byte[] block = { 0x00, 0xF8, 0x1F, 0x00, 0xE4, 0x00, 0x00, 0x00 };
        byte[] rgba = TextureDecoders.DecodeDxt1(block, 2, 3);
        Assert.Equal(2 * 3 * 4, rgba.Length);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, Px(rgba, 1, 0, 2));
    }

    [Fact]
    public void Dxt1_SecondBlockColumnIsAddressedRowMajor()
    {
        // 8x4 image: block 0 all red, block 1 all blue (c0 = c1 = blue, index 0).
        byte[] red = { 0x00, 0xF8, 0x00, 0x00, 0, 0, 0, 0 };
        byte[] blue = { 0x1F, 0x00, 0x1F, 0x00, 0, 0, 0, 0 };
        byte[] data = new byte[16];
        red.CopyTo(data, 0);
        blue.CopyTo(data, 8);
        byte[] rgba = TextureDecoders.DecodeDxt1(data, 8, 4);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, Px(rgba, 3, 3, 8));
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, Px(rgba, 4, 0, 8));
    }

    [Fact]
    public void Dxt5_InterpolatedAlpha8Mode()
    {
        // a0=200 > a1=100: palette 200,100,185,171,157,142,128,114. Colour block is black (c0=c1=0, indices 0).
        // Texel alpha indices 0,1,2,7 -> 200,100,185,114. Index bits: 0 | 1<<3 | 2<<6 | 7<<9 = 3720 = 0x0E88.
        byte[] block = { 200, 100, 0x88, 0x0E, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        byte[] rgba = TextureDecoders.DecodeDxt5(block, 4, 4);
        Assert.Equal(new byte[] { 0, 0, 0, 200 }, Px(rgba, 0, 0, 4));
        Assert.Equal(new byte[] { 0, 0, 0, 100 }, Px(rgba, 1, 0, 4));
        Assert.Equal(new byte[] { 0, 0, 0, 185 }, Px(rgba, 2, 0, 4));
        Assert.Equal(new byte[] { 0, 0, 0, 114 }, Px(rgba, 3, 0, 4));
    }

    [Fact]
    public void Dxt5_SixValueAlphaModeHasZeroAndFullEndpoints()
    {
        // a0=50 <= a1=200: palette 50,200,80,110,140,170,0,255.
        // Texel 0 -> idx6 (0), texel 1 -> idx7 (255), texel 2 -> idx0 (50), texel 3 -> idx4 (140).
        // Bits: 6 | 7<<3 | 4<<9 = 2110 = 0x083E.
        byte[] block = { 50, 200, 0x3E, 0x08, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 };
        byte[] rgba = TextureDecoders.DecodeDxt5(block, 4, 4);
        Assert.Equal(0, Px(rgba, 0, 0, 4)[3]);
        Assert.Equal(255, Px(rgba, 1, 0, 4)[3]);
        Assert.Equal(50, Px(rgba, 2, 0, 4)[3]);
        Assert.Equal(140, Px(rgba, 3, 0, 4)[3]);
    }

    [Fact]
    public void Dxt1_ThreeColourPaletteWhenC0LessOrEqualC1()
    {
        // c0 = pure blue (0x001F), c1 = pure red (0xF800) => c0 <= c1.
        // Palette: idx0 = blue (0,0,255); idx1 = red (255,0,0);
        //          idx2 = (c0+c1)/2 = (127,0,127); idx3 = black (0,0,0). Alpha always 255 for RGB DXT1.
        byte[] block = { 0x1F, 0x00, 0x00, 0xF8, 0xE4, 0x00, 0x00, 0x00 };
        byte[] rgba = TextureDecoders.DecodeDxt1(block, 4, 4);

        Assert.Equal(new byte[] { 0, 0, 255, 255 }, Px(rgba, 0, 0, 4));
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, Px(rgba, 1, 0, 4));
        Assert.Equal(new byte[] { 127, 0, 127, 255 }, Px(rgba, 2, 0, 4));
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, Px(rgba, 3, 0, 4));

        // Equal endpoints (c0 == c1 == white 0xFFFF): index 3 must still be black (0,0,0,255).
        byte[] equalBlock = { 0xFF, 0xFF, 0xFF, 0xFF, 0xE4, 0x00, 0x00, 0x00 };
        byte[] equalRgba = TextureDecoders.DecodeDxt1(equalBlock, 4, 4);
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, Px(equalRgba, 0, 0, 4));
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, Px(equalRgba, 2, 0, 4));
        Assert.Equal(new byte[] { 0, 0, 0, 255 }, Px(equalRgba, 3, 0, 4));
    }

    [Fact]
    public void TextureImage_RejectsCompressedWithFewerLevelsThanMipCount()
    {
        Assert.Throws<ArgumentException>(() => new TextureImage(
            4, 4, UnityTextureFormat.DXT1, 2,
            UE.TextureWrapMode.Clamp, UE.FilterMode.Point,
            new[] { new byte[8] }));
    }

    [Fact]
    public void Rgb565_ExpandsWithBitReplication()
    {
        byte[] src = { 0x00, 0xF8, 0xE0, 0x07, 0x1F, 0x00, 0x10, 0x84 };
        byte[] rgba = TextureDecoders.ToRgba8(UnityTextureFormat.RGB565, 4, 1, src)!;
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, Px(rgba, 0, 0, 4));
        Assert.Equal(new byte[] { 0, 255, 0, 255 }, Px(rgba, 1, 0, 4));
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, Px(rgba, 2, 0, 4));
        // 0x8410: r=16 -> 132, g=32 -> 130, b=16 -> 132.
        Assert.Equal(new byte[] { 132, 130, 132, 255 }, Px(rgba, 3, 0, 4));
    }

    [Fact]
    public void Argb4444_NibbleOrderIsAlphaFirst()
    {
        // word 0x8ABC: A=8, R=0xA, G=0xB, B=0xC. Stored little endian: BC 8A.
        byte[] rgba = TextureDecoders.ToRgba8(UnityTextureFormat.ARGB4444, 1, 1, new byte[] { 0xBC, 0x8A })!;
        Assert.Equal(new byte[] { 170, 187, 204, 136 }, Px(rgba, 0, 0, 1));
    }

    [Fact]
    public void Rgba4444_NibbleOrderIsAlphaLast()
    {
        byte[] rgba = TextureDecoders.ToRgba8(UnityTextureFormat.RGBA4444, 1, 1, new byte[] { 0xBC, 0x8A })!;
        Assert.Equal(new byte[] { 136, 170, 187, 204 }, Px(rgba, 0, 0, 1));
    }

    [Fact]
    public void Argb32_BytesAreAlphaFirst()
    {
        byte[] rgba = TextureDecoders.ToRgba8(UnityTextureFormat.ARGB32, 1, 1, new byte[] { 0x10, 0x20, 0x30, 0x40 })!;
        Assert.Equal(new byte[] { 0x20, 0x30, 0x40, 0x10 }, Px(rgba, 0, 0, 1));
    }

    [Fact]
    public void Rgba32_PassesThroughAndRgb24GetsOpaqueAlpha()
    {
        byte[] rgba = TextureDecoders.ToRgba8(UnityTextureFormat.RGBA32, 1, 1, new byte[] { 1, 2, 3, 4 })!;
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, Px(rgba, 0, 0, 1));
        byte[] rgb = TextureDecoders.ToRgba8(UnityTextureFormat.RGB24, 1, 1, new byte[] { 9, 8, 7 })!;
        Assert.Equal(new byte[] { 9, 8, 7, 255 }, Px(rgb, 0, 0, 1));
    }

    [Fact]
    public void Alpha8_BecomesWhiteWithAlpha()
    {
        byte[] rgba = TextureDecoders.ToRgba8(UnityTextureFormat.Alpha8, 1, 1, new byte[] { 77 })!;
        Assert.Equal(new byte[] { 255, 255, 255, 77 }, Px(rgba, 0, 0, 1));
    }

    [Fact]
    public void ShortSourceThrowsAndUnknownFormatIsNull()
    {
        Assert.Throws<ArgumentException>(() => TextureDecoders.ToRgba8(UnityTextureFormat.RGBA32, 2, 2, new byte[4]));
        Assert.Throws<ArgumentException>(() => TextureDecoders.DecodeDxt1(new byte[7], 4, 4));
        Assert.Null(TextureDecoders.ToRgba8(999, 1, 1, new byte[4]));
    }

    [Fact]
    public void FormatIdsAndBlockSizes()
    {
        Assert.Equal(8, UnityTextureFormat.BlockBytes(UnityTextureFormat.DXT1));
        Assert.Equal(16, UnityTextureFormat.BlockBytes(UnityTextureFormat.DXT5));
        Assert.Equal(2 * 2 * 8, UnityTextureFormat.CompressedLevelBytes(UnityTextureFormat.DXT1, 5, 5));
        Assert.Equal(4 * 16, UnityTextureFormat.CompressedLevelBytes(UnityTextureFormat.DXT5, 8, 8));
        Assert.Equal(2, UnityTextureFormat.BytesPerPixel(UnityTextureFormat.RGB565));
        Assert.Equal(1, UnityTextureFormat.MipDimension(1, 5));
        Assert.False(UnityTextureFormat.IsSupported(UnityTextureFormat.ARGB4444 + 100));
    }

    [Fact]
    public void ShimSourceConvertsColorFloatsRowBottomFirst()
    {
        var tex = new UE.Texture2D(2, 1, UE.TextureFormat.RGBA32, false);
        tex.SetPixels(new[] { new UE.Color(1f, 0f, 0.5f, 0f), new UE.Color(0f, 1f, 0f, 1f) });
        UE.TextureWrapMode wrapMode = UE.TextureWrapMode.Clamp;
        tex.wrapMode = wrapMode;

        TextureImage? img = new ShimTextureDataSource().Resolve(tex);
        Assert.NotNull(img);
        Assert.Equal(UnityTextureFormat.RGBA32, img!.UnityFormat);
        Assert.Equal(UE.TextureWrapMode.Clamp, img.Wrap);
        Assert.Equal(new byte[] { 255, 0, 128, 0, 0, 255, 0, 255 }, img.Levels[0]);
    }

    [Fact]
    public void ShimSourceRawProviderWins()
    {
        var tex = new UE.Texture2D(1, 1, UE.TextureFormat.RGBA32, false);
        tex.RawData = new byte[8];
        tex.RawFormat = UnityTextureFormat.DXT1;
        var raw = new TextureImage(4, 4, UnityTextureFormat.DXT1, 1, UE.TextureWrapMode.Repeat,
            UE.FilterMode.Point, new byte[][] { new byte[8] });
        var source = new ShimTextureDataSource { RawProvider = t => ReferenceEquals(t, tex) ? raw : null };
        Assert.Same(raw, source.Resolve(tex));
    }

    [Fact]
    public void ShimSourceReadsTexture2DRawDataAndRawFormatDirectly()
    {
        byte[] dxt1 = { 0x00, 0xF8, 0x1F, 0x00, 0xE4, 0x00, 0x00, 0x00 };
        var tex = new UE.Texture2D(4, 4, UE.TextureFormat.DXT1, false)
        {
            wrapMode = UE.TextureWrapMode.Clamp,
            filterMode = UE.FilterMode.Point,
            RawData = dxt1,
            RawFormat = UnityTextureFormat.DXT1
        };

        TextureImage? img = new ShimTextureDataSource().Resolve(tex);
        Assert.NotNull(img);
        Assert.Equal(4, img!.Width);
        Assert.Equal(4, img.Height);
        Assert.Equal(UnityTextureFormat.DXT1, img.UnityFormat);
        Assert.Equal(1, img.MipCount);
        Assert.Equal(UE.TextureWrapMode.Clamp, img.Wrap);
        Assert.Equal(UE.FilterMode.Point, img.Filter);
        Assert.Single(img.Levels);
        Assert.Same(dxt1, img.Levels[0]);
    }
}
