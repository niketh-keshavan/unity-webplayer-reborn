#nullable enable

using System;
using System.IO;
using Uwp.Backend.SilkGL.Window;

namespace Uwp.Cli;

/// <summary>
/// Implements <c>uwp screenshot &lt;bundle.unity3d&gt; [--frames N] [-o out.png] [--press KEY@FRAME[:HOLD]]... [--level N] [--width W] [--height H] [--fps N] [--trace-draws trace.json] [--host <player.unity3d>] [--verbose]</c>:
/// runs N fixed steps in a hidden window (OpenGL 3.3 core, FBO target), reads the final frame back and writes a PNG.
/// Scripted <c>--press</c> keys are fed to the headless input source on their steps (see <see cref="ScriptedKeyPress"/>).
/// <c>--trace-draws</c> also writes a JSON draw trace of the captured frame (cameras, renderer decisions with skip
/// reasons, GUI draws with screen rects, texture upload failures); see <see cref="Uwp.Backend.SilkGL.DrawTrace"/>.
/// <para>
/// Security note: managed game assemblies from the bundle execute in-process with the caller's privileges. Only run trusted bundles.
/// </para>
/// </summary>
public static class ScreenshotCommand
{
    public const string Usage = "uwp screenshot <bundle.unity3d> [--frames N] [-o out.png] [--press KEY@FRAME[:HOLD]]... [--level N] [--width W] [--height H] [--fps N] [--trace-draws trace.json] [--host <player.unity3d>] [--verbose]";

    private const int DefaultFrames = 60;

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        const PlayerArgOptions options = PlayerArgOptions.Display | PlayerArgOptions.Output | PlayerArgOptions.Press |
                                         PlayerArgOptions.TraceDraws;
        if (!PlayerArgs.TryParse(args, Usage, options, out PlayerArgs parsed, stderr))
        {
            return 1;
        }

        parsed.Frames ??= DefaultFrames;
        PlayerArgs.WarnPressesPastFrames(parsed.KeyPresses, parsed.Frames.Value, stderr);
        string output = parsed.Output ?? Path.GetFileNameWithoutExtension(parsed.BundlePath) + "-screenshot.png";
        if (!TryResolveOutput(output, stderr, out string fullOutput)) return 1;
        parsed.Output = fullOutput;

        if (parsed.TraceDrawsPath is not null)
        {
            if (!TryResolveOutput(parsed.TraceDrawsPath, stderr, out string fullTrace)) return 1;
            parsed.TraceDrawsPath = fullTrace;
        }

        int code = PlayCommand.Execute(parsed, stdout, stderr, offscreen: true, out GlRunResult? result);
        if (code == 0 && result is not null)
        {
            stdout.WriteLine($"Wrote {parsed.Output} ({result.FramebufferWidth}x{result.FramebufferHeight}, {result.FramesRun} frame(s))");
            if (parsed.TraceDrawsPath is not null && result.DrawTrace is not null)
            {
                File.WriteAllText(parsed.TraceDrawsPath, result.DrawTrace.ToJson());
                stdout.WriteLine($"Wrote draw trace {parsed.TraceDrawsPath} (frame {result.DrawTrace.Frame})");
            }
        }

        return code;
    }

    private static bool TryResolveOutput(string path, TextWriter stderr, out string fullPath)
    {
        fullPath = Path.GetFullPath(path);
        string? dir = Path.GetDirectoryName(fullPath);
        if (dir is not null && !Directory.Exists(dir))
        {
            stderr.WriteLine($"Error: output directory does not exist: {dir}");
            return false;
        }

        var info = new FileInfo(fullPath);
        if (info.LinkTarget is not null || (info.Exists && (info.Attributes & FileAttributes.ReparsePoint) != 0))
        {
            stderr.WriteLine($"Error: refusing to write to symbolic link: {fullPath}");
            return false;
        }

        return true;
    }
}
