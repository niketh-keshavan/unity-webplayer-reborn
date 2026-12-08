#nullable enable

using System;
using Silk.NET.OpenGL;

namespace Uwp.Backend.SilkGL.Textures;

/// <summary>
/// Minimal GL texture operations used by <see cref="GlTextureCache"/>. Abstracted so the cache state machine,
/// error handling, unpack-alignment save/restore, and invalidation/eviction can be unit-tested without a GPU.
/// </summary>
internal interface IGlTextureApi
{
    uint GenTexture();
    void DeleteTexture(uint name);
    int GetBoundTexture2D();
    void BindTexture2D(uint name);
    int GetUnpackAlignment();
    void SetUnpackAlignment(int alignment);
    void TexImage2D(int level, int width, int height, byte[] rgba);
    void CompressedTexImage2D(int level, int width, int height, uint internalFormat, byte[] data, int size);
    void GenerateMipmap2D();
    void TexParameter2D(TextureParameterName param, int value);
    bool SupportsExtension(string extensionName);
    GLEnum GetError();
}

internal sealed unsafe class SilkGlTextureApi : IGlTextureApi
{
    private readonly GL _gl;

    public SilkGlTextureApi(GL gl)
    {
        _gl = gl ?? throw new ArgumentNullException(nameof(gl));
    }

    public uint GenTexture() => _gl.GenTexture();

    public void DeleteTexture(uint name) => _gl.DeleteTexture(name);

    public int GetBoundTexture2D()
    {
        _gl.GetInteger(GetPName.TextureBinding2D, out int prev);
        return prev;
    }

    public void BindTexture2D(uint name) => _gl.BindTexture(TextureTarget.Texture2D, name);

    public int GetUnpackAlignment()
    {
        _gl.GetInteger(GetPName.UnpackAlignment, out int align);
        return align;
    }

    public void SetUnpackAlignment(int alignment) =>
        _gl.PixelStore(PixelStoreParameter.UnpackAlignment, alignment);

    public void TexImage2D(int level, int width, int height, byte[] rgba)
    {
        fixed (byte* p = rgba)
        {
            _gl.TexImage2D(TextureTarget.Texture2D, level, (int)InternalFormat.Rgba8,
                (uint)width, (uint)height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, p);
        }
    }

    public void CompressedTexImage2D(int level, int width, int height, uint internalFormat, byte[] data, int size)
    {
        fixed (byte* p = data)
        {
            _gl.CompressedTexImage2D(TextureTarget.Texture2D, level, (InternalFormat)internalFormat,
                (uint)width, (uint)height, 0, (uint)size, p);
        }
    }

    public void GenerateMipmap2D() => _gl.GenerateMipmap(TextureTarget.Texture2D);

    public void TexParameter2D(TextureParameterName param, int value) =>
        _gl.TexParameter(TextureTarget.Texture2D, param, value);

    public bool SupportsExtension(string extensionName)
    {
        _gl.GetInteger(GetPName.NumExtensions, out int count);
        for (uint i = 0; i < (uint)count; i++)
        {
            string? name = _gl.GetStringS(StringName.Extensions, i);
            if (string.Equals(name, extensionName, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    public GLEnum GetError() => _gl.GetError();
}
