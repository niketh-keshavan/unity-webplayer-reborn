using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Uwp.Cli;
using Uwp.Formats.Bundle;

namespace Uwp.Formats.Tests;

/// <summary>
/// Regression checks against user-supplied bundles in the gitignored testdata/ folder.
/// Each case is skipped when its bundle is absent (CI, fresh clones).
/// </summary>
public class RealBundleTests
{
    [SkippableTheory]
    [InlineData("tropical-skiing.unity3d")]          // 2.6.1f3, SerializedFile v6
    [InlineData("angry-bots.unity3d")]                // 3.4.1f5, v8, multi-level
    [InlineData("lego-star-wars-yoda-chronicles.unity3d")] // 4.1.2f1, v9
    [InlineData("slender-eight-pages.unity3d")]       // 4.3.4f1, v9
    public void DumpScene_DecodesEveryObjectWithoutErrors(string bundle)
    {
        string path = TestBundles.Require(bundle);

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        int exit = CliApp.Run(new[] { "dump-scene", "--json", path }, stdout, stderr);
        Assert.Equal(0, exit);

        using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
        var files = doc.RootElement.GetProperty("serializedFiles").EnumerateArray().ToList();
        Assert.NotEmpty(files);

        string text = stdout.ToString();
        Assert.DoesNotContain("<missing GameObject>", text);
        foreach (JsonElement f in files)
        {
            foreach (JsonProperty p in f.EnumerateObject())
            {
                if (p.Name.Contains("rror", StringComparison.Ordinal) && p.Value.ValueKind == JsonValueKind.Array)
                {
                    Assert.Equal(0, p.Value.GetArrayLength());
                }
            }
        }
    }

    // Issue #69: a UnityWeb v6 bundle (LZ4HC blocksInfo after a one-byte header pad, LZMA storage block).
    [SkippableFact]
    public void LegoMightyMicros_UnityWebV6_ParsesDirectoryAndFirstAssembly()
    {
        string path = TestBundles.Require(
            "cache.lego.com__r__catalogs__-__media__catalogs__games__dccomicssuperheroes__mightymicros__Super Heroes.unity3d");

        using FileStream stream = File.OpenRead(path);
        using BundleFile bundle = BundleReader.Read(stream);

        Assert.Equal(BundleSignature.UnityWeb, bundle.Header.Signature);
        Assert.Equal(6u, bundle.Header.FormatVersion);
        Assert.Equal("5.3.3f1", bundle.Header.UnityRevision);
        Assert.Equal(CompressionType.Lz4HC, bundle.Header.BlocksInfoCompression);
        Assert.Single(bundle.Blocks);
        Assert.Equal(CompressionType.Lzma, bundle.Blocks[0].Compression);
        Assert.Equal(21, bundle.Entries.Count);

        BundleEntry first = bundle.FindEntry("UnityEngine.UI.dll")
            ?? throw new InvalidOperationException("UnityEngine.UI.dll is missing from the directory.");
        byte[] head = first.ReadAllBytes();
        Assert.Equal(217088, head.Length);
        Assert.Equal("MZ", Encoding.ASCII.GetString(head, 0, 2));
    }
}
