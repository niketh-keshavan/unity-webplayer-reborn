#nullable enable

using System;
using System.Collections.Generic;
using Silk.NET.OpenGL;
using Uwp.Backend.SilkGL.Textures;
using UE = UnityEngine;

namespace Uwp.Formats.Tests;

/// <summary>
/// Deterministic unit tests for <see cref="GlTextureCache"/> using a fake GL backend.
/// Always run on every platform (including macOS xUnit and headless CI).
/// </summary>
public class GlTextureCacheUnitTests
{
    private sealed class FakeGl : IGlTextureApi
    {
        private uint _nextName = 1;
        public HashSet<uint> LiveTextures { get; } = new();
        public List<uint> DeletedTextures { get; } = new();
        public uint BoundTexture { get; private set; }
        public int UnpackAlignment { get; set; } = 4;
        public List<int> UnpackAlignmentHistory { get; } = new();
        public bool S3tcSupported { get; set; } = true;
        public Queue<GLEnum> Errors { get; } = new();
        public List<(uint Name, int Level, int W, int H, byte[] Data)> Uploaded2D { get; } = new();
        public List<(uint Name, int Level, int W, int H, uint Fmt, byte[] Data)> UploadedCompressed { get; } = new();
        public Dictionary<(uint Name, TextureParameterName Param), int> Parameters { get; } = new();
        public int GenerateMipmapCalls { get; private set; }

        public uint GenTexture()
        {
            uint id = _nextName++;
            LiveTextures.Add(id);
            return id;
        }

        public void DeleteTexture(uint name)
        {
            LiveTextures.Remove(name);
            DeletedTextures.Add(name);
            if (BoundTexture == name) BoundTexture = 0;
        }

        public int GetBoundTexture2D() => (int)BoundTexture;
        public void BindTexture2D(uint name) => BoundTexture = name;

        public int GetUnpackAlignment() => UnpackAlignment;

        public void SetUnpackAlignment(int alignment)
        {
            UnpackAlignment = alignment;
            UnpackAlignmentHistory.Add(alignment);
        }

        public void TexImage2D(int level, int width, int height, byte[] rgba)
        {
            byte[] copy = new byte[rgba.Length];
            System.Buffer.BlockCopy(rgba, 0, copy, 0, rgba.Length);
            Uploaded2D.Add((BoundTexture, level, width, height, copy));
        }

        public void CompressedTexImage2D(int level, int width, int height, uint internalFormat, byte[] data, int size)
        {
            byte[] copy = new byte[size];
            System.Buffer.BlockCopy(data, 0, copy, 0, size);
            UploadedCompressed.Add((BoundTexture, level, width, height, internalFormat, copy));
        }

        public void GenerateMipmap2D() => GenerateMipmapCalls++;

        public void TexParameter2D(TextureParameterName param, int value) =>
            Parameters[(BoundTexture, param)] = value;

        public bool SupportsExtension(string extensionName) =>
            S3tcSupported && extensionName == "GL_EXT_texture_compression_s3tc";

        public GLEnum GetError() => Errors.Count > 0 ? Errors.Dequeue() : GLEnum.NoError;
    }

    [Fact]
    public void Rgba32Upload_SavesAndRestoresUnpackAlignmentAndBinding()
    {
        var gl = new FakeGl { UnpackAlignment = 4 };
        gl.BindTexture2D(99);
        using var cache = new GlTextureCache(gl);

        var tex = new UE.Texture2D(2, 1, UE.TextureFormat.RGBA32, false);
        tex.SetPixels(new[] { new UE.Color(1f, 0f, 0f, 1f), new UE.Color(0f, 1f, 0f, 1f) });

        uint name = cache.Get(tex);
        Assert.NotEqual(0u, name);
        Assert.Equal(4, gl.UnpackAlignment);
        Assert.Equal(new[] { 1, 4 }, gl.UnpackAlignmentHistory);
        Assert.Equal(99u, gl.BoundTexture);
        Assert.Single(gl.Uploaded2D);
        Assert.Equal(new byte[] { 255, 0, 0, 255, 0, 255, 0, 255 }, gl.Uploaded2D[0].Data);
    }

    [Fact]
    public void TextureApply_AutomaticallyInvalidatesCacheAndReuploads()
    {
        var gl = new FakeGl();
        using var cache = new GlTextureCache(gl);

        var tex = new UE.Texture2D(1, 1, UE.TextureFormat.RGBA32, false);
        tex.SetPixel(0, 0, new UE.Color(1f, 0f, 0f, 1f));
        uint name1 = cache.Get(tex);
        Assert.Single(gl.Uploaded2D);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, gl.Uploaded2D[0].Data);

        // Mutate and call Apply() — RenderHooks.TextureChanged must invalidate automatically.
        tex.SetPixel(0, 0, new UE.Color(0f, 0f, 1f, 1f));
        tex.Apply();

        uint name2 = cache.Get(tex);
        Assert.Equal(name1, name2);
        Assert.Equal(2, gl.Uploaded2D.Count);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, gl.Uploaded2D[1].Data);
    }

    [Fact]
    public void ExceptionDuringUpload_DeletesTextureNameAndKeepsEntryDirtyForRetry()
    {
        var gl = new FakeGl();
        int calls = 0;
        var source = new ShimTextureDataSource
        {
            RawProvider = _ =>
            {
                calls++;
                if (calls == 1) throw new InvalidOperationException("transient source failure");
                return null; // fall through to shim pixels
            }
        };

        using var cache = new GlTextureCache(gl, source);
        var tex = new UE.Texture2D(1, 1, UE.TextureFormat.RGBA32, false);
        tex.SetPixel(0, 0, new UE.Color(0f, 1f, 0f, 1f));

        Assert.Throws<InvalidOperationException>(() => cache.Get(tex));
        Assert.Empty(gl.LiveTextures);
        Assert.Single(gl.DeletedTextures);

        // Next Get must retry because entry stayed dirty.
        uint name = cache.Get(tex);
        Assert.NotEqual(0u, name);
        Assert.Contains(name, gl.LiveTextures);
        Assert.Single(gl.Uploaded2D);
        Assert.Equal(new byte[] { 0, 255, 0, 255 }, gl.Uploaded2D[0].Data);
    }

    [Fact]
    public void GlErrorDuringUpload_FallsBackToWhiteAndReportsFailure()
    {
        var gl = new FakeGl();
        string? failureReason = null;
        using var cache = new GlTextureCache(gl)
        {
            OnUploadFailed = (_, reason) => failureReason = reason
        };

        // DrainErrors sees NoError first, then CheckUploadError sees OutOfMemory.
        gl.Errors.Enqueue(GLEnum.NoError);
        gl.Errors.Enqueue(GLEnum.OutOfMemory);

        var tex = new UE.Texture2D(2, 2, UE.TextureFormat.RGBA32, false);
        uint result = cache.Get(tex);

        Assert.Equal(cache.White, result);
        Assert.NotNull(failureReason);
        Assert.Contains("OutOfMemory", failureReason);
        Assert.Single(gl.DeletedTextures);
    }

    [Fact]
    public void SamplerChangesAfterUpload_ReapplyParametersWithoutReuploadingPixels()
    {
        var gl = new FakeGl();
        using var cache = new GlTextureCache(gl);

        var tex = new UE.Texture2D(2, 2, UE.TextureFormat.RGBA32, false)
        {
            wrapMode = UE.TextureWrapMode.Repeat,
            filterMode = UE.FilterMode.Bilinear
        };

        uint name = cache.Get(tex);
        Assert.Single(gl.Uploaded2D);
        Assert.Equal((int)GLEnum.Repeat, gl.Parameters[(name, TextureParameterName.TextureWrapS)]);
        Assert.Equal((int)GLEnum.Linear, gl.Parameters[(name, TextureParameterName.TextureMagFilter)]);

        tex.wrapMode = UE.TextureWrapMode.Clamp;
        tex.filterMode = UE.FilterMode.Point;

        uint name2 = cache.Get(tex);
        Assert.Equal(name, name2);
        Assert.Single(gl.Uploaded2D); // no re-upload
        Assert.Equal(0x812F, gl.Parameters[(name, TextureParameterName.TextureWrapS)]); // GL_CLAMP_TO_EDGE
        Assert.Equal((int)GLEnum.Nearest, gl.Parameters[(name, TextureParameterName.TextureMagFilter)]);
    }

    [Fact]
    public void WhiteAfterDispose_ThrowsObjectDisposedException()
    {
        var gl = new FakeGl();
        var cache = new GlTextureCache(gl);
        cache.Dispose();

        Assert.Throws<ObjectDisposedException>(() => _ = cache.White);
        Assert.Throws<ObjectDisposedException>(() => cache.Get(null));
        Assert.Empty(gl.LiveTextures);
    }

    [Fact]
    public void DestroyImmediate_EvictsTextureAndDeletesGlNameOnNextGet()
    {
        var gl = new FakeGl();
        using var cache = new GlTextureCache(gl);

        var tex = new UE.Texture2D(2, 2, UE.TextureFormat.RGBA32, false);
        uint name = cache.Get(tex);
        Assert.Equal(1, cache.CachedCount);
        Assert.Contains(name, gl.LiveTextures);

        UE.Object.DestroyImmediate(tex);

        // Next Get drains evictions on GL thread and returns White for destroyed texture.
        uint afterDestroy = cache.Get(tex);
        Assert.Equal(cache.White, afterDestroy);
        Assert.Equal(0, cache.CachedCount);
        Assert.DoesNotContain(name, gl.LiveTextures);
        Assert.Contains(name, gl.DeletedTextures);
    }

    [Fact]
    public void ForceCpuDecodeToggle_ReuploadsCompressedTexture()
    {
        var gl = new FakeGl { S3tcSupported = true };
        byte[] dxt1 = { 0x00, 0xF8, 0x1F, 0x00, 0x00, 0x00, 0x00, 0x00 };
        var image = new TextureImage(4, 4, UnityTextureFormat.DXT1, 1,
            UE.TextureWrapMode.Clamp, UE.FilterMode.Point, new[] { dxt1 });
        var source = new ShimTextureDataSource { RawProvider = _ => image };
        using var cache = new GlTextureCache(gl, source);

        var tex = new UE.Texture2D(4, 4, UE.TextureFormat.RGBA32, false);
        uint name1 = cache.Get(tex);
        Assert.Single(gl.UploadedCompressed);
        Assert.Empty(gl.Uploaded2D);

        cache.ForceCpuDecode = true;
        uint name2 = cache.Get(tex);
        Assert.Equal(name1, name2);
        Assert.Single(gl.Uploaded2D);
    }

    [Fact]
    public void UnsupportedFormat_ReportsFailureAndReturnsWhite()
    {
        var gl = new FakeGl();
        string? reason = null;
        var badImage = new TextureImage(4, 4, 999, 1,
            UE.TextureWrapMode.Clamp, UE.FilterMode.Point, new[] { new byte[16] });
        var source = new ShimTextureDataSource { RawProvider = _ => badImage };
        using var cache = new GlTextureCache(gl, source)
        {
            OnUploadFailed = (_, r) => reason = r
        };

        var tex = new UE.Texture2D(4, 4, UE.TextureFormat.RGBA32, false);
        Assert.Equal(cache.White, cache.Get(tex));
        Assert.NotNull(reason);
        Assert.Contains("999", reason);
    }

    [Fact]
    public void ShimRawData_UploadsCompressedWithoutRawProvider_AndClearsOnApply()
    {
        var gl = new FakeGl { S3tcSupported = true };
        using var cache = new GlTextureCache(gl);

        byte[] dxt1 = { 0x00, 0xF8, 0x1F, 0x00, 0x04, 0x00, 0x00, 0x00 };
        var tex = new UE.Texture2D(4, 4, UE.TextureFormat.DXT1, false)
        {
            RawData = dxt1,
            RawFormat = UnityTextureFormat.DXT1
        };

        uint name = cache.Get(tex);
        Assert.NotEqual(0u, name);
        Assert.Single(gl.UploadedCompressed);
        Assert.Equal(dxt1, gl.UploadedCompressed[0].Data);
        Assert.Empty(gl.Uploaded2D);

        // Mutating pixels + Apply() clears RawData/RawFormat and re-uploads RGBA8.
        tex.SetPixel(0, 0, new UE.Color(0f, 1f, 0f, 1f));
        tex.Apply();
        Assert.Null(tex.RawData);
        Assert.Equal(0, tex.RawFormat);

        Assert.Equal(name, cache.Get(tex));
        Assert.Single(gl.Uploaded2D);
        Assert.Equal(new byte[] { 0, 255, 0, 255 }, gl.Uploaded2D[0].Data[..4]);
    }

    [Fact]
    public void ShimRawData_DecodesOnCpuWhenS3tcUnavailable()
    {
        var gl = new FakeGl { S3tcSupported = false };
        using var cache = new GlTextureCache(gl);

        // Red / blue endpoints, texel 0 = red (idx 0), texel 1 = blue (idx 1).
        byte[] dxt1 = { 0x00, 0xF8, 0x1F, 0x00, 0x04, 0x00, 0x00, 0x00 };
        var tex = new UE.Texture2D(4, 4, UE.TextureFormat.DXT1, false)
        {
            RawData = dxt1,
            RawFormat = UnityTextureFormat.DXT1
        };

        uint name = cache.Get(tex);
        Assert.NotEqual(0u, name);
        Assert.Empty(gl.UploadedCompressed);
        Assert.Single(gl.Uploaded2D);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, gl.Uploaded2D[0].Data[0..4]);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, gl.Uploaded2D[0].Data[4..8]);
    }
}
