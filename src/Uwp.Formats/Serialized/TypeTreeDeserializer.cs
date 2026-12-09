#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Uwp.Formats.IO;

namespace Uwp.Formats.Serialized;

/// <summary>
/// Generic value reader driven by a <see cref="TypeTree"/>. Output follows the conventions in
/// <see cref="TypeTreeObject"/> (structs, lists, byte[], strings, maps, primitives, PPtr).
/// </summary>
public static class TypeTreeDeserializer
{
    private const int AlignFlag = 0x4000;
    private const int IsArrayFlag = 1;

    /// <summary>Reads one object described by the tree's root node from the reader's current position.</summary>
    public static object? Read(TypeTree tree, EndianBinaryReader r)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(r);
        if (tree.Nodes.Count == 0)
        {
            throw new ArgumentException("TypeTree has no nodes.", nameof(tree));
        }

        return new Walker(tree.Nodes, r).ReadNode(0);
    }

    /// <summary>
    /// Converts a PPtr value produced by <see cref="Read"/> into a <see cref="PPtr"/>.
    /// null yields the null reference (<c>default</c>). Accepts a <see cref="TypeTreeObject"/> (or any
    /// dictionary) with "m_FileID" and "m_PathID" keys, and an already-converted <see cref="PPtr"/>.
    /// </summary>
    public static PPtr ToPPtr(object? v)
    {
        switch (v)
        {
            case null:
                return default;
            case PPtr p:
                return p;
            case IDictionary<string, object?> d:
                if (!d.TryGetValue("m_FileID", out object? file) || !d.TryGetValue("m_PathID", out object? path)
                    || file is null || path is null)
                {
                    throw new InvalidDataException("PPtr object is missing m_FileID or m_PathID.");
                }

                return new PPtr(Convert.ToInt32(file), Convert.ToInt64(path));
            default:
                throw new ArgumentException($"Cannot convert {v.GetType().Name} to PPtr.", nameof(v));
        }
    }

    private sealed class Walker
    {
        private readonly IReadOnlyList<TypeTreeNode> _nodes;
        private readonly EndianBinaryReader _r;
        private readonly int[] _ends;

        public Walker(IReadOnlyList<TypeTreeNode> nodes, EndianBinaryReader r)
        {
            _nodes = nodes;
            _r = r;
            _ends = ComputeSubtreeEnds(nodes);
        }

        /// <summary>Reads the full subtree rooted at <paramref name="i"/> and applies its align flag.</summary>
        public object? ReadNode(int i)
        {
            TypeTreeNode n = _nodes[i];
            object? value = ReadValue(i, n);
            if ((n.MetaFlag & AlignFlag) != 0)
            {
                _r.Align(4);
            }

            return value;
        }

        private object? ReadValue(int i, TypeTreeNode n)
        {
            var children = ChildrenOf(i);

            if (children.Count == 0)
            {
                // Childless non-primitive nodes (e.g. empty GameManager/LevelGameManager roots,
                // byteSize 0) occur in real files; treat them as empty structs.
                return IsPrimitive(n.Type) ? ReadPrimitive(n.Type) : new TypeTreeObject { TypeName = n.Type };
            }

            if (n.Type == "string")
            {
                // Alignment after the character array is governed by MetaFlag (0x4000) on the
                // Array child (set in Unity v6+) or on the string node itself. SerializedFile v5
                // (Unity 2.0) does not set 0x4000 and does not pad strings to 4 bytes.
                object? payload = ReadNode(children[0]);
                return payload is byte[] bytes ? Encoding.UTF8.GetString(bytes) : string.Empty;
            }

            if (n.Type == "map" && children.Count == 1)
            {
                var pairs = ReadNode(children[0]) as List<object?>
                    ?? throw new InvalidDataException("Map node does not contain an array of pairs.");
                var result = new List<KeyValuePair<object?, object?>>(pairs.Count);
                foreach (object? item in pairs)
                {
                    var pair = item as TypeTreeObject
                        ?? throw new InvalidDataException("Map entry is not a pair object.");
                    result.Add(new KeyValuePair<object?, object?>(pair["first"], pair["second"]));
                }

                return result;
            }

            if (IsArrayShape(n, children))
            {
                return ReadArray(children[0], children[1]);
            }

            if ((n.Type == "vector" || n.Type == "staticvector") && children.Count == 1)
            {
                return ReadNode(children[0]);
            }

            var obj = new TypeTreeObject { TypeName = n.Type };
            foreach (int c in children)
            {
                obj[_nodes[c].Name] = ReadNode(c);
            }

            if (n.Type.StartsWith("PPtr<", StringComparison.Ordinal))
            {
                NormalizePPtr(obj);
            }

            return obj;
        }

        private object ReadArray(int sizeIndex, int dataIndex)
        {
            int size = Convert.ToInt32(ReadNode(sizeIndex));
            if (size < 0)
            {
                throw new InvalidDataException($"Negative array size: {size}.");
            }

            TypeTreeNode data = _nodes[dataIndex];
            if (data.Type is "UInt8" or "char" or "SInt8")
            {
                if (_r.BaseStream.CanSeek && size > _r.Length - _r.Position)
                {
                    throw new InvalidDataException($"Array size {size} exceeds the remaining stream length.");
                }

                return _r.ReadBytesExact(size);
            }

            var list = new List<object?>(size);
            for (int k = 0; k < size; k++)
            {
                list.Add(ReadNode(dataIndex));
            }

            return list;
        }

        private static bool IsPrimitive(string type) => type is "bool" or "SInt8" or "UInt8" or "char" or "SInt16" or "short" or "UInt16" or "unsigned short" or "SInt32" or "int" or "UInt32" or "unsigned int" or "SInt64" or "long long" or "UInt64" or "unsigned long long" or "float" or "double";

        private object? ReadPrimitive(string type)
        {
            switch (type)
            {
                case "bool": return _r.ReadBoolean();
                case "SInt8": return unchecked((sbyte)_r.ReadByte());
                case "UInt8":
                case "char": return _r.ReadByte();
                case "SInt16":
                case "short": return _r.ReadInt16();
                case "UInt16":
                case "unsigned short": return _r.ReadUInt16();
                case "SInt32":
                case "int": return _r.ReadInt32();
                case "UInt32":
                case "unsigned int": return _r.ReadUInt32();
                case "SInt64":
                case "long long": return _r.ReadInt64();
                case "UInt64":
                case "unsigned long long": return _r.ReadUInt64();
                case "float": return _r.ReadSingle();
                case "double": return _r.ReadDouble();
                default:
                    throw new NotSupportedException($"TypeTree leaf node of unsupported type '{type}'.");
            }
        }

        private static void NormalizePPtr(TypeTreeObject obj)
        {
            if (obj.TryGetValue("m_FileID", out object? file) && file is not null)
            {
                obj["m_FileID"] = Convert.ToInt32(file);
            }

            if (obj.TryGetValue("m_PathID", out object? path) && path is not null)
            {
                obj["m_PathID"] = Convert.ToInt64(path);
            }
        }

        private bool IsArrayShape(TypeTreeNode n, List<int> children)
        {
            return children.Count == 2
                && (n.Type == "Array" || (n.TypeFlags & IsArrayFlag) != 0)
                && _nodes[children[0]].Name == "size";
        }

        private List<int> ChildrenOf(int i)
        {
            var children = new List<int>();
            int end = _ends[i];
            for (int c = i + 1; c < end; c = _ends[c])
            {
                children.Add(c);
            }

            return children;
        }

        private static int[] ComputeSubtreeEnds(IReadOnlyList<TypeTreeNode> nodes)
        {
            int count = nodes.Count;
            var ends = new int[count];
            var stack = new Stack<int>();
            for (int j = 0; j < count; j++)
            {
                while (stack.Count > 0 && nodes[stack.Peek()].Level >= nodes[j].Level)
                {
                    ends[stack.Pop()] = j;
                }

                stack.Push(j);
            }

            while (stack.Count > 0)
            {
                ends[stack.Pop()] = count;
            }

            return ends;
        }
    }
}
