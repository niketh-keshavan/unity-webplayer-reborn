using System;
using System.Collections.Generic;
using System.IO;
using Uwp.Formats.Compression;
using Uwp.Formats.IO;

namespace Uwp.Formats.Bundle;

/// <summary>
/// Parses UnityFS bundles and version 6+ UnityWeb/UnityRaw bundles.
/// </summary>
public static class UnityFsBundleReader
{
    private const int MaxStorageBlocks = 1_000_000;
    private const int MaxDirectoryNodes = 1_000_000;

    public static BundleFile Read(Stream stream, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);

        long startPosition = stream.Position;
        using var reader = new EndianBinaryReader(stream, isBigEndian: true, leaveOpen: leaveOpen);

        string rawSignature = reader.ReadCString(maxLength: 64);
        BundleSignature signature = rawSignature switch
        {
            "UnityFS" => BundleSignature.UnityFS,
            "UnityWeb" => BundleSignature.UnityWeb,
            "UnityRaw" => BundleSignature.UnityRaw,
            _ => throw new InvalidDataException($"Unexpected UnityFS bundle signature: '{rawSignature}'.")
        };

        uint version = reader.ReadUInt32();
        string unityVersion = reader.ReadCString();
        string unityRevision = reader.ReadCString();

        long size = reader.ReadInt64();
        if (size <= 0)
        {
            throw new InvalidDataException($"Invalid UnityFS bundle size: {size}.");
        }

        uint compressedBlocksInfoSize = reader.ReadUInt32();
        uint uncompressedBlocksInfoSize = reader.ReadUInt32();
        var flags = (ArchiveFlags)reader.ReadUInt32();

        if (compressedBlocksInfoSize > int.MaxValue || uncompressedBlocksInfoSize > int.MaxValue)
        {
            throw new InvalidDataException("UnityFS blocksInfo size exceeds supported 2 GB limit.");
        }

        // UnityWeb/UnityRaw version 6 carry one padding byte after the archive flags; UnityFS does not.
        // Sample: a 5.3.3f1 "UnityWeb" v6 bundle has its header fields end at offset 47, a 0x00 pad
        // byte at 47, and its LZ4HC blocksInfo at 48. Skipping this byte keeps BlocksInfo readable.
        if (signature != BundleSignature.UnityFS)
        {
            reader.ReadByte();
        }

        if (version >= 7)
        {
            reader.Align(16);
        }

        byte[] compressedBlocksInfo;
        if ((flags & ArchiveFlags.BlocksInfoAtTheEnd) != 0)
        {
            long blocksStartPosition = reader.Position;
            long blocksInfoOffset = startPosition + size - compressedBlocksInfoSize;
            if (blocksInfoOffset < blocksStartPosition || blocksInfoOffset + compressedBlocksInfoSize > reader.Length)
            {
                throw new InvalidDataException(
                    $"Invalid BlocksInfoAtTheEnd offset ({blocksInfoOffset}) for stream length {reader.Length}.");
            }

            reader.Position = blocksInfoOffset;
            compressedBlocksInfo = reader.ReadBytesExact((int)compressedBlocksInfoSize);
            reader.Position = blocksStartPosition;
        }
        else
        {
            compressedBlocksInfo = reader.ReadBytesExact((int)compressedBlocksInfoSize);
            if ((flags & ArchiveFlags.BlockInfoNeedPaddingAtStart) != 0)
            {
                reader.Align(16);
            }
        }

        var blocksInfoCompression = (CompressionType)((uint)flags & (uint)ArchiveFlags.CompressionTypeMask);
        byte[] blocksInfoBytes = BundleDecompressor.Decompress(
            compressedBlocksInfo,
            (int)uncompressedBlocksInfoSize,
            blocksInfoCompression,
            isUnityFsBlock: true);

        (byte[] hash, List<StorageBlock> blocks, List<BundleDirectoryNode> directoryNodes) =
            ParseBlocksAndDirectoryInfo(blocksInfoBytes);

        byte[] logicalData = ReadAndDecompressBlocks(reader, blocks);

        foreach (BundleDirectoryNode node in directoryNodes)
        {
            if (node.Offset < 0 || node.Size < 0 || node.Offset + node.Size > logicalData.Length)
            {
                throw new InvalidDataException(
                    $"Directory node '{node.Path}' bounds [{node.Offset}, {node.Offset + node.Size}) exceed logical bundle size {logicalData.Length}.");
            }
        }

        var header = new BundleHeader
        {
            Signature = signature,
            RawSignature = rawSignature,
            FormatVersion = version,
            UnityVersion = unityVersion,
            UnityRevision = unityRevision,
            Size = size,
            CompressedBlocksInfoSize = compressedBlocksInfoSize,
            UncompressedBlocksInfoSize = uncompressedBlocksInfoSize,
            Flags = flags,
            Hash = hash
        };

        return new BundleFile(header, blocks.AsReadOnly(), directoryNodes.AsReadOnly(), logicalData);
    }

    private static (byte[] Hash, List<StorageBlock> Blocks, List<BundleDirectoryNode> DirectoryNodes)
        ParseBlocksAndDirectoryInfo(byte[] blocksInfoBytes)
    {
        using var ms = new MemoryStream(blocksInfoBytes, writable: false);
        using var infoReader = new EndianBinaryReader(ms, isBigEndian: true, leaveOpen: false);

        byte[] hash = infoReader.ReadBytesExact(16);

        int blockCount = infoReader.ReadInt32();
        if (blockCount < 0 || blockCount > MaxStorageBlocks)
        {
            throw new InvalidDataException($"Invalid UnityFS storage block count: {blockCount}.");
        }

        var blocks = new List<StorageBlock>(blockCount);
        for (int i = 0; i < blockCount; i++)
        {
            uint uncompressedSize = infoReader.ReadUInt32();
            uint compressedSize = infoReader.ReadUInt32();
            ushort blockFlags = infoReader.ReadUInt16();
            blocks.Add(new StorageBlock(uncompressedSize, compressedSize, blockFlags));
        }

        int directoryCount = infoReader.ReadInt32();
        if (directoryCount < 0 || directoryCount > MaxDirectoryNodes)
        {
            throw new InvalidDataException($"Invalid UnityFS directory node count: {directoryCount}.");
        }

        var directoryNodes = new List<BundleDirectoryNode>(directoryCount);
        for (int i = 0; i < directoryCount; i++)
        {
            long offset = infoReader.ReadInt64();
            long nodeSize = infoReader.ReadInt64();
            uint nodeFlags = infoReader.ReadUInt32();
            string path = infoReader.ReadCString();
            directoryNodes.Add(new BundleDirectoryNode(offset, nodeSize, nodeFlags, path));
        }

        return (hash, blocks, directoryNodes);
    }

    private static byte[] ReadAndDecompressBlocks(EndianBinaryReader reader, List<StorageBlock> blocks)
    {
        long totalUncompressed = 0;
        foreach (StorageBlock block in blocks)
        {
            totalUncompressed += block.UncompressedSize;
            if (totalUncompressed > int.MaxValue)
            {
                throw new InvalidDataException("Total uncompressed bundle size exceeds 2 GB.");
            }
        }

        byte[] logicalData = new byte[(int)totalUncompressed];
        int logicalOffset = 0;

        foreach (StorageBlock block in blocks)
        {
            if (block.CompressedSize > int.MaxValue || block.UncompressedSize > int.MaxValue)
            {
                throw new InvalidDataException("Storage block size exceeds 2 GB.");
            }

            byte[] compressedBlock = reader.ReadBytesExact((int)block.CompressedSize);
            byte[] decompressedBlock = BundleDecompressor.Decompress(
                compressedBlock,
                (int)block.UncompressedSize,
                block.Compression,
                isUnityFsBlock: true);

            Buffer.BlockCopy(decompressedBlock, 0, logicalData, logicalOffset, decompressedBlock.Length);
            logicalOffset += decompressedBlock.Length;
        }

        return logicalData;
    }
}
