#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Uwp.Formats.Tests;

/// <summary>
/// Issue #113, call site: GlSceneRenderer.DrawCamera draws the collected TextMesh glyphs. The renderer needs a GL
/// context, so this runs the TextMeshRenderCheck program in a child process (its main thread owns the GLFW window)
/// and checks the PNG it renders. Removing the draw call makes the frame black and this test fails.
/// </summary>
public class TextMeshRenderTests
{
    [SkippableFact]
    public async Task DrawCameraRendersTextMeshGlyphsOntoTheFramebuffer()
    {
        string checkDll = Path.Combine(AppContext.BaseDirectory, "TextMeshRenderCheck.dll");
        Skip.IfNot(File.Exists(checkDll), "TextMeshRenderCheck.dll is not in the test output.");

        string dir = Path.Combine(Path.GetTempPath(), "uwp-textmesh-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string png = Path.Combine(dir, "textmesh-check.png");
            var psi = new ProcessStartInfo(DotnetHost.Resolve())
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add(checkDll);
            psi.ArgumentList.Add(png);

            using var proc = Process.Start(psi)!;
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
                Assert.Fail("TextMeshRenderCheck did not finish within 120s");
            }

            string stdout = await stdoutTask;
            string stderr = await stderrTask;
            // Exit 2: the check found no OpenGL context (headless host). Anything else is a real result.
            Skip.If(proc.ExitCode == 2, "No offscreen OpenGL context: " + stderr.Trim());
            Assert.True(proc.ExitCode == 0, $"TextMesh render check failed ({proc.ExitCode}): {stdout} {stderr}");
            Assert.True(File.Exists(png), "TextMesh render check wrote no PNG");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
