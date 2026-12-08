#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Silk.NET.OpenGL;
using UE = UnityEngine;

namespace Uwp.Backend.SilkGL.Textures;

/// <summary>
/// GL texture cache for shim textures. Uploads happen lazily inside <see cref="Get"/>, which the renderer calls
/// on the window thread during RenderFrame.
/// </summary>
/// <remarks>
/// Supported uploads: RGBA32, ARGB32, RGB24, Alpha8 (converted to RGBA8, mips via glGenerateMipmap when
/// mipCount &gt; 1), DXT1 and DXT5 (mip chain uploaded as-is through GL_EXT_texture_compression_s3tc when the
/// extension is present, otherwise decoded on the CPU to RGBA8), and RGB565 / ARGB4444 / RGBA4444 (decoded to RGBA8).
/// Anything else, and null, maps to the 1x1 white texture.
/// Row order: Unity stores rows bottom first, which is what GL expects for t = 0 at the bottom, so no flip is applied.
/// Wrap maps Repeat/Clamp/Mirror to GL; MirrorOnce is approximated with ClampToEdge (no GL 3.3 equivalent).
/// Textures are cached by reference. Subscribes to <see cref="UE.RenderHooks.TextureChanged"/> for automatic
/// invalidation on <see cref="UE.Texture2D.Apply()"/> and <see cref="UE.RenderHooks.TextureDestroyed"/> for
/// GL-thread eviction when textures are destroyed.
/// </remarks>
public sealed class GlTextureCache : IGlTextureCache
{
    private const uint GL_COMPRESSED_RGB_S3TC_DXT1_EXT = 0x83F0;
    private const uint GL_COMPRESSED_RGBA_S3TC_DXT5_EXT = 0x83F3;
    private const uint GL_CLAMP_TO_EDGE = 0x812F;
    private const uint GL_MIRRORED_REPEAT = 0x8370;
    private const uint GL_NEAREST_MIPMAP_NEAREST = 0x2700;
    private const uint GL_LINEAR_MIPMAP_NEAREST = 0x2701;
    private const uint GL_LINEAR_MIPMAP_LINEAR = 0x2703;

    private readonly IGlTextureApi _gl;
    private readonly ITextureDataSource _source;
    private readonly Dictionary<UE.Texture, Entry> _entries = new(ReferenceEqualityComparer.Instance);
    private readonly ConcurrentQueue<UE.Texture> _pendingEvictions = new();
    private uint _white;
    private bool _disposed;
    private bool? _s3tc;
    private bool _forceCpuDecode;

    public GlTextureCache(GL gl, ITextureDataSource? source = null)
        : this(new SilkGlTextureApi(gl ?? throw new ArgumentNullException(nameof(gl))), source)
    {
    }

    internal GlTextureCache(IGlTextureApi gl, ITextureDataSource? source = null)
    {
        _gl = gl ?? throw new ArgumentNullException(nameof(gl));
        _source = source ?? new ShimTextureDataSource();
        UE.RenderHooks.TextureChanged += Invalidate;
        UE.RenderHooks.TextureDestroyed += EnqueueEviction;
    }

    /// <summary>
    /// When true, DXT data is always decoded on the CPU even if S3TC is available. Toggling marks cached
    /// compressed textures dirty so they re-upload with the new path on the next <see cref="Get"/>.
    /// </summary>
    public bool ForceCpuDecode
    {
        get => _forceCpuDecode;
        set
        {
            if (_forceCpuDecode == value) return;
            _forceCpuDecode = value;
            foreach (Entry entry in _entries.Values)
            {
                if (entry.IsCompressed)
                {
                    entry.Dirty = true;
                    entry.Failed = false;
                }
            }
        }
    }

    /// <summary>
    /// Optional diagnostic callback invoked whenever a texture upload fails and falls back to <see cref="White"/>.
    /// </summary>
    public Action<UE.Texture, string>? OnUploadFailed { get; set; }

    /// <summary>True when GL_EXT_texture_compression_s3tc is exposed by the current context (queried once).</summary>
    public bool SupportsS3tc => _s3tc ??= _gl.SupportsExtension("GL_EXT_texture_compression_s3tc");

    /// <summary>Number of textures currently tracked by the cache (excluding the white fallback).</summary>
    public int CachedCount => _entries.Count;

    public uint White
    {
        get
        {
            ThrowIfDisposed();
            if (_white == 0) _white = CreateWhite();
            return _white;
        }
    }

    public uint Get(UE.Texture? texture)
    {
        ThrowIfDisposed();
        PruneDestroyed();
        if (texture is null || texture.IsDestroyed) return White;

        if (!_entries.TryGetValue(texture, out Entry? entry))
        {
            entry = new Entry();
            _entries[texture] = entry;
            entry.Dirty = true;
        }

        if (entry.Dirty)
        {
            if (entry.Name == 0) entry.Name = _gl.GenTexture();
            bool ok;
            int mipCount;
            bool isCompressed;
            try
            {
                ok = Upload(entry.Name, texture, out mipCount, out isCompressed);
            }
            catch
            {
                _gl.DeleteTexture(entry.Name);
                entry.Name = 0;
                entry.Dirty = true;
                throw;
            }

            entry.Dirty = false;
            if (!ok)
            {
                _gl.DeleteTexture(entry.Name);
                entry.Name = 0;
                entry.Failed = true;
            }
            else
            {
                entry.Failed = false;
                entry.MipCount = mipCount;
                entry.IsCompressed = isCompressed;
                entry.LastWrap = texture.wrapMode;
                entry.LastFilter = texture.filterMode;
            }
        }
        else if (!entry.Failed && (entry.LastWrap != texture.wrapMode || entry.LastFilter != texture.filterMode))
        {
            int prev = BindTexture2D(entry.Name);
            try
            {
                SetParameters(entry.MipCount, texture.wrapMode, texture.filterMode);
            }
            finally
            {
                RestoreBinding(prev);
            }
            entry.LastWrap = texture.wrapMode;
            entry.LastFilter = texture.filterMode;
        }

        return entry.Failed ? White : entry.Name;
    }

    /// <summary>Marks the texture dirty so the next Get re-uploads it. Unknown textures are ignored.</summary>
    public void Invalidate(UE.Texture texture)
    {
        if (texture is null || _disposed) return;
        if (_entries.TryGetValue(texture, out Entry? entry))
        {
            entry.Dirty = true;
            entry.Failed = false;
        }
    }

    /// <summary>
    /// Deletes GL textures for any shim textures that have been destroyed since the last call.
    /// Must be called on the GL thread (also invoked automatically by <see cref="Get"/>).
    /// </summary>
    public void PruneDestroyed()
    {
        ThrowIfDisposed();
        while (_pendingEvictions.TryDequeue(out UE.Texture? destroyed))
        {
            if (_entries.Remove(destroyed, out Entry? entry) && entry.Name != 0)
            {
                _gl.DeleteTexture(entry.Name);
                entry.Name = 0;
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        UE.RenderHooks.TextureChanged -= Invalidate;
        UE.RenderHooks.TextureDestroyed -= EnqueueEviction;
        while (_pendingEvictions.TryDequeue(out _)) { }
        foreach (Entry entry in _entries.Values)
            if (entry.Name != 0) _gl.DeleteTexture(entry.Name);
        _entries.Clear();
        if (_white != 0) _gl.DeleteTexture(_white);
        _white = 0;
    }

    private void EnqueueEviction(UE.Texture texture)
    {
        if (texture is null || _disposed) return;
        _pendingEvictions.Enqueue(texture);
    }

    private void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(GlTextureCache));
    }

    private void ReportFailure(UE.Texture texture, string reason)
    {
        OnUploadFailed?.Invoke(texture, reason);
    }

    private uint CreateWhite()
    {
        uint name = _gl.GenTexture();
        byte[] white = { 255, 255, 255, 255 };
        int prev = BindTexture2D(name);
        try
        {
            Upload2D(0, 1, 1, white);
            SetParameters(1, UE.TextureWrapMode.Clamp, UE.FilterMode.Point);
        }
        finally
        {
            RestoreBinding(prev);
        }
        return name;
    }

    private bool Upload(uint name, UE.Texture texture, out int uploadedMipCount, out bool isCompressed)
    {
        uploadedMipCount = 1;
        isCompressed = false;

        TextureImage? img = _source.Resolve(texture);
        if (img is null)
        {
            ReportFailure(texture, "Texture data source returned null.");
            return false;
        }
        if (!UnityTextureFormat.IsSupported(img.UnityFormat))
        {
            ReportFailure(texture, $"Unsupported Unity texture format {img.UnityFormat}.");
            return false;
        }

        bool compressed = UnityTextureFormat.IsCompressed(img.UnityFormat);
        isCompressed = compressed;
        if (compressed && img.Levels.Length < img.MipCount)
        {
            ReportFailure(texture, $"Compressed texture declared {img.MipCount} mip levels but supplied {img.Levels.Length}.");
            return false;
        }

        bool nativeDxt = compressed && !_forceCpuDecode && SupportsS3tc;
        DrainErrors();
        int prev = BindTexture2D(name);
        try
        {
            if (compressed)
            {
                for (int level = 0; level < img.MipCount; level++)
                {
                    int w = UnityTextureFormat.MipDimension(img.Width, level);
                    int h = UnityTextureFormat.MipDimension(img.Height, level);
                    byte[] data = img.Levels[level];
                    if (nativeDxt)
                    {
                        int need = UnityTextureFormat.CompressedLevelBytes(img.UnityFormat, w, h);
                        if (data.Length < need)
                        {
                            ReportFailure(texture, $"Compressed mip {level} length {data.Length} is smaller than required {need} bytes.");
                            return false;
                        }
                        UploadCompressed(level, w, h, img.UnityFormat, data, need);
                    }
                    else
                    {
                        byte[]? rgba = TextureDecoders.DecodeCompressed(img.UnityFormat, w, h, data);
                        if (rgba is null)
                        {
                            ReportFailure(texture, $"Failed to decode compressed format {img.UnityFormat} at mip {level}.");
                            return false;
                        }
                        Upload2D(level, w, h, rgba);
                    }
                }
                if (CheckUploadError(texture)) return false;
                SetParameters(img.MipCount, img.Wrap, img.Filter);
                if (CheckUploadError(texture)) return false;
                uploadedMipCount = img.MipCount;
            }
            else
            {
                byte[]? rgba = TextureDecoders.ToRgba8(img.UnityFormat, img.Width, img.Height, img.Levels[0]);
                if (rgba is null)
                {
                    ReportFailure(texture, $"Failed to convert uncompressed format {img.UnityFormat} to RGBA8.");
                    return false;
                }
                Upload2D(0, img.Width, img.Height, rgba);
                if (img.MipCount > 1) _gl.GenerateMipmap2D();
                if (CheckUploadError(texture)) return false;
                SetParameters(img.MipCount, img.Wrap, img.Filter);
                if (CheckUploadError(texture)) return false;
                uploadedMipCount = img.MipCount;
            }
        }
        catch (ArgumentException ex)
        {
            // Malformed level data: treat as unsupported and show white.
            ReportFailure(texture, ex.Message);
            return false;
        }
        finally
        {
            RestoreBinding(prev);
        }
        return true;
    }

    private void DrainErrors()
    {
        for (int i = 0; i < 16; i++)
        {
            if (_gl.GetError() == GLEnum.NoError) break;
        }
    }

    private bool CheckUploadError(UE.Texture texture)
    {
        GLEnum err = _gl.GetError();
        if (err == GLEnum.NoError) return false;
        DrainErrors();
        ReportFailure(texture, $"OpenGL error during texture upload: {err}.");
        return true;
    }

    private void Upload2D(int level, int w, int h, byte[] rgba)
    {
        int prevAlign = _gl.GetUnpackAlignment();
        if (prevAlign != 1) _gl.SetUnpackAlignment(1);
        try
        {
            _gl.TexImage2D(level, w, h, rgba);
        }
        finally
        {
            if (prevAlign != 1) _gl.SetUnpackAlignment(prevAlign);
        }
    }

    private void UploadCompressed(int level, int w, int h, int unityFormat, byte[] data, int size)
    {
        uint fmt = unityFormat == UnityTextureFormat.DXT1
            ? GL_COMPRESSED_RGB_S3TC_DXT1_EXT
            : GL_COMPRESSED_RGBA_S3TC_DXT5_EXT;
        _gl.CompressedTexImage2D(level, w, h, fmt, data, size);
    }

    private void SetParameters(int mipCount, UE.TextureWrapMode wrap, UE.FilterMode filter)
    {
        bool mips = mipCount > 1;
        uint wrapMode = wrap switch
        {
            UE.TextureWrapMode.Clamp => GL_CLAMP_TO_EDGE,
            UE.TextureWrapMode.MirrorOnce => GL_CLAMP_TO_EDGE,
            UE.TextureWrapMode.Mirror => GL_MIRRORED_REPEAT,
            _ => (uint)GLEnum.Repeat,
        };
        uint minFilter;
        uint magFilter;
        switch (filter)
        {
            case UE.FilterMode.Point:
                magFilter = (uint)GLEnum.Nearest;
                minFilter = mips ? GL_NEAREST_MIPMAP_NEAREST : (uint)GLEnum.Nearest;
                break;
            case UE.FilterMode.Trilinear:
                magFilter = (uint)GLEnum.Linear;
                minFilter = mips ? GL_LINEAR_MIPMAP_LINEAR : (uint)GLEnum.Linear;
                break;
            default:
                magFilter = (uint)GLEnum.Linear;
                minFilter = mips ? GL_LINEAR_MIPMAP_NEAREST : (uint)GLEnum.Linear;
                break;
        }

        _gl.TexParameter2D(TextureParameterName.TextureWrapS, (int)wrapMode);
        _gl.TexParameter2D(TextureParameterName.TextureWrapT, (int)wrapMode);
        _gl.TexParameter2D(TextureParameterName.TextureMinFilter, (int)minFilter);
        _gl.TexParameter2D(TextureParameterName.TextureMagFilter, (int)magFilter);
        _gl.TexParameter2D(TextureParameterName.TextureMaxLevel, Math.Max(0, mipCount - 1));
    }

    private int BindTexture2D(uint name)
    {
        int prev = _gl.GetBoundTexture2D();
        _gl.BindTexture2D(name);
        return prev;
    }

    private void RestoreBinding(int prev) => _gl.BindTexture2D((uint)prev);

    private sealed class Entry
    {
        public uint Name { get; set; }
        public bool Dirty { get; set; }
        public bool Failed { get; set; }
        public int MipCount { get; set; } = 1;
        public bool IsCompressed { get; set; }
        public UE.TextureWrapMode LastWrap { get; set; }
        public UE.FilterMode LastFilter { get; set; }
    }
}
