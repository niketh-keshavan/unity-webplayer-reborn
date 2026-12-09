#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Reflection;
using Uwp.Formats.Serialized;
using Uwp.Runtime.Player;

namespace Uwp.Runtime.Player.Hydration;

/// <summary>Per-Populate state: the file/resolver for PPtrs, the warning sink and counters.</summary>
internal sealed class HydrationContext
{
    public HydrationContext(SerializedFile file, IObjectResolver resolver, IList<string> warnings)
    {
        File = file;
        Resolver = resolver;
        Warnings = warnings;
    }

    public SerializedFile File { get; }

    public IObjectResolver Resolver { get; }

    public IList<string> Warnings { get; }

    public int FieldsSet { get; set; }

    public int UnresolvedReferences { get; set; }

    public void Warn(string message) => Warnings.Add(message);
}

/// <summary>
/// Converts TypeTree values (as produced by <see cref="TypeTreeDeserializer"/>) into C# field values and assigns them.
/// Failures are reported as warnings "Type.field: reason" and never escape a field, element or nested object.
/// </summary>
internal static class ValueConverter
{
    private const int MaxDepth = 64;

    private static readonly HashSet<Type> PrimitiveTypes = new()
    {
        typeof(bool), typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int), typeof(uint),
        typeof(long), typeof(ulong), typeof(float), typeof(double), typeof(char),
    };

    /// <summary>Assigns every serializable field of <paramref name="type"/> that has data. Missing data keeps defaults.</summary>
    public static void PopulateInstance(object instance, Type type, IDictionary<string, object?> data, HydrationContext ctx, string path, int depth)
    {
        if (depth > MaxDepth)
        {
            throw new InvalidDataException("nested data deeper than 64 levels");
        }

        foreach (FieldPlan plan in FieldPlanner.PlanFor(type))
        {
            if (!data.TryGetValue(plan.DataName, out object? raw))
            {
                continue; // Unity keeps the initializer value when the data has no such field.
            }

            string fieldPath = path + "." + plan.Field.Name;
            try
            {
                object? value = ConvertValue(plan.Field.FieldType, raw, ctx, fieldPath, depth + 1, inCollection: false);
                plan.Field.SetValue(instance, value);
                ctx.FieldsSet++;
            }
            catch (Exception ex)
            {
                ctx.Warn($"{fieldPath}: {ex.Message}");
            }
        }
    }

    internal static object? ConvertValue(Type t, object? v, HydrationContext ctx, string path, int depth, bool inCollection)
    {
        if (depth > MaxDepth)
        {
            throw new InvalidDataException("nested data deeper than 64 levels");
        }

        if (t.IsEnum)
        {
            return ConvertEnum(t, v);
        }

        if (t == typeof(string))
        {
            return ConvertString(v);
        }

        if (PrimitiveTypes.Contains(t))
        {
            return ConvertPrimitive(t, v);
        }

        if (typeof(UnityEngine.Object).IsAssignableFrom(t))
        {
            return ConvertReference(t, v, ctx);
        }

        if (t.IsArray)
        {
            if (inCollection)
            {
                throw new NotSupportedException("nested arrays are not serializable");
            }

            if (t.GetArrayRank() != 1)
            {
                throw new NotSupportedException("multi-dimensional arrays are not serializable");
            }

            return ConvertSequence(t.GetElementType()!, t, v, ctx, path, depth);
        }

        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(List<>))
        {
            if (inCollection)
            {
                throw new NotSupportedException("nested lists are not serializable");
            }

            return ConvertSequence(t.GetGenericArguments()[0], t, v, ctx, path, depth);
        }

        if (!FieldPlanner.IsStructuredType(t))
        {
            throw new NotSupportedException($"type '{t.FullName}' is not serializable (missing [Serializable] or unsupported kind)");
        }

        return ConvertStructured(t, v, ctx, path, depth);
    }

    private static object? ConvertEnum(Type t, object? v)
    {
        if (v is null)
        {
            throw new InvalidCastException($"expected {t.Name}, got null");
        }

        if (v.GetType() == t)
        {
            return v;
        }

        if (!IsIntegral(v))
        {
            throw new InvalidCastException($"expected an integer for enum {t.Name}, got {v.GetType().Name}");
        }

        object num = ChangeChecked(v, Enum.GetUnderlyingType(t), t);
        return Enum.ToObject(t, num);
    }

    private static object ConvertString(object? v)
    {
        return v switch
        {
            null => string.Empty,
            string s => s,
            _ => throw new InvalidCastException($"expected string, got {v.GetType().Name}"),
        };
    }

    private static object ConvertPrimitive(Type t, object? v)
    {
        if (v is null)
        {
            throw new InvalidCastException($"expected {t.Name}, got null");
        }

        if (v.GetType() == t)
        {
            return v;
        }

        if (t == typeof(bool))
        {
            // Unity stores bools as a single byte in many old TypeTrees (UInt8): any non-zero integral is true.
            if (IsIntegral(v))
            {
                return Convert.ToInt64(v, CultureInfo.InvariantCulture) != 0;
            }

            throw new InvalidCastException($"expected {t.Name}, got {v.GetType().Name}");
        }

        if (v is bool)
        {
            throw new InvalidCastException($"expected {t.Name}, got {v.GetType().Name}");
        }

        if (t == typeof(float) || t == typeof(double))
        {
            if (!IsNumeric(v))
            {
                throw new InvalidCastException($"expected {t.Name}, got {v.GetType().Name}");
            }

            return ChangeChecked(v, t, t);
        }

        // Integral and char targets accept only integral sources (floats are a real mismatch, not a rounding case).
        if (!IsIntegral(v))
        {
            throw new InvalidCastException($"expected {t.Name}, got {v.GetType().Name}");
        }

        return ChangeChecked(v, t, t);
    }

    private static object ConvertReference(Type t, object? v, HydrationContext ctx)
    {
        if (v is null)
        {
            return null!;
        }

        if (v is not (IDictionary<string, object?> or PPtr))
        {
            throw new InvalidCastException($"expected PPtr for {t.Name}, got {v.GetType().Name}");
        }

        PPtr pptr = TypeTreeDeserializer.ToPPtr(v);
        if (pptr.IsNull)
        {
            return null!;
        }

        UnityEngine.Object? resolved = ctx.Resolver.Resolve(ctx.File, pptr);
        if (resolved is null)
        {
            ctx.UnresolvedReferences++;
            return null!;
        }

        if (!t.IsInstanceOfType(resolved))
        {
            throw new InvalidCastException(
                $"PPtr {pptr.FileId}:{pptr.PathId} resolves to {resolved.GetType().Name}, which is not assignable to {t.Name}");
        }

        return resolved;
    }

    /// <summary>Arrays (asArray) and List&lt;T&gt; share this path; data is always a list or a byte[].</summary>
    private static object ConvertSequence(Type elem, Type container, object? v, HydrationContext ctx, string path, int depth)
    {
        if (elem.IsArray || (elem.IsGenericType && elem.GetGenericTypeDefinition() == typeof(List<>)))
        {
            throw new NotSupportedException("nested arrays/lists are not serializable");
        }

        IList<object?> items = AsItems(v, elem);
        bool asArray = container.IsArray;
        Array? array = asArray ? Array.CreateInstance(elem, items.Count) : null;
        IList? list = asArray ? null : (IList)Activator.CreateInstance(container, items.Count)!;

        for (int i = 0; i < items.Count; i++)
        {
            object? value = ConvertElement(elem, items[i], ctx, $"{path}[{i}]", depth);
            if (array is not null)
            {
                array.SetValue(value, i);
            }
            else
            {
                list!.Add(value);
            }
        }

        return (object?)array ?? list!;
    }

    private static IList<object?> AsItems(object? v, Type elem)
    {
        switch (v)
        {
            case null:
                return new List<object?>();
            case List<object?> list:
                return list;
            case byte[] bytes:
                if (!PrimitiveTypes.Contains(elem))
                {
                    throw new InvalidCastException($"byte array data cannot populate a {elem.Name} sequence");
                }

                // SInt8 arrays arrive as raw bytes: reinterpret them (0xFF -> -1), never range-check them.
                var boxed = new List<object?>(bytes.Length);
                foreach (byte b in bytes)
                {
                    object element = b;
                    if (elem == typeof(sbyte))
                    {
                        element = unchecked((sbyte)b);
                    }
                    else if (elem == typeof(char))
                    {
                        element = (char)b;
                    }
                    else if (elem == typeof(bool))
                    {
                        element = b != 0; // bool[] is stored as one byte per element
                    }

                    boxed.Add(element);
                }

                return boxed;
            case TypeTreeObject { Count: 1 } wrapper when wrapper.TryGetValue("Array", out object? inner):
                // Some serialized containers arrive as a one-member wrapper object { Array: [...] }.
                return AsItems(inner, elem);
            case TypeTreeObject obj:
                throw new InvalidCastException(
                    $"expected an array, got {obj.TypeName} {{{string.Join(", ", obj.Keys)}}}");
            default:
                throw new InvalidCastException($"expected an array, got {v.GetType().Name}");
        }
    }

    private static object? ConvertElement(Type elem, object? item, HydrationContext ctx, string path, int depth)
    {
        try
        {
            return ConvertValue(elem, item, ctx, path, depth + 1, inCollection: true);
        }
        catch (Exception ex)
        {
            ctx.Warn($"{path}: {ex.Message}");
            return DefaultOf(elem);
        }
    }

    private static object? ConvertStructured(Type t, object? v, HydrationContext ctx, string path, int depth)
    {
        if (v is null)
        {
            if (t.IsValueType)
            {
                throw new InvalidCastException($"expected {t.Name}, got null");
            }

            return CreateInstance(t);
        }

        if (v is not IDictionary<string, object?> data)
        {
            throw new InvalidCastException($"expected an object for {t.Name}, got {v.GetType().Name}");
        }

        object instance = CreateInstance(t);
        PopulateInstance(instance, t, data, ctx, path, depth);
        return instance;
    }

    /// <summary>Creates a serializable struct/class. Unity does not run constructors' side effects beyond initializers, so a no-arg ctor is used when present.</summary>
    internal static object CreateInstance(Type t)
    {
        if (t.IsValueType)
        {
            return Activator.CreateInstance(t)!;
        }

        ConstructorInfo? ctor = t.GetConstructor(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
        if (ctor is not null)
        {
            try
            {
                return ctor.Invoke(null);
            }
            catch (TargetInvocationException)
            {
                // Fall through: a throwing constructor must not prevent the data from loading.
            }
        }

        return RuntimeHelpers.GetUninitializedObject(t);
    }

    private static object? DefaultOf(Type t)
    {
        if (t.IsValueType)
        {
            return Activator.CreateInstance(t);
        }

        if (t == typeof(string))
        {
            return string.Empty;
        }

        return FieldPlanner.IsStructuredType(t) && !typeof(UnityEngine.Object).IsAssignableFrom(t) ? CreateInstance(t) : null;
    }

    private static bool IsIntegral(object v) =>
        v is byte or sbyte or short or ushort or int or uint or long or ulong;

    private static bool IsNumeric(object v) => IsIntegral(v) || v is float or double;

    private static object ChangeChecked(object v, Type target, Type reported)
    {
        // Native UInt32 values stored in C# Int32 fields preserve their bits, including int-backed enums.
        // This is UInt32 -> Int32 only; UInt16/UInt64 and all other targets remain range-checked.
        if (target == typeof(int) && v is uint unsigned32)
        {
            return unchecked((int)unsigned32);
        }

        try
        {
            return Convert.ChangeType(v, target, CultureInfo.InvariantCulture);
        }
        catch (OverflowException)
        {
            throw new InvalidCastException($"value {v} is out of range for {reported.Name}");
        }
    }
}
