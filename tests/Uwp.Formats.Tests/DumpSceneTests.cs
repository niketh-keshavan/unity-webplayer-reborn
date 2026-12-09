#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Uwp.Cli;
using Xunit;

namespace Uwp.Formats.Tests;

/// <summary>Tests for <c>uwp dump-scene</c> using synthetic bundles built by <see cref="SceneFileFixture"/>.</summary>
public class DumpSceneTests : IDisposable
{
    private static readonly byte[] DllBytes = Encoding.UTF8.GetBytes("MZ-synthetic-assembly");

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "uwp-dumpscene-tests-" + Guid.NewGuid().ToString("N"));

    public DumpSceneTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private string WriteBundle(params (string Name, byte[] Data)[] entries)
    {
        byte[] bytes = SyntheticBundleBuilder.BuildUnityFsBundle(
            "UnityFS",
            6,
            "2020.3.0f1",
            "2020.3.0f1_rev",
            entries.Select(e => (e.Name, e.Data, 0u)).ToArray());
        string path = Path.Combine(_dir, "scene.unity3d");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private string SceneBundle(bool trees = true, bool corruptTransform = false) =>
        WriteBundle((SceneFileFixture.LevelEntry, SceneFileFixture.Build(trees, corruptTransform)));

    private static (int Code, string Out, string Err) Run(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        int code = CliApp.Run(args, stdout, stderr);
        return (code, stdout.ToString().Replace("\r\n", "\n"), stderr.ToString().Replace("\r\n", "\n"));
    }

    [Fact]
    public void TextOutputShowsHeaderHistogramAndHierarchy()
    {
        string path = SceneBundle();

        var (code, text, err) = Run("dump-scene", path);

        Assert.Equal(0, code);
        Assert.Equal(string.Empty, err);
        Assert.Contains("== level0 ==", text);
        Assert.Matches(@"Format version:\s+17\n", text);
        Assert.Matches(@"Unity version:\s+2020\.3\.0f1\n", text);
        Assert.Matches(@"Type trees:\s+yes\n", text);
        Assert.Matches(@"Objects:\s+10\n", text);
        Assert.Matches(@"Externals:\s+1\n", text);
        Assert.Matches(@"GameObject \(1\)\s+4\n", text);
        Assert.Matches(@"Transform \(4\)\s+4\n", text);
        Assert.Matches(@"MeshFilter \(33\)\s+1\n", text);
        Assert.Matches(@"MonoBehaviour \(114\)\s+1\n", text);

        string[] lines = text.Split('\n');
        int start = Array.IndexOf(lines, "Hierarchy:");
        Assert.True(start >= 0, "Hierarchy section missing");
        string[] expected =
        {
            "  Root [Transform]",
            "    Child [Transform, MeshFilter, external(fileID=1, pathID=99)]",
            "      Grandchild [Transform]",
            "  Second [Transform]",
        };
        Assert.Equal(expected, lines.Skip(start + 1).Take(expected.Length).ToArray());
    }

    [Fact]
    public void JsonOutputIsMachineReadable()
    {
        string path = SceneBundle();

        var (code, text, _) = Run("dump-scene", path, "--json");

        Assert.Equal(0, code);
        using JsonDocument doc = JsonDocument.Parse(text);
        JsonElement file = doc.RootElement.GetProperty("serializedFiles")[0];
        Assert.Equal("level0", file.GetProperty("name").GetString());
        Assert.Equal(17, file.GetProperty("formatVersion").GetInt32());
        Assert.True(file.GetProperty("hasTypeTrees").GetBoolean());
        Assert.Equal(10, file.GetProperty("objectCount").GetInt32());

        JsonElement histogram = file.GetProperty("histogram");
        Assert.Equal("GameObject", histogram[0].GetProperty("className").GetString());
        Assert.Equal(4, histogram[0].GetProperty("count").GetInt32());

        JsonElement roots = file.GetProperty("hierarchy");
        Assert.Equal(2, roots.GetArrayLength());
        JsonElement root = roots[0];
        Assert.Equal("Root", root.GetProperty("name").GetString());
        JsonElement child = root.GetProperty("children")[0];
        Assert.Equal("Child", child.GetProperty("name").GetString());
        Assert.Equal("external(fileID=1, pathID=99)", child.GetProperty("components")[2].GetProperty("text").GetString());
        Assert.Equal("Grandchild", child.GetProperty("children")[0].GetProperty("name").GetString());
        Assert.Equal("Second", roots[1].GetProperty("name").GetString());
    }

    [Fact]
    public void NoTypeTreesPrintsHeaderHistogramAndNote()
    {
        string path = SceneBundle(trees: false);

        var (code, text, _) = Run("dump-scene", path);

        Assert.Equal(0, code);
        Assert.Matches(@"Type trees:\s+no\n", text);
        Assert.Matches(@"Objects:\s+10\n", text);
        Assert.Matches(@"GameObject \(1\)\s+4\n", text);
        Assert.Contains("No type trees", text);
        Assert.DoesNotContain("Root [", text);
    }

    [Fact]
    public void NonSerializedEntriesAreSkippedAndReported()
    {
        string path = WriteBundle(
            (SceneFileFixture.LevelEntry, SceneFileFixture.Build(trees: true, corruptTransform: false)),
            ("Assembly-CSharp.dll", DllBytes));

        var (code, text, _) = Run("dump-scene", path);

        Assert.Equal(0, code);
        Assert.Contains("== level0 ==", text);
        Assert.Contains("Skipped entries (not a SerializedFile): 1", text);
        Assert.Contains("  Assembly-CSharp.dll: ", text);
        Assert.DoesNotContain("== Assembly-CSharp.dll ==", text);
    }

    [Fact]
    public void FileOptionRestrictsOutputToOneEntry()
    {
        string path = WriteBundle(
            (SceneFileFixture.LevelEntry, SceneFileFixture.Build(trees: true, corruptTransform: false)),
            ("level1", SceneFileFixture.Build(trees: false, corruptTransform: false)),
            ("Assembly-CSharp.dll", DllBytes));

        var (code, text, _) = Run("dump-scene", path, "--file", "level1");

        Assert.Equal(0, code);
        Assert.Contains("== level1 ==", text);
        Assert.DoesNotContain("== level0 ==", text);
        Assert.DoesNotContain("Skipped entries", text);
    }

    [Fact]
    public void FileOptionOnNonSerializedEntryFails()
    {
        string path = WriteBundle(
            (SceneFileFixture.LevelEntry, SceneFileFixture.Build(trees: true, corruptTransform: false)),
            ("Assembly-CSharp.dll", DllBytes));

        var (code, _, err) = Run("dump-scene", path, "--file", "Assembly-CSharp.dll");

        Assert.Equal(1, code);
        Assert.Contains("is not a SerializedFile", err);
    }

    [Fact]
    public void FileOptionWithUnknownEntryFails()
    {
        string path = SceneBundle();

        var (code, _, err) = Run("dump-scene", path, "--file", "nope");

        Assert.Equal(1, code);
        Assert.Contains("no entry named 'nope'", err);
    }

    [Fact]
    public void PerObjectDecodeErrorIsReportedNotThrown()
    {
        string path = SceneBundle(corruptTransform: true);

        var (code, text, _) = Run("dump-scene", path);

        Assert.Equal(0, code);
        Assert.Contains("Decode errors (", text);
        Assert.Contains("Transform 21:", text);
        Assert.Contains("<missing Transform>", text);
        Assert.Contains("1 transform(s) not reachable from a root", text);
    }

    [Fact]
    public void JsonOutputHandlesDeepTransformHierarchy()
    {
        const int depth = 200;
        string path = WriteBundle((SceneFileFixture.LevelEntry, SceneFileFixture.BuildDeepChain(depth)));

        var (code, text, err) = Run("dump-scene", path, "--json");

        Assert.Equal(0, code);
        Assert.Equal(string.Empty, err);

        // The nested output is deeper than System.Text.Json's default MaxDepth of 64.
        using JsonDocument doc = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = (depth * 2) + 64 });
        JsonElement node = doc.RootElement.GetProperty("serializedFiles")[0].GetProperty("hierarchy")[0];
        for (int i = 0; i < depth; i++)
        {
            Assert.Equal($"Node{i}", node.GetProperty("name").GetString());
            JsonElement children = node.GetProperty("children");
            if (i + 1 < depth)
            {
                Assert.Equal(1, children.GetArrayLength());
                node = children[0];
            }
            else
            {
                Assert.Equal(0, children.GetArrayLength());
            }
        }
    }

    [SkippableFact]
    public void VillageBundleJsonDumpSucceedsOnDeepHierarchy()
    {
        string path = TestBundles.Require("i.cdn.turner.com__toon__games__dragons__wild-skies__assets__village.unity3d");

        var (code, text, err) = Run("dump-scene", path, "--json");

        Assert.Equal(0, code);
        Assert.Equal(string.Empty, err);
        using JsonDocument doc = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 2048 });
        JsonElement files = doc.RootElement.GetProperty("serializedFiles");
        Assert.True(files.GetArrayLength() > 0);
    }

    [Fact]
    public void MissingBundleArgumentIsUsageError()
    {
        var (code, _, err) = Run("dump-scene");

        Assert.Equal(1, code);
        Assert.Contains("requires a <bundle.unity3d> argument", err);
    }

    [Fact]
    public void UnknownOptionIsUsageError()
    {
        var (code, _, err) = Run("dump-scene", "x.unity3d", "--bogus");

        Assert.Equal(1, code);
        Assert.Contains("unknown option '--bogus'", err);
    }
}

/// <summary>
/// Builds a synthetic format-17 little-endian SerializedFile with GameObject/Transform type trees.
/// Layout follows the assumptions documented in SerializedFile.cs (the parser's own contract).
/// </summary>
internal static class SceneFileFixture
{
    public const string LevelEntry = "level0";
    private const int HeaderSize = 20;
    private const uint Version = 17;
    private const int ClassMonoBehaviour = 114;

    private const int AlignFlag = 0x4000;

    private sealed record TreeNode(string Type, string Name, int Level, int ByteSize = -1, int TypeFlags = 0, int MetaFlag = 0);

    private sealed record TypeDef(int ClassId, IReadOnlyList<TreeNode>? Tree);

    private sealed record ObjDef(long PathId, int TypeIndex, byte[] Data);

    // Depth-first flattened trees, as the blob format stores them.
    private static readonly IReadOnlyList<TreeNode> GameObjectTree = new TreeNode[]
    {
        new("GameObject", "Base", 0),
        new("vector", "m_Component", 1),
        new("Array", "Array", 2, -1, 1),
        new("int", "size", 3, 4),
        new("ComponentPair", "data", 3),
        new("PPtr<Component>", "component", 4),
        new("int", "m_FileID", 5, 4),
        new("SInt64", "m_PathID", 5, 8),
        new("int", "m_Layer", 1, 4),
        new("string", "m_Name", 1),
        new("Array", "Array", 2, -1, 1, AlignFlag),
        new("int", "size", 3, 4),
        new("char", "data", 3, 1),
        new("int", "m_Tag", 1, 4),
        new("bool", "m_IsActive", 1, 1),
    };

    private static readonly IReadOnlyList<TreeNode> TransformTree = new TreeNode[]
    {
        new("Transform", "Base", 0),
        new("PPtr<GameObject>", "m_GameObject", 1),
        new("int", "m_FileID", 2, 4),
        new("SInt64", "m_PathID", 2, 8),
        new("vector", "m_Children", 1),
        new("Array", "Array", 2, -1, 1),
        new("int", "size", 3, 4),
        new("PPtr<Transform>", "data", 3),
        new("int", "m_FileID", 4, 4),
        new("SInt64", "m_PathID", 4, 8),
        new("PPtr<Transform>", "m_Father", 1),
        new("int", "m_FileID", 2, 4),
        new("SInt64", "m_PathID", 2, 8),
    };

    private static readonly IReadOnlyList<TreeNode> StubTree = new TreeNode[] { new("Component", "Base", 0) };

    /// <summary>
    /// Scene: Root(GO10 -> T11) -> Child(GO20 -> T21, components Transform, MeshFilter(22), external fileID=1 pathID=99)
    /// -> Grandchild(GO30 -> T31); plus a second root Second(GO40 -> T41); an unattached MonoBehaviour(50).
    /// </summary>
    public static byte[] Build(bool trees, bool corruptTransform)
    {
        var types = new List<TypeDef>
        {
            new(1, trees ? GameObjectTree : null),
            new(4, trees ? TransformTree : null),
            new(33, trees ? StubTree : null),
            new(ClassMonoBehaviour, trees ? StubTree : null),
        };

        var objects = new List<ObjDef>
        {
            new(10, 0, GameObjectData("Root", (0, 11))),
            new(20, 0, GameObjectData("Child", (0, 21), (0, 22), (1, 99))),
            new(30, 0, GameObjectData("Grandchild", (0, 31))),
            new(40, 0, GameObjectData("Second", (0, 41))),
            new(11, 1, TransformData(10, new long[] { 21 }, 0)),
            new(21, 1, corruptTransform ? new byte[3] : TransformData(20, new long[] { 31 }, 11)),
            new(31, 1, TransformData(30, Array.Empty<long>(), 21)),
            new(41, 1, TransformData(40, Array.Empty<long>(), 0)),
            new(22, 2, Array.Empty<byte>()),
            new(50, 3, Array.Empty<byte>()),
        };

        var externals = new[] { "library/unity default resources" };
        return Serialize(types, objects, externals, trees);
    }

    /// <summary>
    /// Scene with a single root chain of <paramref name="depth"/> transforms, for depth-limit tests.
    /// Node i (GameObject 10+i, Transform 1000+i) is the parent of node i+1.
    /// </summary>
    public static byte[] BuildDeepChain(int depth)
    {
        var types = new List<TypeDef>
        {
            new(1, GameObjectTree),
            new(4, TransformTree),
        };

        var objects = new List<ObjDef>();
        for (int i = 0; i < depth; i++)
        {
            long gameObject = 10 + i;
            long transform = 1000 + i;
            long[] children = i + 1 < depth ? new long[] { 1000 + i + 1 } : Array.Empty<long>();
            long father = i == 0 ? 0 : 1000 + i - 1;
            objects.Add(new ObjDef(gameObject, 0, GameObjectData($"Node{i}", (0, transform))));
            objects.Add(new ObjDef(transform, 1, TransformData(gameObject, children, father)));
        }

        return Serialize(types, objects, Array.Empty<string>(), trees: true);
    }

    private static byte[] GameObjectData(string name, params (int File, long Path)[] components)
    {
        var s = new ByteSink(0);
        s.I32(components.Length);
        foreach (var (file, path) in components)
        {
            s.I32(file);
            s.I64(path);
        }

        s.I32(0); // m_Layer
        byte[] nameBytes = Encoding.UTF8.GetBytes(name);
        s.I32(nameBytes.Length);
        s.Bytes(nameBytes);
        s.Align(4);
        s.I32(0); // m_Tag
        s.U8(1);  // m_IsActive
        return s.ToArray();
    }

    private static byte[] TransformData(long gameObject, long[] children, long father)
    {
        var s = new ByteSink(0);
        s.I32(0);
        s.I64(gameObject);
        s.I32(children.Length);
        foreach (long child in children)
        {
            s.I32(0);
            s.I64(child);
        }

        s.I32(0);
        s.I64(father);
        return s.ToArray();
    }

    private static byte[] Serialize(List<TypeDef> types, List<ObjDef> objects, string[] externals, bool trees)
    {
        // Metadata starts right after the 20-byte header.
        var m = new ByteSink(HeaderSize);
        m.CString("2020.3.0f1");
        m.I32(19); // target platform
        m.U8(trees ? 1 : 0);
        m.I32(types.Count);
        foreach (TypeDef t in types)
        {
            m.I32(t.ClassId);
            m.U8(0);   // stripped
            m.I16(-1); // script type index
            if (t.ClassId < 0 || t.ClassId == ClassMonoBehaviour)
            {
                m.Bytes(Hash16(0xA0 + t.ClassId));
            }

            m.Bytes(Hash16(0xB0 + t.ClassId));
            if (trees)
            {
                WriteBlob(m, t.Tree ?? throw new InvalidOperationException("missing tree"));
            }
        }

        m.I32(objects.Count);
        var starts = new long[objects.Count];
        long running = 0;
        for (int i = 0; i < objects.Count; i++)
        {
            starts[i] = running;
            running += objects[i].Data.Length;
        }

        for (int i = 0; i < objects.Count; i++)
        {
            m.Align(4);
            m.I64(objects[i].PathId);
            m.U32((uint)starts[i]);
            m.U32((uint)objects[i].Data.Length);
            m.I32(objects[i].TypeIndex);
        }

        m.I32(0); // script types
        m.I32(externals.Length);
        foreach (string pathName in externals)
        {
            m.CString(string.Empty); // tempEmpty
            m.Bytes(new Guid("11111111-2222-3333-4444-555555555555").ToByteArray());
            m.I32(0);
            m.CString(pathName);
        }

        m.CString("scene user info"); // user information (v5+)

        byte[] meta = m.ToArray();
        long afterMeta = HeaderSize + meta.Length;
        long dataOffset = (afterMeta + 15) / 16 * 16;

        var data = new ByteSink(0);
        foreach (ObjDef o in objects)
        {
            data.Bytes(o.Data);
        }

        byte[] payload = data.ToArray();
        long fileSize = dataOffset + payload.Length;

        var f = new ByteSink(0);
        BeU32(f, meta.Length);
        BeU32(f, fileSize);
        BeU32(f, (long)Version);
        BeU32(f, dataOffset);
        f.U8(0); // little-endian
        f.U8(0);
        f.U8(0);
        f.U8(0);
        f.Bytes(meta);
        while (f.Count < dataOffset)
        {
            f.U8(0);
        }

        f.Bytes(payload);
        return f.ToArray();
    }

    private static void WriteBlob(ByteSink m, IReadOnlyList<TreeNode> nodes)
    {
        var buffer = new List<byte>();
        var offsets = new Dictionary<string, uint>();
        uint Intern(string s)
        {
            if (!offsets.TryGetValue(s, out uint off))
            {
                off = (uint)buffer.Count;
                buffer.AddRange(Encoding.UTF8.GetBytes(s));
                buffer.Add(0);
                offsets[s] = off;
            }

            return off;
        }

        var resolved = nodes.Select(n => (Node: n, TypeOff: Intern(n.Type), NameOff: Intern(n.Name))).ToList();

        m.I32(nodes.Count);
        m.I32(buffer.Count);
        for (int i = 0; i < resolved.Count; i++)
        {
            var (node, typeOff, nameOff) = resolved[i];
            m.I16(1);                 // version
            m.U8(node.Level);
            m.U8(node.TypeFlags);
            m.U32(typeOff);
            m.U32(nameOff);
            m.I32(node.ByteSize);
            m.I32(i);                 // index
            m.I32(node.MetaFlag);     // meta flag
        }

        m.Bytes(buffer.ToArray());
    }

    private static void BeU32(ByteSink s, long value)
    {
        s.U8((int)((value >> 24) & 0xFF));
        s.U8((int)((value >> 16) & 0xFF));
        s.U8((int)((value >> 8) & 0xFF));
        s.U8((int)(value & 0xFF));
    }

    private static byte[] Hash16(int seed)
    {
        var b = new byte[16];
        for (int i = 0; i < b.Length; i++)
        {
            b[i] = (byte)(seed * 31 + i * 7);
        }

        return b;
    }

    /// <summary>Little-endian byte sink; alignment is computed against <c>baseOffset + Count</c>.</summary>
    private sealed class ByteSink
    {
        private readonly List<byte> _bytes = new();
        private readonly int _baseOffset;

        public ByteSink(int baseOffset)
        {
            _baseOffset = baseOffset;
        }

        public int Count => _bytes.Count;

        public void U8(int value) => _bytes.Add((byte)value);

        public void I16(int value)
        {
            _bytes.Add((byte)value);
            _bytes.Add((byte)(value >> 8));
        }

        public void U32(uint value) => Num(value, 4);

        public void I32(int value) => Num(unchecked((uint)value), 4);

        public void I64(long value) => Num(unchecked((ulong)value), 8);

        private void Num(ulong value, int size)
        {
            for (int i = 0; i < size; i++)
            {
                _bytes.Add((byte)(value >> (i * 8)));
            }
        }

        public void Bytes(byte[] data) => _bytes.AddRange(data);

        public void CString(string s)
        {
            _bytes.AddRange(Encoding.UTF8.GetBytes(s));
            _bytes.Add(0);
        }

        public void Align(int alignment)
        {
            while ((_baseOffset + _bytes.Count) % alignment != 0)
            {
                _bytes.Add(0);
            }
        }

        public byte[] ToArray() => _bytes.ToArray();
    }
}
