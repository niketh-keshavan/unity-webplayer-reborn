#nullable enable

using System;
using System.IO;
using UnityEngine;
using Uwp.Cli;
using Uwp.Runtime.Player;
using Uwp.Runtime.Player.Headless;

namespace Uwp.Formats.Tests;

/// <summary>Parsing of <c>--press KEY@FRAME[:HOLD]</c>, and the steps on which scripted keys reach Input.</summary>
// The shim's Input and object registry are process-wide statics, so the PlayerLoop collection runs these serially.
[Collection("PlayerLoop")]
public class ScriptedKeyPressTests
{
    private sealed class FakeSceneLoader : ISceneLoader
    {
        public int LevelCount => 1;

        public LoadedScene LoadLevel(int index) =>
            new LoadedScene("level0", Array.Empty<GameObject>(), Array.Empty<MonoBehaviour>(), Array.Empty<string>());
    }

    private static (int ExitCode, string Stderr) Invoke(Func<string[], TextWriter, TextWriter, int> command, params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int code = command(args, stdout, stderr);
        return (code, stderr.ToString());
    }

    [Theory]
    [InlineData("Return@400:6", KeyCode.Return, 400, 6)]
    [InlineData("Escape@900", KeyCode.Escape, 900, 1)]
    [InlineData("enter@3", KeyCode.Return, 3, 1)]
    [InlineData("SPACE@2:1", KeyCode.Space, 2, 1)]
    [InlineData(" Return @ 7 : 2 ", KeyCode.Return, 7, 2)]
    public void TryParse_ValidSpec_ReturnsKeyFrameAndHold(string text, KeyCode key, int frame, int hold)
    {
        bool ok = ScriptedKeyPress.TryParse(text, out ScriptedKeyPress? press, out string? error);

        Assert.True(ok, error);
        Assert.Null(error);
        Assert.Equal(new ScriptedKeyPress(key, frame, hold), press);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Return")]
    [InlineData("@400")]
    [InlineData("Bogus@3")]
    [InlineData("13@4")]
    [InlineData("None@3")]
    [InlineData("none@3")]
    [InlineData("-1@4")]
    [InlineData("Return@")]
    [InlineData("Return@0")]
    [InlineData("Return@-3")]
    [InlineData("Return@x")]
    [InlineData("Return@3:0")]
    [InlineData("Return@3:")]
    [InlineData("Return@3:2:1")]
    public void TryParse_InvalidSpec_ReturnsFalseWithMessage(string text)
    {
        bool ok = ScriptedKeyPress.TryParse(text, out ScriptedKeyPress? press, out string? error);

        Assert.False(ok);
        Assert.Null(press);
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void CancelKeyPress_QueuesQuitForMainThreadAndCancelsTermination()
    {
        var loop = new PlayerLoop();
        loop.Boot(new FakeSceneLoader());
        var args = (ConsoleCancelEventArgs)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ConsoleCancelEventArgs));
        PlayCommand.HandleCancelKeyPress(loop, args);
        Assert.True(args.Cancel);
        Assert.False(loop.QuitRequested);
        loop.PollHostQuitRequest();
        Assert.True(loop.QuitRequested);
        loop.PollHostQuitRequest();
        Assert.Single(loop.Report().HostEvents);
    }

    [Fact]
    public void Screenshot_PressWithUnknownKey_ReturnsOneBeforeAnyWindowOpens()
    {
        var (code, stderr) = Invoke(ScreenshotCommand.Run, "screenshot", "missing.unity3d", "--press", "Bogus@3");

        Assert.Equal(1, code);
        Assert.Contains("--press unknown key 'Bogus'", stderr);
        Assert.Contains("Usage: uwp screenshot", stderr);
    }

    [Fact]
    public void TryParse_NoneKey_IsRejectedWithItsOwnMessage()
    {
        bool ok = ScriptedKeyPress.TryParse("None@3", out ScriptedKeyPress? press, out string? error);

        Assert.False(ok);
        Assert.Null(press);
        Assert.Contains("not a pressable key", error);
        Assert.False(ScriptedKeyPress.TryResolveKey("None", out _));
    }

    [Fact]
    public void Screenshot_PressBeyondFrames_WarnsOnStderr()
    {
        var (code, stderr) = Invoke(ScreenshotCommand.Run, "screenshot", "missing.unity3d", "--frames", "10", "--press", "Return@11");

        Assert.Equal(1, code); // bundle is missing, so the run never starts; the warning is about the arguments
        Assert.Contains("Warning: 1 --press frame(s) are past --frames 10 and will never fire; first is Return@11.", stderr);
    }

    [Fact]
    public void Screenshot_PressOnLastFrame_DoesNotWarn()
    {
        var (_, stderr) = Invoke(ScreenshotCommand.Run, "screenshot", "missing.unity3d", "--frames", "10", "--press", "Return@10");

        Assert.DoesNotContain("Warning", stderr);
    }

    [Fact]
    public void RunHeadless_PressBeyondFrames_WarnsOnStderr()
    {
        var (code, stderr) = Invoke(RunHeadlessCommand.Run, "run-headless", "missing.unity3d", "--press", "Return@61", "--frames", "60");

        Assert.Equal(1, code);
        Assert.Contains("Warning: 1 --press frame(s) are past --frames 60 and will never fire; first is Return@61.", stderr);
    }

    [Fact]
    public void RunHeadless_DefaultFrames_WarnsForPressPastSixtySteps()
    {
        var (_, stderr) = Invoke(RunHeadlessCommand.Run, "run-headless", "missing.unity3d", "--press", "Return@61");

        Assert.Contains("--frames 60", stderr);
    }

    [Fact]
    public void RunHeadless_DisplayOption_IsRejectedBecauseItHasNoWindow()
    {
        var (code, stderr) = Invoke(RunHeadlessCommand.Run, "run-headless", "missing.unity3d", "--fps", "30");

        Assert.Equal(1, code);
        Assert.Contains("unknown option '--fps'", stderr);
    }

    [Fact]
    public void HeadlessInputSource_PressesWithoutFrameProvider_Throw()
    {
        var presses = new[] { new ScriptedKeyPress(KeyCode.Return, 3) };

        Assert.Throws<ArgumentException>(() => new HeadlessInputSource(Array.Empty<KeyCode>(), presses, frame: null));
    }

    [Fact]
    public void Screenshot_PressWithoutValue_ReturnsOne()
    {
        var (code, stderr) = Invoke(ScreenshotCommand.Run, "screenshot", "missing.unity3d", "--press");

        Assert.Equal(1, code);
        Assert.Contains("--press needs a value", stderr);
    }

    [Fact]
    public void Play_RejectsPress_BecauseWindowedInputIgnoresScriptedKeys()
    {
        var (code, stderr) = Invoke(PlayCommand.Run, "play", "missing.unity3d", "--press", "Return@3");

        Assert.Equal(1, code);
        Assert.Contains("unknown option '--press'", stderr);
    }

    [Fact]
    public void RunHeadless_PressWithBadFrame_ReturnsOne()
    {
        var (code, stderr) = Invoke(RunHeadlessCommand.Run, "run-headless", "missing.unity3d", "--press", "Return@0");

        Assert.Equal(1, code);
        Assert.Contains("--press frame must be an integer of at least 1", stderr);
    }

    [Fact]
    public void RunHeadless_PressWithoutValue_ReturnsOne()
    {
        var (code, stderr) = Invoke(RunHeadlessCommand.Run, "run-headless", "missing.unity3d", "--press");

        Assert.Equal(1, code);
        Assert.Contains("--press needs a value", stderr);
    }

    /// <summary>
    /// Each scripted key must read as held (GetKey) only on its steps and produce one GetKeyDown on its first step.
    /// HeldKeys must keep holding on every step. Input is sampled at the start of each Step, so checking after Step
    /// tests that step's own frame.
    /// </summary>
    [Fact]
    public void ScriptedKeys_ReachInputOnExactlyTheirSteps()
    {
        var options = new PlayerOptions
        {
            HeldKeys = new[] { KeyCode.LeftShift },
            KeyPresses = new[]
            {
                new ScriptedKeyPress(KeyCode.Return, Frame: 3, HoldFrames: 2),
                new ScriptedKeyPress(KeyCode.Escape, Frame: 5),
            },
        };
        var loop = new PlayerLoop(options);
        try
        {
            loop.Boot(new FakeSceneLoader(), 0);

            // Index 0 is unused so the arrays are indexed by 1-based step number.
            var returnHeld = new bool[7];
            var returnDown = new bool[7];
            var escapeHeld = new bool[7];
            for (int step = 1; step <= 6; step++)
            {
                loop.Step();
                Assert.Equal(step, loop.FrameCount);
                returnHeld[step] = Input.GetKey(KeyCode.Return);
                returnDown[step] = Input.GetKeyDown(KeyCode.Return);
                escapeHeld[step] = Input.GetKey(KeyCode.Escape);
                Assert.True(Input.GetKey(KeyCode.LeftShift), $"HeldKeys not held on step {step}");
            }

            Assert.Equal(new[] { false, false, false, true, true, false, false }, returnHeld);
            Assert.Equal(new[] { false, false, false, true, false, false, false }, returnDown);
            Assert.Equal(new[] { false, false, false, false, false, true, false }, escapeHeld);
        }
        finally
        {
            Input.SetSource(null);
            Input.ClearState();
        }
    }
}
