#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Uwp.Backend.SilkGL.Window;
using Uwp.Formats.Bundle;
using UnityEngine;

namespace Uwp.Cli;

/// <summary>
/// Process entry point for the <c>uwp</c> command-line tool.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        int code = CliApp.Run(args, Console.Out, Console.Error);

        // Game code can start foreground threads that never finish (Dragons: Wild Skies' engine plugin polls in a
        // Thread.Sleep loop). The web player tore the game down with the page, so the CLI ends the process itself
        // instead of waiting for them.
        Console.Out.Flush();
        Console.Error.Flush();
        Environment.Exit(code);
        return code;
    }
}

/// <summary>
/// Command dispatch and output formatting for the <c>uwp</c> command-line tool.
/// </summary>
public static class CliApp
{
    private const string DefaultOutputSuffix = "_extracted";

    public static int Run(string[] args, TextWriter stdout, TextWriter stderr) =>
        Run(args, stdout, stderr, AudioSession.OpenAL);

    internal static int Run(string[] args, TextWriter stdout, TextWriter stderr, Func<Action<string>?, IAudioBackend?> openAudio)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        if (args.Length == 0)
        {
            WriteUsage(stderr);
            return 1;
        }

        string command = args[0];
        if (command is "--help" or "-h")
        {
            WriteUsage(stdout);
            return 0;
        }

        try
        {
            return command switch
            {
                "list" => RunList(args, stdout, stderr),
                "inspect" => RunInspect(args, stdout, stderr),
                "extract" => RunExtract(args, stdout, stderr),
                "api-audit" => ApiAuditCommand.Run(args, stdout, stderr),
                "dump-scene" => DumpSceneCommand.Run(args, stdout, stderr),
                "shim-check" => ShimCheckCommand.Run(args, stdout, stderr),
                "stub-report" => StubReportCommand.Run(args, stdout, stderr),
                "run-headless" => RunHeadlessCommand.Run(args, stdout, stderr),
                "play" => PlayCommand.Run(args, stdout, stderr, openAudio),
                "screenshot" => ScreenshotCommand.Run(args, stdout, stderr),
                _ => RunUnknownCommand(command, stderr),
            };
        }
        catch (Exception ex) when (IsReportableError(ex))
        {
            stderr.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }

    private static bool IsReportableError(Exception ex) =>
        ex is FileNotFoundException
            or DirectoryNotFoundException
            or IOException
            or InvalidDataException
            or NotSupportedException
            or UnauthorizedAccessException
            or ArgumentException
            or GlHostException;

    private static void WriteUsage(TextWriter writer)
    {
        writer.WriteLine("uwp - inspect and extract Unity .unity3d bundles");
        writer.WriteLine();
        writer.WriteLine("Usage:");
        writer.WriteLine("  uwp list <bundle.unity3d>");
        writer.WriteLine("  uwp inspect <bundle.unity3d>");
        writer.WriteLine("  uwp extract <bundle.unity3d> [-o|--output <outDir>]");
        writer.WriteLine("  uwp api-audit <bundle.unity3d> [--json] [--markdown <path>]");
        writer.WriteLine("  uwp dump-scene <bundle.unity3d> [--json] [--file <entryName>]");
        writer.WriteLine("  uwp shim-check <bundle.unity3d> [--json]");
        writer.WriteLine($"  {StubReportCommand.Usage}");
        writer.WriteLine("  uwp run-headless <bundle.unity3d> [--frames N] [--level N] [--json] [--physics bepu|kinematic] [--press KEY@FRAME[:HOLD]]... [--host <player.unity3d>] [--verbose]");
        writer.WriteLine("      --physics bepu|kinematic (play, screenshot, run-headless): BepuPhysics v2 is the default; kinematic keeps the shim's built-in queries.");
        writer.WriteLine($"  {PlayCommand.Usage}");
        writer.WriteLine("      --mute (play): do not open an audio device.");
        writer.WriteLine($"  {ScreenshotCommand.Usage}");
        writer.WriteLine("      --trace-draws PATH (screenshot): also write a JSON draw trace of the captured frame: cameras, renderers drawn or skipped with the reason, GUI draws with screen rects, texture upload failures.");
        writer.WriteLine("      --press KEY@FRAME[:HOLD] (screenshot, run-headless): holds KEY for HOLD steps (default 1) starting at step FRAME, counted from boot (step 1 is the first frame). KEY is a KeyCode name such as Return, Escape or Space, or Enter. Repeatable.");
        writer.WriteLine("      Example: uwp screenshot game.unity3d --frames 800 --press Return@391:6 --press Return@403:6 -o out.png");
        writer.WriteLine("  uwp --help, -h");
        writer.WriteLine();
        writer.WriteLine("Commands:");
        writer.WriteLine("  list     List the files contained in a bundle");
        writer.WriteLine("  inspect  Show bundle header, storage blocks, and files");
        writer.WriteLine($"  extract  Extract all files (default output: <bundle>{DefaultOutputSuffix})");
    }

    private static int RunUnknownCommand(string command, TextWriter stderr)
    {
        stderr.WriteLine($"Error: unknown command '{command}'.");
        WriteUsage(stderr);
        return 1;
    }

    private static int RunList(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (!TryGetSinglePath(args, "list", stderr, out string bundlePath))
        {
            return 1;
        }

        using BundleFile bundle = BundleReader.Open(bundlePath);
        WriteEntryTable(stdout, bundle.Entries);
        return 0;
    }

    private static int RunInspect(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (!TryGetSinglePath(args, "inspect", stderr, out string bundlePath))
        {
            return 1;
        }

        using BundleFile bundle = BundleReader.Open(bundlePath);
        BundleHeader header = bundle.Header;
        bool isLegacy = IsLegacy(header);

        WriteField(stdout, "Signature", header.Signature.ToString());
        WriteField(stdout, "RawSignature", header.RawSignature);
        WriteField(stdout, "FormatVersion", header.FormatVersion.ToString());
        WriteField(stdout, "UnityVersion", header.UnityVersion);
        WriteField(stdout, "UnityRevision", header.UnityRevision);
        WriteField(stdout, "Size", header.Size.ToString());

        if (isLegacy)
        {
            WriteField(stdout, "MinimumStreamedBytes", header.MinimumStreamedBytes.ToString());
            WriteField(stdout, "HeaderSize", header.HeaderSize.ToString());
            WriteField(stdout, "LevelCount", header.LevelCount.ToString());
            if (header.FormatVersion >= 3)
            {
                WriteField(stdout, "FileInfoHeaderSize", header.FileInfoHeaderSize.ToString());
            }
            WriteField(stdout, "Compression", header.Signature == BundleSignature.UnityWeb ? "LZMA" : "None");
        }
        else
        {
            WriteField(stdout, "Compression", header.BlocksInfoCompression.ToString());
        }

        WriteField(stdout, "ArchiveFlags", $"0x{(uint)header.Flags:X}");

        if (isLegacy)
        {
            WriteLegacyCheckpoints(stdout, bundle.Blocks);
        }
        else
        {
            WriteStorageBlocks(stdout, bundle.Blocks);
        }

        stdout.WriteLine();
        stdout.WriteLine("Offsets are byte positions in the decompressed data stream, not in the file.");
        stdout.WriteLine($"Files ({bundle.Entries.Count}):");
        WriteEntryTable(stdout, bundle.Entries);
        return 0;
    }

    private static int RunExtract(string[] args, TextWriter stdout, TextWriter stderr)
    {
        string? bundlePath = null;
        string? outputDirectory = null;

        for (int i = 1; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg is "-o" or "--output")
            {
                if (i + 1 >= args.Length)
                {
                    stderr.WriteLine($"Error: missing value for {arg}.");
                    WriteUsage(stderr);
                    return 1;
                }

                outputDirectory = args[++i];
            }
            else if (arg.StartsWith('-'))
            {
                stderr.WriteLine($"Error: unknown option '{arg}'.");
                WriteUsage(stderr);
                return 1;
            }
            else if (bundlePath is null)
            {
                bundlePath = arg;
            }
            else
            {
                stderr.WriteLine($"Error: unexpected argument '{arg}'.");
                WriteUsage(stderr);
                return 1;
            }
        }

        if (bundlePath is null)
        {
            stderr.WriteLine("Error: extract requires a <bundle.unity3d> argument.");
            WriteUsage(stderr);
            return 1;
        }

        outputDirectory ??= Path.GetFileNameWithoutExtension(bundlePath) + DefaultOutputSuffix;

        using BundleFile bundle = BundleReader.Open(bundlePath);
        int count = BundleExtractor.ExtractAll(bundle, outputDirectory, stdout);
        stdout.WriteLine($"Extracted {count} file(s) to {outputDirectory}");
        return 0;
    }

    /// <summary>
    /// Validates that the command has exactly one positional argument and no options.
    /// </summary>
    private static bool TryGetSinglePath(string[] args, string command, TextWriter stderr, out string bundlePath)
    {
        bundlePath = string.Empty;
        string? positional = null;

        for (int i = 1; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg.StartsWith('-'))
            {
                stderr.WriteLine($"Error: unknown option '{arg}'.");
                WriteUsage(stderr);
                return false;
            }

            if (positional is not null)
            {
                stderr.WriteLine($"Error: unexpected argument '{arg}'.");
                WriteUsage(stderr);
                return false;
            }

            positional = arg;
        }

        if (positional is null)
        {
            stderr.WriteLine($"Error: {command} requires a <bundle.unity3d> argument.");
            WriteUsage(stderr);
            return false;
        }

        bundlePath = positional;
        return true;
    }

    /// <summary>
    /// Legacy (UnityWeb/UnityRaw v1-v5) bundles are parsed by a different reader and have no storage blocks.
    /// </summary>
    private static bool IsLegacy(BundleHeader header) =>
        header.Signature != BundleSignature.UnityFS && header.FormatVersion < 6;

    private static void WriteField(TextWriter writer, string label, string value) =>
        writer.WriteLine($"{label + ":",-22}{value}");

    private static void WriteStorageBlocks(TextWriter writer, IReadOnlyList<StorageBlock> blocks)
    {
        long compressedTotal = blocks.Sum(b => (long)b.CompressedSize);
        long uncompressedTotal = blocks.Sum(b => (long)b.UncompressedSize);

        writer.WriteLine();
        writer.WriteLine("Storage Blocks:");
        WriteField(writer, "  Count", blocks.Count.ToString());
        WriteField(writer, "  Compressed total", compressedTotal.ToString());
        WriteField(writer, "  Uncompressed total", uncompressedTotal.ToString());

        for (int i = 0; i < blocks.Count; i++)
        {
            StorageBlock block = blocks[i];
            writer.WriteLine(
                $"  [{i}] compression={block.Compression,-6} " +
                $"compressed={block.CompressedSize} " +
                $"uncompressed={block.UncompressedSize} " +
                $"flags=0x{block.Flags:X}");
        }
    }

    /// <summary>
    /// Legacy level-table entries are cumulative (compressedEnd, uncompressedEnd) checkpoints relative to
    /// the payload start, not per-level sizes. Printed as-is; do not sum them. See docs/format-notes.md section 2.2.
    /// </summary>
    private static void WriteLegacyCheckpoints(TextWriter writer, IReadOnlyList<StorageBlock> checkpoints)
    {
        writer.WriteLine();
        writer.WriteLine("Level Checkpoints (cumulative, relative to payload start):");
        if (checkpoints.Count == 0)
        {
            writer.WriteLine("  (none)");
            return;
        }

        for (int i = 0; i < checkpoints.Count; i++)
        {
            StorageBlock checkpoint = checkpoints[i];
            writer.WriteLine(
                $"  [{i}] compressedEnd={checkpoint.CompressedSize} " +
                $"uncompressedEnd={checkpoint.UncompressedSize}");
        }
    }

    private static void WriteEntryTable(TextWriter writer, IReadOnlyList<BundleEntry> entries)
    {
        if (entries.Count == 0)
        {
            writer.WriteLine("  (no entries)");
            return;
        }

        var rows = new List<(string Path, string Size, string Offset, string Flags)>(entries.Count + 1)
        {
            ("Path", "Size", "StreamOffset", "Flags"),
        };

        foreach (BundleEntry entry in entries)
        {
            rows.Add((
                entry.Path,
                entry.Size.ToString(),
                entry.Offset.ToString(),
                $"0x{entry.Flags:X}"));
        }

        int pathWidth = rows.Max(r => r.Path.Length);
        int sizeWidth = rows.Max(r => r.Size.Length);
        int offsetWidth = rows.Max(r => r.Offset.Length);

        foreach (var row in rows)
        {
            writer.WriteLine(
                $"{row.Path.PadRight(pathWidth)}  " +
                $"{row.Size.PadLeft(sizeWidth)}  " +
                $"{row.Offset.PadLeft(offsetWidth)}  " +
                row.Flags);
        }
    }
}
