#nullable enable

using GL = Silk.NET.OpenGL.GL;
using Texture = UnityEngine.Texture;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Silk.NET.Input;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;
using CursorMode = Silk.NET.Input.CursorMode;
using Uwp.Backend.SilkGL.Gui;
using Uwp.Runtime.Player;
using UnityEngine;

namespace Uwp.Backend.SilkGL.Window;

/// <summary>Window host configuration.</summary>
public sealed record GlWindowOptions
{
    public int Width { get; init; } = 960;
    public int Height { get; init; } = 600;
    public string Title { get; init; } = "Unity Web Player";

    /// <summary>Hidden window rendering into an FBO that is read back to <see cref="ScreenshotPath"/>.</summary>
    public bool Offscreen { get; init; }

    /// <summary>Windowed mode: fixed loop rate. Offscreen mode steps as fast as possible.</summary>
    public int TargetFps { get; init; } = 60;

    /// <summary>Frames to run. Null = until the window is closed or the game quits (windowed mode only).</summary>
    public int? Frames { get; init; }

    /// <summary>Offscreen only: PNG written from the last frame.</summary>
    public string? ScreenshotPath { get; init; }

    /// <summary>
    /// Offscreen only: record a <see cref="DrawTrace"/> of the captured (last) frame into
    /// <see cref="GlRunResult.DrawTrace"/>. Texture upload failures are collected over the whole run.
    /// </summary>
    public bool TraceDraws { get; init; }
}

public sealed record GlRunResult(int FramesRun, bool QuitRequested, string? ScreenshotPath, int FramebufferWidth, int FramebufferHeight,
    DrawTrace? DrawTrace = null);

/// <summary>Thrown when the OpenGL window, context, or offscreen framebuffer cannot be initialized.</summary>
public sealed class GlHostException : Exception
{
    public GlHostException(string message) : base(message) { }
    public GlHostException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>
/// Owns the Silk.NET window and OpenGL 3.3 core (forward-compatible) context and drives the player:
/// boot, then per frame: capture input, <see cref="PlayerLoop.Step"/>, <see cref="IGlFrameRenderer.RenderFrame"/>
/// (cameras, then GUI and OnGUI via <see cref="GuiFramePass"/>), swap. OnGUI is deferred out of Step, so it runs once
/// per frame inside the render pass. Windowed mode paces at <see cref="GlWindowOptions.TargetFps"/>. Offscreen mode
/// renders into an FBO and reads the last frame back as a PNG.
/// <para>All GL calls run on the calling (window) thread. On macOS this must be the process main thread.</para>
/// </summary>
public sealed class GlWindowHost
{
    /// <summary>Upper bound for requested window/offscreen dimensions in pixels.</summary>
    public const int MaxDimension = 16384;

    // UnityEngine.Input and UnityEngine.Screen are process-wide statics, so host runs are serialized.
    private static readonly object s_runLock = new();

    private readonly PlayerLoop _loop;
    private readonly GlWindowOptions _options;

    public GlWindowHost(PlayerLoop loop, GlWindowOptions options)
    {
        _loop = loop ?? throw new ArgumentNullException(nameof(loop));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        if (options.Width <= 0 || options.Height <= 0 || options.Width > MaxDimension || options.Height > MaxDimension)
            throw new ArgumentOutOfRangeException(nameof(options), $"Window size must be between 1 and {MaxDimension}.");
        if (options.TargetFps <= 0)
            throw new ArgumentOutOfRangeException(nameof(options), "TargetFps must be positive.");
        if (options.Frames is < 0)
            throw new ArgumentOutOfRangeException(nameof(options), "Frames must be non-negative.");
    }

    /// <summary>
    /// Boots <paramref name="level"/> of <paramref name="loader"/> and runs it. Throws
    /// <see cref="PlayerBootException"/> if the level cannot load (before any window is created).
    /// Concurrent runs in the same process are serialized so shared shim state is never interleaved.
    /// </summary>
    public GlRunResult Run(ISceneLoader loader, int level = 0) => Run(loader, level, null);

    // Start the CLI audio session before Awake and tear it down before another window can boot.
    internal GlRunResult Run(ISceneLoader loader, int level, Func<IDisposable>? startSession)
    {
        ArgumentNullException.ThrowIfNull(loader);
        lock (s_runLock)
        {
            using var session = startSession?.Invoke();
            // The GUI pass drives OnGUI once per frame; Step must not run it too.
            _loop.DeferImguiToRenderer();
            _loop.Boot(loader, level);
            return _options.Offscreen ? RunOffscreen() : RunWindowed();
        }
    }

    // ---- windowed ----

    private GlRunResult RunWindowed()
    {
        IWindow window = CreateWindow(offscreen: false);
        IInputContext? input = null;
        IScreenHost previousScreenHost = Screen.Host;
        try
        {
            InitializeWindow(window);

            GL gl;
            WindowInputSource source;
            (gl, input, source) = SetUpWindow(window);

            Vector2D<int> fbSize = EffectiveFramebufferSize(window);
            using var session = new RenderSession(gl, fbSize.X, fbSize.Y, _loop);

            Screen.Host = new WindowScreenHost(window, input, offscreen: false);
            Screen.SetSize(fbSize.X, fbSize.Y);
            Input.SetSource(source);

            var period = TimeSpan.FromSeconds(1.0 / _options.TargetFps);
            var clock = Stopwatch.StartNew();
            TimeSpan nextDue = period;
            int frames = 0;
            int maxFrames = _options.Frames ?? int.MaxValue;
            Vector2D<int> lastFbSize = fbSize;

            while (!window.IsClosing && frames < maxFrames)
            {
                _loop.PollHostQuitRequest();
                if (_loop.QuitRequested) break;
                window.DoEvents();

                if (window.IsClosing) break;

                fbSize = EffectiveFramebufferSize(window);
                if (fbSize != lastFbSize)
                {
                    lastFbSize = fbSize;
                    Screen.SetSize(fbSize.X, fbSize.Y);
                }

                session.Ctx.FramebufferWidth = fbSize.X;
                session.Ctx.FramebufferHeight = fbSize.Y;

                source.Capture();
                _loop.Step();
                session.Render();
                window.SwapBuffers();
                frames++;

                nextDue = Pace(clock, period, nextDue);
            }

            return new GlRunResult(frames, _loop.QuitRequested, null, session.Ctx.FramebufferWidth, session.Ctx.FramebufferHeight);
        }
        finally
        {
            Screen.Host = previousScreenHost;
            Input.SetSource(null);
            Input.ClearState();
            input?.Dispose();
            window.Dispose();
        }
    }

    /// <summary>Sleeps until <paramref name="nextDue"/> on the window clock; returns the next due time.</summary>
    private static TimeSpan Pace(Stopwatch clock, TimeSpan period, TimeSpan nextDue)
    {
        TimeSpan now = clock.Elapsed;
        if (nextDue > now)
        {
            Thread.Sleep(nextDue - now);
        }
        else if (now - nextDue > period * 8)
        {
            // Far behind (window drag, debugger): drop the backlog instead of bursting to catch up.
            return now + period;
        }

        return nextDue + period;
    }

    // ---- offscreen ----

    private GlRunResult RunOffscreen()
    {
        IWindow window = CreateWindow(offscreen: true);
        IInputContext? input = null;
        IScreenHost previousScreenHost = Screen.Host;
        try
        {
            InitializeWindow(window);

            GL gl;
            // The hidden window gets no device input, so its WindowInputSource is not installed. Input comes from the
            // loop's headless source (PlayerOptions.HeldKeys and KeyPresses), which Boot installed.
            (gl, input, _) = SetUpWindow(window);

            int width = _options.Width;
            int height = _options.Height;
            Screen.Host = new WindowScreenHost(window, input, offscreen: true);
            Screen.SetSize(width, height);

            using var session = new RenderSession(gl, width, height, _loop);
            using var target = new OffscreenTarget(gl, width, height);
            DrawTrace? trace = _options.TraceDraws ? new DrawTrace() : null;
            if (trace != null) session.TraceTextureFailures(trace);

            int frames = _options.Frames ?? 0;
            int ran = 0;
            for (; ran < frames && !_loop.QuitRequested; ran++)
            {
                _loop.Step();
                target.Bind();
                // The captured frame is the last one; a game quitting early leaves the trace of its last frame.
                bool traced = trace != null && (ran == frames - 1 || _loop.QuitRequested);
                if (traced) trace!.Frame = ran + 1;
                session.Render(traced ? trace : null);
            }

            // Render the final state even when zero steps ran, so the image always reflects the renderer.
            if (ran == 0)
            {
                target.Bind();
                session.Render(trace);
            }

            string? written = null;
            if (_options.ScreenshotPath is not null)
            {
                byte[] pixels = target.ReadRgba();
                PngWriter.Write(_options.ScreenshotPath, width, height, pixels);
                written = _options.ScreenshotPath;
            }

            return new GlRunResult(ran, _loop.QuitRequested, written, width, height, trace);
        }
        finally
        {
            Screen.Host = previousScreenHost;
            Input.SetSource(null);
            Input.ClearState();
            input?.Dispose();
            window.Dispose();
        }
    }

    // ---- setup helpers ----

    private IWindow CreateWindow(bool offscreen)
    {
        var options = WindowOptions.Default with
        {
            Size = new Vector2D<int>(_options.Width, _options.Height),
            Title = _options.Title,
            IsVisible = !offscreen,
            // VSync is intentionally disabled for M3; windowed mode uses fixed-rate Thread.Sleep pacing in Pace().
            VSync = false,
            ShouldSwapAutomatically = false,
            API = new GraphicsAPI(ContextAPI.OpenGL, ContextProfile.Core, ContextFlags.ForwardCompatible, new APIVersion(3, 3)),
        };

        try
        {
            return Silk.NET.Windowing.Window.Create(options);
        }
        catch (Exception ex) when (ex is not GlHostException and not ArgumentException)
        {
            throw new GlHostException($"Failed to create OpenGL window: {ex.Message}", ex);
        }
    }

    private static void InitializeWindow(IWindow window)
    {
        try
        {
            window.Initialize();
        }
        catch (Exception ex) when (ex is not GlHostException and not ArgumentException)
        {
            throw new GlHostException($"Failed to initialize OpenGL window: {ex.Message}", ex);
        }
    }

    private static Vector2D<int> EffectiveFramebufferSize(IWindow window)
    {
        Vector2D<int> fb = window.FramebufferSize;
        return fb.X > 0 && fb.Y > 0 ? fb : window.Size;
    }

    /// <summary>
    /// Computes the HiDPI ratio from window points to framebuffer pixels.
    /// Returns (1, 1) when either size is non-positive.
    /// </summary>
    internal static (float ScaleX, float ScaleY) ComputeHiDpiScale(
        int windowWidth, int windowHeight, int framebufferWidth, int framebufferHeight)
    {
        float sx = windowWidth > 0 && framebufferWidth > 0 ? (float)framebufferWidth / windowWidth : 1f;
        float sy = windowHeight > 0 && framebufferHeight > 0 ? (float)framebufferHeight / windowHeight : 1f;
        return (sx, sy);
    }

    private static (GL Gl, IInputContext Input, WindowInputSource Source) SetUpWindow(IWindow window)
    {
        GL gl = GL.GetApi(window);

        IInputContext input = window.CreateInput();
        try
        {
            var source = new WindowInputSource();

            foreach (IKeyboard keyboard in input.Keyboards)
            {
                keyboard.KeyDown += (_, key, _) => source.KeyDown(SilkKeyMap.ToKeyCode(key));
                keyboard.KeyUp += (_, key, _) => source.KeyUp(SilkKeyMap.ToKeyCode(key));
                keyboard.KeyChar += (_, c) => source.TextTyped(c);
            }

            foreach (IMouse mouse in input.Mice)
            {
                mouse.MouseMove += (_, pos) =>
                {
                    (float sx, float sy) = ComputeHiDpiScale(
                        window.Size.X, window.Size.Y, window.FramebufferSize.X, window.FramebufferSize.Y);
                    source.MouseMoved(pos.X * sx, pos.Y * sy);
                };
                mouse.MouseDown += (_, button) => source.KeyDown(SilkKeyMap.ToMouseKeyCode(button));
                mouse.MouseUp += (_, button) => source.KeyUp(SilkKeyMap.ToMouseKeyCode(button));
                mouse.Scroll += (_, wheel) => source.Scrolled(wheel.Y);
            }

            window.FocusChanged += focused =>
            {
                if (!focused) source.ReleaseAll();
            };

            return (gl, input, source);
        }
        catch
        {
            input.Dispose();
            throw;
        }
    }

    /// <summary>Forwards <see cref="Screen"/> resolution, fullscreen, and cursor requests to the Silk.NET window.</summary>
    internal sealed class WindowScreenHost : IScreenHost
    {
        private readonly IWindow _window;
        private readonly IInputContext _input;
        private readonly bool _offscreen;
        private bool _showCursor = true;
        private bool _lockCursor;

        public WindowScreenHost(IWindow window, IInputContext input, bool offscreen)
        {
            _window = window;
            _input = input;
            _offscreen = offscreen;
        }

        public void SetResolution(int width, int height, bool fullScreen)
        {
            if (_offscreen || width <= 0 || height <= 0) return;
            _window.WindowState = fullScreen ? WindowState.Fullscreen : WindowState.Normal;
            _window.Size = new Vector2D<int>(width, height);
        }

        public void SetFullScreen(bool fullScreen)
        {
            if (_offscreen) return;
            _window.WindowState = fullScreen ? WindowState.Fullscreen : WindowState.Normal;
        }

        public void SetShowCursor(bool show)
        {
            _showCursor = show;
            ApplyCursorMode();
        }

        public void SetLockCursor(bool locked)
        {
            _lockCursor = locked;
            ApplyCursorMode();
        }

        private void ApplyCursorMode()
        {
            if (_offscreen) return;
            CursorMode mode = _lockCursor
                ? CursorMode.Disabled
                : (_showCursor ? CursorMode.Normal : CursorMode.Hidden);
            foreach (IMouse mouse in _input.Mice)
            {
                mouse.Cursor.CursorMode = mode;
            }
        }
    }

    /// <summary>
    /// Per-run GL objects: the shim texture cache and the frame renderer, both built through
    /// <see cref="GlBackendFactory"/>. <see cref="Render"/> clears and draws into whatever framebuffer is bound.
    /// </summary>
    internal sealed class RenderSession : IDisposable
    {
        private readonly IGlTextureCache _textures;
        private readonly IGlFrameRenderer _renderer;

        internal RenderSession(GL gl, int framebufferWidth, int framebufferHeight, PlayerLoop loop)
        {
            _textures = GlBackendFactory.TextureCache(gl);
            try
            {
                _renderer = GlBackendFactory.FrameRenderer(gl, loop);
            }
            catch
            {
                // The ctor failed, so Dispose will never run: release the cache here or its RenderHooks
                // subscriptions and GL textures outlive the session.
                _textures.Dispose();
                throw;
            }
            Ctx = new GlContext(gl, _textures)
            {
                FramebufferWidth = framebufferWidth,
                FramebufferHeight = framebufferHeight,
            };
        }

        public GlContext Ctx { get; }

        public void Render() => _renderer.RenderFrame(Ctx);

        /// <summary>Renders one frame, recording it into <paramref name="trace"/> when that is not null.</summary>
        public void Render(DrawTrace? trace)
        {
            if (trace == null || _renderer is not GlFrameRenderer frame)
            {
                Render();
                return;
            }

            frame.Trace = trace;
            try
            {
                Render();
            }
            finally
            {
                frame.Trace = null;
            }
        }

        /// <summary>Collects texture uploads that fall back to white into <paramref name="trace"/> for the whole run.</summary>
        public void TraceTextureFailures(DrawTrace trace)
        {
            if (_textures is Textures.GlTextureCache cache)
                cache.OnUploadFailed = (texture, reason) => trace.AddTextureFailure(texture, reason);
        }

        public void Dispose()
        {
            if (_renderer is IDisposable rd) rd.Dispose();
            _textures.Dispose();
        }
    }

    /// <summary>Hidden-window render target: RGBA8 color plus depth/stencil, read back bottom-up then flipped.</summary>
    private sealed class OffscreenTarget : IDisposable
    {
        private readonly GL _gl;
        private readonly int _width;
        private readonly int _height;
        private readonly uint _fbo;
        private readonly uint _color;
        private readonly uint _depth;

        public OffscreenTarget(GL gl, int width, int height)
        {
            _gl = gl;
            _width = width;
            _height = height;

            _gl.GetInteger(GetPName.MaxRenderbufferSize, out int maxRenderbufferSize);
            if (maxRenderbufferSize > 0 && (width > maxRenderbufferSize || height > maxRenderbufferSize))
            {
                throw new GlHostException(
                    $"Requested offscreen size {width}x{height} exceeds GL_MAX_RENDERBUFFER_SIZE ({maxRenderbufferSize}).");
            }

            _color = _gl.GenRenderbuffer();
            _gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _color);
            _gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.Rgba8, (uint)width, (uint)height);

            _depth = _gl.GenRenderbuffer();
            _gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _depth);
            _gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.Depth24Stencil8, (uint)width, (uint)height);
            _gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, 0);

            _fbo = _gl.GenFramebuffer();
            _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo);
            _gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
                RenderbufferTarget.Renderbuffer, _color);
            _gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthStencilAttachment,
                RenderbufferTarget.Renderbuffer, _depth);

            GLEnum status = _gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
            if (status != GLEnum.FramebufferComplete)
            {
                Dispose();
                throw new GlHostException($"Offscreen framebuffer incomplete: {status}");
            }
        }

        public void Bind()
        {
            _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo);
            _gl.Viewport(0, 0, (uint)_width, (uint)_height);
        }

        /// <summary>Reads the FBO as top-to-bottom RGBA rows.</summary>
        public byte[] ReadRgba()
        {
            _gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _fbo);
            _gl.PixelStore(PixelStoreParameter.PackAlignment, 1);
            var bottomUp = new byte[_width * _height * 4];
            _gl.ReadPixels(0, 0, (uint)_width, (uint)_height, PixelFormat.Rgba, PixelType.UnsignedByte, bottomUp.AsSpan());
            _gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);

            int stride = _width * 4;
            var topDown = new byte[bottomUp.Length];
            for (int y = 0; y < _height; y++)
            {
                System.Buffer.BlockCopy(bottomUp, (_height - 1 - y) * stride, topDown, y * stride, stride);
            }

            return topDown;
        }

        public void Dispose()
        {
            _gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
            _gl.DeleteFramebuffer(_fbo);
            _gl.DeleteRenderbuffer(_color);
            _gl.DeleteRenderbuffer(_depth);
        }
    }
}
