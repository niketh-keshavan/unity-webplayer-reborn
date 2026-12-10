using System;
using System.Collections.Generic;
using System.IO;
using Uwp.Formats.IO;

namespace Uwp.Formats.Serialized;

/// <summary>
/// Parser for Unity SerializedFile assets (format versions 5 through 22; the layout details are
/// most carefully handled for 5-15). Implementation written from format knowledge and checked
/// against real Unity 2.0.2f2 (v5), 2.5.5b4 (v7), 2.6.1f3 (v6), 3.4.1f5 (v8) and 4.x (v9) files.
/// </summary>
/// <remarks>
/// Assumptions (see tests and docs/format-notes.md section 9):
/// <list type="bullet">
/// <item>Header: metadataSize, fileSize, version, dataOffset are u32 BE. For v9+ an endianness byte
/// (0 = little, non-zero = big) and three reserved bytes follow. For v22+ the header continues with
/// metadataSize u32, fileSize i64, dataOffset i64, reserved i64 (48-byte header in total), read in
/// the file's byte order.</item>
/// <item>For v&lt;9 the metadata sits at the end of the file, starting at <c>fileSize - metadataSize</c>;
/// the endianness byte is the first byte of that region. Object byteStart values are absolute in
/// those files (dataOffset is 0), and the first object's data starts at offset 16.</item>
/// <item>The unityVersion string is present from v8. Format 5, 6 and 7 files (Unity 2.x) go straight
/// from the endianness byte to the type count.</item>
/// <item>Type table: before v13 each type is classId i32 plus an optional legacy tree (no hash);
/// from v13 each type is classId, stripped (v16+), scriptTypeIndex (v17+), a script id when
/// classId &lt; 0 or 114, a 16-byte old type hash, and an optional blob tree.</item>
/// <item>Object table: align to 4 before each object for v14+; pathId is i64 for v14+ or when
/// bigIdEnabled, otherwise i32; byteStart is u64 for v22+, otherwise u32; classId u16 before v16;
/// scriptTypeIndex i16 for v11..15; stripped u8 for v15..16.</item>
/// <item>Trailing tables: script types (v11+), externals (v6+), ref types (v20+), user information (v5+).</item>
/// </list>
/// Type trees for files that have them are decoded through <see cref="TypeTree"/> and
/// <see cref="TypeTreeDeserializer"/>.
/// </remarks>
public sealed class SerializedFile
{
    /// <summary>Lowest format version this parser accepts.</summary>
    public const int MinSupportedVersion = 5;

    /// <summary>Highest format version this parser accepts.</summary>
    public const int MaxSupportedVersion = 22;

    private const int ClassIdMonoBehaviour = 114;
    private const int HashLength = 16;
    private const int HeaderPrefixSize = 16;
    private const int MaxTableCount = 10_000_000;
    private const int MaxUserInfoLength = 1 << 20;

    private readonly byte[] _data;
    private readonly Dictionary<long, ObjectInfo> _objectsByPathId;

    private SerializedFile(byte[] data, string name, Dictionary<long, ObjectInfo> objectsByPathId)
    {
        _data = data;
        _objectsByPathId = objectsByPathId;
        Name = name;
    }

    /// <summary>Name given to <see cref="Parse"/>; used for diagnostics only.</summary>
    public string Name { get; }

    /// <summary>Format version from the header (5..22).</summary>
    public int FormatVersion { get; private set; }

    /// <summary>Unity engine version string (format 8+; empty otherwise).</summary>
    public string UnityVersion { get; private set; } = string.Empty;

    /// <summary>Raw target platform id (format 8+; 0 otherwise).</summary>
    public int TargetPlatform { get; private set; }

    /// <summary>True when the file's multi-byte values are big-endian.</summary>
    public bool IsBigEndian { get; private set; }

    /// <summary>True when the file stores type trees (always true before v13, which has no flag).</summary>
    public bool HasTypeTrees { get; private set; }

    /// <summary>Type table.</summary>
    public IReadOnlyList<SerializedType> Types { get; private set; } = Array.Empty<SerializedType>();

    /// <summary>Object table, in file order.</summary>
    public IReadOnlyList<ObjectInfo> Objects { get; private set; } = Array.Empty<ObjectInfo>();

    /// <summary>External file references.</summary>
    public IReadOnlyList<FileIdentifier> Externals { get; private set; } = Array.Empty<FileIdentifier>();

    /// <summary>Script types table (format 11+; empty otherwise).</summary>
    public IReadOnlyList<ScriptTypeRef> ScriptTypes { get; private set; } = Array.Empty<ScriptTypeRef>();

    /// <summary>Ref types table (format 20+; empty otherwise).</summary>
    public IReadOnlyList<SerializedType> RefTypes { get; private set; } = Array.Empty<SerializedType>();

    /// <summary>Optional user information string (format 5+).</summary>
    public string UserInformation { get; private set; } = string.Empty;

    /// <summary>Returns the object with the given path id, or null when absent.</summary>
    public ObjectInfo? GetObject(long pathId)
    {
        return _objectsByPathId.TryGetValue(pathId, out ObjectInfo? info) ? info : null;
    }

    /// <summary>
    /// Returns the object's raw data bytes as a view over the file buffer (no copy).
    /// </summary>
    public ReadOnlyMemory<byte> GetObjectBytes(ObjectInfo o)
    {
        ArgumentNullException.ThrowIfNull(o);
        if (o.ByteStart < 0 || o.ByteStart > _data.Length || o.ByteSize > _data.Length - o.ByteStart)
        {
            throw new InvalidDataException($"Object {o.PathId} data range is outside the file.");
        }

        return new ReadOnlyMemory<byte>(_data, checked((int)o.ByteStart), checked((int)o.ByteSize));
    }

    /// <summary>
    /// Deserializes an object using its type tree.
    /// </summary>
    /// <returns>The decoded value; for struct-like objects this is a <see cref="TypeTreeObject"/>.</returns>
    /// <exception cref="NotSupportedException">The object's type has no type tree.</exception>
    public object? ReadObject(ObjectInfo o)
    {
        ArgumentNullException.ThrowIfNull(o);
        TypeTree? tree = o.Type?.Tree;
        if (tree is null)
        {
            throw new NotSupportedException(
                $"Object {o.PathId} (class {o.ClassId}) has no type tree; cannot deserialize.");
        }

        // GetObjectBytes performs the bounds check; the slice itself is re-read from the buffer.
        _ = GetObjectBytes(o);
        using var stream = new MemoryStream(_data, checked((int)o.ByteStart), (int)o.ByteSize, writable: false);
        using var reader = new EndianBinaryReader(stream, IsBigEndian, leaveOpen: true);
        return TypeTreeDeserializer.Read(tree, reader);
    }

    /// <summary>
    /// Parses a SerializedFile from an in-memory buffer.
    /// </summary>
    /// <param name="data">Complete file bytes.</param>
    /// <param name="name">Name used for diagnostics.</param>
    /// <exception cref="NotSupportedException">The format version is outside 5..22.</exception>
    /// <exception cref="InvalidDataException">The header or a table is malformed.</exception>
    public static SerializedFile Parse(byte[] data, string name) => Parse(data, name, legacyResourceTypeIds: false);

    /// <summary>Parses a built-in resource file whose v15 object records use class IDs instead of type indices.</summary>
    public static SerializedFile ParseBuiltinResources(byte[] data, string name) => Parse(data, name, legacyResourceTypeIds: true);

    private static SerializedFile Parse(byte[] data, string name, bool legacyResourceTypeIds)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(name);
        if (data.Length < HeaderPrefixSize)
        {
            throw new InvalidDataException("SerializedFile is shorter than its header.");
        }

        using var stream = new MemoryStream(data, writable: false);
        using var r = new EndianBinaryReader(stream, isBigEndian: true, leaveOpen: true);

        // Header prefix: always big-endian.
        long metadataSize = r.ReadUInt32();
        long fileSize = r.ReadUInt32();
        uint version = r.ReadUInt32();
        long dataOffset = r.ReadUInt32();

        if (version < MinSupportedVersion || version > MaxSupportedVersion)
        {
            throw new NotSupportedException(
                $"Unsupported SerializedFile version {version} (supported: {MinSupportedVersion}-{MaxSupportedVersion}).");
        }

        bool bigEndian = true;
        if (version >= 9)
        {
            bigEndian = r.ReadByte() != 0;
            r.ReadBytesExact(3); // reserved
        }

        if (version >= 22)
        {
            r.IsBigEndian = bigEndian;
            metadataSize = r.ReadUInt32();
            fileSize = r.ReadInt64();
            dataOffset = r.ReadInt64();
            r.ReadInt64(); // reserved
        }

        if (fileSize < 0 || fileSize > data.Length)
        {
            throw new InvalidDataException(
                $"Header fileSize {fileSize} exceeds the buffer length {data.Length} (or is negative).");
        }

        if (dataOffset < 0 || dataOffset > fileSize)
        {
            throw new InvalidDataException($"Header dataOffset {dataOffset} lies outside the file.");
        }

        long headerEnd = r.Position;
        long metadataStart;
        long metadataEnd;
        if (version >= 9)
        {
            metadataStart = headerEnd;
            metadataEnd = metadataStart + metadataSize;
        }
        else
        {
            metadataStart = fileSize - metadataSize;
            metadataEnd = fileSize;
            if (metadataStart < headerEnd)
            {
                throw new InvalidDataException("Metadata region overlaps the header.");
            }

            r.Position = metadataStart;
            bigEndian = r.ReadByte() != 0;
        }

        if (metadataSize < 0 || metadataEnd > fileSize)
        {
            throw new InvalidDataException("Metadata region extends past the end of the file.");
        }

        // For v<9 the reader is already positioned just after the endianness byte.
        r.IsBigEndian = bigEndian;
        if (version >= 9)
        {
            r.Position = metadataStart;
        }

        return Metadata.ParseAll(r, (int)version, bigEndian, metadataEnd, data, name, fileSize, dataOffset, legacyResourceTypeIds);
    }

    /// <summary>
    /// Reads the metadata and object tables. Kept separate from the header code so the
    /// header and metadata layouts can be reviewed independently.
    /// </summary>
    private static class Metadata
    {
        public static SerializedFile ParseAll(
            EndianBinaryReader r,
            int version,
            bool bigEndian,
            long metadataEnd,
            byte[] data,
            string name,
            long fileSize,
            long dataOffset,
            bool legacyResourceTypeIds)
        {
            if (version == 7)
            {
                // Some v7 builds (e.g. Unity 2.5.5b4) omit unityVersion, while UnityPy reads it at >= 7.
                // Try without the version string first; accept only if metadata ends with zero slack.
                long startPos = r.Position;
                try
                {
                    SerializedFile withoutString = ParseAllCore(
                        r, version, bigEndian, metadataEnd, data, name, fileSize, dataOffset,
                        readVersionString: false, legacyResourceTypeIds);
                    if (r.Position == metadataEnd)
                    {
                        return withoutString;
                    }
                }
                catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
                {
                    // Fall through and retry with the version string.
                }

                r.Position = startPos;
                return ParseAllCore(
                    r, version, bigEndian, metadataEnd, data, name, fileSize, dataOffset,
                    readVersionString: true, legacyResourceTypeIds);
            }

            return ParseAllCore(
                r, version, bigEndian, metadataEnd, data, name, fileSize, dataOffset,
                readVersionString: version >= 8, legacyResourceTypeIds);
        }

        private static SerializedFile ParseAllCore(
            EndianBinaryReader r,
            int version,
            bool bigEndian,
            long metadataEnd,
            byte[] data,
            string name,
            long fileSize,
            long dataOffset,
            bool readVersionString,
            bool legacyResourceTypeIds)
        {
            string unityVersion = readVersionString ? r.ReadCString(maxLength: 1024) : string.Empty;

            int targetPlatform = version >= 8 ? r.ReadInt32() : 0;

            bool enableTypeTree = version >= 13 ? r.ReadByte() != 0 : true;

            IReadOnlyList<SerializedType> types = ReadTypes(r, version, enableTypeTree);

            int bigIdEnabled = 0;
            if (version >= 7 && version < 14)
            {
                bigIdEnabled = r.ReadInt32();
            }

            IReadOnlyList<ObjectInfo> objects = ReadObjects(r, version, bigIdEnabled, dataOffset, fileSize, types,
                legacyResourceTypeIds && version == 15 && !enableTypeTree);

            var scriptTypes = new List<ScriptTypeRef>();
            if (version >= 11)
            {
                int count = ReadCount(r, "script type");
                for (int i = 0; i < count; i++)
                {
                    int localIndex = r.ReadInt32();
                    long localId = version >= 14 ? r.ReadInt64() : r.ReadInt32();
                    scriptTypes.Add(new ScriptTypeRef(localIndex, localId));
                }
            }

            var externals = new List<FileIdentifier>();
            {
                int count = ReadCount(r, "external");
                for (int i = 0; i < count; i++)
                {
                    string tempEmpty = version >= 6 ? r.ReadCString(maxLength: 4096) : string.Empty;
                    byte[] guidBytes = r.ReadBytesExact(HashLength);
                    int type = r.ReadInt32();
                    string pathName = r.ReadCString(maxLength: 4096);
                    externals.Add(new FileIdentifier(tempEmpty, new Guid(guidBytes), type, pathName));
                }
            }

            var refTypes = new List<SerializedType>();
            if (version >= 20)
            {
                int count = ReadCount(r, "ref type");
                for (int i = 0; i < count; i++)
                {
                    refTypes.Add(ReadTypeRecord(r, version, enableTypeTree));
                }
            }

            string userInfo = string.Empty;
            if (version >= 5)
            {
                userInfo = r.ReadCString(MaxUserInfoLength);
            }

            if (r.Position > metadataEnd)
            {
                throw new InvalidDataException(
                    $"Metadata parsing overran its region by {r.Position - metadataEnd} bytes.");
            }

            var byId = new Dictionary<long, ObjectInfo>(objects.Count);
            foreach (ObjectInfo o in objects)
            {
                byId.TryAdd(o.PathId, o);
            }

            var file = new SerializedFile(data, name, byId)
            {
                FormatVersion = version,
                UnityVersion = unityVersion,
                TargetPlatform = targetPlatform,
                IsBigEndian = bigEndian,
                HasTypeTrees = enableTypeTree,
                Types = types,
                Objects = objects,
                Externals = externals.AsReadOnly(),
                ScriptTypes = scriptTypes.AsReadOnly(),
                RefTypes = refTypes.AsReadOnly(),
                UserInformation = userInfo,
            };

            return file;
        }

        private static IReadOnlyList<SerializedType> ReadTypes(EndianBinaryReader r, int version, bool enableTypeTree)
        {
            int count = ReadCount(r, "type");
            var types = new List<SerializedType>(count);
            for (int i = 0; i < count; i++)
            {
                types.Add(version >= 13
                    ? ReadTypeRecord(r, version, enableTypeTree)
                    : ReadLegacyTypeRecord(r, version, enableTypeTree));
            }

            return types.AsReadOnly();
        }

        private static SerializedType ReadTypeRecord(EndianBinaryReader r, int version, bool enableTypeTree)
        {
            int classId = r.ReadInt32();
            bool isStripped = version >= 16 && r.ReadByte() != 0;
            short scriptTypeIndex = version >= 17 ? r.ReadInt16() : (short)-1;
            byte[]? scriptId = null;
            if (classId < 0 || classId == ClassIdMonoBehaviour)
            {
                scriptId = r.ReadBytesExact(HashLength);
            }

            byte[] oldTypeHash = r.ReadBytesExact(HashLength);
            TypeTree? tree = enableTypeTree ? TypeTree.ReadBlob(r, version) : null;
            return new SerializedType(classId, isStripped, scriptTypeIndex, scriptId, oldTypeHash, tree);
        }

        private static SerializedType ReadLegacyTypeRecord(EndianBinaryReader r, int version, bool enableTypeTree)
        {
            int classId = r.ReadInt32();
            TypeTree? tree = enableTypeTree ? TypeTree.ReadLegacy(r, version) : null;
            return new SerializedType(classId, false, -1, null, null, tree);
        }

        private static IReadOnlyList<ObjectInfo> ReadObjects(
            EndianBinaryReader r,
            int version,
            int bigIdEnabled,
            long dataOffset,
            long fileSize,
            IReadOnlyList<SerializedType> types,
            bool legacyResourceTypeIds)
        {
            int count = ReadCount(r, "object");
            var objects = new List<ObjectInfo>(count);
            for (int i = 0; i < count; i++)
            {
                if (version >= 14)
                {
                    r.Align(4);
                }

                long pathId = version >= 14 || bigIdEnabled != 0 ? r.ReadInt64() : r.ReadInt32();

                long byteStart;
                if (version >= 22)
                {
                    ulong raw = r.ReadUInt64();
                    if (raw > long.MaxValue)
                    {
                        throw new InvalidDataException($"Object {pathId} byteStart is out of range.");
                    }

                    byteStart = (long)raw;
                }
                else
                {
                    byteStart = r.ReadUInt32();
                }

                uint byteSize = r.ReadUInt32();
                int typeId = r.ReadInt32();

                int classIdField = -1;
                if (version < 16)
                {
                    classIdField = r.ReadUInt16();
                }

                if (version < 11)
                {
                    r.ReadUInt16(); // isDestroyed
                }

                if (version >= 11 && version < 16)
                {
                    r.ReadInt16(); // scriptTypeIndex (redundant with the type record)
                }

                if (version >= 15 && version <= 16)
                {
                    r.ReadByte(); // stripped
                }

                long absoluteStart = checked(dataOffset + byteStart);
                if (absoluteStart < 0 || absoluteStart > fileSize || byteSize > fileSize - absoluteStart)
                {
                    throw new InvalidDataException(
                        $"Object {pathId} data range [{absoluteStart}, +{byteSize}) lies outside the file.");
                }

                SerializedType? type = ResolveType(types, typeId, classIdField, version, pathId, legacyResourceTypeIds);
                int classId = version < 16 ? classIdField : (type?.ClassId ?? -1);

                objects.Add(new ObjectInfo(pathId, absoluteStart, byteSize, typeId, classId, type));
            }

            return objects.AsReadOnly();
        }

        private static SerializedType? ResolveType(
            IReadOnlyList<SerializedType> types, int typeId, int classIdField, int version, long pathId, bool legacyResourceTypeIds)
        {
            if (version < 13 || legacyResourceTypeIds)
            {
                // Pre-13 m_TypeID is the class id (negative script ids for MonoBehaviour), not a
                // table index. Verified on real 2.6.1 / 3.4.1 / 4.1.2 / 4.3.4 bundles.
                foreach (SerializedType t in types)
                {
                    if (t.ClassId == typeId)
                    {
                        return t;
                    }
                }

                foreach (SerializedType t in types)
                {
                    if (t.ClassId == classIdField)
                    {
                        return t;
                    }
                }

                return null;
            }

            if (typeId >= 0 && typeId < types.Count)
            {
                return types[typeId];
            }

            throw new InvalidDataException($"Object {pathId} references missing type index {typeId}.");
        }

        private static int ReadCount(EndianBinaryReader r, string what)
        {
            int count = r.ReadInt32();
            if (count < 0 || count > MaxTableCount)
            {
                throw new InvalidDataException($"Invalid {what} count: {count}.");
            }

            return count;
        }
    }
}
