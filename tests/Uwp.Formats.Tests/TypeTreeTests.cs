#nullable enable

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Uwp.Formats.IO;
using Uwp.Formats.Serialized;
using Xunit;

namespace Uwp.Formats.Tests;

/// <summary>
/// Tests for the legacy and blob TypeTree readers and the generic TypeTree deserializer.
/// All byte fixtures are synthetic, big-endian, and built inline.
/// </summary>
public class TypeTreeTests
{
    private const int AlignFlag = 0x4000;

    private static TypeTreeNode N(string type, string name, int level, int typeFlags = 0, int meta = 0, int size = 0)
        => new(type, name, size, 0, typeFlags, 1, meta, level);

    private static EndianBinaryReader Reader(params byte[][] parts)
        => new(new MemoryStream(Cat(parts)), isBigEndian: true);

    private static byte[] Cat(params byte[][] parts)
    {
        var ms = new MemoryStream();
        foreach (byte[] p in parts)
        {
            ms.Write(p);
        }

        return ms.ToArray();
    }

    private static byte[] I32(int v) { var b = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(b, v); return b; }
    private static byte[] U32(uint v) { var b = new byte[4]; BinaryPrimitives.WriteUInt32BigEndian(b, v); return b; }
    private static byte[] I16(short v) { var b = new byte[2]; BinaryPrimitives.WriteInt16BigEndian(b, v); return b; }
    private static byte[] U16(ushort v) { var b = new byte[2]; BinaryPrimitives.WriteUInt16BigEndian(b, v); return b; }
    private static byte[] I64(long v) { var b = new byte[8]; BinaryPrimitives.WriteInt64BigEndian(b, v); return b; }
    private static byte[] U64(ulong v) { var b = new byte[8]; BinaryPrimitives.WriteUInt64BigEndian(b, v); return b; }
    private static byte[] CStr(string s) => Cat(Encoding.UTF8.GetBytes(s), new byte[] { 0 });
    private static byte[] Pad(int n) => new byte[n];

    // ------------------------------------------------------------------
    // Deserializer: primitives, structs, arrays, strings, align, PPtr
    // ------------------------------------------------------------------

    [Fact]
    public void Primitives_ReadBigEndianValuesIntoStruct()
    {
        var tree = new TypeTree(new[]
        {
            N("Struct", "root", 0),
            N("int", "a", 1),
            N("bool", "b", 1),
            N("short", "c", 1),
            N("float", "f", 1),
            N("double", "d", 1),
            N("long long", "l", 1),
        });
        using var r = Reader(
            I32(0x01020304), new byte[] { 1 }, I16(-2), U32(0x3FC00000), U64(0x4000000000000000UL),
            I64(0x0102030405060708L));

        var obj = Assert.IsType<TypeTreeObject>(TypeTreeDeserializer.Read(tree, r));

        Assert.Equal(0x01020304, obj["a"]);
        Assert.Equal(true, obj["b"]);
        Assert.Equal((short)-2, obj["c"]);
        Assert.Equal(1.5f, obj["f"]);
        Assert.Equal(2.0, obj["d"]);
        Assert.Equal(0x0102030405060708L, obj["l"]);
        Assert.Equal(r.Length, r.Position);
    }

    [Fact]
    public void NestedStruct_ReadsChildrenInDepthFirstOrder()
    {
        var tree = new TypeTree(new[]
        {
            N("Outer", "root", 0),
            N("Inner", "inner", 1),
            N("int", "x", 2),
            N("int", "y", 1),
        });
        using var r = Reader(I32(7), I32(9));

        var obj = Assert.IsType<TypeTreeObject>(TypeTreeDeserializer.Read(tree, r));
        var inner = Assert.IsType<TypeTreeObject>(obj["inner"]);

        Assert.Equal("Inner", inner.TypeName);
        Assert.Equal(7, inner["x"]);
        Assert.Equal(9, obj["y"]);
    }

    [Fact]
    public void IntArray_ReadsElementsAsList()
    {
        var tree = new TypeTree(new[]
        {
            N("Holder", "root", 0),
            N("vector", "vec", 1),
            N("Array", "Array", 2, typeFlags: 1),
            N("int", "size", 3),
            N("int", "data", 3),
        });
        using var r = Reader(I32(3), I32(10), I32(20), I32(30));

        var obj = Assert.IsType<TypeTreeObject>(TypeTreeDeserializer.Read(tree, r));

        Assert.Equal(new List<object?> { 10, 20, 30 }, obj["vec"]);
    }

    [Fact]
    public void ByteArray_ReadsAsByteArrayAndAlignsAfterFlaggedNode()
    {
        var tree = new TypeTree(new[]
        {
            N("Holder", "root", 0),
            N("vector", "arr", 1),
            N("Array", "Array", 2, typeFlags: 1, meta: AlignFlag),
            N("int", "size", 3),
            N("UInt8", "data", 3),
            N("int", "after", 1),
        });
        // size=3, three data bytes, one pad byte to the 4-byte boundary, then an int.
        using var r = Reader(I32(3), new byte[] { 0xAA, 0xBB, 0xCC }, Pad(1), I32(5));

        var obj = Assert.IsType<TypeTreeObject>(TypeTreeDeserializer.Read(tree, r));

        Assert.Equal(new byte[] { 0xAA, 0xBB, 0xCC }, obj["arr"]);
        Assert.Equal(5, obj["after"]);
    }

    [Fact]
    public void String_ReadsUtf8AndAlignsToFourBytes()
    {
        var tree = new TypeTree(new[]
        {
            N("S", "root", 0),
            N("string", "s", 1),
            N("Array", "Array", 2, typeFlags: 1, meta: AlignFlag),
            N("int", "size", 3),
            N("char", "data", 3),
            N("int", "n", 1),
        });
        // length 2 ("hi"), two pad bytes to reach a 4-byte boundary (Array has AlignFlag 0x4000), then the int.
        using var r = Reader(I32(2), Encoding.ASCII.GetBytes("hi"), Pad(2), I32(0x12345678));

        var obj = Assert.IsType<TypeTreeObject>(TypeTreeDeserializer.Read(tree, r));

        Assert.Equal("hi", obj["s"]);
        Assert.Equal(0x12345678, obj["n"]);
    }

    [Fact]
    public void String_WithoutAlignFlag_DoesNotPad()
    {
        // SerializedFile v5 (Unity 2.0) omits AlignFlag (0x4000) and stores strings without 4-byte padding.
        var tree = new TypeTree(new[]
        {
            N("PlayerSettings", "Base", 0),
            N("string", "companyName", 1, meta: 0x800),
            N("Array", "Array", 2, typeFlags: 1, meta: 0x801),
            N("SInt32", "size", 3, meta: 0x801),
            N("char", "data", 3, meta: 0x801),
            N("string", "productName", 1, meta: 0x800),
            N("Array", "Array", 2, typeFlags: 1, meta: 0x801),
            N("SInt32", "size", 3, meta: 0x801),
            N("char", "data", 3, meta: 0x801),
            N("int", "defaultScreenWidth", 1, meta: 0x800),
        });
        // 4 + 18 = 22 (mod 4 = 2), followed immediately by 4 + 11 = 15 -> 37 (mod 4 = 1), followed by int32 = 41 bytes.
        using var r = Reader(
            I32(18), Encoding.ASCII.GetBytes("Unity Technologies"),
            I32(11), Encoding.ASCII.GetBytes("Shadow Demo"),
            I32(1024));

        var obj = Assert.IsType<TypeTreeObject>(TypeTreeDeserializer.Read(tree, r));

        Assert.Equal("Unity Technologies", obj["companyName"]);
        Assert.Equal("Shadow Demo", obj["productName"]);
        Assert.Equal(1024, obj["defaultScreenWidth"]);
        Assert.Equal(r.Length, r.Position);
    }

    [Fact]
    public void GameObject_V5Layout_UnalignedTrailingName_ReadsExactBytes()
    {
        // Exact Unity 2.0.2f2 (SerializedFile v5) GameObject TypeTree (issue #93):
        // m_Name is the final field and neither string nor Array sets AlignFlag (0x4000).
        var tree = new TypeTree(new[]
        {
            N("GameObject", "Base", 0, meta: 0x0, size: -1),
            N("vector", "m_Component", 1, meta: 0x61, size: -1),
            N("Array", "Array", 2, typeFlags: 1, meta: 0x61, size: -1),
            N("SInt32", "size", 3, meta: 0x61, size: 4),
            N("pair", "data", 3, meta: 0x61, size: 12),
            N("SInt32", "first", 4, meta: 0x61, size: 4),
            N("PPtr<Component>", "second", 4, meta: 0x61, size: 8),
            N("SInt32", "m_FileID", 5, meta: 0x61, size: 4),
            N("SInt32", "m_PathID", 5, meta: 0x61, size: 4),
            N("UInt8", "m_IsActive", 1, meta: 0x1, size: 1),
            N("UInt32", "m_Layer", 1, meta: 0x0, size: 4),
            N("UInt16", "m_Tag", 1, meta: 0x0, size: 2),
            N("string", "m_Name", 1, meta: 0x0, size: -1),
            N("Array", "Array", 2, typeFlags: 1, meta: 0x1, size: -1),
            N("SInt32", "size", 3, meta: 0x1, size: 4),
            N("char", "data", 3, meta: 0x1, size: 1),
        });
        // 4 + 2*12 + 1 + 4 + 2 + 4 + 14 = 53 bytes (53 % 4 == 1); no trailing padding.
        using var r = Reader(
            I32(2),
            I32(4), I32(0), I32(0x53),
            I32(0x84), I32(0), I32(0x1a),
            new byte[] { 1 },
            U32(0),
            U16(0),
            I32(14), Encoding.ASCII.GetBytes("UIInstructions"));

        var obj = Assert.IsType<TypeTreeObject>(TypeTreeDeserializer.Read(tree, r));

        Assert.Equal("UIInstructions", obj["m_Name"]);
        Assert.Equal((byte)1, obj["m_IsActive"]);
        Assert.Equal(0u, obj["m_Layer"]);
        Assert.Equal((ushort)0, obj["m_Tag"]);
        var components = Assert.IsType<List<object?>>(obj["m_Component"]);
        Assert.Equal(2, components.Count);
        Assert.Equal(53, r.Position);
        Assert.Equal(r.Length, r.Position);
    }

    [Fact]
    public void Align4Flag_OnPrimitive_PadsBeforeNextField()
    {
        var tree = new TypeTree(new[]
        {
            N("A", "root", 0),
            N("UInt8", "b", 1, meta: AlignFlag),
            N("int", "i", 1),
        });
        using var r = Reader(new byte[] { 0x05 }, Pad(3), I32(7));

        var obj = Assert.IsType<TypeTreeObject>(TypeTreeDeserializer.Read(tree, r));

        Assert.Equal((byte)5, obj["b"]);
        Assert.Equal(7, obj["i"]);
        Assert.Equal(8, r.Position);
    }

    [Fact]
    public void PPtr_WidensInt32PathIdToInt64()
    {
        var tree = new TypeTree(new[]
        {
            N("PPtr<Texture2D>", "root", 0),
            N("int", "m_FileID", 1),
            N("SInt32", "m_PathID", 1),
        });
        using var r = Reader(I32(1), I32(42));

        var obj = Assert.IsType<TypeTreeObject>(TypeTreeDeserializer.Read(tree, r));

        Assert.IsType<long>(obj["m_PathID"]);
        Assert.Equal(new PPtr(1, 42L), TypeTreeDeserializer.ToPPtr(obj));
    }

    [Fact]
    public void PPtr_AcceptsSInt64PathIdAndNullHelper()
    {
        var tree = new TypeTree(new[]
        {
            N("PPtr<Object>", "root", 0),
            N("int", "m_FileID", 1),
            N("SInt64", "m_PathID", 1),
        });
        using var r = Reader(I32(0), I64(1L << 40));

        object? value = TypeTreeDeserializer.Read(tree, r);

        Assert.Equal(new PPtr(0, 1L << 40), TypeTreeDeserializer.ToPPtr(value));
        Assert.Equal(default, TypeTreeDeserializer.ToPPtr(null));
        Assert.True(TypeTreeDeserializer.ToPPtr(null).IsNull);
    }

    [Fact]
    public void Map_ReadsPairsAsKeyValueList()
    {
        var tree = new TypeTree(new[]
        {
            N("map", "m", 0),
            N("Array", "Array", 1, typeFlags: 1),
            N("int", "size", 2),
            N("pair", "data", 2),
            N("int", "first", 3),
            N("int", "second", 3),
        });
        using var r = Reader(I32(2), I32(1), I32(100), I32(2), I32(200));

        var pairs = Assert.IsType<List<KeyValuePair<object?, object?>>>(TypeTreeDeserializer.Read(tree, r));

        Assert.Equal(new[] { (1, 100), (2, 200) }, pairs.Select(p => ((int)p.Key!, (int)p.Value!)).ToArray());
    }

    // ------------------------------------------------------------------
    // Legacy recursive reader
    // ------------------------------------------------------------------

    private static byte[] LegacyNode(string type, string name, int size, int index, int isArray, int meta, int childCount)
        => Cat(CStr(type), CStr(name), I32(size), I32(index), I32(isArray), I32(1), I32(meta), I32(childCount));

    [Fact]
    public void ReadLegacy_RecursiveNodesFlattenWithLevels()
    {
        byte[] bytes = Cat(
            LegacyNode("Base", "Root", 8, 0, 0, 0, 2),
            LegacyNode("int", "a", 4, 1, 0, 0, 0),
            LegacyNode("vector", "v", -1, 2, 0, 0, 1),
            LegacyNode("Array", "Array", -1, 3, 1, 0, 2),
            LegacyNode("int", "size", 4, 4, 0, 0, 0),
            LegacyNode("int", "data", 4, 5, 0, 0, 0));
        using var r = new EndianBinaryReader(new MemoryStream(bytes), isBigEndian: true);

        TypeTree tree = TypeTree.ReadLegacy(r, formatVersion: 9);

        Assert.Equal(6, tree.Nodes.Count);
        Assert.Equal(new[] { 0, 1, 1, 2, 3, 3 }, tree.Nodes.Select(n => n.Level).ToArray());
        Assert.Equal(new[] { "Root", "a", "v", "Array", "size", "data" }, tree.Nodes.Select(n => n.Name).ToArray());
        Assert.Equal(1, tree.Nodes[3].TypeFlags);
        Assert.Equal(bytes.Length, r.Position);
    }

    [Fact]
    public void ReadLegacy_ThenDeserialize_ReadsArrayValues()
    {
        byte[] bytes = Cat(
            LegacyNode("Holder", "root", 0, 0, 0, 0, 1),
            LegacyNode("vector", "vec", -1, 1, 0, 0, 1),
            LegacyNode("Array", "Array", -1, 2, 1, 0, 2),
            LegacyNode("int", "size", 4, 3, 0, 0, 0),
            LegacyNode("int", "data", 4, 4, 0, 0, 0));
        // The legacy tree is followed by the object payload.
        using var r = new EndianBinaryReader(new MemoryStream(Cat(bytes, I32(2), I32(8), I32(9))), isBigEndian: true);
        TypeTree tree = TypeTree.ReadLegacy(r, formatVersion: 9);

        var obj = Assert.IsType<TypeTreeObject>(TypeTreeDeserializer.Read(tree, r));

        Assert.Equal(new List<object?> { 8, 9 }, obj["vec"]);
    }

    // ------------------------------------------------------------------
    // Blob reader
    // ------------------------------------------------------------------

    private static byte[] BlobNode(int version, int level, int typeFlags, uint typeOff, uint nameOff,
        int byteSize, int index, int meta, bool withHash)
    {
        return Cat(
            U16((ushort)version), new[] { (byte)level, (byte)typeFlags },
            U32(typeOff), U32(nameOff), I32(byteSize), I32(index), I32(meta),
            withHash ? U64(0xDEADBEEFCAFEBABEUL) : Array.Empty<byte>());
    }

    // Common string table: "AABB" is offset 0, "AnimationClip" is offset 5 (AABB + NUL).
    private const uint CommonFlag = 0x80000000u;

    [Fact]
    public void ReadBlob_ResolvesLocalAndCommonStrings()
    {
        byte[] buffer = Encoding.UTF8.GetBytes("m_Name\0int\0");
        // "m_Name" at offset 0, "int" at offset 7.
        byte[] bytes = Cat(
            I32(3), I32(buffer.Length),
            BlobNode(12, 0, 0, CommonFlag | 0u, 0u, 8, 0, 0, withHash: false),
            BlobNode(12, 1, 0, 7u, CommonFlag | 5u, 4, 1, 0, withHash: false),
            BlobNode(12, 1, 0, 7u, CommonFlag | 0u, 4, 2, 0, withHash: false),
            buffer);
        using var r = new EndianBinaryReader(new MemoryStream(bytes), isBigEndian: true);

        TypeTree tree = TypeTree.ReadBlob(r, formatVersion: 12);

        Assert.Equal(new[] { "AABB", "int", "int" }, tree.Nodes.Select(n => n.Type).ToArray());
        Assert.Equal(new[] { "m_Name", "AnimationClip", "AABB" }, tree.Nodes.Select(n => n.Name).ToArray());
        Assert.Equal(new[] { 0, 1, 1 }, tree.Nodes.Select(n => n.Level).ToArray());
        Assert.Equal(12, tree.Nodes[0].Version);
        Assert.Equal(bytes.Length, r.Position);
    }

    [Fact]
    public void ReadBlob_FormatAtLeast19_SkipsRefTypeHash()
    {
        byte[] buffer = Encoding.UTF8.GetBytes("m_Name\0int\0");
        byte[] bytes = Cat(
            I32(2), I32(buffer.Length),
            BlobNode(19, 0, 0, CommonFlag | 0u, 0u, 8, 0, 0, withHash: true),
            BlobNode(19, 1, 0, 7u, 0u, 4, 1, 0, withHash: true),
            buffer);
        using var r = new EndianBinaryReader(new MemoryStream(bytes), isBigEndian: true);

        TypeTree tree = TypeTree.ReadBlob(r, formatVersion: 19);

        Assert.Equal(2, tree.Nodes.Count);
        Assert.Equal("int", tree.Nodes[1].Type);
        Assert.Equal(bytes.Length, r.Position);
    }

    [Fact]
    public void ReadBlob_ThenDeserialize_BuildsNamedStruct()
    {
        byte[] buffer = Encoding.UTF8.GetBytes("m_Name\0int\0");
        byte[] treeBytes = Cat(
            I32(3), I32(buffer.Length),
            BlobNode(12, 0, 0, CommonFlag | 0u, 0u, 8, 0, 0, withHash: false),
            BlobNode(12, 1, 0, 7u, CommonFlag | 5u, 4, 1, 0, withHash: false),
            BlobNode(12, 1, 0, 7u, CommonFlag | 0u, 4, 2, 0, withHash: false),
            buffer);
        byte[] payload = Cat(I32(11), I32(22));
        using var r = new EndianBinaryReader(new MemoryStream(Cat(treeBytes, payload)), isBigEndian: true);
        TypeTree tree = TypeTree.ReadBlob(r, formatVersion: 12);

        var obj = Assert.IsType<TypeTreeObject>(TypeTreeDeserializer.Read(tree, r));

        Assert.Equal("AABB", obj.TypeName);
        Assert.Equal(11, obj["AnimationClip"]);
        Assert.Equal(22, obj["AABB"]);
    }

    [Fact]
    public void ReadBlob_UnknownCommonOffset_Throws()
    {
        byte[] bytes = Cat(
            I32(1), I32(0),
            BlobNode(12, 0, 0, CommonFlag | 0xFFFFu, 0u, 0, 0, 0, withHash: false));
        using var r = new EndianBinaryReader(new MemoryStream(bytes), isBigEndian: true);

        Assert.Throws<InvalidDataException>(() => TypeTree.ReadBlob(r, formatVersion: 12));
    }

    [Fact]
    public void ToPPtr_RejectsUnrecognizedShape()
    {
        Assert.Throws<ArgumentException>(() => TypeTreeDeserializer.ToPPtr("not a pptr"));
    }
}
