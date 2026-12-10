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

        // Meshes imported with mesh compression keep an empty m_VertexData and quantized m_CompressedMesh streams.
        if (Tt.Int(Tt.Raw(vd, "m_VertexCount")) == 0 && TryDecodeCompressed(o, warnings) is { } compressed)
        {
            return compressed;
        }

        int vertexCount = Tt.Int(Tt.Raw(vd, "m_VertexCount"));
        var channels = ReadChannels(vd);
        byte[] data = Tt.BytesField(vd, "m_DataSize");
        int[] strides;
        long[] streamBase;
        bool[] valid;
        if (channels.Count == 0 && vertexCount > 0 && data.Length > 0
            && TryReadStreamMaskLayout(vd, vertexCount, data.Length, out channels, out strides, out streamBase, out valid))
        {
            // Unity 3.x layout: no m_Channels list; each m_Streams entry carries a channel mask, offset and stride.
        }
        else
        {
            if (channels.Count == 0 || vertexCount <= 0 || data.Length == 0)
            {
                if (vertexCount > 0 && data.Length > 0)
                    warnings.Add($"mesh vertex data ({vertexCount} vertices) has no channel layout that could be read");
                return null;
            }

            strides = StreamStrides(channels, vertexCount, data.Length, out valid);
            streamBase = new long[strides.Length];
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

    // ---- m_CompressedMesh ----------------------------------------------------------------------------------

    /// <summary>
    /// Decodes m_CompressedMesh (mesh compression Low/Medium/High). Each channel is a PackedBitVector: m_NumItems
    /// values of m_BitSize bits packed LSB first into m_Data; float vectors map a value x to
    /// m_Start + m_Range * x / (2^m_BitSize - 1). Normals and tangents store x and y only, z is rebuilt from unit
    /// length with its sign in m_NormalSigns / m_TangentSigns (tangent w is the second sign). Colors pack four 8-bit
    /// channels per item. Triangles are the index list the submeshes address with firstByte / 2. Skin weights are not
    /// decoded (the mesh draws in bind pose). Returns null when the mesh has no compressed vertices.
    /// </summary>
    public static MeshGeometry? TryDecodeCompressed(TypeTreeObject o, List<string> warnings)
    {
        ArgumentNullException.ThrowIfNull(o);
        var cm = Tt.ObjField(o, "m_CompressedMesh");
        var vertexVector = Tt.ObjField(cm, "m_Vertices");
        int itemCount = Tt.Int(Tt.Raw(vertexVector, "m_NumItems"));
        if (cm is null || itemCount < 3)
        {
            return null;
        }

        float[]? pos = UnpackFloats(vertexVector, itemCount);
        if (pos is null)
        {
            warnings.Add("compressed mesh vertex stream is shorter than m_NumItems; mesh skipped");
            return null;
        }

        int vc = itemCount / 3;
        float[]? uv0 = null, uv1 = null, nrm = null, tan = null, col = null;

        var uvVector = Tt.ObjField(cm, "m_UV");
        int uvItems = Tt.Int(Tt.Raw(uvVector, "m_NumItems"));
        if (uvItems >= vc * 2 && UnpackFloats(uvVector, Math.Min(uvItems, vc * 4)) is { } uvs)
        {
            uv0 = uvs.AsSpan(0, vc * 2).ToArray();
            if (uvs.Length >= vc * 4) uv1 = uvs.AsSpan(vc * 2, vc * 2).ToArray();
        }

        var normalVector = Tt.ObjField(cm, "m_Normals");
        if (Tt.Int(Tt.Raw(normalVector, "m_NumItems")) == vc * 2
            && UnpackFloats(normalVector, vc * 2) is { } nxy
            && UnpackInts(Tt.ObjField(cm, "m_NormalSigns"), vc) is { } nsign)
        {
            nrm = new float[vc * 3];
            for (int i = 0; i < vc; i++)
            {
                (float x, float y, float z) = Unit(nxy[i * 2], nxy[i * 2 + 1], nsign[i] != 0);
                nrm[i * 3] = x; nrm[i * 3 + 1] = y; nrm[i * 3 + 2] = z;
            }
        }

        var tangentVector = Tt.ObjField(cm, "m_Tangents");
        if (Tt.Int(Tt.Raw(tangentVector, "m_NumItems")) == vc * 2
            && UnpackFloats(tangentVector, vc * 2) is { } txy
            && UnpackInts(Tt.ObjField(cm, "m_TangentSigns"), vc * 2) is { } tsign)
        {
            tan = new float[vc * 4];
            for (int i = 0; i < vc; i++)
            {
                (float x, float y, float z) = Unit(txy[i * 2], txy[i * 2 + 1], tsign[i * 2] != 0);
                tan[i * 4] = x; tan[i * 4 + 1] = y; tan[i * 4 + 2] = z;
                tan[i * 4 + 3] = tsign[i * 2 + 1] != 0 ? 1f : -1f;
            }
        }

        var colorVector = Tt.ObjField(cm, "m_Colors");
        int colorItems = Tt.Int(Tt.Raw(colorVector, "m_NumItems"));
        if (colorItems == vc && Tt.Int(Tt.Raw(colorVector, "m_BitSize")) == 32
            && UnpackBits(Tt.BytesField(colorVector, "m_Data"), 8, vc * 4) is { } rgba)
        {
            col = new float[vc * 4];
            for (int i = 0; i < col.Length; i++) col[i] = rgba[i] / 255f;
        }

        var triVector = Tt.ObjField(cm, "m_Triangles");
        int[] indices = UnpackInts(triVector, Tt.Int(Tt.Raw(triVector, "m_NumItems"))) is { } tri
            ? Array.ConvertAll(tri, v => unchecked((int)v))
            : Array.Empty<int>();

        return new MeshGeometry
        {
            VertexCount = vc,
            Positions = pos.Length == vc * 3 ? pos : pos.AsSpan(0, vc * 3).ToArray(),
            Normals = nrm,
            Tangents = tan,
            Colors = col,
            UV0 = uv0,
            UV1 = uv1,
            SubMeshes = SubMeshesFromIndexList(o, indices, warnings),
        };
    }

    private static (float X, float Y, float Z) Unit(float x, float y, bool positiveZ)
    {
        float zz = 1f - x * x - y * y;
        float z = zz > 0f ? MathF.Sqrt(zz) : 0f;
        if (zz < 0f)
        {
            float len = MathF.Sqrt(x * x + y * y);
            if (len > 0f) { x /= len; y /= len; }
        }

        return (x, y, positiveZ ? z : -z);
    }

    /// <summary>Submeshes over an already-unpacked index list (compressed meshes): firstByte counts 16-bit indices.</summary>
    private static IReadOnlyList<int[]> SubMeshesFromIndexList(TypeTreeObject o, int[] indices, List<string> warnings)
    {
        var subs = new List<int[]>();
        foreach (object? item in Tt.ListField(o, "m_SubMeshes"))
        {
            if (item is not TypeTreeObject sm) continue;
            long first = Tt.Get<long>(sm, "firstByte") / 2;
            int count = Tt.Get<int>(sm, "indexCount");
            int topology = Tt.Raw(sm, "topology") is { } t ? Tt.Int(t) : (Tt.Bool(Tt.Raw(sm, "isTriStrip")) ? 1 : 0);
            int baseVertex = Tt.Get<int>(sm, "baseVertex");
            if (first < 0 || count < 0 || first > indices.Length || count > indices.Length - first)
            {
                warnings.Add("compressed mesh submesh index range lies outside m_Triangles; submesh skipped");
                subs.Add(Array.Empty<int>());
                continue;
            }

            int[] raw = new int[count];
            for (int i = 0; i < count; i++) raw[i] = unchecked(indices[first + i] + baseVertex);
            if (topology == 0) subs.Add(raw);
            else if (topology == 1) subs.Add(StripToTriangles(raw));
            else
            {
                warnings.Add($"mesh submesh topology {topology} is not decoded; submesh skipped");
                subs.Add(Array.Empty<int>());
            }
        }

        if (subs.Count == 0) subs.Add(Array.Empty<int>());
        return subs;
    }

    private static float[]? UnpackFloats(TypeTreeObject? vector, int count)
    {
        if (vector is null || count <= 0) return null;
        int bitSize = Tt.Int(Tt.Raw(vector, "m_BitSize"));
        float start = Tt.Float(Tt.Raw(vector, "m_Start"));
        float range = Tt.Float(Tt.Raw(vector, "m_Range"));
        if (bitSize < 0 || bitSize > 32) return null;
        var result = new float[count];
        if (bitSize == 0)
        {
            Array.Fill(result, start);
            return result;
        }

        uint[]? bits = UnpackBits(Tt.BytesField(vector, "m_Data"), bitSize, count);
        if (bits is null) return null;
        double max = bitSize == 32 ? uint.MaxValue : (1u << bitSize) - 1;
        for (int i = 0; i < count; i++) result[i] = (float)(start + range * (bits[i] / max));
        return result;
    }

    private static uint[]? UnpackInts(TypeTreeObject? vector, int count)
    {
        if (vector is null || count <= 0) return null;
        int bitSize = Tt.Int(Tt.Raw(vector, "m_BitSize"));
        if (bitSize < 0 || bitSize > 32) return null;
        return bitSize == 0 ? new uint[count] : UnpackBits(Tt.BytesField(vector, "m_Data"), bitSize, count);
    }

    /// <summary>Reads <paramref name="count"/> values of <paramref name="bitSize"/> bits, LSB first. Null if data is short.</summary>
    internal static uint[]? UnpackBits(byte[] data, int bitSize, int count)
    {
        if ((long)bitSize * count > (long)data.Length * 8) return null;
        var result = new uint[count];
        int index = 0, bitPos = 0;
        for (int i = 0; i < count; i++)
        {
            ulong x = 0;
            int bits = 0;
            while (bits < bitSize)
            {
                x |= (ulong)(data[index] >> bitPos) << bits;
                int n = Math.Min(bitSize - bits, 8 - bitPos);
                bitPos += n;
                bits += n;
                if (bitPos == 8)
                {
                    index++;
                    bitPos = 0;
                }
            }

            result[i] = (uint)(x & (bitSize == 32 ? uint.MaxValue : (1UL << bitSize) - 1));
        }

        return result;
    }

    // Unity 3.x stream channel bits (m_Streams[].channelMask / m_CurrentChannels), in the order a stream packs them:
    // vertex float3, normal float3, color 4 x UNorm8, uv0 float2, uv1 float2, tangent float4.
    private static readonly (int Semantic, int Format, int Dimension)[] s_streamMaskChannels =
    {
        (ChannelVertex, 0, 3), (ChannelNormal, 0, 3), (ChannelColor, 2, 4), (ChannelUV0, 0, 2), (ChannelUV1, 0, 2),
        (ChannelTangent, 0, 4),
    };

    /// <summary>
    /// Builds the channel table for the Unity 3.x VertexData layout, which has no m_Channels: every m_Streams entry
    /// has a channelMask, a byte offset into m_DataSize and a stride, and packs its masked channels back to back in
    /// bit order with fixed formats (see <see cref="s_streamMaskChannels"/>). The result is indexed like m_Channels
    /// (modern semantic order) so the shared reader applies. Returns false when no stream describes a channel or a
    /// stream does not fit the data.
    /// </summary>
    private static bool TryReadStreamMaskLayout(TypeTreeObject vd, int vertexCount, int dataLength,
        out List<Channel> channels, out int[] strides, out long[] streamBase, out bool[] valid)
    {
        // 3.x serializes the four streams as a fixed array, which the type tree flattens to m_Streams[0]..m_Streams[3].
        List<object?> streams = Tt.ListField(vd, "m_Streams");
        if (streams.Count == 0)
        {
            for (int i = 0; vd.ContainsKey($"m_Streams[{i}]"); i++) streams.Add(Tt.Raw(vd, $"m_Streams[{i}]"));
        }

        channels = new List<Channel>();
        strides = new int[streams.Count];
        streamBase = new long[streams.Count];
        valid = new bool[streams.Count];
        var bySemantic = new Channel?[ChannelUV1 + 1];
        bool any = false;
        for (int s = 0; s < streams.Count; s++)
        {
            if (streams[s] is not IDictionary<string, object?> info) continue;
            long mask = Tt.ToLong(Tt.Raw(info, "channelMask"));
            if (mask == 0) continue;
            long offset = Tt.ToLong(Tt.Raw(info, "offset"));
            int stride = Tt.Int(Tt.Raw(info, "stride"));
            if (offset < 0 || stride <= 0 || (long)stride * vertexCount > dataLength - offset) return false;

            int within = 0;
            for (int bit = 0; bit < s_streamMaskChannels.Length; bit++)
            {
                if (((mask >> bit) & 1) == 0) continue;
                (int semantic, int format, int dim) = s_streamMaskChannels[bit];
                bySemantic[semantic] = new Channel(s, within, format, dim);
                within += dim * s_formatSize[format];
            }

            if (within > stride) return false;
            strides[s] = stride;
            streamBase[s] = offset;
            valid[s] = true;
            any = true;
        }

        if (!any) return false;
        foreach (Channel? c in bySemantic)
        {
            // Absent channels get dimension 0, which the reader treats as missing.
            channels.Add(c ?? new Channel(0, 0, 0, 0));
        }

        return true;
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
        // 4.x+ has m_IndexFormat; older meshes may carry m_Use16BitIndices instead (3.5 has neither: 16-bit).
        object? use16 = Tt.Raw(o, "m_Use16BitIndices");
        bool wide = Tt.Raw(o, "m_IndexFormat") is { } format ? Tt.Int(format) == 1 : use16 is not null && !Tt.Bool(use16);
        int stride = wide ? 4 : 2;

        foreach (object? item in Tt.ListField(o, "m_SubMeshes"))
        {
            if (item is not TypeTreeObject sm)
            {
                continue;
            }

            long first = Tt.Get<long>(sm, "firstByte");
            int count = Tt.Get<int>(sm, "indexCount");
            // 3.x submeshes have isTriStrip instead of topology.
            int topology = Tt.Raw(sm, "topology") is { } t ? Tt.Int(t) : (Tt.Bool(Tt.Raw(sm, "isTriStrip")) ? 1 : 0);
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
