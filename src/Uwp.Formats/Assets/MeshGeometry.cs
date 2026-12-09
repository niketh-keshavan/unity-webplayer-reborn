#nullable enable

using System;
using System.Collections.Generic;
using System.Buffers.Binary;
using Uwp.Formats.Serialized;

namespace Uwp.Formats.Assets;

/// <summary>
/// Geometry decoded from a modern Mesh: m_VertexData (channels + interleaved streams) and m_IndexBuffer.
/// All arrays are flat: positions/normals xyz, tangents xyzw, uv pairs, colors rgba in 0..1. Null when absent.
/// </summary>
public sealed class MeshGeometry
{
    public int VertexCount { get; init; }
    public float[]? Positions { get; init; }
    public float[]? Normals { get; init; }
    public float[]? Tangents { get; init; }
    public float[]? UV0 { get; init; }
    public float[]? UV1 { get; init; }
    public float[]? Colors { get; init; }
    public IReadOnlyList<int[]> SubMeshes { get; init; } = Array.Empty<int[]>();

    // Unity's ShaderChannel order (vertex, normal, tangent, color, texcoord0..7).
    private const int ChannelVertex = 0;
    private const int ChannelNormal = 1;
    private const int ChannelTangent = 2;
    private const int ChannelColor = 3;
    private const int ChannelUV0 = 4;
    private const int ChannelUV1 = 5;

    // Unity VertexChannelFormat: Float32, Float16, UNorm8, SNorm8, UNorm16, SNorm16, UInt8, SInt8, UInt16, SInt16, UInt32, SInt32.
    private static readonly int[] s_formatSize = { 4, 2, 1, 1, 2, 2, 1, 1, 2, 2, 4, 4 };

    private readonly record struct Channel(int Stream, int Offset, int Format, int Dimension);

    /// <summary>
    /// Decodes the geometry. Returns null when the mesh has no m_VertexData channels (legacy flat-array meshes),
    /// and adds a message to <paramref name="warnings"/> for data that cannot be decoded.
    /// </summary>
    public static MeshGeometry? TryDecode(TypeTreeObject o, List<string> warnings)
    {
        ArgumentNullException.ThrowIfNull(o);
        var vd = Tt.ObjField(o, "m_VertexData");
        if (vd is null)
        {
            return null;
        }

        int vertexCount = Tt.Int(Tt.Raw(vd, "m_VertexCount"));
        var channels = ReadChannels(vd);
        byte[] data = Tt.BytesField(vd, "m_DataSize");
        if (channels.Count == 0 || vertexCount <= 0 || data.Length == 0)
        {
            return null;
        }

        int[] strides = StreamStrides(channels, vertexCount, data.Length, out bool[] valid);
        long[] streamBase = new long[strides.Length];
        long total = 0;
        for (int s = 0; s < strides.Length; s++)
        {
            streamBase[s] = total;
            long streamBytes = (long)strides[s] * vertexCount;
            if (streamBytes < 0 || streamBytes > data.Length - total)
            {
                warnings.Add($"mesh vertex data is {data.Length} bytes; more expected for {vertexCount} vertices");
                return null;
            }

            total += streamBytes;
        }

        float[]? pos = Read(channels, ChannelVertex, 3, vertexCount, data, strides, streamBase, valid, 0f);
        float[]? nrm = Read(channels, ChannelNormal, 3, vertexCount, data, strides, streamBase, valid, 0f);
        float[]? tan = Read(channels, ChannelTangent, 4, vertexCount, data, strides, streamBase, valid, 1f);
        float[]? col = Read(channels, ChannelColor, 4, vertexCount, data, strides, streamBase, valid, 1f);
        float[]? uv0 = Read(channels, ChannelUV0, 2, vertexCount, data, strides, streamBase, valid, 0f);
        float[]? uv1 = Read(channels, ChannelUV1, 2, vertexCount, data, strides, streamBase, valid, 0f);

        var subs = DecodeSubMeshes(o, warnings);
        return new MeshGeometry
        {
            VertexCount = vertexCount,
            Positions = pos,
            Normals = nrm,
            Tangents = tan,
            Colors = col,
            UV0 = uv0,
            UV1 = uv1,
            SubMeshes = subs,
        };
    }

    private static List<Channel> ReadChannels(TypeTreeObject vd)
    {
        var list = new List<Channel>();
        foreach (object? item in Tt.ListField(vd, "m_Channels"))
        {
            if (item is IDictionary<string, object?> c)
            {
                list.Add(new Channel(Tt.Int(Tt.Raw(c, "stream")), Tt.Int(Tt.Raw(c, "offset")),
                    Tt.Int(Tt.Raw(c, "format")), Tt.Int(Tt.Raw(c, "dimension"))));
            }
        }

        return list;
    }

    /// <summary>
    /// Stride of each stream. Unity packs a stream's channels back to back, so the stride is the span of the
    /// channels. Some builds align each stream to 4 bytes; the variant whose total matches m_DataSize wins.
    /// </summary>
    private static int[] StreamStrides(List<Channel> channels, int vertexCount, int dataLength, out bool[] valid)
    {
        const int MaxStreamIndex = 255;
        int streams = 0;
        foreach (Channel ch in channels)
        {
            if (ch.Stream < 0 || ch.Stream > MaxStreamIndex || ch.Offset < 0
                || ch.Format < 0 || ch.Format >= s_formatSize.Length || ch.Dimension <= 0)
            {
                continue;
            }

            streams = Math.Max(streams, ch.Stream + 1);
        }

        var raw = new int[streams];
        foreach (Channel ch in channels)
        {
            if (ch.Stream < 0 || ch.Stream >= streams || ch.Offset < 0
                || ch.Format < 0 || ch.Format >= s_formatSize.Length || ch.Dimension <= 0)
            {
                continue;
            }

            long end = (long)ch.Offset + (long)ch.Dimension * s_formatSize[ch.Format];
            if (end > int.MaxValue)
            {
                continue;
            }

            raw[ch.Stream] = Math.Max(raw[ch.Stream], (int)end);
        }

        int[] aligned = new int[streams];
        for (int s = 0; s < streams; s++)
        {
            aligned[s] = raw[s] > int.MaxValue - 3 ? raw[s] : (raw[s] + 3) & ~3;
        }

        long Sum(int[] strides)
        {
            long t = 0;
            foreach (int st in strides)
            {
                long streamBytes = (long)st * vertexCount;
                if (streamBytes < 0 || streamBytes > long.MaxValue - t)
                {
                    return -1;
                }

                t += streamBytes;
            }

            return t;
        }

        valid = new bool[streams];
        for (int s = 0; s < streams; s++)
        {
            valid[s] = raw[s] > 0;
        }

        // Prefer the packed layout; use 4-byte-aligned strides only when that is the layout matching the data.
        return Sum(raw) != dataLength && Sum(aligned) == dataLength ? aligned : raw;
    }

    private static float[]? Read(List<Channel> channels, int semantic, int outDim, int count, byte[] data,
        int[] strides, long[] streamBase, bool[] valid, float fill)
    {
        // m_Channels is indexed by Unity's ShaderChannel; a short list simply lacks the later channels.
        if (semantic >= channels.Count)
        {
            return null;
        }

        Channel c = channels[semantic];
        if (c.Format < 0 || c.Format >= s_formatSize.Length || c.Dimension <= 0 || c.Offset < 0
            || c.Stream < 0 || c.Stream >= strides.Length || !valid[c.Stream])
        {
            return null;
        }

        int elem = s_formatSize[c.Format];
        int dim = Math.Min(c.Dimension, outDim);
        long span = (long)dim * elem;
        if (span > strides[c.Stream] - c.Offset)
        {
            return null;
        }

        long firstStart = streamBase[c.Stream] + c.Offset;
        long lastEnd = firstStart + (long)(count - 1) * strides[c.Stream] + span;
        if (firstStart < 0 || lastEnd > data.Length)
        {
            return null;
        }

        var result = new float[count * outDim];
        for (int i = 0; i < count; i++)
        {
            long vertexStart = firstStart + (long)i * strides[c.Stream];
            for (int k = 0; k < outDim; k++)
            {
                result[i * outDim + k] = k < dim
                    ? ReadComponent(data, vertexStart + (long)k * elem, c.Format)
                    : (k == 3 ? 1f : fill);
            }
        }

        return result;
    }

    private static float ReadComponent(byte[] d, long p, int format)
    {
        int o = (int)p;
        return format switch
        {
            0 => BitConverter.ToSingle(d, o),
            1 => (float)BitConverter.UInt16BitsToHalf(BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(o, 2))),
            2 => d[o] / 255f,
            3 => Math.Max((sbyte)d[o] / 127f, -1f),
            4 => BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(o, 2)) / 65535f,
            5 => Math.Max(BinaryPrimitives.ReadInt16LittleEndian(d.AsSpan(o, 2)) / 32767f, -1f),
            6 => d[o],
            7 => (sbyte)d[o],
            8 => BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(o, 2)),
            9 => BinaryPrimitives.ReadInt16LittleEndian(d.AsSpan(o, 2)),
            10 => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(o, 4)),
            _ => BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(o, 4)),
        };
    }

    /// <summary>
    /// Legacy-layout submeshes, gated on the layout rather than on the modern decode: returns null whenever the mesh
    /// has m_VertexData, so a modern mesh whose vertex data fails to decode is never read through the legacy
    /// m_SubMeshes rules (those lack baseVertex and use topology, not isTriStrip).
    /// </summary>
    public static IReadOnlyList<int[]>? TryDecodeLegacyLayout(TypeTreeObject o, List<string> warnings)
    {
        ArgumentNullException.ThrowIfNull(o);
        return Tt.ObjField(o, "m_VertexData") is not null ? null : TryDecodeLegacySubMeshes(o, warnings);
    }

    /// <summary>
    /// Submeshes of a legacy Mesh (no m_VertexData, Unity 3.x era). The indices sit in m_IndexBuffer as 16-bit values
    /// unless m_Use16BitIndices is 0. Each m_SubMeshes entry gives firstByte and indexCount into that buffer, and a
    /// non-zero isTriStrip marks a triangle strip (BOXGAME's legacy meshes store strips: their non-degenerate
    /// triangle count equals triangleCount). Returns null when the mesh has no legacy index data.
    /// </summary>
    public static IReadOnlyList<int[]>? TryDecodeLegacySubMeshes(TypeTreeObject o, List<string> warnings)
    {
        ArgumentNullException.ThrowIfNull(o);
        byte[] index = Tt.BytesField(o, "m_IndexBuffer");
        List<object?> entries = Tt.ListField(o, "m_SubMeshes");
        if (index.Length == 0 || entries.Count == 0)
        {
            return null;
        }

        object? use16 = Tt.Raw(o, "m_Use16BitIndices");
        bool wide = use16 is not null && !Tt.Bool(use16);
        int stride = wide ? 4 : 2;

        var subs = new List<int[]>();
        foreach (object? item in entries)
        {
            if (item is not TypeTreeObject sm)
            {
                continue;
            }

            long first = Tt.Get<long>(sm, "firstByte");
            int count = Tt.Get<int>(sm, "indexCount");
            bool strip = Tt.Bool(Tt.Raw(sm, "isTriStrip"));
            long byteCount = (long)count * stride;
            if (first < 0 || count < 0 || first > index.Length || byteCount > index.Length - first)
            {
                warnings.Add("legacy mesh submesh index range lies outside m_IndexBuffer; submesh skipped");
                subs.Add(Array.Empty<int>());
                continue;
            }

            int[] raw = new int[count];
            for (int i = 0; i < count; i++)
            {
                long p = first + (long)i * stride;
                raw[i] = wide
                    ? unchecked((int)BinaryPrimitives.ReadUInt32LittleEndian(index.AsSpan((int)p, 4)))
                    : BinaryPrimitives.ReadUInt16LittleEndian(index.AsSpan((int)p, 2));
            }

            subs.Add(strip ? StripToTriangles(raw) : raw);
        }

        return subs.Count == 0 ? null : subs;
    }

    private static IReadOnlyList<int[]> DecodeSubMeshes(TypeTreeObject o, List<string> warnings)
    {
        var subs = new List<int[]>();
        byte[] index = Tt.BytesField(o, "m_IndexBuffer");
        bool wide = Tt.Get<int>(o, "m_IndexFormat") == 1;
        int stride = wide ? 4 : 2;

        foreach (object? item in Tt.ListField(o, "m_SubMeshes"))
        {
            if (item is not TypeTreeObject sm)
            {
                continue;
            }

            long first = Tt.Get<long>(sm, "firstByte");
            int count = Tt.Get<int>(sm, "indexCount");
            int topology = Tt.Get<int>(sm, "topology");
            int baseVertex = Tt.Get<int>(sm, "baseVertex");
            long byteCount = (long)count * stride;
            if (first < 0 || count < 0 || first > index.Length || byteCount > index.Length - first)
            {
                warnings.Add("mesh submesh index range lies outside m_IndexBuffer; submesh skipped");
                subs.Add(Array.Empty<int>());
                continue;
            }

            int[] raw = new int[count];
            for (int i = 0; i < count; i++)
            {
                long p = first + (long)i * stride;
                int idx = wide
                    ? unchecked((int)BinaryPrimitives.ReadUInt32LittleEndian(index.AsSpan((int)p, 4)))
                    : BinaryPrimitives.ReadUInt16LittleEndian(index.AsSpan((int)p, 2));
                raw[i] = unchecked(idx + baseVertex);
            }

            switch (topology)
            {
                case 0: // triangles
                    subs.Add(raw);
                    break;
                case 1: // triangle strip
                    subs.Add(StripToTriangles(raw));
                    break;
                default:
                    warnings.Add($"mesh submesh topology {topology} is not decoded; submesh skipped");
                    subs.Add(Array.Empty<int>());
                    break;
            }
        }

        if (subs.Count == 0)
        {
            subs.Add(Array.Empty<int>());
        }

        return subs;
    }

    private static int[] StripToTriangles(int[] strip)
    {
        var tris = new List<int>();
        for (int i = 0; i + 2 < strip.Length; i++)
        {
            int a = i % 2 == 0 ? strip[i] : strip[i + 1];
            int b = i % 2 == 0 ? strip[i + 1] : strip[i];
            int c = strip[i + 2];
            if (a == b || b == c || a == c)
            {
                continue;
            }

            tris.Add(a);
            tris.Add(b);
            tris.Add(c);
        }

        return tris.ToArray();
    }
}
