using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using K4os.Compression.LZ4;
using SharpCompress.Compressors.LZMA;
using Uwp.Formats.Bundle;

namespace Uwp.Formats.Tests;

/// <summary>
/// Builds Unity bundle containers entirely in memory so readers can be round-trip tested without binary fixtures.
/// Integers are big-endian, except the 8-byte legacy UnityWeb LZMA size prefix, which is little-endian.
/// </summary>
internal static class SyntheticBundleBuilder
{
    private const int HashLength = 16;
    private const int BlockAlignment = 16;

    /// <summary>
    /// Builds a legacy UnityRaw (v1-v5) or UnityWeb (v1-v5) bundle.
    /// </summary>
    /// <param name="signature">"UnityRaw" or "UnityWeb".</param>
    /// <param name="version">Format version, 1 through 5. Version 4+ writes a zeroed hash and CRC.</param>
    /// <param name="unityVersion">Unity version string written into the header.</param>
    /// <param name="unityRevision">Unity revision string written into the header.</param>
    /// <param name="entries">Files to place in the directory, in order.</param>
    /// <param name="compressLzma">
    /// Must be false for UnityRaw. UnityWeb payloads are always LZMA-wrapped because the reader always decodes them,
    /// so this flag is ignored for UnityWeb.
    /// </param>
    /// <param name="overrideFileInfoHeaderSize">
    /// Value for the version 3+ fileInfoHeaderSize field. Defaults to the directory byte length.
    /// Only valid for version 3 and above.
    /// </param>
    /// <returns>The complete bundle file bytes.</returns>
    public static byte[] BuildLegacyBundle(
        string signature,
        uint version,
        string unityVersion,
        string unityRevision,
        IReadOnlyList<(string Path, byte[] Data)> entries,
        bool compressLzma = false,
        uint? overrideFileInfoHeaderSize = null)
    {
        ArgumentNullException.ThrowIfNull(signature);
        ArgumentNullException.ThrowIfNull(entries);

        if (signature is not ("UnityWeb" or "UnityRaw"))
        {
            throw new ArgumentException($"Unsupported legacy signature '{signature}'.", nameof(signature));
        }

        if (version < 1 || version > 5)
        {
            throw new ArgumentOutOfRangeException(nameof(version), version, "Legacy bundles support versions 1-5.");
        }

        if (compressLzma && signature == "UnityRaw")
        {
            throw new ArgumentException("UnityRaw payloads are never LZMA-compressed.", nameof(compressLzma));
        }

        if (overrideFileInfoHeaderSize.HasValue && version < 3)
        {
            throw new ArgumentException("fileInfoHeaderSize only exists in version 3 and above.", nameof(overrideFileInfoHeaderSize));
        }

        // Directory: i32 nodeCount, then per node: CString path, u32 offset, u32 size.
        // Offsets index the decompressed payload, which begins with the directory (LegacyBundleReader behavior).
        int directoryLength = 4;
        foreach ((string path, _) in entries)
        {
            directoryLength += Encoding.UTF8.GetByteCount(path) + 1 + 4 + 4;
        }

        var logical = new BeWriter();
        logical.I32(entries.Count);
        uint cursor = (uint)directoryLength;
        foreach ((string path, byte[] data) in entries)
        {
            logical.CString(path);
            logical.U32(cursor);
            logical.U32((uint)data.Length);
            cursor += (uint)data.Length;
        }

        foreach ((_, byte[] data) in entries)
        {
            logical.Bytes(data);
        }

        byte[] logicalData = logical.ToArray();

        // UnityWeb payload: 5-byte LZMA props + 8-byte LE uncompressed size + LZMA stream.
        byte[] payload;
        if (signature == "UnityWeb")
        {
            (byte[] properties, byte[] compressed) = LzmaEncode(logicalData);
            var wrapped = new BeWriter();
            wrapped.Bytes(properties);
            wrapped.I64LittleEndian(logicalData.Length);
            wrapped.Bytes(compressed);
            payload = wrapped.ToArray();
        }
        else
        {
            payload = logicalData;
        }

        uint fileInfoHeaderSize = overrideFileInfoHeaderSize ?? (uint)directoryLength;

        // Header fields are fixed width, so measuring with zeros gives the final header length.
        int headerLength = WriteLegacyHeader(0, 0).Length;
        uint completeFileSize = (uint)(headerLength + payload.Length);
        byte[] header = WriteLegacyHeader((uint)headerLength, completeFileSize);

        var file = new BeWriter();
        file.Bytes(header);
        file.Bytes(payload);
        return file.ToArray();

        byte[] WriteLegacyHeader(uint headerSize, uint fileSize)
        {
            var w = new BeWriter();
            w.CString(signature);
            w.U32(version);
            w.CString(unityVersion);
            w.CString(unityRevision);
            if (version >= 4)
            {
                w.Bytes(new byte[HashLength]);
                w.U32(0); // CRC
            }

            w.U32(0); // minimumStreamedBytes
            w.U32(headerSize);
            w.U32(0); // numberOfLevelsToDownloadBeforeStreaming

            // One level describing the stored payload.
            w.I32(1);
            w.U32((uint)payload.Length);
            w.U32((uint)logicalData.Length);

            if (version >= 2)
            {
                w.U32(fileSize);
            }

            if (version >= 3)
            {
                w.U32(fileInfoHeaderSize);
            }

            return w.ToArray();
        }
    }

    /// <summary>
    /// Builds a UnityFS (or version 6/7 UnityWeb/UnityRaw) bundle with a blocksInfo table and storage blocks.
    /// </summary>
    /// <param name="signature">"UnityFS", "UnityWeb", or "UnityRaw".</param>
    /// <param name="version">Format version, 6 or 7. Version 7 aligns the header to 16 bytes.</param>
    /// <param name="unityVersion">Unity version string written into the header.</param>
    /// <param name="unityRevision">Unity revision string written into the header.</param>
    /// <param name="entries">
    /// Directory nodes, in order. Their Data, concatenated, forms the logical bundle stream.
    /// </param>
    /// <param name="customBlocks">
    /// Storage blocks to write. Their LogicalSlices must concatenate to exactly the entries' data.
    /// Null writes a single uncompressed block containing the whole logical stream.
    /// </param>
    /// <param name="blocksInfoCompression">Compression applied to the blocksInfo table.</param>
    /// <param name="extraFlags">
    /// Additional archive flags. Compression bits are replaced by <paramref name="blocksInfoCompression"/>,
    /// and BlocksInfoAtTheEnd follows <paramref name="blocksInfoAtTheEnd"/>.
    /// </param>
    /// <param name="blocksInfoAtTheEnd">Places blocksInfo after the storage blocks at the end of the file.</param>
    /// <returns>The complete bundle file bytes.</returns>
    public static byte[] BuildUnityFsBundle(
        string signature,
        uint version,
        string unityVersion,
        string unityRevision,
        IReadOnlyList<(string Path, byte[] Data, uint Flags)> entries,
        IReadOnlyList<(byte[] LogicalSlice, CompressionType Compression)>? customBlocks = null,
        CompressionType blocksInfoCompression = CompressionType.None,
        ArchiveFlags extraFlags = ArchiveFlags.None,
        bool blocksInfoAtTheEnd = false)
    {
        ArgumentNullException.ThrowIfNull(signature);
        ArgumentNullException.ThrowIfNull(entries);

        if (signature is not ("UnityFS" or "UnityWeb" or "UnityRaw"))
        {
            throw new ArgumentException($"Unsupported UnityFS-family signature '{signature}'.", nameof(signature));
        }

        if (version is not (6 or 7))
        {
            throw new ArgumentOutOfRangeException(nameof(version), version, "UnityFS builder supports versions 6 and 7.");
        }

        // Logical stream = all entry data concatenated; directory offsets index into it.
        var nodes = new List<(long Offset, long Size, uint Flags, string Path)>(entries.Count);
        long cursor = 0;
        foreach ((string path, byte[] data, uint nodeFlags) in entries)
        {
            ArgumentNullException.ThrowIfNull(data);
            nodes.Add((cursor, data.Length, nodeFlags, path));
            cursor += data.Length;
        }

        byte[] logicalData = new byte[cursor];
        long copyOffset = 0;
        foreach ((_, byte[] data, _) in entries)
        {
            data.CopyTo(logicalData, copyOffset);
            copyOffset += data.Length;
        }

        IReadOnlyList<(byte[] LogicalSlice, CompressionType Compression)> blockSpecs;
        if (customBlocks is null)
        {
            blockSpecs = logicalData.Length == 0
                ? Array.Empty<(byte[], CompressionType)>()
                : new[] { (logicalData, CompressionType.None) };
        }
        else
        {
            if (!customBlocks.SelectMany(b => b.LogicalSlice).SequenceEqual(logicalData))
            {
                throw new ArgumentException(
                    "customBlocks must concatenate to exactly the entries' data.", nameof(customBlocks));
            }

            blockSpecs = customBlocks;
        }

        var storage = new List<(uint Uncompressed, uint Compressed, ushort Flags, byte[] Bytes)>(blockSpecs.Count);
        foreach ((byte[] slice, CompressionType compression) in blockSpecs)
        {
            byte[] compressed = Compress(slice, compression);
            storage.Add(((uint)slice.Length, (uint)compressed.Length, (ushort)compression, compressed));
        }

        // blocksInfo: 16-byte hash, i32 blockCount, blocks (u32, u32, u16), i32 nodeCount, nodes (i64, i64, u32, CString).
        var info = new BeWriter();
        info.Bytes(new byte[HashLength]);
        info.I32(storage.Count);
        foreach ((uint uncompressed, uint compressed, ushort blockFlags, _) in storage)
        {
            info.U32(uncompressed);
            info.U32(compressed);
            info.U16(blockFlags);
        }

        info.I32(nodes.Count);
        foreach ((long offset, long size, uint nodeFlags, string path) in nodes)
        {
            info.I64(offset);
            info.I64(size);
            info.U32(nodeFlags);
            info.CString(path);
        }

        byte[] infoBytes = info.ToArray();
        byte[] compressedInfo = Compress(infoBytes, blocksInfoCompression);

        uint flags = ((uint)extraFlags
            & ~(uint)ArchiveFlags.CompressionTypeMask
            & ~(uint)ArchiveFlags.BlocksInfoAtTheEnd)
            | (uint)blocksInfoCompression;
        if (blocksInfoAtTheEnd)
        {
            flags |= (uint)ArchiveFlags.BlocksInfoAtTheEnd;
        }

        var file = new BeWriter();
        file.Bytes(WriteUnityFsHeader(0));

        if (blocksInfoAtTheEnd)
        {
            // Header, storage blocks, then blocksInfo at file end (reader seeks to start + size - compressedSize).
            WriteStorageBlocks(file);
            file.Bytes(compressedInfo);
        }
        else
        {
            // Header, blocksInfo, optional 16-byte pad, then storage blocks.
            file.Bytes(compressedInfo);
            if ((flags & (uint)ArchiveFlags.BlockInfoNeedPaddingAtStart) != 0)
            {
                file.Align(BlockAlignment);
            }

            WriteStorageBlocks(file);
        }

        byte[] bytes = file.ToArray();

        // The i64 size field is fixed width, so the header length does not change when it is patched in.
        WriteUnityFsHeader(bytes.Length).CopyTo(bytes, 0);
        return bytes;

        void WriteStorageBlocks(BeWriter target)
        {
            foreach ((_, _, _, byte[] blockBytes) in storage)
            {
                target.Bytes(blockBytes);
            }
        }

        byte[] WriteUnityFsHeader(long totalSize)
        {
            var w = new BeWriter();
            w.CString(signature);
            w.U32(version);
            w.CString(unityVersion);
            w.CString(unityRevision);
            w.I64(totalSize);
            w.U32((uint)compressedInfo.Length);
            w.U32((uint)infoBytes.Length);
            w.U32(flags);
            if (signature != "UnityFS")
            {
                // UnityWeb/UnityRaw v6 write one padding byte after the archive flags.
                w.U8(0);
            }

            if (version >= 7)
            {
                w.Align(BlockAlignment);
            }

            return w.ToArray();
        }
    }

    /// <summary>
    /// Compresses a UnityFS block or blocksInfo payload. LZMA output is 5-byte props + stream (no size prefix).
    /// LZ4 and LZ4HC share the same block format here, so both use the fast encoder.
    /// </summary>
    private static byte[] Compress(byte[] data, CompressionType compression)
    {
        switch (compression)
        {
            case CompressionType.None:
                return (byte[])data.Clone();

            case CompressionType.Lz4:
            case CompressionType.Lz4HC:
                return Lz4Encode(data);

            case CompressionType.Lzma:
            {
                (byte[] properties, byte[] payload) = LzmaEncode(data);
                var w = new BeWriter();
                w.Bytes(properties);
                w.Bytes(payload);
                return w.ToArray();
            }

            default:
                throw new NotSupportedException($"Cannot encode compression type '{compression}'.");
        }
    }

    private static byte[] Lz4Encode(byte[] data)
    {
        byte[] target = new byte[LZ4Codec.MaximumOutputSize(data.Length)];
        int written = LZ4Codec.Encode(data.AsSpan(), target.AsSpan());
        return target.AsSpan(0, written).ToArray();
    }

    /// <summary>
    /// Encodes with LZMA and returns the encoder's 5-byte properties and the compressed payload.
    /// Properties must be read before disposing: disposing the encoder flushes the payload into the output stream.
    /// </summary>
    private static (byte[] Properties, byte[] Payload) LzmaEncode(byte[] data)
    {
        var output = new MemoryStream();
        byte[] properties;
        using (LzmaStream encoder = LzmaStream.Create(new LzmaEncoderProperties(), false, output))
        {
            properties = encoder.Properties;
            encoder.Write(data, 0, data.Length);
        }

        return (properties, output.ToArray());
    }

    /// <summary>
    /// Minimal big-endian writer over a MemoryStream.
    /// </summary>
    private sealed class BeWriter
    {
        private readonly MemoryStream _stream = new();

        public void U8(byte value) => _stream.WriteByte(value);

        public void U16(ushort value)
        {
            Span<byte> buffer = stackalloc byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(buffer, value);
            _stream.Write(buffer);
        }

        public void U32(uint value)
        {
            Span<byte> buffer = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(buffer, value);
            _stream.Write(buffer);
        }

        public void I32(int value)
        {
            Span<byte> buffer = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(buffer, value);
            _stream.Write(buffer);
        }

        public void I64(long value)
        {
            Span<byte> buffer = stackalloc byte[8];
            BinaryPrimitives.WriteInt64BigEndian(buffer, value);
            _stream.Write(buffer);
        }

        public void I64LittleEndian(long value)
        {
            Span<byte> buffer = stackalloc byte[8];
            BinaryPrimitives.WriteInt64LittleEndian(buffer, value);
            _stream.Write(buffer);
        }

        public void Bytes(ReadOnlySpan<byte> data) => _stream.Write(data);

        public void CString(string value)
        {
            Bytes(Encoding.UTF8.GetBytes(value));
            _stream.WriteByte(0);
        }

        /// <summary>Pads with zeros until the absolute stream position is a multiple of <paramref name="alignment"/>.</summary>
        public void Align(int alignment)
        {
            while (_stream.Length % alignment != 0)
            {
                _stream.WriteByte(0);
            }
        }

        public byte[] ToArray() => _stream.ToArray();
    }
}
