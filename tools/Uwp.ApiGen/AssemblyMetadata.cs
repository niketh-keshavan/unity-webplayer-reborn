using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;

namespace Uwp.ApiGen;

internal sealed record Parameter(string Name, string Type, ParameterAttributes Flags, string? Default);
internal sealed record GenericParameter(GenericParameterAttributes Flags, string[] Constraints);
internal sealed record Method(string Name, string Type, bool Static, MethodAttributes Flags,
    Parameter[] Parameters, GenericParameter[] Generics, bool Stub)
{
    public string Slot => $"{Name}`{Generics.Length}({string.Join(",", Parameters.Select(p => p.Type))})";
    public string Key => $"{(Static ? "static" : "instance")} {Type} {Slot}";
    public bool Visible => (Flags & MethodAttributes.MemberAccessMask) is MethodAttributes.Public or MethodAttributes.Family or MethodAttributes.FamORAssem;
}
internal sealed record Field(string Name, string Type, FieldAttributes Flags, string? Value, bool Stub)
{
    public string Key => $"{Type} {Name}";
    public bool Visible => (Flags & FieldAttributes.FieldAccessMask) == FieldAttributes.Public;
}
internal sealed record ApiType(string Name, string Namespace, string LocalName, string? Parent, string? Base,
    TypeAttributes Flags, GenericParameter[] Generics, Method[] Methods, Field[] Fields, string[] Interfaces,
    string[] Attributes, bool Generated)
{
    public bool Visible => (Flags & TypeAttributes.VisibilityMask) is TypeAttributes.Public or TypeAttributes.NestedPublic or TypeAttributes.NestedFamily or TypeAttributes.NestedFamORAssem;
    public bool Static => Flags.HasFlag(TypeAttributes.Abstract) && Flags.HasFlag(TypeAttributes.Sealed);
    public bool Interface => Flags.HasFlag(TypeAttributes.Interface);
    public bool Enum => Base == "System.Enum";
    public bool Struct => Base == "System.ValueType";
    public bool Delegate => Base == "System.MulticastDelegate";
}

internal static class AssemblyMetadata
{
    public static Dictionary<string, ApiType> Read(string path, out Version assemblyVersion)
    {
        using var file = File.OpenRead(path);
        using var pe = new PEReader(file);
        var md = pe.GetMetadataReader();
        assemblyVersion = md.GetAssemblyDefinition().Version;
        return md.TypeDefinitions.Select(h => ReadType(md, h)).ToDictionary(t => t.Name, StringComparer.Ordinal);
    }

    private static ApiType ReadType(MetadataReader md, TypeDefinitionHandle handle)
    {
        var td = md.GetTypeDefinition(handle);
        var attributes = td.GetCustomAttributes().Select(h => (AttributeName(md, h), h)).ToArray();
        return new ApiType(Signatures.Name(md, handle), md.GetString(td.Namespace), md.GetString(td.Name),
            td.IsNested ? Signatures.Name(md, td.GetDeclaringType()) : null,
            td.BaseType.IsNil ? null : Signatures.Name(md, td.BaseType),
            td.Attributes, ReadGenerics(md, td.GetGenericParameters()),
            td.GetMethods().Select(h => ReadMethod(md, h)).ToArray(),
            td.GetFields().Select(h => ReadField(md, h)).ToArray(),
            td.GetInterfaceImplementations().Select(h => Signatures.Name(md, md.GetInterfaceImplementation(h).Interface)).ToArray(),
            attributes.Select(a => ReadTypeAttribute(md, a.Item1, a.h)).OfType<string>().ToArray(),
            attributes.Any(a => a.Item1 == "System.CodeDom.Compiler.GeneratedCodeAttribute" &&
                md.GetBlobReader(md.GetCustomAttribute(a.h).Value).ReadSerializedStringAfterProlog() == "Uwp.ApiGen"));
    }

    private static Method ReadMethod(MetadataReader md, MethodDefinitionHandle handle)
    {
        var method = md.GetMethodDefinition(handle);
        var sig = method.DecodeSignature(Signatures.Instance, null);
        var parameters = method.GetParameters().Select(md.GetParameter).Where(p => p.SequenceNumber > 0)
            .ToDictionary(p => (int)p.SequenceNumber - 1);
        return new Method(md.GetString(method.Name), sig.ReturnType, !sig.Header.IsInstance, method.Attributes,
            sig.ParameterTypes.Select((t, i) => parameters.TryGetValue(i, out var p)
                ? new Parameter(p.Name.IsNil ? "arg" + i : md.GetString(p.Name), t, p.Attributes, Constant(md, p.GetDefaultValue()))
                : new Parameter("arg" + i, t, 0, null)).ToArray(),
            ReadGenerics(md, method.GetGenericParameters()),
            IsStub(md, method.GetCustomAttributes()));
    }

    private static Field ReadField(MetadataReader md, FieldDefinitionHandle handle)
    {
        var field = md.GetFieldDefinition(handle);
        return new Field(md.GetString(field.Name), field.DecodeSignature(Signatures.Instance, null),
            field.Attributes, Constant(md, field.GetDefaultValue()), IsStub(md, field.GetCustomAttributes()));
    }

    private static GenericParameter[] ReadGenerics(MetadataReader md, GenericParameterHandleCollection handles) =>
        handles.Select(md.GetGenericParameter).Select(p => new GenericParameter(p.Attributes,
            p.GetConstraints().Select(h => Signatures.Name(md, md.GetGenericParameterConstraint(h).Type)).ToArray())).ToArray();

    private static bool IsStub(MetadataReader md, CustomAttributeHandleCollection attrs) =>
        attrs.Any(h => AttributeName(md, h) == "UnityEngine.ApiStubAttribute");

    private static string AttributeName(MetadataReader md, CustomAttributeHandle handle)
    {
        var ctor = md.GetCustomAttribute(handle).Constructor;
        return Signatures.Name(md, ctor.Kind == HandleKind.MemberReference
            ? md.GetMemberReference((MemberReferenceHandle)ctor).Parent
            : md.GetMethodDefinition((MethodDefinitionHandle)ctor).GetDeclaringType());
    }

    private static string? ReadTypeAttribute(MetadataReader md, string name, CustomAttributeHandle handle)
    {
        if (name == "System.FlagsAttribute") return "global::System.Flags";
        if (name != "System.AttributeUsageAttribute") return null;
        var reader = md.GetBlobReader(md.GetCustomAttribute(handle).Value);
        if (reader.ReadUInt16() != 1) throw new BadImageFormatException("Invalid attribute prolog");
        var targets = reader.ReadInt32();
        var named = new List<string>();
        int count = reader.ReadUInt16();
        for (int i = 0; i < count; i++)
        {
            reader.ReadByte(); // field or property
            if (reader.ReadByte() != (byte)SerializationTypeCode.Boolean)
                throw new BadImageFormatException("Unexpected AttributeUsage argument");
            named.Add($", {reader.ReadSerializedString()} = {(reader.ReadBoolean() ? "true" : "false")}");
        }
        return $"global::System.AttributeUsage((global::System.AttributeTargets){targets}{string.Concat(named)})";
    }

    private static string? ReadSerializedStringAfterProlog(this BlobReader reader) =>
        reader.ReadUInt16() == 1 ? reader.ReadSerializedString() : null;

    private static string? Constant(MetadataReader md, ConstantHandle handle)
    {
        if (handle.IsNil) return null;
        var constant = md.GetConstant(handle);
        var reader = md.GetBlobReader(constant.Value);
        return constant.TypeCode switch
        {
            ConstantTypeCode.Boolean => reader.ReadBoolean() ? "true" : "false",
            ConstantTypeCode.Char => "(char)" + reader.ReadUInt16().ToString(CultureInfo.InvariantCulture),
            ConstantTypeCode.String => JsonSerializer.Serialize(reader.ReadUTF16(reader.RemainingBytes)),
            ConstantTypeCode.NullReference => "null",
            ConstantTypeCode.Single => Floating(reader.ReadSingle(), "float", "F"),
            ConstantTypeCode.Double => Floating(reader.ReadDouble(), "double", "D"),
            ConstantTypeCode.Int64 => reader.ReadInt64().ToString(CultureInfo.InvariantCulture) + "L",
            ConstantTypeCode.UInt64 => reader.ReadUInt64().ToString(CultureInfo.InvariantCulture) + "UL",
            ConstantTypeCode.UInt32 => reader.ReadUInt32().ToString(CultureInfo.InvariantCulture) + "U",
            _ => Convert.ToString(reader.ReadConstant(constant.TypeCode), CultureInfo.InvariantCulture),
        };
    }

    private static string Floating<T>(T value, string keyword, string suffix) where T : IFloatingPoint<T> =>
        T.IsNaN(value) ? keyword + ".NaN" : T.IsPositiveInfinity(value) ? keyword + ".PositiveInfinity" :
        T.IsNegativeInfinity(value) ? keyword + ".NegativeInfinity" : value.ToString("R", CultureInfo.InvariantCulture) + suffix;
}
