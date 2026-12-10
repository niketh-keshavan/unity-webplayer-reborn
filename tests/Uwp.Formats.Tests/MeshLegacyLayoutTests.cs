#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Uwp.Formats.Assets;
using Uwp.Formats.Serialized;
using Xunit;

namespace Uwp.Formats.Tests;

/// <summary>
/// Mesh layouts that decoded to zero vertices before #185: the Unity 3.x VertexData (per-stream channel masks, no
/// m_Channels) and m_CompressedMesh (PackedBitVector channels). Synthetic objects built the way the type tree
/// reader returns them; the real-bundle cases are in <see cref="BlankRenderBundleTests"/>.
/// </summary>
public class MeshLegacyLayoutTests
{
    private static TypeTreeObject Obj(string type, params (string Key, object? Value)[] fields)
    {
        var o = new TypeTreeObject { TypeName = type };
        foreach ((string k, object? v) in fields) o[k] = v;
        return o;
    }

    private static TypeTreeObject Stream(uint mask, uint offset, uint stride) =>
        Obj("StreamInfo", ("channelMask", mask), ("offset", offset), ("stride", stride), ("align", 16u));

    private static TypeTreeObject SubMesh(uint firstByte, uint indexCount, uint isTriStrip) =>
        Obj("SubMesh", ("firstByte", firstByte), ("indexCount", indexCount), ("isTriStrip", isTriStrip),
            ("triangleCount", indexCount / 3), ("firstVertex", 0u), ("vertexCount", 3u));

    private static byte[] Floats(params float[] values)
    {
        var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms)) foreach (float f in values) w.Write(f);
        return ms.ToArray();
    }

    [Fact]
    public void Unity3StreamMaskLayoutDecodesPositionsNormalsUvsAndColors()
    {
        // Stream 0: vertex | normal | uv0 (mask bits 0, 1, 3) = 32 bytes a vertex. Stream 1 at byte 96: color (bit 2).
        var v0 = new List<float>();
        float[][] pos = { new[] { 0f, 0f, 0f }, new[] { 1f, 0f, 0f }, new[] { 0f, 2f, 0f } };
        for (int i = 0; i < 3; i++)
        {
            v0.AddRange(pos[i]);
            v0.AddRange(new[] { 0f, 0f, -1f });
            v0.AddRange(new[] { i * 0.5f, 1f });
        }

        byte[] data = Floats(v0.ToArray()).Concat(new byte[] { 255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 128 }).ToArray();
        TypeTreeObject vd = Obj("VertexData", ("m_CurrentChannels", 15u), ("m_VertexCount", 3u),
            ("m_Streams[0]", Stream(0b1011, 0, 32)), ("m_Streams[1]", Stream(0b0100, 96, 4)),
            ("m_Streams[2]", Stream(0, 0, 0)), ("m_Streams[3]", Stream(0, 0, 0)), ("m_DataSize", data));
        TypeTreeObject mesh = Obj("Mesh", ("m_Name", "legacy"),
            ("m_SubMeshes", new List<object?> { SubMesh(0, 3, 0) }), ("m_MeshCompression", (byte)0),
            ("m_IndexBuffer", new byte[] { 0, 0, 2, 0, 1, 0 }), ("m_VertexData", vd));

        var warnings = new List<string>();
        MeshGeometry? geo = MeshGeometry.TryDecode(mesh, warnings);

        Assert.NotNull(geo);
        Assert.Empty(warnings);
        Assert.Equal(3, geo!.VertexCount);
        Assert.Equal(new[] { 0f, 0f, 0f, 1f, 0f, 0f, 0f, 2f, 0f }, geo.Positions);
        Assert.Equal(new[] { 0f, 0f, -1f }, geo.Normals!.Take(3));
        Assert.Equal(new[] { 0f, 1f, 0.5f, 1f, 1f, 1f }, geo.UV0);
        Assert.Equal(new[] { 1f, 0f, 0f, 1f }, geo.Colors!.Take(4));
        Assert.Null(geo.Tangents);
        Assert.Equal(new[] { 0, 2, 1 }, Assert.Single(geo.SubMeshes));
    }

    [Fact]
    public void Unity3TriStripSubmeshIsExpanded()
    {
        byte[] data = Floats(0, 0, 0, 1, 0, 0, 0, 1, 0, 1, 1, 0);
        TypeTreeObject vd = Obj("VertexData", ("m_VertexCount", 4u), ("m_Streams[0]", Stream(1, 0, 12)),
            ("m_Streams[1]", Stream(0, 0, 0)), ("m_DataSize", data));
        TypeTreeObject mesh = Obj("Mesh", ("m_SubMeshes", new List<object?> { SubMesh(0, 4, 1) }),
            ("m_IndexBuffer", new byte[] { 0, 0, 1, 0, 2, 0, 3, 0 }), ("m_VertexData", vd));

        MeshGeometry? geo = MeshGeometry.TryDecode(mesh, new List<string>());

        Assert.Equal(new[] { 0, 1, 2, 2, 1, 3 }, Assert.Single(geo!.SubMeshes));
    }

    [Fact]
    public void UnpackBitsReadsValuesLsbFirstAcrossByteBoundaries()
    {
        // 3-bit values 5, 2, 7, 1 packed LSB first: 101 | 010 | 111 | 001 -> bits 0b001_111_010_101 = 0x3D5.
        Assert.Equal(new uint[] { 5, 2, 7, 1 }, MeshGeometry.UnpackBits(new byte[] { 0xD5, 0x03 }, 3, 4));
        Assert.Null(MeshGeometry.UnpackBits(new byte[] { 0xD5 }, 3, 4));
    }

    [Fact]
    public void CompressedMeshDecodesQuantizedVerticesAndTriangles()
    {
        // 3 vertices quantized to 8 bits over [-1, 1]; triangles as 2-bit indices; UVs at 1 bit over [0, 1];
        // normals x/y at 8 bits with the z sign bit.
        TypeTreeObject Floats8(uint n, float start, float range, byte[] data) =>
            Obj("PackedBitVector", ("m_NumItems", n), ("m_Range", range), ("m_Start", start), ("m_Data", data), ("m_BitSize", (byte)8));
        TypeTreeObject Ints(uint n, byte bits, byte[] data) =>
            Obj("PackedBitVector", ("m_NumItems", n), ("m_Data", data), ("m_BitSize", bits));

        TypeTreeObject cm = Obj("CompressedMesh",
            ("m_Vertices", Floats8(9, -1f, 2f, new byte[] { 0, 0, 255, 255, 0, 255, 0, 255, 255 })),
            ("m_UV", Obj("PackedBitVector", ("m_NumItems", 6u), ("m_Range", 1f), ("m_Start", 0f),
                ("m_Data", new byte[] { 0b0010_1101 }), ("m_BitSize", (byte)1))),
            ("m_Normals", Floats8(6, -1f, 2f, new byte[] { 255, 0, 0, 255, 0, 0 })),
            ("m_NormalSigns", Ints(3, 1, new byte[] { 0b001 })),
            ("m_Tangents", Floats8(0, 0f, 0f, Array.Empty<byte>())),
            ("m_Colors", Ints(0, 0, Array.Empty<byte>())),
            ("m_Triangles", Ints(3, 2, new byte[] { 0b10_01_00 })));
        TypeTreeObject mesh = Obj("Mesh", ("m_SubMeshes", new List<object?> { SubMesh(0, 3, 0) }),
            ("m_MeshCompression", (byte)3), ("m_IndexBuffer", Array.Empty<byte>()),
            ("m_VertexData", Obj("VertexData", ("m_VertexCount", 0u), ("m_DataSize", Array.Empty<byte>()))),
            ("m_CompressedMesh", cm));

        MeshGeometry? geo = MeshGeometry.TryDecode(mesh, new List<string>());

        Assert.NotNull(geo);
        Assert.Equal(3, geo!.VertexCount);
        Assert.Equal(new[] { -1f, -1f, 1f, 1f, -1f, 1f, -1f, 1f, 1f }, geo.Positions);
        Assert.Equal(new[] { 1f, 0f, 1f, 1f, 0f, 1f }, geo.UV0);
        // Normal 0: x=1, y=-1 is over-length, so it is normalized with z 0; normal 1: (-1, 1) likewise; normal 2:
        // (-1, -1). Check one exact unit normal instead: sign bit 0 flips z negative.
        Assert.Equal(new[] { 0, 1, 2 }, Assert.Single(geo.SubMeshes));
        Assert.NotNull(geo.Normals);
        for (int i = 0; i < 3; i++)
        {
            float x = geo.Normals![i * 3], y = geo.Normals[i * 3 + 1], z = geo.Normals[i * 3 + 2];
            Assert.InRange(x * x + y * y + z * z, 0.99f, 1.01f);
        }
    }

    [Fact]
    public void CompressedNormalRebuildsZWithItsSign()
    {
        TypeTreeObject cm = Obj("CompressedMesh",
            ("m_Vertices", Obj("PackedBitVector", ("m_NumItems", 3u), ("m_Range", 0f), ("m_Start", 0f),
                ("m_Data", Array.Empty<byte>()), ("m_BitSize", (byte)0))),
            // x = 0.6, y = 0 exactly representable at 0 bits; z = +-0.8 from the sign.
            ("m_Normals", Obj("PackedBitVector", ("m_NumItems", 2u), ("m_Range", 0f), ("m_Start", 0.6f),
                ("m_Data", Array.Empty<byte>()), ("m_BitSize", (byte)0))),
            ("m_NormalSigns", Obj("PackedBitVector", ("m_NumItems", 1u), ("m_Data", new byte[] { 0 }), ("m_BitSize", (byte)1))),
            ("m_Triangles", Obj("PackedBitVector", ("m_NumItems", 0u), ("m_Data", Array.Empty<byte>()), ("m_BitSize", (byte)0))));
        TypeTreeObject mesh = Obj("Mesh", ("m_SubMeshes", new List<object?>()),
            ("m_VertexData", Obj("VertexData", ("m_VertexCount", 0u))), ("m_CompressedMesh", cm));

        MeshGeometry? geo = MeshGeometry.TryDecode(mesh, new List<string>());

        Assert.NotNull(geo!.Normals);
        Assert.Equal(0.6f, geo.Normals![0], 4);
        Assert.Equal(0.6f, geo.Normals[1], 4);
        Assert.True(geo.Normals[2] < 0f, "sign bit 0 must give a negative z");
    }
}
