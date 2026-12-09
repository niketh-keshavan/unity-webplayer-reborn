#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;

namespace Uwp.Runtime.Player.Hydration;

/// <summary>One serialized field: the C# field and the TypeTree name its value is stored under.</summary>
internal sealed record FieldPlan(FieldInfo Field, string DataName);

/// <summary>
/// Computes and caches (per Type) the Unity-serializable fields, following Unity 2.x–4.x rules:
/// <list type="bullet">
/// <item>instance fields that are public or carry [SerializeField];</item>
/// <item>excluding static, const, readonly, [NonSerialized] fields and all properties;</item>
/// <item>base classes contribute too, up to (excluding) the shim Object hierarchy (MonoBehaviour, ScriptableObject, ...).</item>
/// </list>
/// Shim value types and helper classes (Rect, LayerMask, ...) store Unity's private m_ fields without attributes,
/// so every instance field of a shim type is planned.
/// </summary>
internal static class FieldPlanner
{
    private static readonly System.Reflection.Assembly ShimAssembly = typeof(UnityEngine.Object).Assembly;
    private static readonly System.Reflection.Assembly UiShimAssembly = typeof(UnityEngine.UI.Graphic).Assembly;
    private static readonly ConcurrentDictionary<Type, FieldPlan[]> Cache = new();

    public static FieldPlan[] PlanFor(Type type) => Cache.GetOrAdd(type, Build);

    /// <summary>True for types of the UnityEngine shim and of the UnityEngine.UI shim (uGUI, EventSystems).</summary>
    public static bool IsShimType(Type t) => t.Assembly == ShimAssembly || t.Assembly == UiShimAssembly;

    /// <summary>True for shim classes that derive from UnityEngine.Object (MonoBehaviour, Component, uGUI Text, ...).</summary>
    public static bool IsShimObject(Type t) => IsShimType(t) && typeof(UnityEngine.Object).IsAssignableFrom(t);

    /// <summary>
    /// True for the engine's own root classes (MonoBehaviour, Component, ScriptableObject, ...). The field walk stops
    /// here. uGUI classes are not roots: a uGUI component's own and inherited fields are serialized data.
    /// </summary>
    private static bool IsEngineRoot(Type t) => t.Assembly == ShimAssembly && typeof(UnityEngine.Object).IsAssignableFrom(t);

    /// <summary>True when the type can be serialized as a struct/class (shim types, or [Serializable] user types).</summary>
    public static bool IsStructuredType(Type t) =>
        !t.IsAbstract
        && !t.IsInterface
        && !t.IsGenericType
        && !typeof(UnityEngine.Object).IsAssignableFrom(t)
        && (IsShimType(t) || t.IsDefined(typeof(SerializableAttribute), false));

    private static FieldPlan[] Build(Type type)
    {
        var chain = new List<Type>();
        for (Type? t = type; t != null && t != typeof(object) && t != typeof(ValueType) && !IsEngineRoot(t); t = t.BaseType)
        {
            chain.Add(t);
        }

        chain.Reverse(); // base classes first, like the serializer's data order

        var plans = new List<FieldPlan>();
        foreach (Type declaring in chain)
        {
            foreach (FieldInfo f in declaring.GetFields(
                         BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (IsSerializable(f))
                {
                    plans.Add(new FieldPlan(f, DataNameOf(f)));
                }
            }
        }

        return plans.ToArray();
    }

    private static bool IsSerializable(FieldInfo f)
    {
        if (f.IsStatic || f.IsLiteral)
        {
            return false;
        }

        if (f.IsDefined(typeof(NonSerializedAttribute), false))
        {
            return false;
        }

        if (IsShimType(f.DeclaringType!))
        {
            // Shim fields are planned whatever their access: uGUI keeps Unity's serialized names (m_Text, m_Interactable)
            // as private fields, and auto-property backing fields never match a TypeTree name.
            return true;
        }

        if (f.IsInitOnly)
        {
            return false;
        }

        return f.IsPublic || f.IsDefined(typeof(UnityEngine.SerializeField), false);
    }

    /// <summary>Maps a C# field to its TypeTree name where the shim's field naming differs from Unity's.</summary>
    private static string DataNameOf(FieldInfo f)
    {
        Type owner = f.DeclaringType!;
        if (IsShimType(owner))
        {
            // Matrix4x4 stores m{row}{col} in the shim but e{row}{col} in serialized data.
            if (owner.FullName == "UnityEngine.Matrix4x4" && f.Name.Length == 3 && f.Name[0] == 'm')
            {
                return "e" + f.Name.Substring(1);
            }

            // LayerMask keeps its bits in m_Mask; Unity serializes them as m_Bits.
            if (owner.FullName == "UnityEngine.LayerMask" && f.Name == "m_Mask")
            {
                return "m_Bits";
            }
        }

        return f.Name;
    }
}
