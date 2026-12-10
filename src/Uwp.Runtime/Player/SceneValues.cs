#nullable enable

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using Uwp.Formats.Serialized;
using UE = UnityEngine;

namespace Uwp.Runtime.Player;

/// <summary>Tolerant readers over TypeTree values used by the scene loader (field sets differ between Unity versions).</summary>
internal static class TreeValues
{
    public static object? Get(IDictionary<string, object?>? o, string name) =>
        o is not null && o.TryGetValue(name, out object? v) ? v : null;

    public static bool TryDouble(object? v, out double d)
    {
        d = 0;
        switch (v)
        {
            case bool b:
                d = b ? 1 : 0;
                return true;
            case sbyte or byte or short or ushort or int or uint or long or ulong or float or double:
                d = Convert.ToDouble(v, CultureInfo.InvariantCulture);
                return true;
            default:
                return false;
        }
    }

    public static float Float(object? v, float fallback = 0f) => TryDouble(v, out double d) ? (float)d : fallback;

    public static int Int(object? v, int fallback = 0) => TryDouble(v, out double d) ? (int)d : fallback;

    public static bool Bool(object? v, bool fallback = false)
    {
        if (v is bool b)
        {
            return b;
        }

        return TryDouble(v, out double d) ? d != 0 : fallback;
    }

    public static string Str(object? v, string fallback = "") => v as string ?? fallback;

    /// <summary>True for a PPtr-shaped dictionary (m_FileID / m_PathID) or an already converted PPtr.</summary>
    public static bool TryPPtr(object? v, out PPtr pptr)
    {
        pptr = default;
        if (v is PPtr direct)
        {
            pptr = direct;
            return true;
        }

        if (v is not IDictionary<string, object?> d || !d.ContainsKey("m_PathID") || !d.ContainsKey("m_FileID"))
        {
            return false;
        }

        try
        {
            pptr = TypeTreeDeserializer.ToPPtr(d);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentException or InvalidCastException or OverflowException or FormatException)
        {
            return false;
        }
    }

    public static PPtr PPtrField(IDictionary<string, object?>? o, string name) =>
        TryPPtr(Get(o, name), out PPtr p) ? p : default;

    /// <summary>Elements of a TypeTree array (List&lt;object?&gt;); empty when absent.</summary>
    public static List<object?> Items(object? v) => v as List<object?> ?? new List<object?>();

    /// <summary>Key/value pairs from a TypeTree map (KeyValuePair list or {first, second} dictionaries).</summary>
    public static IEnumerable<(string Key, object? Value)> Pairs(object? v)
    {
        // Map entries arrive as List<object?> or as typed lists of KeyValuePair<TKey, TValue>; accept any list.
        if (v is not System.Collections.IList list)
        {
            yield break;
        }

        foreach (object? item in list)
        {
            if (item is KeyValuePair<object?, object?> kv && kv.Key is string k)
            {
                yield return (k, kv.Value);
            }
            else if (item is IDictionary<string, object?> d
                && d.TryGetValue("first", out object? first) && first is string fk
                && d.TryGetValue("second", out object? second))
            {
                yield return (fk, second);
            }
            else if (item is not null && KeyValueName(item) is { } named)
            {
                yield return named;
            }
        }
    }

    /// <summary>
    /// Name-keyed map entries such as material properties: a boxed KeyValuePair whose key is a FastPropertyName
    /// object ({name: "_MainTex"}). Generic struct variance does not reach these, so they are read by reflection.
    /// </summary>
    private static (string Key, object? Value)? KeyValueName(object item)
    {
        Type t = item.GetType();
        if (!t.IsGenericType || t.GetGenericTypeDefinition() != typeof(KeyValuePair<,>))
        {
            return null;
        }

        object? key = t.GetProperty("Key")?.GetValue(item);
        object? value = t.GetProperty("Value")?.GetValue(item);
        string? name = key switch
        {
            string s => s,
            IDictionary<string, object?> d when d.TryGetValue("name", out object? n) && n is string ns => ns,
            _ => null,
        };
        return name is null ? null : (name, value);
    }

    public static byte[] Bytes(object? v) => v switch
    {
        byte[] b => b,
        string s => Encoding.UTF8.GetBytes(s),
        List<object?> l => ToBytes(l),
        _ => Array.Empty<byte>(),
    };

    private static byte[] ToBytes(List<object?> l)
    {
        var result = new byte[l.Count];
        for (int i = 0; i < l.Count; i++)
        {
            result[i] = unchecked((byte)Int(l[i]));
        }

        return result;
    }

    /// <summary>Reads the named numeric components of a vector-like dictionary.</summary>
    public static bool TryComponents(object? v, IReadOnlyList<string> keys, out double[] components)
    {
        components = Array.Empty<double>();
        if (v is not IDictionary<string, object?> d)
        {
            return false;
        }

        var result = new double[keys.Count];
        for (int i = 0; i < keys.Count; i++)
        {
            if (!d.TryGetValue(keys[i], out object? x) || !TryDouble(x, out result[i]))
            {
                return false;
            }
        }

        components = result;
        return true;
    }
}

/// <summary>
/// Converts TypeTree values into shim members by reflection (public properties/fields with Unity names).
/// Resolves PPtr-valued members through the owning file's context. Failures are reported, never thrown.
/// </summary>
internal sealed class ValueBinder
{
    private static readonly Dictionary<Type, string[]> s_structKeys = new()
    {
        [typeof(UE.Vector2)] = new[] { "x", "y" },
        [typeof(UE.Vector3)] = new[] { "x", "y", "z" },
        [typeof(UE.Vector4)] = new[] { "x", "y", "z", "w" },
        [typeof(UE.Quaternion)] = new[] { "x", "y", "z", "w" },
        [typeof(UE.Color)] = new[] { "r", "g", "b", "a" },
        [typeof(UE.Rect)] = new[] { "x", "y", "width", "height" },
    };

    private readonly Func<PPtr, UE.Object?> _resolve;
    private readonly Action<string, string> _warnOnce;

    /// <param name="resolve">Resolves a PPtr relative to the file being read.</param>
    /// <param name="warnOnce">Reports a warning; the key deduplicates repeats.</param>
    public ValueBinder(Func<PPtr, UE.Object?> resolve, Action<string, string> warnOnce)
    {
        _resolve = resolve;
        _warnOnce = warnOnce;
    }

    /// <summary>Reads a streamed (.resS) payload by its StreamData reference; null when the stream is not in the bundle.</summary>
    public Func<Uwp.Formats.Assets.StreamInfo, byte[]?>? StreamReader { get; init; }

    public UE.Object? Resolve(PPtr pptr) => pptr.IsNull ? null : _resolve(pptr);

    public void Report(string key, string message) => _warnOnce(key, message);

    /// <summary>Path of the external file at a 1-based FileID of the file being read; null when unavailable.</summary>
    public Func<int, string?>? ExternalPathResolver { get; init; }

    public string? ExternalPath(int fileId) => ExternalPathResolver?.Invoke(fileId);

    /// <summary>Sets <paramref name="member"/> on <paramref name="target"/> from a raw TypeTree value. False when skipped.</summary>
    public bool Set(object target, string member, object? raw)
    {
        Type t = target.GetType();
        PropertyInfo? p = t.GetProperty(member, BindingFlags.Public | BindingFlags.Instance);
        if (p is { CanWrite: true } && p.GetIndexParameters().Length == 0)
        {
            if (!TryConvert(raw, p.PropertyType, out object? value))
            {
                return Unconverted(t, member, raw, p.PropertyType);
            }

            return Store(t, member, () => p.SetValue(target, value));
        }

        FieldInfo? f = t.GetField(member, BindingFlags.Public | BindingFlags.Instance);
        if (f is not null)
        {
            if (!TryConvert(raw, f.FieldType, out object? value))
            {
                return Unconverted(t, member, raw, f.FieldType);
            }

            return Store(t, member, () => f.SetValue(target, value));
        }

        return false;
    }

    /// <summary>
    /// A raw value that is present but has no known shape is reported once per member, so the field stays at its
    /// shim default visibly. An absent value (null) is expected for some Unity versions and stays silent.
    /// </summary>
    private bool Unconverted(Type owner, string member, object? raw, Type type)
    {
        if (raw is not null)
        {
            Report($"shape:{owner.Name}.{member}",
                $"{owner.Name}.{member}: value shape not recognized for {type.Name}; left at shim default");
        }

        return false;
    }

    private bool Store(Type owner, string member, Action write)
    {
        try
        {
            write();
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or TargetInvocationException or NotSupportedException)
        {
            Report($"set:{owner.Name}.{member}", $"could not set {owner.Name}.{member}: {ex.GetType().Name}");
            return false;
        }
    }

    /// <summary>
    /// Decodes a packed ColorRGBA (4.x). In little-endian serialized files the four bytes are stored in memory order
    /// r, g, b, a (red in bits 0..7, green in 8..15, blue in 16..23, alpha in 24..31). Confirmed against 4.x testdata
    /// bundles (e.g. A Dance of Fire and Ice PlanetRed/PlanetBlue trails and Colossal Catastrophe Fire particles);
    /// see docs/format-notes.md section 9c.
    /// </summary>
    private static UE.Color PackedColor(uint bits) => new(
        (bits & 0xFF) / 255f,
        ((bits >> 8) & 0xFF) / 255f,
        ((bits >> 16) & 0xFF) / 255f,
        ((bits >> 24) & 0xFF) / 255f);

    /// <summary>Converts a raw TypeTree value to <paramref name="type"/>. False when the shapes do not match.</summary>
    public bool TryConvert(object? raw, Type type, out object? value)
    {
        value = null;
        if (raw is null)
        {
            return false;
        }

        if (type.IsInstanceOfType(raw))
        {
            value = raw;
            return true;
        }

        if (typeof(UE.Object).IsAssignableFrom(type))
        {
            if (!TreeValues.TryPPtr(raw, out PPtr pp))
            {
                return false;
            }

            UE.Object? obj = Resolve(pp);
            if (obj is null)
            {
                return true; // null reference (or unresolved external): assign null
            }

            if (!type.IsInstanceOfType(obj))
            {
                return false;
            }

            value = obj;
            return true;
        }

        if (type.IsEnum)
        {
            if (!TreeValues.TryDouble(raw, out double e))
            {
                return false;
            }

            value = Enum.ToObject(type, (long)e);
            return true;
        }

        // Some serialized UInt32 values (sorting-layer IDs, for example) are exposed as signed Int32 bit patterns.
        // Reinterpret only the actual UInt32 representation; signed, wider and floating-point inputs stay checked.
        if (type == typeof(int) && raw is uint bits32)
        {
            value = unchecked((int)bits32);
            return true;
        }

        if (type.IsPrimitive)
        {
            if (!TreeValues.TryDouble(raw, out double p))
            {
                return false;
            }

            try
            {
                value = Convert.ChangeType(p, type, CultureInfo.InvariantCulture);
                return true;
            }
            catch (OverflowException)
            {
                return false;
            }
        }

        // Unity 4.x type trees serialize ColorRGBA as one packed UInt32 node named rgba; 3.x trees use r/g/b/a floats.
        if (type == typeof(UE.Color) && raw is IDictionary<string, object?> packedNode
            && packedNode.ContainsKey("rgba") && !packedNode.ContainsKey("r"))
        {
            if (!TreeValues.TryDouble(packedNode["rgba"], out double bits) || bits < 0 || bits > uint.MaxValue)
            {
                return false;
            }

            value = PackedColor((uint)bits);
            return true;
        }

        if (s_structKeys.TryGetValue(type, out string[]? keys))
        {
            if (!TreeValues.TryComponents(raw, keys, out double[] comps))
            {
                return false;
            }

            object boxed = Activator.CreateInstance(type)!;
            for (int i = 0; i < keys.Length; i++)
            {
                FieldInfo? field = type.GetField(keys[i], BindingFlags.Public | BindingFlags.Instance);
                if (field is not null)
                {
                    field.SetValue(boxed, (float)comps[i]);
                    continue;
                }

                PropertyInfo? prop = type.GetProperty(keys[i], BindingFlags.Public | BindingFlags.Instance);
                if (prop is { CanWrite: true })
                {
                    prop.SetValue(boxed, (float)comps[i]);
                }
            }

            value = boxed;
            return true;
        }

        if (type.IsArray && raw is List<object?> list)
        {
            Type elem = type.GetElementType()!;
            var arr = Array.CreateInstance(elem, list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                if (!TryConvert(list[i], elem, out object? ev))
                {
                    return false;
                }

                arr.SetValue(ev, i);
            }

            value = arr;
            return true;
        }

        return false;
    }
}
