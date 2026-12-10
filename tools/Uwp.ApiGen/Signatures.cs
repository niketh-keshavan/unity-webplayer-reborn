using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Text.RegularExpressions;

namespace Uwp.ApiGen;

internal sealed class Signatures : ISignatureTypeProvider<string, object?>
{
    public static readonly Signatures Instance = new();

    internal static string Name(MetadataReader md, EntityHandle handle) => handle.Kind switch
    {
        HandleKind.TypeDefinition => DefinitionName(md, md.GetTypeDefinition((TypeDefinitionHandle)handle)),
        HandleKind.TypeReference => ReferenceName(md, md.GetTypeReference((TypeReferenceHandle)handle)),
        HandleKind.TypeSpecification => md.GetTypeSpecification((TypeSpecificationHandle)handle).DecodeSignature(Instance, null),
        _ => throw new ArgumentException($"Not a type: {handle.Kind}", nameof(handle)),
    };

    private static string DefinitionName(MetadataReader md, TypeDefinition type) => type.IsNested
        ? Name(md, type.GetDeclaringType()) + "+" + md.GetString(type.Name)
        : Qualify(md.GetString(type.Namespace), md.GetString(type.Name));

    private static string ReferenceName(MetadataReader md, TypeReference type) =>
        type.ResolutionScope.Kind == HandleKind.TypeReference
            ? Name(md, type.ResolutionScope) + "+" + md.GetString(type.Name)
            : Qualify(md.GetString(type.Namespace), md.GetString(type.Name));

    private static string Qualify(string ns, string name) => ns.Length == 0 ? name : ns + "." + name;

    public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[" + new string(',', shape.Rank - 1) + "]";
    public string GetByReferenceType(string elementType) => elementType + "&";
    public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => genericType + "<" + string.Join(",", typeArguments) + ">";
    public string GetGenericMethodParameter(object? context, int index) => "!!" + index;
    public string GetGenericTypeParameter(object? context, int index) => "!" + index;
    public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;
    public string GetPinnedType(string elementType) => elementType;
    public string GetPointerType(string elementType) => elementType + "*";
    public string GetSZArrayType(string elementType) => elementType + "[]";
    public string GetFunctionPointerType(MethodSignature<string> signature) => "<function-pointer>";
    public string GetTypeFromDefinition(MetadataReader md, TypeDefinitionHandle handle, byte rawTypeKind) => Name(md, handle);
    public string GetTypeFromReference(MetadataReader md, TypeReferenceHandle handle, byte rawTypeKind) => Name(md, handle);
    public string GetTypeFromSpecification(MetadataReader md, object? context, TypeSpecificationHandle handle, byte rawTypeKind) => Name(md, handle);
    public string GetPrimitiveType(PrimitiveTypeCode typeCode) => "System." + typeCode;

    // Emit fully qualified names, avoiding namespace/type/keyword shadowing by the shim.
    internal static string CSharp(string type) => Regex.Replace(type, @"!!\d+|!\d+|[\w.+]+(?:`\d+)?", match =>
    {
        string name = match.Value;
        if (name.StartsWith("!!", StringComparison.Ordinal)) return "M" + name[2..];
        if (name.StartsWith('!')) return "T" + name[1..];
        string? alias = name switch
        {
            "System.Void" => "void", "System.Boolean" => "bool", "System.Byte" => "byte", "System.SByte" => "sbyte",
            "System.Char" => "char", "System.Int16" => "short", "System.UInt16" => "ushort", "System.Int32" => "int",
            "System.UInt32" => "uint", "System.Int64" => "long", "System.UInt64" => "ulong", "System.Single" => "float",
            "System.Double" => "double", "System.String" => "string", "System.Object" => "object", _ => null,
        };
        if (alias is not null) return alias;
        return "global::" + string.Join('.', name.Split('.', '+').Select(p => Id(p.Split('`')[0])));
    });

    internal static string Id(string name) => "@" + name;
}
