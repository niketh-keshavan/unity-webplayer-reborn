#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.IO.Compression;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Silk.NET.Input;
using Uwp.Backend.SilkGL.Window;
using Uwp.Cli;
using Uwp.Runtime.Player;
using UnityEngine;

namespace Uwp.Formats.Tests;

/// <summary>Key mapping, the window input source, PNG encoding and the offscreen GL path (skipped without GL).</summary>
public class SilkWindowTests
{
    // ---- key mapping ----

    [Theory]
    [InlineData(Key.A, KeyCode.A)]
    [InlineData(Key.Z, KeyCode.Z)]
    [InlineData(Key.Number0, KeyCode.Alpha0)]
    [InlineData(Key.Number9, KeyCode.Alpha9)]
    [InlineData(Key.Keypad0, KeyCode.Keypad0)]
    [InlineData(Key.Keypad9, KeyCode.Keypad9)]
    [InlineData(Key.F1, KeyCode.F1)]
    [InlineData(Key.F15, KeyCode.F15)]
    [InlineData(Key.Space, KeyCode.Space)]
    [InlineData(Key.Enter, KeyCode.Return)]
    [InlineData(Key.Escape, KeyCode.Escape)]
    [InlineData(Key.Tab, KeyCode.Tab)]
    [InlineData(Key.Backspace, KeyCode.Backspace)]
    [InlineData(Key.Left, KeyCode.LeftArrow)]
    [InlineData(Key.Right, KeyCode.RightArrow)]
    [InlineData(Key.Up, KeyCode.UpArrow)]
    [InlineData(Key.Down, KeyCode.DownArrow)]
    [InlineData(Key.ShiftLeft, KeyCode.LeftShift)]
    [InlineData(Key.ShiftRight, KeyCode.RightShift)]
    [InlineData(Key.ControlLeft, KeyCode.LeftControl)]
    [InlineData(Key.ControlRight, KeyCode.RightControl)]
    [InlineData(Key.AltLeft, KeyCode.LeftAlt)]
    [InlineData(Key.AltRight, KeyCode.RightAlt)]
    [InlineData(Key.Apostrophe, KeyCode.Quote)]
    [InlineData(Key.GraveAccent, KeyCode.BackQuote)]
    [InlineData(Key.BackSlash, KeyCode.Backslash)]
    [InlineData(Key.Equal, KeyCode.Equals)]
    [InlineData(Key.KeypadEnter, KeyCode.KeypadEnter)]
    [InlineData(Key.KeypadDecimal, KeyCode.KeypadPeriod)]
    [InlineData(Key.NumLock, KeyCode.Numlock)]
    [InlineData(Key.PrintScreen, KeyCode.Print)]
    public void SilkKeysMapToUnityKeyCodes(Key key, KeyCode expected)
    {
        Assert.Equal(expected, SilkKeyMap.ToKeyCode(key));
    }

    [Fact]
    public void SuperKeysMapToPlatformAppropriateUnityKeyCodes()
    {
        Assert.Equal(KeyCode.LeftWindows, SilkKeyMap.ToKeyCode(Key.SuperLeft, isWindows: true));
        Assert.Equal(KeyCode.RightWindows, SilkKeyMap.ToKeyCode(Key.SuperRight, isWindows: true));
        Assert.Equal(KeyCode.LeftCommand, SilkKeyMap.ToKeyCode(Key.SuperLeft, isWindows: false));
        Assert.Equal(KeyCode.RightCommand, SilkKeyMap.ToKeyCode(Key.SuperRight, isWindows: false));
    }

    [Theory]
    [InlineData(Key.Unknown)]
    [InlineData(Key.World1)]
    [InlineData(Key.F25)]
    public void KeysWithoutUnityEquivalentMapToNone(Key key)
    {
        Assert.Equal(KeyCode.None, SilkKeyMap.ToKeyCode(key));
    }

    [Fact]
    public void AllLettersAndDigitsMapContiguously()
    {
        for (int i = 0; i < 26; i++)
        {
            Assert.Equal((KeyCode)('a' + i), SilkKeyMap.ToKeyCode(Key.A + i));
        }

        for (int i = 0; i < 10; i++)
        {
            Assert.Equal((KeyCode)(KeyCode.Alpha0 + i), SilkKeyMap.ToKeyCode(Key.Number0 + i));
        }
    }

    [Theory]
    [InlineData(MouseButton.Left, KeyCode.Mouse0)]
    [InlineData(MouseButton.Right, KeyCode.Mouse1)]
    [InlineData(MouseButton.Middle, KeyCode.Mouse2)]
    [InlineData(MouseButton.Button4, KeyCode.Mouse3)]
    [InlineData(MouseButton.Button7, KeyCode.Mouse6)]
    [InlineData(MouseButton.Button8, KeyCode.None)]
    public void MouseButtonsMapToUnityMouseKeys(MouseButton button, KeyCode expected)
    {
        Assert.Equal(expected, SilkKeyMap.ToMouseKeyCode(button));
    }

    // ---- window input source: snapshot and edge logic ----

    [Fact]
    public void HeldKeyIsVisibleOnlyInCapturedSnapshot()
    {
        var src = new WindowInputSource();
        src.KeyDown(KeyCode.W);
        Assert.False(src.IsKeyHeld(KeyCode.W), "nothing is visible before Capture");

        src.Capture();
        Assert.True(src.IsKeyHeld(KeyCode.W));

        src.KeyUp(KeyCode.W);
        Assert.True(src.IsKeyHeld(KeyCode.W), "release is not visible until the next Capture");

        src.Capture();
        Assert.False(src.IsKeyHeld(KeyCode.W));
    }

    [Fact]
    public void TapBetweenCapturesIsReportedHeldForOneSnapshot()
    {
        var src = new WindowInputSource();
        src.KeyDown(KeyCode.Space);
        src.KeyUp(KeyCode.Space);

        src.Capture();
        Assert.True(src.IsKeyHeld(KeyCode.Space), "a tap must not be lost");

        src.Capture();
        Assert.False(src.IsKeyHeld(KeyCode.Space));
    }

    [Fact]
    public void RepeatedKeyDownDoesNotRelatchWhileHeld()
    {
        var src = new WindowInputSource();
        src.KeyDown(KeyCode.A);
        src.Capture();
        src.KeyDown(KeyCode.A); // key repeat from the OS
        src.Capture();
        Assert.True(src.IsKeyHeld(KeyCode.A));
    }

    [Fact]
    public void MouseDeltaAccumulatesAndResetsPerCapture()
    {
        var src = new WindowInputSource();
        src.MouseMoved(100, 100);
        src.Capture();
        src.MouseMoved(110, 95);
        src.MouseMoved(120, 90);
        src.Capture();

        Assert.Equal(120f, src.MouseX);
        Assert.Equal(90f, src.MouseY);
        Assert.Equal(20f, src.MouseDeltaX);
        Assert.Equal(-10f, src.MouseDeltaY);

        src.Capture();
        Assert.Equal(0f, src.MouseDeltaX);
        Assert.Equal(0f, src.MouseDeltaY);
        Assert.Equal(120f, src.MouseX);
    }

    [Fact]
    public void ScrollAndTextAreConsumedByCapture()
    {
        var src = new WindowInputSource();
        src.Scrolled(1.5f);
        src.Scrolled(0.5f);
        src.TextTyped('h');
        src.TextTyped('i');
        src.Capture();

        Assert.Equal(2f, src.ScrollDelta);
        Assert.Equal("hi", src.InputString);

        src.Capture();
        Assert.Equal(0f, src.ScrollDelta);
        Assert.Equal(string.Empty, src.InputString);
    }

    [Fact]
    public void ReleaseAllClearsStuckKeys()
    {
        var src = new WindowInputSource();
        src.KeyDown(KeyCode.LeftShift);
        src.Capture();
        src.ReleaseAll();
        src.Capture();
        Assert.False(src.IsKeyHeld(KeyCode.LeftShift));
    }

    [Fact]
    public void ReleaseAllBeforeCaptureClearsPendingPresses()
    {
        var src = new WindowInputSource();
        src.KeyDown(KeyCode.W);
        src.ReleaseAll();
        src.Capture();
        Assert.False(src.IsKeyHeld(KeyCode.W), "focus loss before Capture must not deliver a stale press");
    }

    [Fact]
    public void WindowInputReachesUnityEngineInput()
    {
        var src = new WindowInputSource();
        try
        {
            Input.SetSource(src);
            Input.ResetAxesToDefaults();
            Input.ClearState();
            Time.BeginFrame(0.02f);

            // A tap that goes down and up between two captures is held for exactly one frame.
            src.KeyDown(KeyCode.Space);
            src.KeyUp(KeyCode.Space);
            src.Capture();
            Input.BeginFrame();
            Assert.True(Input.GetKeyDown(KeyCode.Space));
            Assert.True(Input.GetKey(KeyCode.Space));
            Assert.False(Input.GetKeyUp(KeyCode.Space));

            src.Capture();
            Input.BeginFrame();
            Assert.False(Input.GetKey(KeyCode.Space));
            Assert.True(Input.GetKeyUp(KeyCode.Space));

            // Mouse button and position follow the same path.
            src.MouseMoved(40f, 50f);
            src.KeyDown(KeyCode.Mouse0);
            src.Capture();
            Input.BeginFrame();
            Assert.True(Input.GetMouseButtonDown(0));
            Assert.Equal(40f, Input.mousePosition.x);

            // Typed text reaches Input.inputString for one frame.
            src.TextTyped('q');
            src.Capture();
            Input.BeginFrame();
            Assert.Equal("q", Input.inputString);
        }
        finally
        {
            Input.SetSource(null);
            Input.ClearState();
        }
    }

    [Fact]
    public void ShimVirtualAxesAndMouseYFollowUnityConventions()
    {
        var src = new WindowInputSource();
        try
        {
            Input.SetSource(src);
            Input.ResetAxesToDefaults();
            Input.ClearState();
            Time.BeginFrame(0.1f);

            // Key-driven virtual axes (Horizontal / Vertical / Fire1).
            src.KeyDown(KeyCode.D);
            src.KeyDown(KeyCode.W);
            src.KeyDown(KeyCode.Mouse0);
            src.MouseMoved(100, 100);
            src.Capture();
            Input.BeginFrame();

            Assert.Equal(1f, Input.GetAxisRaw("Horizontal"));
            Assert.Equal(1f, Input.GetAxisRaw("Vertical"));
            Assert.True(Input.GetButton("Fire1"));

            // Moving mouse UP in top-left window coordinates (y decreases: 100 -> 80) must give positive Mouse Y.
            src.MouseMoved(115, 80);
            src.Scrolled(2f);
            src.Capture();
            Input.BeginFrame();

            Assert.Equal(15f, Input.GetAxisRaw("Mouse X"));
            Assert.Equal(20f, Input.GetAxisRaw("Mouse Y"));
            Assert.Equal(2f, Input.GetAxisRaw("Mouse ScrollWheel"));

            // Moving mouse DOWN (y increases: 80 -> 110) must give negative Mouse Y.
            src.MouseMoved(115, 110);
            src.Capture();
            Input.BeginFrame();

            Assert.Equal(-30f, Input.GetAxisRaw("Mouse Y"));
        }
        finally
        {
            Input.SetSource(null);
            Input.ClearState();
        }
    }

    [Fact]
    public void InputClearStateClearsHeldKeysAfterSourceDetaches()
    {
        var src = new WindowInputSource();
        try
        {
            Input.SetSource(src);
            src.KeyDown(KeyCode.E);
            src.Capture();
            Input.BeginFrame();
            Assert.True(Input.GetKey(KeyCode.E));

            Input.SetSource(null);
            Input.ClearState();
            Assert.False(Input.GetKey(KeyCode.E));
            Assert.False(Input.anyKey);
        }
        finally
        {
            Input.SetSource(null);
            Input.ClearState();
        }
    }

    [Fact]
    public void ShimInputReportsPressAndReleaseEdgesFromTheSource()
    {
        var src = new WindowInputSource();
        try
        {
            Input.SetSource(src);

            src.KeyDown(KeyCode.Mouse0);
            src.Capture();
            Input.BeginFrame();
            Assert.True(Input.GetMouseButtonDown(0));
            Assert.True(Input.GetMouseButton(0));

            src.KeyUp(KeyCode.Mouse0);
            src.Capture();
            Input.BeginFrame();
            Assert.False(Input.GetMouseButtonDown(0));
            Assert.True(Input.GetMouseButtonUp(0));
            Assert.False(Input.GetMouseButton(0));
        }
        finally
        {
            Input.SetSource(null);
        }
    }

    [Fact]
    public void ShimMousePositionIsBottomLeftOriginAgainstScreenHeight()
    {
        var src = new WindowInputSource();
        try
        {
            Screen.SetSize(960, 600);
            Input.SetSource(src);
            src.MouseMoved(10, 50); // top-left origin, window points
            src.Capture();
            Input.BeginFrame();
            Assert.Equal(new Vector3(10f, 550f, 0f), Input.mousePosition);
        }
        finally
        {
            Input.SetSource(null);
        }
    }

    // ---- PNG encoder ----

    [Fact]
    public void PngWriterEncodesValidRgbaImage()
    {
        byte[] rgba =
        {
            255, 0, 0, 255,   0, 255, 0, 255,
            0, 0, 255, 255,   255, 255, 255, 128,
        };
        using var ms = new MemoryStream();
        PngWriter.Write(ms, 2, 2, rgba);
        byte[] png = ms.ToArray();

        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png[..8]);
        Assert.Equal(2, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)));
        Assert.Equal(2, BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4)));
        Assert.Equal(6, png[25]); // RGBA

        // IEND CRC is a fixed constant.
        Assert.Equal(new byte[] { 0xAE, 0x42, 0x60, 0x82 }, png[^4..]);

        byte[] idat = ReadChunk(png, "IDAT");
        using var inflated = new MemoryStream();
        using (var z = new ZLibStream(new MemoryStream(idat), CompressionMode.Decompress))
        {
            z.CopyTo(inflated);
        }

        byte[] scan = inflated.ToArray();
        Assert.Equal(2 * (1 + 8), scan.Length);
        Assert.Equal(0, scan[0]);
        Assert.Equal(rgba[0..8], scan[1..9]);
        Assert.Equal(0, scan[9]);
        Assert.Equal(rgba[8..16], scan[10..18]);
    }

    [Fact]
    public void PngWriterRejectsWrongDataLength()
    {
        using var ms = new MemoryStream();
        Assert.Throws<ArgumentException>(() => PngWriter.Write(ms, 2, 2, new byte[4]));
    }

    [Fact]
    public void PngWriterPreservesExistingFileWhenValidationFails()
    {
        string dir = Path.Combine(Path.GetTempPath(), "uwp-png-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "existing.png");
            byte[] sentinel = { 1, 2, 3, 4, 5 };
            File.WriteAllBytes(path, sentinel);

            Assert.Throws<ArgumentException>(() => PngWriter.Write(path, 2, 2, new byte[4]));
            Assert.Equal(sentinel, File.ReadAllBytes(path));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void PngWriterWritesAtomicallyAndRejectsSymlinkDestination()
    {
        string dir = Path.Combine(Path.GetTempPath(), "uwp-png-sym-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string target = Path.Combine(dir, "target.txt");
            byte[] sentinel = Encoding.UTF8.GetBytes("do-not-overwrite");
            File.WriteAllBytes(target, sentinel);

            string link = Path.Combine(dir, "link.png");
            try
            {
                File.CreateSymbolicLink(link, target);
            }
            catch (UnauthorizedAccessException)
            {
                // Windows without developer mode / SeCreateSymbolicLinkPrivilege.
                return;
            }
            catch (IOException)
            {
                return;
            }

            byte[] rgba = new byte[16];
            Assert.Throws<IOException>(() => PngWriter.Write(link, 2, 2, rgba));
            Assert.Equal(sentinel, File.ReadAllBytes(target));

            // Normal path writes cleanly and leaves no temp files behind.
            string outPath = Path.Combine(dir, "ok.png");
            PngWriter.Write(outPath, 2, 2, rgba);
            Assert.True(File.Exists(outPath));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void GlWindowHostValidatesOptions()
    {
        var loop = new PlayerLoop(new PlayerOptions());
        Assert.Throws<ArgumentOutOfRangeException>(() => new GlWindowHost(loop, new GlWindowOptions { Frames = -1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GlWindowHost(loop, new GlWindowOptions { Width = GlWindowHost.MaxDimension + 1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GlWindowHost(loop, new GlWindowOptions { Height = GlWindowHost.MaxDimension + 1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GlWindowHost(loop, new GlWindowOptions { Width = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GlWindowHost(loop, new GlWindowOptions { TargetFps = 0 }));
    }

    [Theory]
    [InlineData(960, 600, 1920, 1200, 2f, 2f)]
    [InlineData(800, 600, 800, 600, 1f, 1f)]
    [InlineData(0, 600, 1920, 1200, 1f, 2f)]
    [InlineData(960, 600, 0, 0, 1f, 1f)]
    public void ComputeHiDpiScaleReturnsFramebufferToWindowRatio(
        int winW, int winH, int fbW, int fbH, float expectedX, float expectedY)
    {
        (float sx, float sy) = GlWindowHost.ComputeHiDpiScale(winW, winH, fbW, fbH);
        Assert.Equal(expectedX, sx);
        Assert.Equal(expectedY, sy);
    }

    private static byte[] ReadChunk(byte[] png, string type)
    {
        int i = 8;
        while (i < png.Length)
        {
            int len = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(i, 4));
            string t = Encoding.ASCII.GetString(png, i + 4, 4);
            if (t == type) return png[(i + 8)..(i + 8 + len)];
            i += 12 + len;
        }

        throw new InvalidDataException($"no {type} chunk");
    }

    // ---- CLI wiring ----

    [Fact]
    public void ScreenshotAndPlayRequireABundleArgument()
    {
        using var err = new StringWriter();
        using var outw = new StringWriter();
        Assert.Equal(1, CliApp.Run(new[] { "screenshot" }, outw, err));
        Assert.Contains("required", err.ToString());

        using var err2 = new StringWriter();
        Assert.Equal(1, CliApp.Run(new[] { "play", "x.unity3d", "--frames" }, outw, err2));
        Assert.Contains("needs a value", err2.ToString());

        using var err3 = new StringWriter();
        Assert.Equal(1, CliApp.Run(new[] { "screenshot", "x.unity3d", "--width", "99999", "--height", "99999" }, outw, err3));
        Assert.Contains("out of range", err3.ToString());

        using var helpOut = new StringWriter();
        using var helpErr = new StringWriter();
        Assert.Equal(0, CliApp.Run(new[] { "--help" }, helpOut, helpErr));
        string help = helpOut.ToString();
        Assert.Contains("uwp play <bundle.unity3d> [--level N] [--width W] [--height H] [--fps N] [--frames N] [--mute] [--host <player.unity3d>] [--verbose]", help);
        Assert.Contains("uwp screenshot <bundle.unity3d> [--frames N] [-o out.png] [--press KEY@FRAME[:HOLD]]... [--level N] [--width W] [--height H] [--fps N] [--trace-draws trace.json] [--host <player.unity3d>] [--verbose]", help);
        Assert.Contains("--trace-draws PATH (screenshot)", help);
    }

    [Fact]
    public void ScreenshotCommandRejectsSymlinkOutput()
    {
        string dir = Path.Combine(Path.GetTempPath(), "uwp-cli-sym-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string target = Path.Combine(dir, "victim.txt");
            File.WriteAllText(target, "keep");
            string link = Path.Combine(dir, "shot.png");
            try
            {
                File.CreateSymbolicLink(link, target);
            }
            catch (UnauthorizedAccessException) { return; }
            catch (IOException) { return; }

            using var outw = new StringWriter();
            using var err = new StringWriter();
            int code = CliApp.Run(new[] { "screenshot", "missing.unity3d", "-o", link }, outw, err);
            Assert.Equal(1, code);
            Assert.Contains("symbolic link", err.ToString());
            Assert.Equal("keep", File.ReadAllText(target));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ---- offscreen GL readback ----
    // GLFW/Cocoa must run on the process main thread, and xunit runs tests off it (a test-thread
    // GLFW init deadlocks). So the GL check runs the real `uwp screenshot` in a child process, whose
    // main thread is the CLI's. It needs a local bundle (testdata is never committed) and a GL 3.3 core context;
    // when the bundle is absent, the custom FactAttribute marks the test as Skipped in xUnit.

    [RequiresSlenderBundleFact]
    public async Task OffscreenScreenshotOfBundleIsOpaqueAndRendered()
    {
        string bundle = FindSlenderBundle()!;

        string uwpDll = typeof(CliApp).Assembly.Location;
        string dir = Path.Combine(Path.GetTempPath(), "uwp-silk-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string png = Path.Combine(dir, "shot.png");
            var psi = new System.Diagnostics.ProcessStartInfo(DotnetHost.Resolve())
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add(uwpDll);
            foreach (string a in new[] { "screenshot", bundle, "--frames", "5", "--width", "64", "--height", "48", "-o", png })
                psi.ArgumentList.Add(a);

            using var proc = System.Diagnostics.Process.Start(psi)!;
            Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
            Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
            try
            {
                await proc.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                proc.Kill(entireProcessTree: true);
                Assert.Fail("uwp screenshot did not finish within 120s");
            }

            string err = await stderrTask;
            if (proc.ExitCode != 0)
            {
                // No usable OpenGL 3.3 core context (headless environment without a display).
                if (IsHeadlessGlUnavailable(err))
                    return;
                Assert.Fail($"uwp screenshot failed ({proc.ExitCode}): {err} {await stdoutTask}");
            }

            (int w, int h, byte[] pixels) = DecodeRgba(File.ReadAllBytes(png));
            Assert.Equal(64, w);
            Assert.Equal(48, h);

            // The presented frame is opaque everywhere, whatever the camera background alpha is.
            for (int i = 3; i < pixels.Length; i += 4)
            {
                Assert.Equal(255, pixels[i]);
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void TraceDrawsIsAScreenshotOptionThatNeedsAPath()
    {
        using var outw = new StringWriter();
        using var playErr = new StringWriter();
        Assert.Equal(1, CliApp.Run(new[] { "play", "x.unity3d", "--trace-draws", "t.json" }, outw, playErr));
        Assert.Contains("unknown option '--trace-draws'", playErr.ToString());

        using var shotErr = new StringWriter();
        Assert.Equal(1, CliApp.Run(new[] { "screenshot", "x.unity3d", "--trace-draws" }, outw, shotErr));
        Assert.Contains("--trace-draws needs an output path", shotErr.ToString());
    }

    /// <summary>
    /// #185 end to end: the Blurst splash logos are GUITextures sized by their transform scale. The real CLI writes the
    /// PNG and a draw trace whose GUI rows carry the logo's screen rect, and the frame is no longer one flat colour.
    /// </summary>
    [SkippableFact]
    public async Task ScreenshotTraceDrawsRecordsTheFrameThatWasCaptured()
    {
        string bundle = TestBundles.Require("blurst.com__crane-wars__crane-wars.unity3d");
        string uwpDll = typeof(CliApp).Assembly.Location;
        string dir = Path.Combine(Path.GetTempPath(), "uwp-trace-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string png = Path.Combine(dir, "shot.png");
            string json = Path.Combine(dir, "trace.json");
            var psi = new System.Diagnostics.ProcessStartInfo(DotnetHost.Resolve())
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add(uwpDll);
            foreach (string a in new[] { "screenshot", bundle, "--frames", "300", "-o", png, "--trace-draws", json })
                psi.ArgumentList.Add(a);

            using var proc = System.Diagnostics.Process.Start(psi)!;
            Task<string> stderrTask = proc.StandardError.ReadToEndAsync();
            Task<string> stdoutTask = proc.StandardOutput.ReadToEndAsync();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(180));
            await proc.WaitForExitAsync(cts.Token);
            string err = await stderrTask;
            if (proc.ExitCode != 0 && IsHeadlessGlUnavailable(err)) return;
            Assert.True(proc.ExitCode == 0, $"uwp screenshot failed ({proc.ExitCode}): {err} {await stdoutTask}");

            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(json));
            System.Text.Json.JsonElement root = doc.RootElement;
            Assert.Equal(300, root.GetProperty("Frame").GetInt32());
            Assert.Contains(root.GetProperty("Cameras").EnumerateArray(), c => c.GetProperty("Rendered").GetBoolean());
            System.Text.Json.JsonElement logo = root.GetProperty("Gui").EnumerateArray()
                .First(g => g.GetProperty("Source").GetString()!.StartsWith("GUITexture Logo - Flashbang", StringComparison.Ordinal));
            float[] rect = logo.GetProperty("Rect").EnumerateArray().Select(e => e.GetSingle()).ToArray();
            Assert.True(rect[2] > 100f && rect[3] > 100f, $"logo rect {string.Join(",", rect)} has no size");

            (_, _, byte[] pixels) = DecodeRgba(File.ReadAllBytes(png));
            var colours = new HashSet<int>();
            for (int i = 0; i < pixels.Length; i += 4) colours.Add(pixels[i] << 16 | pixels[i + 1] << 8 | pixels[i + 2]);
            Assert.True(colours.Count > 50, $"frame has {colours.Count} colours; the logo did not draw");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static bool IsHeadlessGlUnavailable(string stderr) =>
        stderr.Contains("GLFW", StringComparison.OrdinalIgnoreCase)
        || stderr.Contains("OpenGL", StringComparison.OrdinalIgnoreCase)
        || stderr.Contains("GlfwException", StringComparison.OrdinalIgnoreCase)
        || stderr.Contains("PlatformNotSupportedException", StringComparison.OrdinalIgnoreCase)
        || stderr.Contains("DISPLAY", StringComparison.Ordinal);

    private static string? FindSlenderBundle()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "testdata", "slender-eight-pages.unity3d");
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }

    private sealed class RequiresSlenderBundleFactAttribute : FactAttribute
    {
        public RequiresSlenderBundleFactAttribute()
        {
            if (FindSlenderBundle() is null)
            {
                Skip = "testdata/slender-eight-pages.unity3d is not present (game bundles are not committed).";
            }
        }
    }

    /// <summary>Decodes the 8-bit RGBA PNG this encoder writes (filter 0 rows only).</summary>
    private static (int W, int H, byte[] Pixels) DecodeRgba(byte[] png)
    {
        int w = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4));
        int h = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4));
        using var inflated = new MemoryStream();
        using (var z = new ZLibStream(new MemoryStream(ReadChunk(png, "IDAT")), CompressionMode.Decompress))
        {
            z.CopyTo(inflated);
        }

        byte[] scan = inflated.ToArray();
        int stride = w * 4;
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            Assert.Equal(0, scan[y * (stride + 1)]);
            Array.Copy(scan, y * (stride + 1) + 1, pixels, y * stride, stride);
        }

        return (w, h, pixels);
    }
}
