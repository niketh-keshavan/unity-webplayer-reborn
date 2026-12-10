using System.Diagnostics;
using System.Text.Json;
using Uwp.ApiGen;

namespace Uwp.Formats.Tests;

public sealed class ApiGeneratorTests
{
    [Fact]
    public async Task RegenerationIsDeterministicAndHandWrittenMembersWin()
    {
        var temp = Directory.CreateTempSubdirectory("uwp-apigen-");
        try
        {
            string runtime = await Compile(temp, "Runtime", "UnityEngine", """
                namespace UnityEngine;
                public enum ApiGenMode : byte { Zero = 0, Later = 17, Max = 255 }
                public class ApiGenProbe {
                    public const long Limit = 1234567890123L;
                    public int Implemented() => 0;
                    public string GetNew(int value = 7) => "oracle";
                    public int Number { get; set; }
                    public ApiGenMode Mode => ApiGenMode.Max;
                }
                """);
            string game = await Compile(temp, "Game", "Game", """
                using UnityEngine;
                public static class Entry {
                    public static string Read(ApiGenProbe probe) {
                        probe.Number = 5;
                        return probe.Implemented() + probe.GetNew() + probe.Number + probe.Mode;
                    }
                }
                """, $"<ItemGroup><Reference Include=\"UnityEngine\"><HintPath>{runtime}</HintPath></Reference></ItemGroup>");
            const string hand = """
                namespace UnityEngine;
                public partial class ApiGenProbe { public int Implemented() => 42; }
                [System.AttributeUsage(System.AttributeTargets.All)]
                internal sealed class ApiStubAttribute : System.Attribute { }
                internal static class StubHits { internal static void Record(string name, ref int flag) { } }
                """;
            string shim = await Compile(temp, "Shim", "UnityEngine", hand);
            var input = RuntimeApi.Read(runtime, temp.FullName);
            var references = new References();
            using (var file = File.OpenRead(game)) references.ReadAssembly(file, input.Rank);
            string output = Path.Combine(temp.FullName, "Shim", "Generated");
            string report = Path.Combine(temp.FullName, "report.json");
            Uwp.ApiGen.Program.Generate([input], references, shim, output, report);
            string fileName = Path.Combine(output, "EraSurface.Generated.cs");
            string generated = File.ReadAllText(fileName);
            string firstReport = File.ReadAllText(report);
            Assert.DoesNotContain("Implemented", generated);
            Assert.Contains("@Max = 255", generated);
            Assert.Contains("(int)(7)", generated);
            Assert.Contains("ApiGenProbe.GetNew", generated);
            Assert.Contains("1234567890123L", generated);
            Uwp.ApiGen.Program.Generate([input], references, shim, output, report);
            Assert.Equal(generated, File.ReadAllText(fileName));
            Assert.Equal(firstReport, File.ReadAllText(report));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [SkippableFact]
    public void ReadsKnownEnumValuesFromALocalRuntime()
    {
        string? root = Environment.GetEnvironmentVariable("UWP_UNITY_RUNTIME_DIR");
        Skip.If(string.IsNullOrEmpty(root) || !Directory.Exists(root),
            "Set UWP_UNITY_RUNTIME_DIR to a folder containing UnityEngine.dll files.");
        string? dll = Directory.EnumerateFiles(root!, "UnityEngine.dll", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .FirstOrDefault();
        Skip.If(dll is null, "No UnityEngine.dll found under UWP_UNITY_RUNTIME_DIR.");

        var types = AssemblyMetadata.Read(dll!, out _);
        Assert.Equal("0", types["UnityEngine.SendMessageOptions"].Fields.Single(f => f.Name == "RequireReceiver").Value);
        Assert.Equal("1", types["UnityEngine.SendMessageOptions"].Fields.Single(f => f.Name == "DontRequireReceiver").Value);
        Assert.Equal("0", types["UnityEngine.Space"].Fields.Single(f => f.Name == "World").Value);
        Assert.Equal("1", types["UnityEngine.Space"].Fields.Single(f => f.Name == "Self").Value);
        Assert.Equal("0", types["UnityEngine.PlayMode"].Fields.Single(f => f.Name == "StopSameLayer").Value);
        Assert.Equal("4", types["UnityEngine.PlayMode"].Fields.Single(f => f.Name == "StopAll").Value);
    }

    private static async Task<string> Compile(DirectoryInfo root, string folder, string assembly, string source, string items = "")
    {
        string path = Path.Combine(root.FullName, folder);
        Directory.CreateDirectory(path);
        string project = Path.Combine(path, "Fixture.csproj");
        File.WriteAllText(project, $"""
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework><AssemblyName>{assembly}</AssemblyName></PropertyGroup>
              {items}
            </Project>
            """);
        File.WriteAllText(Path.Combine(path, "Fixture.cs"), source);
        using var process = Process.Start(new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = path,
            ArgumentList = { "build", project, "-warnaserror", "-nodeReuse:false", "--nologo" },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        })!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { process.Kill(entireProcessTree: true); throw; }
        Assert.True(process.ExitCode == 0, (await stdout) + (await stderr));
        return Path.Combine(path, "bin", "Debug", "net10.0", assembly + ".dll");
    }
}
