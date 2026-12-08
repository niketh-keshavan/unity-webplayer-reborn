using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Text;
using Uwp.Formats.Bundle;
using Xunit;
using static Uwp.Formats.Tests.SyntheticBundleBuilder;

namespace Uwp.Formats.Tests;

/// <summary>
/// Round-trip tests for the Unity bundle readers using in-memory bundles produced by <see cref="SyntheticBundleBuilder"/>.
/// Negative tests that need a field the builder cannot emit (Lzham, out-of-bounds directory nodes) build a valid
/// bundle first and then patch the known byte offset of that field.
/// </summary>
public class BundleReaderTests
{
    private const string UnityVersion = "2020.3.0f1";
    private const string UnityRevision = "rev-test";

    // ------------------------------------------------------------------
    // 1. UnityRaw v2 (single file) and v3 (multi-file directory)
    // ------------------------------------------------------------------

    [Fact]
    public void UnityRawV2_SingleFile_ParsesHeaderEntriesAndBytes()
    {
        byte[] data = Pattern(300, seed: 7);
        byte[] file = BuildLegacyBundle(
            "UnityRaw", 2, "5.6.0f3", "rev-v2",
            new[] { ("Assets/sprite.bin", data) });

        using BundleFile bundle = Open(file);

        Assert.Equal(BundleSignature.UnityRaw, bundle.Header.Signature);
        Assert.Equal("UnityRaw", bundle.Header.RawSignature);
        Assert.Equal(2u, bundle.Header.FormatVersion);
        Assert.Equal("5.6.0f3", bundle.Header.UnityVersion);
        Assert.Equal("rev-v2", bundle.Header.UnityRevision);
        Assert.Equal((long)file.Length, bundle.Header.Size);

        Assert.Single(bundle.Entries);
        Assert.Equal("Assets/sprite.bin", bundle.Entries[0].Path);
        AssertEntryBytes(bundle, "Assets/sprite.bin", data);
    }

    [Fact]
    public void UnityRawV3_MultiFileDirectory_ParsesHeaderEntriesPathsAndBytes()
    {
        byte[] texture = Pattern(1000, seed: 1);
        byte[] readme = Utf8("hello from the directory");
        byte[] tail = Pattern(17, seed: 99);

        byte[] file = BuildLegacyBundle(
            "UnityRaw", 3, "5.0.1f1", "rev-v3",
            new[]
            {
                ("Assets/texture.bin", texture),
                ("Assets/nested/readme.txt", readme),
                ("Assets/tail.bin", tail),
            });

        using BundleFile bundle = Open(file);

        Assert.Equal(BundleSignature.UnityRaw, bundle.Header.Signature);
        Assert.Equal("UnityRaw", bundle.Header.RawSignature);
        Assert.Equal(3u, bundle.Header.FormatVersion);
        Assert.Equal("5.0.1f1", bundle.Header.UnityVersion);
        Assert.Equal("rev-v3", bundle.Header.UnityRevision);

        Assert.Equal(3, bundle.Entries.Count);
        Assert.Equal(
            new[] { "Assets/texture.bin", "Assets/nested/readme.txt", "Assets/tail.bin" },
            bundle.Entries.Select(e => e.Path).ToArray());

        AssertEntryBytes(bundle, "Assets/texture.bin", texture);
        AssertEntryBytes(bundle, "Assets/nested/readme.txt", readme);
        AssertEntryBytes(bundle, "Assets/tail.bin", tail);
    }

    // ------------------------------------------------------------------
    // 2. UnityWeb v3 with a real LZMA payload
    // ------------------------------------------------------------------

    [Fact]
    public void UnityWebV3_LzmaPayload_ParsesHeaderEntriesAndBytes()
    {
        byte[] readme = RepeatedText("compressible line of text\n", 400);
        byte[] blob = Pattern(2048, seed: 5);

        byte[] file = BuildLegacyBundle(
            "UnityWeb", 3, "5.0.0f4", "rev-web",
            new[] { ("Assets/readme.txt", readme), ("Assets/blob.bin", blob) },
            compressLzma: true);

        using BundleFile bundle = Open(file);

        Assert.Equal(BundleSignature.UnityWeb, bundle.Header.Signature);
        Assert.Equal("UnityWeb", bundle.Header.RawSignature);
        Assert.Equal(3u, bundle.Header.FormatVersion);
        Assert.Equal("5.0.0f4", bundle.Header.UnityVersion);
        Assert.Equal("rev-web", bundle.Header.UnityRevision);

        // The payload really is LZMA-compressed: one level, stored compressed, smaller than the logical stream.
        Assert.Single(bundle.Blocks);
        Assert.Equal(CompressionType.Lzma, bundle.Blocks[0].Compression);
        Assert.True(bundle.Blocks[0].CompressedSize < bundle.Blocks[0].UncompressedSize);

        Assert.Equal(
            new[] { "Assets/readme.txt", "Assets/blob.bin" },
            bundle.Entries.Select(e => e.Path).ToArray());
        AssertEntryBytes(bundle, "Assets/readme.txt", readme);
        AssertEntryBytes(bundle, "Assets/blob.bin", blob);
    }

    // ------------------------------------------------------------------
    // 3. UnityFS v6, uncompressed blocksInfo at the start
    // ------------------------------------------------------------------

    [Fact]
    public void UnityFsV6_UncompressedBlocksInfoAtStart_ParsesHeaderBlocksEntriesAndBytes()
    {
        byte[] first = Utf8("first file");
        byte[] second = Pattern(500, seed: 11);

        byte[] file = BuildUnityFsBundle(
            "UnityFS", 6, UnityVersion, UnityRevision,
            new[] { ("a.txt", first, 4u), ("dir/b.bin", second, 0u) });

        using BundleFile bundle = Open(file);

        Assert.Equal(BundleSignature.UnityFS, bundle.Header.Signature);
        Assert.Equal("UnityFS", bundle.Header.RawSignature);
        Assert.Equal(6u, bundle.Header.FormatVersion);
        Assert.Equal(UnityVersion, bundle.Header.UnityVersion);
        Assert.Equal(UnityRevision, bundle.Header.UnityRevision);
        Assert.Equal((long)file.Length, bundle.Header.Size);
        Assert.Equal(ArchiveFlags.None, bundle.Header.Flags);
        Assert.Equal(CompressionType.None, bundle.Header.BlocksInfoCompression);
        Assert.Equal(16, bundle.Header.Hash!.Length);

        Assert.Single(bundle.Blocks);
        Assert.Equal((uint)(first.Length + second.Length), bundle.Blocks[0].UncompressedSize);
        Assert.Equal(CompressionType.None, bundle.Blocks[0].Compression);

        Assert.Equal(2, bundle.Entries.Count);
        Assert.Equal(new[] { "a.txt", "dir/b.bin" }, bundle.Entries.Select(e => e.Path).ToArray());
        Assert.Equal(4u, bundle.Entries[0].Flags);
        Assert.Equal(0L, bundle.Entries[0].Offset);
        Assert.Equal((long)first.Length, bundle.Entries[1].Offset);

        AssertEntryBytes(bundle, "a.txt", first);
        AssertEntryBytes(bundle, "dir/b.bin", second);
    }

    // ------------------------------------------------------------------
    // 4. UnityFS v6, LZ4 blocksInfo at end, file spanning two LZ4 blocks
    // ------------------------------------------------------------------

    [Fact]
    public void UnityFsV6_Lz4BlocksInfoAtEnd_FileSpanningTwoStorageBlocks_RoundTripsExactly()
    {
        byte[] small = Utf8("small-file-before-the-split");
        byte[] spanning = Pattern(200, seed: 42);
        byte[] tail = Utf8("tail-after-both-blocks");
        byte[] logical = Concat(small, spanning, tail);

        // Split in the middle of spanning.bin so that one file's bytes come from two LZ4 blocks.
        int split = small.Length + spanning.Length / 2;
        var blocks = new (byte[] LogicalSlice, CompressionType Compression)[]
        {
            (logical[..split], CompressionType.Lz4),
            (logical[split..], CompressionType.Lz4),
        };

        byte[] file = BuildUnityFsBundle(
            "UnityFS", 6, UnityVersion, UnityRevision,
            new[] { ("small.txt", small, 0u), ("spanning.bin", spanning, 0u), ("tail.txt", tail, 0u) },
            customBlocks: blocks,
            blocksInfoCompression: CompressionType.Lz4,
            blocksInfoAtTheEnd: true);

        using BundleFile bundle = Open(file);

        Assert.Equal(BundleSignature.UnityFS, bundle.Header.Signature);
        Assert.Equal(6u, bundle.Header.FormatVersion);
        Assert.True(bundle.Header.Flags.HasFlag(ArchiveFlags.BlocksInfoAtTheEnd));
        Assert.Equal(CompressionType.Lz4, bundle.Header.BlocksInfoCompression);

        Assert.Equal(2, bundle.Blocks.Count);
        Assert.Equal((uint)split, bundle.Blocks[0].UncompressedSize);
        Assert.Equal((uint)(logical.Length - split), bundle.Blocks[1].UncompressedSize);
        Assert.All(bundle.Blocks, block => Assert.Equal(CompressionType.Lz4, block.Compression));

        Assert.Equal(3, bundle.Entries.Count);
        Assert.Equal((long)small.Length, bundle.Entries[1].Offset);

        AssertEntryBytes(bundle, "small.txt", small);
        AssertEntryBytes(bundle, "spanning.bin", spanning);
        AssertEntryBytes(bundle, "tail.txt", tail);
    }

    // ------------------------------------------------------------------
    // 5. UnityFS v6, LZMA storage block (5-byte props, no 8-byte size prefix)
    // ------------------------------------------------------------------

    [Fact]
    public void UnityFsV6_LzmaStorageBlock_ParsesBytesExactly()
    {
        byte[] text = RepeatedText("lzma compresses this repeated line well\n", 300);
        byte[] bin = Pattern(700, seed: 3);
        byte[] logical = Concat(text, bin);

        var blocks = new (byte[] LogicalSlice, CompressionType Compression)[]
        {
            (logical, CompressionType.Lzma),
        };

        byte[] file = BuildUnityFsBundle(
            "UnityFS", 6, UnityVersion, UnityRevision,
            new[] { ("Assets/text.txt", text, 0u), ("Assets/bin.bin", bin, 0u) },
            customBlocks: blocks);

        using BundleFile bundle = Open(file);

        Assert.Equal(6u, bundle.Header.FormatVersion);
        Assert.Single(bundle.Blocks);
        Assert.Equal(CompressionType.Lzma, bundle.Blocks[0].Compression);
        Assert.True(bundle.Blocks[0].CompressedSize < bundle.Blocks[0].UncompressedSize);

        AssertEntryBytes(bundle, "Assets/text.txt", text);
        AssertEntryBytes(bundle, "Assets/bin.bin", bin);
    }

    // ------------------------------------------------------------------
    // 6. UnityFS v6, BlockInfoNeedPaddingAtStart (0x200)
    // ------------------------------------------------------------------

    [Fact]
    public void UnityFsV6_BlockInfoNeedPaddingAtStart_ParsesBytesExactly()
    {
        // Odd-sized payloads so the blocksInfo table is unlikely to already land on a 16-byte boundary.
        byte[] a = Pattern(37, seed: 1);
        byte[] b = Utf8("padding-test-payload");

        byte[] file = BuildUnityFsBundle(
            "UnityFS", 6, UnityVersion, UnityRevision,
            new[] { ("a.bin", a, 0u), ("b.txt", b, 0u) },
            extraFlags: ArchiveFlags.BlockInfoNeedPaddingAtStart);

        using BundleFile bundle = Open(file);

        Assert.True(bundle.Header.Flags.HasFlag(ArchiveFlags.BlockInfoNeedPaddingAtStart));
        Assert.False(bundle.Header.Flags.HasFlag(ArchiveFlags.BlocksInfoAtTheEnd));

        AssertEntryBytes(bundle, "a.bin", a);
        AssertEntryBytes(bundle, "b.txt", b);
    }

    // ------------------------------------------------------------------
    // 7. UnityFS v7, header aligned to 16 bytes
    // ------------------------------------------------------------------

    [Fact]
    public void UnityFsV7_HeaderAlignedTo16_ParsesBytesExactly()
    {
        byte[] a = Pattern(123, seed: 9);
        byte[] b = Utf8("v7 payload");

        byte[] file = BuildUnityFsBundle(
            "UnityFS", 7, UnityVersion, UnityRevision,
            new[] { ("a.bin", a, 0u), ("b.txt", b, 0u) });

        // The v7 header is padded to 16 bytes, so the blocksInfo hash starts at the aligned offset.
        int unalignedHeaderLength = UnityFsV6HeaderLength(UnityVersion, UnityRevision);
        int alignedHeaderLength = (unalignedHeaderLength + 15) & ~15;
        Assert.Equal(1, BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(alignedHeaderLength + 16)));

        using BundleFile bundle = Open(file);

        Assert.Equal(7u, bundle.Header.FormatVersion);
        Assert.Equal((long)file.Length, bundle.Header.Size);
        AssertEntryBytes(bundle, "a.bin", a);
        AssertEntryBytes(bundle, "b.txt", b);
    }

    // ------------------------------------------------------------------
    // 8. v6 UnityWeb and v6 UnityRaw routed through UnityFsBundleReader
    // ------------------------------------------------------------------

    [Theory]
    [InlineData("UnityWeb", BundleSignature.UnityWeb)]
    [InlineData("UnityRaw", BundleSignature.UnityRaw)]
    public void UnityFsReader_ParsesV6UnityWebAndUnityRaw(string rawSignature, BundleSignature expected)
    {
        byte[] a = Pattern(256, seed: 2);
        byte[] b = Utf8("routed through the UnityFS reader");

        byte[] file = BuildUnityFsBundle(
            rawSignature, 6, UnityVersion, UnityRevision,
            new[] { ("a.bin", a, 0u), ("b.txt", b, 0u) });

        using BundleFile bundle = UnityFsBundleReader.Read(new MemoryStream(file));

        Assert.Equal(expected, bundle.Header.Signature);
        Assert.Equal(rawSignature, bundle.Header.RawSignature);
        Assert.Equal(6u, bundle.Header.FormatVersion);

        AssertEntryBytes(bundle, "a.bin", a);
        AssertEntryBytes(bundle, "b.txt", b);
    }

    // ------------------------------------------------------------------
    // 8b. UnityWeb v6 header padding byte before blocksInfo
    // ------------------------------------------------------------------

    [Fact]
    public void UnityWebV6_HeaderPaddingByte_SkipsOneByteBeforeLz4HcBlocksInfo()
    {
        byte[] a = Pattern(321, seed: 21);
        byte[] b = Utf8("web player v6 payload");

        byte[] file = BuildUnityFsBundle(
            "UnityWeb", 6, "5.x.x", "5.3.3f10",
            new[] { ("a.bin", a, 0u), ("b.txt", b, 0u) },
            blocksInfoCompression: CompressionType.Lz4HC);

        // Header fields end at 48 (already 16-byte aligned); byte 48 is the UnityWeb v6 padding byte.
        const int headerFieldEnd = 48;
        Assert.Equal(0, file[headerFieldEnd]);

        // A nonzero pad byte must still be skipped. Neither skipping 0 bytes nor 16-byte alignment
        // moves past offset 48, so both would start the LZ4HC decode at 48 and fail on this byte.
        file[headerFieldEnd] = 0xAA;

        using BundleFile bundle = Open(file);

        Assert.Equal(BundleSignature.UnityWeb, bundle.Header.Signature);
        Assert.Equal(6u, bundle.Header.FormatVersion);
        Assert.Equal(CompressionType.Lz4HC, bundle.Header.BlocksInfoCompression);
        AssertEntryBytes(bundle, "a.bin", a);
        AssertEntryBytes(bundle, "b.txt", b);
    }

    // ------------------------------------------------------------------
    // 9. Negative tests
    // ------------------------------------------------------------------

    [Fact]
    public void InvalidSignature_ThrowsInvalidDataException()
    {
        byte[] bogus = Concat(Utf8("NotAUnityBundle\0"), new byte[] { 0, 0, 0, 6 }, new byte[64]);

        Assert.Throws<InvalidDataException>(() => BundleReader.Read(new MemoryStream(bogus)));
    }

    [Fact]
    public void TruncatedUnityFs_ThrowsInvalidDataException()
    {
        // Large entry so that half of the file ends inside the storage block, not the header or blocksInfo.
        byte[] file = BuildUnityFsBundle(
            "UnityFS", 6, UnityVersion, UnityRevision,
            new[] { ("big.bin", Pattern(4000, seed: 1), 0u) });

        byte[] truncated = file[..(file.Length / 2)];

        Assert.Throws<InvalidDataException>(() => BundleReader.Read(new MemoryStream(truncated)));
    }

    [Fact]
    public void TruncatedUnityRaw_ThrowsInvalidDataException()
    {
        // The directory is at the start of the payload and still parses, but the entry's bytes run past the end.
        byte[] file = BuildLegacyBundle(
            "UnityRaw", 2, "5.6.0f3", "rev",
            new[] { ("big.bin", Pattern(4000, seed: 2)) });

        byte[] truncated = file[..(file.Length / 2)];

        Assert.Throws<InvalidDataException>(() => BundleReader.Read(new MemoryStream(truncated)));
    }

    [Fact]
    public void UnityFsBlocksInfoWithLzham_ThrowsNotSupportedException()
    {
        byte[] file = BuildUnityFsBundle(
            "UnityFS", 6, UnityVersion, UnityRevision,
            new[] { ("a.bin", Pattern(64, seed: 3), 0u) });

        // The archive flags are the last u32 of the v6 header; the low 6 bits hold the blocksInfo compression.
        int flagsOffset = UnityFsV6HeaderLength(UnityVersion, UnityRevision) - 4;
        uint flags = ReadU32(file, flagsOffset);
        WriteU32(file, flagsOffset, (flags & ~(uint)ArchiveFlags.CompressionTypeMask) | (uint)CompressionType.Lzham);

        Assert.Throws<NotSupportedException>(() => BundleReader.Read(new MemoryStream(file)));
    }

    [Fact]
    public void UnityFsStorageBlockWithLzham_ThrowsNotSupportedException()
    {
        byte[] file = BuildUnityFsBundle(
            "UnityFS", 6, UnityVersion, UnityRevision,
            new[] { ("a.bin", Pattern(64, seed: 4), 0u) });

        // blocksInfo starts right after the v6 header (uncompressed, no padding). Its layout is
        // hash[16], blockCount i32, then per block: uncompressed u32, compressed u32, flags u16.
        int blocksInfoStart = UnityFsV6HeaderLength(UnityVersion, UnityRevision);
        int blockFlagsOffset = blocksInfoStart + 16 + 4 + 4 + 4;
        WriteU16(file, blockFlagsOffset, (ushort)CompressionType.Lzham);

        Assert.Throws<NotSupportedException>(() => BundleReader.Read(new MemoryStream(file)));
    }

    [Fact]
    public void UnityFsDirectoryNodeOutOfBounds_ThrowsInvalidDataException()
    {
        byte[] data = Pattern(100, seed: 4);
        byte[] file = BuildUnityFsBundle(
            "UnityFS", 6, UnityVersion, UnityRevision,
            new[] { ("a.bin", data, 0u) });

        // blocksInfo (uncompressed): hash[16], blockCount i32, one block (10 bytes), nodeCount i32, then node 0:
        // offset i64, size i64, flags u32, CString path. Inflate node 0's size past the logical data length.
        int blocksInfoStart = UnityFsV6HeaderLength(UnityVersion, UnityRevision);
        int nodeStart = blocksInfoStart + 16 + 4 + 10 + 4;
        int nodeSizeOffset = nodeStart + 8;
        WriteI64(file, nodeSizeOffset, data.Length + 1000);

        Assert.Throws<InvalidDataException>(() => BundleReader.Read(new MemoryStream(file)));
    }

    [Fact]
    public void UnityRawDirectoryNodeOutOfBounds_ThrowsInvalidDataException()
    {
        const string path = "Assets/a.bin";
        byte[] file = BuildLegacyBundle(
            "UnityRaw", 2, "5.0.0", "rev",
            new[] { (path, Pattern(100, seed: 5)) });

        // The legacy directory is at the start of the payload: i32 nodeCount, then CString path, u32 offset, u32 size.
        int payloadStart = LegacyV2HeaderLength("UnityRaw", "5.0.0", "rev");
        int nodeSizeOffset = payloadStart + 4 + CStringLength(path) + 4;
        WriteU32(file, nodeSizeOffset, 10_000);

        Assert.Throws<InvalidDataException>(() => BundleReader.Read(new MemoryStream(file)));
    }

    [Fact]
    public void EntryAccessAfterDispose_ThrowsObjectDisposedException()
    {
        byte[] file = BuildUnityFsBundle(
            "UnityFS", 6, UnityVersion, UnityRevision,
            new[] { ("a.bin", Pattern(64, seed: 6), 0u) });

        BundleFile bundle = Open(file);
        BundleEntry entry = Get(bundle, "a.bin");

        bundle.Dispose();

        Assert.Throws<ObjectDisposedException>(() => entry.OpenStream());
        Assert.Throws<ObjectDisposedException>(() => entry.ReadAllBytes());
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    private static BundleFile Open(byte[] file) => BundleReader.Read(new MemoryStream(file));

    private static BundleEntry Get(BundleFile bundle, string path) =>
        bundle.FindEntry(path) ?? throw new InvalidOperationException($"Entry '{path}' was not found.");

    /// <summary>
    /// Checks that the entry is findable by path, and that both ReadAllBytes and OpenStream yield exactly <paramref name="expected"/>.
    /// </summary>
    private static void AssertEntryBytes(BundleFile bundle, string path, byte[] expected)
    {
        BundleEntry entry = Get(bundle, path);
        Assert.Equal(path, entry.Path);
        Assert.Equal((long)expected.Length, entry.Size);
        Assert.Equal(expected, entry.ReadAllBytes());
        Assert.Equal(expected, ReadToEnd(entry.OpenStream()));
    }

    private static byte[] ReadToEnd(Stream stream)
    {
        using Stream source = stream;
        using var buffer = new MemoryStream();
        source.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);

    private static byte[] RepeatedText(string line, int count) =>
        Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(line, count)));

    private static byte[] Pattern(int length, int seed)
    {
        var data = new byte[length];
        for (int i = 0; i < length; i++)
        {
            data[i] = (byte)((i * 31 + seed) & 0xFF);
        }

        return data;
    }

    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    private static int CStringLength(string value) => Encoding.UTF8.GetByteCount(value) + 1;

    /// <summary>
    /// Length of the v6 UnityFS header: signature CString, u32 version, two CStrings, i64 size,
    /// u32 compressed blocksInfo size, u32 uncompressed blocksInfo size, u32 flags. No v6 alignment padding.
    /// </summary>
    private static int UnityFsV6HeaderLength(string unityVersion, string unityRevision) =>
        CStringLength("UnityFS") + 4 + CStringLength(unityVersion) + CStringLength(unityRevision) + 8 + 4 + 4 + 4;

    /// <summary>
    /// Length of a legacy v2 header: signature CString, u32 version, two CStrings, u32 minimumStreamedBytes,
    /// u32 headerSize, u32 levelsToDownload, i32 levelCount, one level (two u32), u32 fileSize.
    /// </summary>
    private static int LegacyV2HeaderLength(string signature, string unityVersion, string unityRevision) =>
        CStringLength(signature) + 4 + CStringLength(unityVersion) + CStringLength(unityRevision) + 4 + 4 + 4 + 4 + 8 + 4;

    private static uint ReadU32(byte[] buffer, int offset) => BinaryPrimitives.ReadUInt32BigEndian(buffer.AsSpan(offset));

    private static void WriteU16(byte[] buffer, int offset, ushort value) =>
        BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(offset), value);

    private static void WriteU32(byte[] buffer, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(offset), value);

    private static void WriteI64(byte[] buffer, int offset, long value) =>
        BinaryPrimitives.WriteInt64BigEndian(buffer.AsSpan(offset), value);
}
