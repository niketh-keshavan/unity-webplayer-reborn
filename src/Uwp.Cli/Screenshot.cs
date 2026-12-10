#nullable enable

using System;
using System.IO;
using Uwp.Backend.SilkGL.Window;

namespace Uwp.Cli;

/// <summary>
/// Implements <c>uwp screenshot &lt;bundle.unity3d&gt; [--frames N] [-o out.png] [--press KEY@FRAME[:HOLD]]... [--level N] [--width W] [--height H] [--fps N] [--host <player.unity3d>] [--verbose]</c>:
/// runs N fixed steps in a hidden window (OpenGL 3.3 core, FBO target), reads the final frame back and writes a PNG.
/// Scripted <c>--press</c> keys are fed to the headless input source on their steps (see <see cref="ScriptedKeyPress"/>).
/// <para>
/// Security note: managed game assemblies from the bundle execute in-process with the caller's privileges. Only run trusted bundles.
/// </para>
/// </summary>
public static class ScreenshotCommand
{
    public const string Usage = "uwp screenshot <bundle.unity3d> [--frames N] [-o out.png] [--press KEY@FRAME[:HOLD]]... [--level N] [--width W] [--height H] [--fps N] [--host <player.unity3d>] [--verbose]";

    private const int DefaultFrames = 60;

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        const PlayerArgOptions options = PlayerArgOptions.Display | PlayerArgOptions.Output | PlayerArgOptions.Press;
        if (!PlayerArgs.TryParse(args, Usage, options, out PlayerArgs parsed, stderr))
        {
            return 1;
        }

        parsed.Frames ??= DefaultFrames;
        PlayerArgs.WarnPressesPastFrames(parsed.KeyPresses, parsed.Frames.Value, stderr);
        string output = parsed.Output ?? Path.GetFileNameWithoutExtension(parsed.BundlePath) + "-screenshot.png";
        string fullOutput = Path.GetFullPath(output);
        string? dir = Path.GetDirectoryName(fullOutput);
        if (dir is not null && !Directory.Exists(dir))
        {
            stderr.WriteLine($"Error: output directory does not exist: {dir}");
            return 1;
        }

        var outputInfo = new FileInfo(fullOutput);
        if (outputInfo.LinkTarget is not null || (outputInfo.Exists && (outputInfo.Attributes & FileAttributes.ReparsePoint) != 0))
        {
            stderr.WriteLine($"Error: refusing to write screenshot to symbolic link: {fullOutput}");
            return 1;
        }

        parsed.Output = fullOutput;
        int code = PlayCommand.Execute(parsed, stdout, stderr, offscreen: true, out GlRunResult? result);
        if (code == 0 && result is not null)
        {
            stdout.WriteLine($"Wrote {parsed.Output} ({result.FramebufferWidth}x{result.FramebufferHeight}, {result.FramesRun} frame(s))");
        }

        return code;
    }
}
