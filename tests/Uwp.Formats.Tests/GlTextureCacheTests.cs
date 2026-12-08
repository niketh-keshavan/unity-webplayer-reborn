#nullable enable

using System;
using System.Runtime.InteropServices;
using System.Threading;
using Silk.NET.Core.Contexts;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;
using Uwp.Backend.SilkGL.Textures;
using UE = UnityEngine;

namespace Uwp.Formats.Tests;

/// <summary>
/// Marks a test that requires a live OpenGL core context. On macOS, probes an offscreen CGL 4.1 core
/// context (which works on any thread, unlike GLFW). On Linux without DISPLAY/WAYLAND_DISPLAY or when no
/// GL context can be created, xUnit explicitly reports the test as Skipped instead of falsely passing.
/// </summary>
internal sealed class GlFactAttribute : FactAttribute
{
    private static readonly Lazy<string?> UnavailableReason = new(() =>
    {
        if (OperatingSystem.IsMacOS())
        {
            return CglContext.Probe();
        }
        if (OperatingSystem.IsLinux() &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")) &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")))
        {
            return "No DISPLAY or WAYLAND_DISPLAY available for OpenGL window creation.";
        }
        return null;
    });

    public GlFactAttribute()
    {
        string? reason = UnavailableReason.Value;
        if (reason is not null) Skip = reason;
    }
}

/// <summary>
/// Offscreen macOS CGL 4.1 core context (works on any thread inside xUnit, no GLFW window needed).
/// </summary>
internal sealed class CglContext : IDisposable
{
    private const string Framework = "/System/Library/Frameworks/OpenGL.framework/OpenGL";
    private const int kCGLPFAAccelerated = 73;
    private const int kCGLPFAOpenGLProfile = 99;
    private const int kCGLOGLPVersion_GL4_Core = 0x4100;

    [DllImport(Framework)] private static extern int CGLChoosePixelFormat(int[] attribs, out IntPtr pix, out int npix);
    [DllImport(Framework)] private static extern int CGLCreateContext(IntPtr pix, IntPtr share, out IntPtr ctx);
    [DllImport(Framework)] private static extern int CGLSetCurrentContext(IntPtr ctx);
    [DllImport(Framework)] private static extern int CGLDestroyContext(IntPtr ctx);
    [DllImport(Framework)] private static extern int CGLDestroyPixelFormat(IntPtr pix);

    private readonly IntPtr _ctx;

    private CglContext(IntPtr ctx, GL gl)
    {
        _ctx = ctx;
        Gl = gl;
    }

    public GL Gl { get; }

    public static string? Probe()
    {
        try
        {
            int[] attribs = { kCGLPFAAccelerated, kCGLPFAOpenGLProfile, kCGLOGLPVersion_GL4_Core, 0 };
            if (CGLChoosePixelFormat(attribs, out IntPtr pix, out int npix) != 0 || pix == IntPtr.Zero || npix == 0)
                return "CGLChoosePixelFormat failed (no GL core renderer).";
            int err = CGLCreateContext(pix, IntPtr.Zero, out IntPtr ctx);
            CGLDestroyPixelFormat(pix);
            if (err != 0 || ctx == IntPtr.Zero)
                return $"CGLCreateContext failed (error {err}).";
            CGLDestroyContext(ctx);
            return null;
        }
        catch (Exception ex)
        {
            return $"No macOS CGL context ({ex.GetType().Name}: {ex.Message}).";
        }
    }

    public static CglContext Create()
    {
        int[] attribs = { kCGLPFAAccelerated, kCGLPFAOpenGLProfile, kCGLOGLPVersion_GL4_Core, 0 };
        if (CGLChoosePixelFormat(attribs, out IntPtr pix, out int npix) != 0 || pix == IntPtr.Zero || npix == 0)
            throw new InvalidOperationException("CGLChoosePixelFormat failed.");
        int err = CGLCreateContext(pix, IntPtr.Zero, out IntPtr ctx);
        CGLDestroyPixelFormat(pix);
        if (err != 0 || ctx == IntPtr.Zero)
            throw new InvalidOperationException($"CGLCreateContext failed (error {err}).");
        if (CGLSetCurrentContext(ctx) != 0)
        {
            CGLDestroyContext(ctx);
            throw new InvalidOperationException("CGLSetCurrentContext failed.");
        }
        IntPtr lib = NativeLibrary.Load(Framework);
        GL gl = GL.GetApi(new LamdaNativeContext(name =>
            NativeLibrary.TryGetExport(lib, name, out IntPtr proc) ? proc : IntPtr.Zero));
        return new CglContext(ctx, gl);
    }

    public void Dispose()
    {
        CGLSetCurrentContext(IntPtr.Zero);
        CGLDestroyContext(_ctx);
    }
}

/// <summary>
/// Real OpenGL upload + readback integration tests (offscreen CGL on macOS, hidden GL 3.3 window elsewhere).
/// </summary>
public class GlTextureCacheTests
{
    private sealed class Ctx : IDisposable
    {
        private readonly IDisposable _owner;

        public Ctx(IDisposable owner, GL gl)
        {
            _owner = owner;
            Gl = gl;
        }

        public GL Gl { get; }

        public void Dispose() => _owner.Dispose();
    }

    private static void RunWithGl(Action<Ctx> body)
    {
        if (OperatingSystem.IsMacOS())
        {
            using CglContext cgl = CglContext.Create();
            using var ctx = new Ctx(cgl, cgl.Gl);
            body(ctx);
            return;
        }

        if (Environment.GetEnvironmentVariable("UWP_GL_INLINE") == "1")
        {
            using Ctx inline = CreateWindowContext();
            body(inline);
            return;
        }

        Exception? failure = null;
        var worker = new Thread(() =>
        {
            try
            {
                using Ctx ctx = CreateWindowContext();
                body(ctx);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        })
        { IsBackground = true };
        worker.Start();
        if (!worker.Join(TimeSpan.FromSeconds(20)))
            Assert.Fail("GL worker timed out waiting for OpenGL context creation.");
        if (failure is not null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    private static Ctx CreateWindowContext()
    {
        var options = WindowOptions.Default;
        options.IsVisible = false;
        options.Size = new Vector2D<int>(16, 16);
        options.Title = "uwp-texture-tests";
        options.API = new GraphicsAPI(ContextAPI.OpenGL, ContextProfile.Core, ContextFlags.ForwardCompatible,
            new APIVersion(3, 3));
        IWindow window = Window.Create(options);
        window.Initialize();
        GL gl = GL.GetApi(window);
        return new Ctx(window, gl);
    }

    private static byte[] ReadRgba(GL gl, uint name, int width, int height)
    {
        gl.BindTexture(TextureTarget.Texture2D, name);
        byte[] buf = new byte[width * height * 4];
        gl.GetTexImage(TextureTarget.Texture2D, 0, PixelFormat.Rgba, PixelType.UnsignedByte, buf.AsSpan());
        return buf;
    }

    private static byte[] Texel(byte[] rgba, int x, int y, int width)
    {
        int o = (y * width + x) * 4;
        return new[] { rgba[o], rgba[o + 1], rgba[o + 2], rgba[o + 3] };
    }

    [GlFact]
    public void Rgba32UploadReadsBackBottomFirstAndApplyReuploads()
    {
        RunWithGl(ctx =>
        {
            using var cache = new GlTextureCache(ctx.Gl);
            var tex = new UE.Texture2D(2, 2, UE.TextureFormat.RGBA32, false);
            tex.SetPixels(new[]
            {
                new UE.Color(1f, 0f, 0f, 1f), new UE.Color(0f, 1f, 0f, 1f),   // bottom row
                new UE.Color(0f, 0f, 1f, 1f), new UE.Color(1f, 1f, 1f, 0.5f), // top row
            });
            tex.wrapMode = UE.TextureWrapMode.Clamp;
            tex.filterMode = UE.FilterMode.Point;
            tex.Apply();

            uint name = cache.Get(tex);
            Assert.NotEqual(0u, name);
            byte[] rgba = ReadRgba(ctx.Gl, name, 2, 2);
            Assert.Equal(new byte[] { 255, 0, 0, 255 }, Texel(rgba, 0, 0, 2));
            Assert.Equal(new byte[] { 0, 255, 0, 255 }, Texel(rgba, 1, 0, 2));
            Assert.Equal(new byte[] { 0, 0, 255, 255 }, Texel(rgba, 0, 1, 2));
            Assert.Equal(new byte[] { 255, 255, 255, 128 }, Texel(rgba, 1, 1, 2));

            tex.SetPixel(0, 0, new UE.Color(0f, 0f, 0f, 1f));
            tex.Apply();
            Assert.Equal(name, cache.Get(tex));
            Assert.Equal(new byte[] { 0, 0, 0, 255 }, Texel(ReadRgba(ctx.Gl, name, 2, 2), 0, 0, 2));
        });
    }

    [GlFact]
    public void NullAndUnsupportedTexturesMapToOneByOneWhite()
    {
        RunWithGl(ctx =>
        {
            using var cache = new GlTextureCache(ctx.Gl);
            uint white = cache.White;
            Assert.Equal(white, cache.Get(null));
            Assert.Equal(new byte[] { 255, 255, 255, 255 }, ReadRgba(ctx.Gl, white, 1, 1));

            var rt = new UE.RenderTexture(4, 4, 0);
            Assert.Equal(white, cache.Get(rt));
        });
    }

    [GlFact]
    public void Dxt1FromShimRawDataUploadsThroughBothNativeAndCpuPaths()
    {
        RunWithGl(ctx =>
        {
            // Red / blue endpoints, row 0 indices 0 and 1 only. Endpoints are exact on any decoder.
            byte[] block = { 0x00, 0xF8, 0x1F, 0x00, 0x04, 0x00, 0x00, 0x00 };
            foreach (bool forceCpu in new[] { false, true })
            {
                using var cache = new GlTextureCache(ctx.Gl) { ForceCpuDecode = forceCpu };
                var tex = new UE.Texture2D(4, 4, UE.TextureFormat.DXT1, false)
                {
                    wrapMode = UE.TextureWrapMode.Clamp,
                    filterMode = UE.FilterMode.Point,
                    RawData = block,
                    RawFormat = UnityTextureFormat.DXT1
                };

                uint name = cache.Get(tex);
                Assert.NotEqual(cache.White, name);
                byte[] rgba = ReadRgba(ctx.Gl, name, 4, 4);
                Assert.Equal(new byte[] { 255, 0, 0, 255 }, Texel(rgba, 0, 0, 4));
                Assert.Equal(new byte[] { 0, 0, 255, 255 }, Texel(rgba, 1, 0, 4));
            }
        });
    }

    [GlFact]
    public void Dxt5MipChainUploadsEveryLevel()
    {
        RunWithGl(ctx =>
        {
            // 4x4 base + 2x2 mip, both one block. Base is opaque black, mip is opaque white (index 0 -> endpoint).
            byte[] baseBlock = new byte[16];
            baseBlock[0] = 255; // alpha0
            baseBlock[1] = 255; // alpha1 (both endpoints opaque)
            byte[] mip = new byte[16];
            mip[0] = 255;
            mip[1] = 255;
            mip[8] = 0xFF; mip[9] = 0xFF; // colour endpoints: white (RGB565 0xFFFF)
            var image = new TextureImage(4, 4, UnityTextureFormat.DXT5, 2,
                UE.TextureWrapMode.Clamp, UE.FilterMode.Trilinear, new[] { baseBlock, mip });

            using var cache = new GlTextureCache(ctx.Gl, new ShimTextureDataSource { RawProvider = _ => image });
            uint name = cache.Get(new UE.Texture2D(4, 4, UE.TextureFormat.RGBA32, false));

            ctx.Gl.BindTexture(TextureTarget.Texture2D, name);
            // GL_TEXTURE_MAX_LEVEL = 0x813D; the Silk enum member name is not stable across versions, so use the value.
            ctx.Gl.GetTexParameter(TextureTarget.Texture2D, (GetTextureParameter)0x813D, out int maxLevel);
            Assert.Equal(1, maxLevel);
            byte[] level1 = new byte[2 * 2 * 4];
            ctx.Gl.GetTexImage(TextureTarget.Texture2D, 1, PixelFormat.Rgba, PixelType.UnsignedByte, level1.AsSpan());
            Assert.Equal(new byte[] { 255, 255, 255, 255 }, Texel(level1, 0, 0, 2));
        });
    }
}
