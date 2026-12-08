#nullable enable

using System;
using System.IO;
using System.Linq;
using System.Text;
using Uwp.Cli;
using Uwp.Formats.Bundle;

namespace Uwp.Formats.Tests;

/// <summary>
/// Tests for path sanitization, bundle extraction, and the <c>uwp</c> command-line dispatch.
/// All temporary files and directories are created under <see cref="Path.GetTempPath"/> and removed in <c>Dispose</c>.
/// </summary>
public class CliTests
{
    private static readonly byte[] MainDataBytes = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
    private static readonly byte[] DllBytes = Encoding.UTF8.GetBytes("MZ-synthetic-assembly");

    /// <summary>
    /// Creates a unique directory under the system temp path and deletes it recursively on disposal.
    /// </summary>
    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "uwp-cli-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }

    private static byte[] BuildValidBundle() =>
        SyntheticBundleBuilder.BuildUnityFsBundle(
            "UnityFS",
            6,
            "2019.4.40f1",
            "2019.4.40f1_rev",
            new[]
            {
                ("mainData", MainDataBytes, 0u),
                ("sub/dir/Assembly-CSharp.dll", DllBytes, 4u),
            });

    private static string WriteBundle(TempDirectory temp, byte[] bytes, string name = "test.unity3d")
    {
        string path = System.IO.Path.Combine(temp.Path, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private static (int ExitCode, string Stdout, string Stderr) Invoke(params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        int exitCode = CliApp.Run(args, stdout, stderr);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    /// <summary>
    /// Returns the whitespace-separated tokens of the list row whose first token is <paramref name="path"/>.
    /// </summary>
    private static string[] FindEntryRow(string output, string path)
    {
        string? line = output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.TrimEnd('\r'))
            .FirstOrDefault(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() == path);

        Assert.NotNull(line);
        return line!.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    /// Returns the value printed after a "Label:" field line in inspect output.
    /// </summary>
    private static string FieldValue(string output, string label)
    {
        string? line = output
            .Split('\n')
            .Select(l => l.TrimEnd('\r'))
            .FirstOrDefault(l => l.StartsWith(label + ":", StringComparison.Ordinal));

        Assert.NotNull(line);
        return line!.Substring(label.Length + 1).Trim();
    }

    // ---------------------------------------------------------------------
    // 1. PathSanitizer.ResolveSafeOutputPath
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData("mainData")]
    [InlineData("sub/dir/Assembly-CSharp.dll")]
    [InlineData("a\\b\\c.bin")]
    public void ResolveSafeOutputPath_ValidRelativePath_ResolvesInsideOutputDirectory(string entryPath)
    {
        using var temp = new TempDirectory();
        string outputDirectory = System.IO.Path.Combine(temp.Path, "out");
        string fullOutput = System.IO.Path.GetFullPath(outputDirectory);

        string resolved = PathSanitizer.ResolveSafeOutputPath(outputDirectory, entryPath);

        Assert.True(
            resolved.StartsWith(fullOutput + System.IO.Path.DirectorySeparatorChar, StringComparison.Ordinal),
            $"Expected '{resolved}' to be inside '{fullOutput}'.");
        Assert.Equal(System.IO.Path.GetFullPath(resolved), resolved);
    }

    [Fact]
    public void ResolveSafeOutputPath_ValidNestedPath_MapsSegmentsUnderOutputDirectory()
    {
        using var temp = new TempDirectory();
        string outputDirectory = System.IO.Path.Combine(temp.Path, "out");

        string resolved = PathSanitizer.ResolveSafeOutputPath(outputDirectory, "a\\b\\c.bin");

        string expected = System.IO.Path.GetFullPath(
            System.IO.Path.Combine(outputDirectory, "a", "b", "c.bin"));
        Assert.Equal(expected, resolved);
    }

    [Theory]
    [InlineData("../evil.txt")]
    [InlineData("a/../../escape")]
    [InlineData("..")]
    [InlineData(".")]
    [InlineData("/etc/passwd")]
    [InlineData("\\\\server\\share\\file")]
    [InlineData("\\rooted")]
    [InlineData("C:\\windows\\system32")]
    [InlineData("C:relative")]
    [InlineData("foo\0bar")]
    [InlineData("")]
    [InlineData("   ")]
    public void ResolveSafeOutputPath_UnsafePath_ThrowsInvalidDataException(string entryPath)
    {
        using var temp = new TempDirectory();
        string outputDirectory = System.IO.Path.Combine(temp.Path, "out");

        Assert.Throws<InvalidDataException>(() =>
            PathSanitizer.ResolveSafeOutputPath(outputDirectory, entryPath));
    }

    // ---------------------------------------------------------------------
    // 2. BundleExtractor.ExtractAll
    // ---------------------------------------------------------------------

    [Fact]
    public void ExtractAll_ValidMultiFileBundle_WritesEveryFileByteForByte()
    {
        using var temp = new TempDirectory();
        string outputDirectory = System.IO.Path.Combine(temp.Path, "out");
        byte[] bundleBytes = BuildValidBundle();

        using BundleFile bundle = BundleReader.Read(new MemoryStream(bundleBytes));
        using var log = new StringWriter();

        int count = BundleExtractor.ExtractAll(bundle, outputDirectory, log);

        Assert.Equal(2, count);
        Assert.Equal(MainDataBytes, File.ReadAllBytes(System.IO.Path.Combine(outputDirectory, "mainData")));
        Assert.Equal(
            DllBytes,
            File.ReadAllBytes(System.IO.Path.Combine(outputDirectory, "sub", "dir", "Assembly-CSharp.dll")));
        Assert.Contains("Extracted mainData", log.ToString());
    }

    [Fact]
    public void ExtractAll_PathTraversalEntry_ThrowsAndWritesNothing()
    {
        using var temp = new TempDirectory();
        string outputDirectory = System.IO.Path.Combine(temp.Path, "out");
        byte[] goodData = Encoding.UTF8.GetBytes("good content");
        byte[] evilData = Encoding.UTF8.GetBytes("evil content");

        byte[] bundleBytes = SyntheticBundleBuilder.BuildUnityFsBundle(
            "UnityFS",
            6,
            "2019.4.40f1",
            "2019.4.40f1_rev",
            new[]
            {
                ("good.txt", goodData, 0u),
                ("../evil.txt", evilData, 0u),
            });

        using BundleFile bundle = BundleReader.Read(new MemoryStream(bundleBytes));

        Assert.Throws<InvalidDataException>(() =>
            BundleExtractor.ExtractAll(bundle, outputDirectory));

        Assert.False(
            File.Exists(System.IO.Path.Combine(outputDirectory, "good.txt")),
            "good.txt must not be written when another entry fails validation.");
        Assert.False(
            File.Exists(System.IO.Path.Combine(temp.Path, "evil.txt")),
            "evil.txt must not be written outside the output directory.");
    }

    // ---------------------------------------------------------------------
    // 3. CliApp.Run
    // ---------------------------------------------------------------------

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    public void Run_HelpFlag_ReturnsZeroAndWritesUsageToStdout(string flag)
    {
        var (exitCode, stdout, stderr) = Invoke(flag);

        Assert.Equal(0, exitCode);
        Assert.Contains("Usage:", stdout);
        Assert.Contains("uwp list", stdout);
        Assert.Equal(string.Empty, stderr);
    }

    [Fact]
    public void Run_NoArguments_ReturnsOneAndWritesUsageToStderr()
    {
        var (exitCode, stdout, stderr) = Invoke();

        Assert.Equal(1, exitCode);
        Assert.Contains("Usage:", stderr);
        Assert.Equal(string.Empty, stdout);
    }

    [Fact]
    public void Run_List_PrintsPathsSizesOffsetsAndFlags()
    {
        using var temp = new TempDirectory();
        string bundlePath = WriteBundle(temp, BuildValidBundle());

        var (exitCode, stdout, stderr) = Invoke("list", bundlePath);

        Assert.Equal(0, exitCode);
        Assert.Equal(string.Empty, stderr);

        // Entries are laid out back-to-back in the logical stream, so the second offset is the first size.
        string[] mainRow = FindEntryRow(stdout, "mainData");
        Assert.Equal(new[] { "mainData", "256", "0", "0x0" }, mainRow);

        string[] dllRow = FindEntryRow(stdout, "sub/dir/Assembly-CSharp.dll");
        Assert.Equal(
            new[] { "sub/dir/Assembly-CSharp.dll", DllBytes.Length.ToString(), "256", "0x4" },
            dllRow);
    }

    [Fact]
    public void Run_Inspect_PrintsHeaderBlocksAndFileTable()
    {
        using var temp = new TempDirectory();
        string bundlePath = WriteBundle(temp, BuildValidBundle());

        var (exitCode, stdout, stderr) = Invoke("inspect", bundlePath);

        Assert.Equal(0, exitCode);
        Assert.Equal(string.Empty, stderr);

        Assert.Equal("UnityFS", FieldValue(stdout, "Signature"));
        Assert.Equal("6", FieldValue(stdout, "FormatVersion"));
        Assert.Contains("Storage Blocks:", stdout);
        Assert.Contains("Files (2):", stdout);
        Assert.Contains("mainData", stdout);
        Assert.Contains("sub/dir/Assembly-CSharp.dll", stdout);
    }

    [Fact]
    public void Run_Extract_WritesFilesByteForByteToOutputDirectory()
    {
        using var temp = new TempDirectory();
        string bundlePath = WriteBundle(temp, BuildValidBundle());
        string outputDirectory = System.IO.Path.Combine(temp.Path, "out");

        var (exitCode, stdout, stderr) = Invoke("extract", bundlePath, "-o", outputDirectory);

        Assert.Equal(0, exitCode);
        Assert.Equal(string.Empty, stderr);
        Assert.Contains("Extracted 2 file(s)", stdout);

        Assert.Equal(MainDataBytes, File.ReadAllBytes(System.IO.Path.Combine(outputDirectory, "mainData")));
        Assert.Equal(
            DllBytes,
            File.ReadAllBytes(System.IO.Path.Combine(outputDirectory, "sub", "dir", "Assembly-CSharp.dll")));
    }

    [Fact]
    public void Run_ExtractWithPathTraversalEntry_ReturnsOneAndWritesNothing()
    {
        using var temp = new TempDirectory();
        byte[] bundleBytes = SyntheticBundleBuilder.BuildUnityFsBundle(
            "UnityFS",
            6,
            "2019.4.40f1",
            "2019.4.40f1_rev",
            new[]
            {
                ("good.txt", Encoding.UTF8.GetBytes("good"), 0u),
                ("../evil.txt", Encoding.UTF8.GetBytes("evil"), 0u),
            });
        string bundlePath = WriteBundle(temp, bundleBytes);
        string outputDirectory = System.IO.Path.Combine(temp.Path, "out");

        var (exitCode, _, stderr) = Invoke("extract", bundlePath, "-o", outputDirectory);

        Assert.Equal(1, exitCode);
        Assert.Contains("Error:", stderr);
        Assert.False(File.Exists(System.IO.Path.Combine(outputDirectory, "good.txt")));
    }

    [Fact]
    public void Run_UnknownCommand_ReturnsOneAndWritesErrorToStderr()
    {
        var (exitCode, stdout, stderr) = Invoke("frobnicate");

        Assert.Equal(1, exitCode);
        Assert.Contains("Error: unknown command 'frobnicate'.", stderr);
        Assert.Equal(string.Empty, stdout);
    }

    [Theory]
    [InlineData("list")]
    [InlineData("inspect")]
    [InlineData("extract")]
    public void Run_MissingFile_ReturnsOneAndWritesErrorToStderr(string command)
    {
        using var temp = new TempDirectory();
        string missingPath = System.IO.Path.Combine(temp.Path, "does-not-exist.unity3d");

        var (exitCode, _, stderr) = Invoke(command, missingPath);

        Assert.Equal(1, exitCode);
        Assert.Contains("Error:", stderr);
    }

    [Theory]
    [InlineData("list")]
    [InlineData("inspect")]
    [InlineData("extract")]
    public void Run_CorruptBundle_ReturnsOneAndWritesErrorToStderr(string command)
    {
        using var temp = new TempDirectory();

        // A C-string signature that is not a known Unity bundle signature.
        byte[] corrupt = Encoding.ASCII.GetBytes("NotAUnityBundle\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0\0");
        string bundlePath = WriteBundle(temp, corrupt, "corrupt.unity3d");
        string outputDirectory = System.IO.Path.Combine(temp.Path, "out");

        string[] args = command == "extract"
            ? new[] { command, bundlePath, "-o", outputDirectory }
            : new[] { command, bundlePath };

        var (exitCode, _, stderr) = Invoke(args);

        Assert.Equal(1, exitCode);
        Assert.Contains("Error:", stderr);
    }

    [Fact]
    public void Run_ExtractWithOutputFlagMissingValue_ReturnsOneAndWritesErrorToStderr()
    {
        using var temp = new TempDirectory();
        string bundlePath = WriteBundle(temp, BuildValidBundle());

        var (exitCode, stdout, stderr) = Invoke("extract", bundlePath, "-o");

        Assert.Equal(1, exitCode);
        Assert.Contains("Error: missing value for -o.", stderr);
        Assert.Equal(string.Empty, stdout);
        Assert.False(Directory.Exists(System.IO.Path.Combine(temp.Path, "out")));
    }

    [Fact]
    public void Run_InspectLegacyV2_LabelsOffsetsAndOmitsFileInfoHeaderSize()
    {
        using var temp = new TempDirectory();
        string bundlePath = WriteBundle(temp, SyntheticBundleBuilder.BuildLegacyBundle(
            "UnityRaw", 2, "3.5.0", "3.5.0f5", new[] { ("mainData", MainDataBytes) }));

        var (exitCode, stdout, stderr) = Invoke("inspect", bundlePath);

        Assert.Equal(0, exitCode);
        Assert.Equal(string.Empty, stderr);
        Assert.Equal("2", FieldValue(stdout, "FormatVersion"));
        Assert.DoesNotContain("FileInfoHeaderSize:", stdout);
        Assert.Contains("StreamOffset", stdout);
        Assert.Contains("Offsets are byte positions in the decompressed data stream", stdout);
    }

    [Fact]
    public void Run_InspectLegacyV3_ShowsFileInfoHeaderSize()
    {
        using var temp = new TempDirectory();
        string bundlePath = WriteBundle(temp, SyntheticBundleBuilder.BuildLegacyBundle(
            "UnityRaw", 3, "3.5.0", "3.5.0f5", new[] { ("mainData", MainDataBytes) }));

        var (exitCode, stdout, _) = Invoke("inspect", bundlePath);

        Assert.Equal(0, exitCode);
        Assert.Equal("3", FieldValue(stdout, "FormatVersion"));
        Assert.True(uint.TryParse(FieldValue(stdout, "FileInfoHeaderSize"), out uint headerSize));
        Assert.True(headerSize > 0);
    }

    [Fact]
    public void Run_InspectLegacyUnityWeb_PrintsCumulativeCheckpoints()
    {
        using var temp = new TempDirectory();
        string bundlePath = WriteBundle(temp, SyntheticBundleBuilder.BuildLegacyBundle(
            "UnityWeb", 3, "3.5.0", "3.5.0f5", new[] { ("mainData", MainDataBytes) }, compressLzma: true));

        var (exitCode, stdout, stderr) = Invoke("inspect", bundlePath);

        Assert.Equal(0, exitCode);
        Assert.Equal(string.Empty, stderr);
        Assert.Contains("Level Checkpoints (cumulative, relative to payload start):", stdout);
        // Directory: i32 count + CString "mainData" + u32 offset + u32 size, followed by the 256-byte file.
        int directoryLength = 4 + Encoding.UTF8.GetByteCount("mainData") + 1 + 4 + 4;
        Assert.Contains($"  [0] compressedEnd=", stdout);
        Assert.Contains($"uncompressedEnd={directoryLength + MainDataBytes.Length}", stdout);
        Assert.DoesNotContain("Storage Blocks:", stdout);
    }
}
