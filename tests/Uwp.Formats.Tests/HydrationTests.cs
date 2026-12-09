#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Uwp.Formats.Bundle;
using Uwp.Formats.Serialized;
using Uwp.Runtime.Hosting;
using Uwp.Runtime.Player;
using Uwp.Runtime.Player.Hydration;
using Xunit;
using Xunit.Abstractions;

namespace Uwp.Formats.Tests;

public enum HydMode
{
    Off = 0,
    On = 1,
    Auto = 2,
}

[Flags]
public enum HydIntFlags : int
{
    None = 0,
    Everything = -1,
}

[Serializable]
public class HydItem
{
    public int Count;
    public string Label = "default";
    public float Weight = 1.5f;
}

[Serializable]
public struct HydPoint
{
    public float X;
    public float Y;
}

public class HydBase : UnityEngine.MonoBehaviour
{
    public int BaseValue = 7;

    [UnityEngine.SerializeField]
    private string basePrivate = "bp";

    public string BasePrivate => basePrivate;
}

public class HydBehaviour : HydBase
{
    public bool Flag;
    public byte B;
    public sbyte SB;
    public short S;
    public short S2;
    public ushort US;
    public int I = 3;
    public uint UI;
    public long L;
    public ulong UL;
    public float F;
    public double D;
    public char C;
    public string Str = "init";
    public HydMode Mode;
    public HydIntFlags IntFlags;

    [UnityEngine.SerializeField]
    private int secret = 0;

    private int privateNoAttr = 1;

    [NonSerialized]
    public int skipped = 99;

    public static int StaticField = 5;

    public readonly int ReadonlyField = 42;

    public const int Konst = 1;

    public int Prop { get; set; } = 1;

    public UnityEngine.Vector3 Pos;
    public UnityEngine.Quaternion Rot;
    public UnityEngine.Color Col;
    public UnityEngine.Rect R;
    public UnityEngine.Matrix4x4 M;
    public UnityEngine.LayerMask Mask;

    public HydItem? Item;
    public HydPoint Pt;

    public List<HydItem>? Items;
    public int[]? Ints;
    public byte[]? Bytes;
    public sbyte[]? SBytes;
    public bool[]? Flags;
    public string[]? Names;
    public HydPoint[]? Pts;

    public UnityEngine.GameObject? GO;
    public UnityEngine.Transform? Tr;
    public UnityEngine.ScriptableObject? So;
    public List<UnityEngine.GameObject>? GOs;

    public int[][]? Nested;
    public Dictionary<string, int>? Dict;
    public HydNotSerializable? NotSer;

    public int PrivateNoAttrValue => privateNoAttr;

    public int SecretValue => secret;
}

/// <summary>Deliberately not [Serializable].</summary>
public class HydNotSerializable
{
    public int X;
}

public class HydScriptable : UnityEngine.ScriptableObject
{
    public int Level = 2;
}

internal sealed class FakeResolver : IObjectResolver
{
    public Dictionary<long, UnityEngine.Object> Map { get; } = new();

    public List<PPtr> Calls { get; } = new();

    public UnityEngine.Object? Resolve(SerializedFile from, PPtr pptr)
    {
        Calls.Add(pptr);
        return Map.TryGetValue(pptr.PathId, out UnityEngine.Object? o) ? o : null;
    }
}

public class HydrationTests
{
    private readonly ITestOutputHelper _out;

    public HydrationTests(ITestOutputHelper output)
    {
        _out = output;
    }

    private static SerializedFile FakeFile() =>
        (SerializedFile)RuntimeHelpers.GetUninitializedObject(typeof(SerializedFile));

    private static TypeTreeObject Obj(string type, params (string K, object? V)[] fields)
    {
        var o = new TypeTreeObject { TypeName = type };
        foreach ((string k, object? v) in fields)
        {
            o[k] = v;
        }

        return o;
    }

    private static TypeTreeObject PPtrData(long pathId, int fileId = 0) =>
        Obj("PPtr<Object>", ("m_FileID", fileId), ("m_PathID", pathId));

    private static List<object?> L(params object?[] items) => new(items);

    private static (HydBehaviour Target, List<string> Warnings, FakeResolver Resolver) Hydrate(TypeTreeObject data, FakeResolver? resolver = null)
    {
        var target = (HydBehaviour)Activator.CreateInstance(typeof(HydBehaviour), nonPublic: true)!;
        var warnings = new List<string>();
        resolver ??= new FakeResolver();
        new MonoBehaviourHydrator().Populate(target, data, FakeFile(), resolver, warnings);
        return (target, warnings, resolver);
    }

    [Fact]
    public void Primitives_AreAssignedFromTypedData()
    {
        var data = Obj("HydBehaviour",
            ("Flag", (byte)1), ("B", (byte)200), ("SB", (sbyte)-5), ("S", (short)-300), ("US", (ushort)60000),
            ("I", -7), ("UI", 4000000000u), ("L", -9_000_000_000L), ("UL", 18_000_000_000_000_000_000UL),
            ("F", 2.5f), ("D", 1e-9), ("C", (byte)65), ("Str", "hello"));

        var (t, warnings, _) = Hydrate(data);

        Assert.Empty(warnings);
        Assert.True(t.Flag);
        Assert.Equal((byte)200, t.B);
        Assert.Equal((sbyte)-5, t.SB);
        Assert.Equal((short)-300, t.S);
        Assert.Equal((ushort)60000, t.US);
        Assert.Equal(-7, t.I);
        Assert.Equal(4000000000u, t.UI);
        Assert.Equal(-9_000_000_000L, t.L);
        Assert.Equal(18_000_000_000_000_000_000UL, t.UL);
        Assert.Equal(2.5f, t.F);
        Assert.Equal(1e-9, t.D);
        Assert.Equal('A', t.C);
        Assert.Equal("hello", t.Str);
    }

    [Theory]
    [InlineData(0xFFFFFFFFu, -1)]
    [InlineData(0x80000001u, unchecked((int)0x80000001u))]
    [InlineData(123u, 123)]
    public void UInt32ToInt_PreservesBitPattern(uint raw, int expected)
    {
        var (target, warnings, _) = Hydrate(Obj("HydBehaviour", ("I", raw)));

        Assert.Empty(warnings);
        Assert.Equal(expected, target.I);
    }

    [Fact]
    public void UInt32LayerMaskEverything_HydratesAsMinusOne()
    {
        var (target, warnings, _) = Hydrate(Obj("HydBehaviour",
            ("Mask", Obj("LayerMask", ("m_Bits", 0xFFFFFFFFu)))));

        Assert.Empty(warnings);
        Assert.Equal(-1, target.Mask.value);
    }

    [Fact]
    public void UInt16UInt32AndUInt64ToNarrowSignedTargets_StayRangeChecked()
    {
        var (target, warnings, _) = Hydrate(Obj("HydBehaviour",
            ("US", 123u),
            ("S", 0x80000000u),
            ("S2", ushort.MaxValue),
            ("L", ulong.MaxValue)));

        Assert.Equal((ushort)123, target.US);
        Assert.Equal((short)0, target.S);
        Assert.Equal((short)0, target.S2);
        Assert.Equal(0L, target.L);
        Assert.Equal(3, warnings.Count);
        Assert.Contains(warnings, w => w.StartsWith("HydBehaviour.S: ") && w.Contains("out of range"));
        Assert.Contains(warnings, w => w.StartsWith("HydBehaviour.S2: ") && w.Contains("out of range"));
        Assert.Contains(warnings, w => w.StartsWith("HydBehaviour.L: ") && w.Contains("out of range"));
    }

    [Fact]
    public void UInt32Everything_HydratesIntoIntBackedFlagsEnum()
    {
        var (target, warnings, _) = Hydrate(Obj("HydBehaviour", ("IntFlags", 0xFFFFFFFFu)));

        Assert.Empty(warnings);
        Assert.Equal(HydIntFlags.Everything, target.IntFlags);
    }

    [SkippableFact]
    public void Funkypotato_GraphicRaycasterEverythingMaskHydratesAsMinusOne()
    {
        string path = TestBundles.Require("funkypotato.com__gamez__adventure-capitalist-in-space.unity3d");
        var loader = TestBundles.NewLoader(path, new MonoBehaviourHydrator(), log: null);
        var raycasters = new List<UnityEngine.UI.GraphicRaycaster>();
        for (int level = 0; level < loader.LevelCount; level++)
        {
            foreach (UnityEngine.GameObject root in loader.LoadLevel(level).RootObjects)
            {
                CollectRaycasters(root, raycasters);
            }
        }

        Assert.NotEmpty(raycasters);
        Assert.Contains(raycasters, raycaster => raycaster.m_BlockingMask.value == -1);
    }

    private static void CollectRaycasters(UnityEngine.GameObject go, List<UnityEngine.UI.GraphicRaycaster> found)
    {
        UnityEngine.UI.GraphicRaycaster? raycaster = go.GetComponent<UnityEngine.UI.GraphicRaycaster>();
        if (raycaster is not null)
        {
            found.Add(raycaster);
        }

        foreach (UnityEngine.Transform child in go.transform.m_Children)
        {
            CollectRaycasters(child.gameObject, found);
        }
    }

    [Fact]
    public void MissingData_KeepsInitializerDefaults_AndExtraDataIsIgnored()
    {
        var data = Obj("HydBehaviour", ("bogusField", 123), ("Flag", true));

        var (t, warnings, _) = Hydrate(data);

        Assert.Empty(warnings);
        Assert.Equal(3, t.I);
        Assert.Equal("init", t.Str);
        Assert.Equal(7, t.BaseValue);
    }

    [Fact]
    public void BaseClassFields_AreMatchedByName_IncludingPrivateSerializeField()
    {
        var data = Obj("HydBehaviour", ("BaseValue", 11), ("basePrivate", "from-data"), ("m_Name", "ignored"));

        var (t, warnings, _) = Hydrate(data);

        Assert.Empty(warnings);
        Assert.Equal(11, t.BaseValue);
        Assert.Equal("from-data", t.BasePrivate);
    }

    [Fact]
    public void NonSerialized_PrivateWithoutAttribute_Static_Readonly_Property_AreSkipped()
    {
        var data = Obj("HydBehaviour",
            ("skipped", 5), ("privateNoAttr", 7), ("StaticField", 9), ("ReadonlyField", 9), ("Prop", 9),
            ("<Prop>k__BackingField", 9), ("Konst", 9), ("secret", 11));

        var (t, warnings, _) = Hydrate(data);

        Assert.Empty(warnings);
        Assert.Equal(99, t.skipped);
        Assert.Equal(1, t.PrivateNoAttrValue);
        Assert.Equal(5, HydBehaviour.StaticField);
        Assert.Equal(42, t.ReadonlyField);
        Assert.Equal(1, t.Prop);
        Assert.Equal(11, t.SecretValue); // [SerializeField] private field is serialized
    }

    [Fact]
    public void Enum_ConvertsFromIntegerData_AndRejectsStrings()
    {
        var (t, warnings, _) = Hydrate(Obj("HydBehaviour", ("Mode", 2)));
        Assert.Empty(warnings);
        Assert.Equal(HydMode.Auto, t.Mode);

        var (t2, warnings2, _) = Hydrate(Obj("HydBehaviour", ("Mode", "Auto")));
        Assert.Equal(HydMode.Off, t2.Mode);
        Assert.Single(warnings2);
        Assert.StartsWith("HydBehaviour.Mode: ", warnings2[0]);
    }

    [Fact]
    public void UnityValueStructs_AreReadByFieldName()
    {
        var data = Obj("HydBehaviour",
            ("Pos", Obj("Vector3f", ("x", 1f), ("y", 2f), ("z", 3f))),
            ("Rot", Obj("Quaternionf", ("x", 0f), ("y", 0.5f), ("z", 0f), ("w", 0.5f))),
            ("Col", Obj("ColorRGBA", ("r", 0.1f), ("g", 0.2f), ("b", 0.3f), ("a", 0.4f))),
            ("R", Obj("Rectf", ("m_XMin", 1f), ("m_YMin", 2f), ("m_Width", 3f), ("m_Height", 4f))),
            ("Mask", Obj("BitField", ("m_Bits", 0x24))));

        var (t, warnings, _) = Hydrate(data);

        Assert.Empty(warnings);
        Assert.Equal(new UnityEngine.Vector3(1f, 2f, 3f), t.Pos);
        Assert.Equal(0.5f, t.Rot.y);
        Assert.Equal(0.5f, t.Rot.w);
        Assert.Equal(0.2f, t.Col.g);
        Assert.Equal(3f, t.R.width);
        Assert.Equal(4f, t.R.height);
        Assert.Equal(0x24, t.Mask.value);
    }

    [Fact]
    public void Matrix4x4_UsesEnnRcDataNames()
    {
        var data = Obj("HydBehaviour", ("M", Obj("Matrix4x4f",
            ("e00", 1f), ("e01", 2f), ("e02", 3f), ("e03", 4f),
            ("e10", 5f), ("e11", 6f), ("e12", 7f), ("e13", 8f),
            ("e20", 9f), ("e21", 10f), ("e22", 11f), ("e23", 12f),
            ("e30", 13f), ("e31", 14f), ("e32", 15f), ("e33", 16f))));

        var (t, warnings, _) = Hydrate(data);

        Assert.Empty(warnings);
        Assert.Equal(1f, t.M.m00);
        Assert.Equal(4f, t.M.m03);   // row 0, column 3
        Assert.Equal(12f, t.M.m23);
        Assert.Equal(16f, t.M.m33);
    }

    [Fact]
    public void NestedSerializableClassesAndStructs_RecurseAndKeepDefaults()
    {
        var data = Obj("HydBehaviour",
            ("Item", Obj("HydItem", ("Count", 4), ("Label", "hi"))),
            ("Pt", Obj("HydPoint", ("X", 1.25f), ("Y", -2f))),
            ("Items", L(
                Obj("HydItem", ("Count", 1)),
                Obj("HydItem", ("Count", 2), ("Weight", 9f)))),
            ("Pts", L(Obj("HydPoint", ("X", 3f)))));

        var (t, warnings, _) = Hydrate(data);

        Assert.Empty(warnings);
        Assert.NotNull(t.Item);
        Assert.Equal(4, t.Item!.Count);
        Assert.Equal("hi", t.Item.Label);
        Assert.Equal(1.5f, t.Item.Weight);          // default kept
        Assert.Equal(1.25f, t.Pt.X);
        Assert.Equal(-2f, t.Pt.Y);
        Assert.Equal(2, t.Items!.Count);
        Assert.Equal(1, t.Items[0].Count);
        Assert.Equal("default", t.Items[0].Label);  // initializer kept for missing member
        Assert.Equal(9f, t.Items[1].Weight);
        Assert.Single(t.Pts!);
        Assert.Equal(3f, t.Pts![0].X);
    }

    [Fact]
    public void ArraysAndLists_ConvertPrimitives_ByteArraysAndSignedBytes()
    {
        var data = Obj("HydBehaviour",
            ("Ints", L(1, 2, 3)),
            ("Bytes", new byte[] { 0, 255, 7 }),
            ("SBytes", new byte[] { 0xFF, 0x01 }),
            ("Flags", new byte[] { 0, 1, 2 }),
            ("Names", L("a", "b")));

        var (t, warnings, _) = Hydrate(data);

        Assert.Empty(warnings);
        Assert.Equal(new[] { 1, 2, 3 }, t.Ints);
        Assert.Equal(new byte[] { 0, 255, 7 }, t.Bytes);
        Assert.Equal(new sbyte[] { -1, 1 }, t.SBytes);
        Assert.Equal(new[] { false, true, true }, t.Flags);
        Assert.Equal(new[] { "a", "b" }, t.Names);
    }

    [Fact]
    public void PPtrs_ResolveThroughResolver_NullAndUnresolvedBecomeNull()
    {
        var go = new UnityEngine.GameObject("go");
        var so = (HydScriptable)UnityEngine.ScriptableObject.CreateInstance(typeof(HydScriptable));
        var resolver = new FakeResolver();
        resolver.Map[5] = go;
        resolver.Map[6] = so;

        var data = Obj("HydBehaviour",
            ("GO", PPtrData(5)),
            ("So", PPtrData(6)),
            ("Tr", PPtrData(5)),                      // GameObject is not a Transform: type check fails
            ("GOs", L(PPtrData(5), PPtrData(0), PPtrData(99))));

        var (t, warnings, _) = Hydrate(data, resolver);

        Assert.Same(go, t.GO);
        Assert.Same(so, t.So);
        Assert.Null(t.Tr);
        Assert.Equal(3, t.GOs!.Count);
        Assert.Same(go, t.GOs[0]);
        Assert.Null(t.GOs[1]);
        Assert.Null(t.GOs[2]);
        Assert.DoesNotContain(resolver.Calls, p => p.IsNull);  // null PPtr is never resolved
        Assert.Single(warnings);
        Assert.StartsWith("HydBehaviour.Tr: ", warnings[0]);
        Assert.Contains("not assignable", warnings[0]);
    }

    [Fact]
    public void PPtrWithExternalFileId_IsForwardedToResolver()
    {
        var resolver = new FakeResolver();
        var data = Obj("HydBehaviour", ("GO", PPtrData(42, fileId: 2)));

        Hydrate(data, resolver);

        PPtr call = Assert.Single(resolver.Calls);
        Assert.Equal(2, call.FileId);
        Assert.Equal(42, call.PathId);
    }

    [Fact]
    public void TypeMismatches_ProduceWarningsAndLeaveField()
    {
        var data = Obj("HydBehaviour",
            ("I", "oops"),
            ("Flag", "yes"),
            ("F", 1.5),                         // double -> float is allowed
            ("L", 2.5f),                        // float -> integer is a real mismatch
            ("Item", 42),
            ("Ints", 7));

        var (t, warnings, _) = Hydrate(data);

        Assert.Equal(3, t.I);
        Assert.False(t.Flag);
        Assert.Equal(1.5f, t.F);
        Assert.Equal(0L, t.L);
        Assert.Null(t.Item);
        Assert.Null(t.Ints);
        Assert.Equal(5, warnings.Count);
        Assert.Contains(warnings, w => w.StartsWith("HydBehaviour.I: "));
        Assert.Contains(warnings, w => w.StartsWith("HydBehaviour.Flag: "));
        Assert.Contains(warnings, w => w.StartsWith("HydBehaviour.L: "));
        Assert.Contains(warnings, w => w.StartsWith("HydBehaviour.Item: "));
        Assert.Contains(warnings, w => w.StartsWith("HydBehaviour.Ints: "));
    }

    [Fact]
    public void ListElementFailure_OnlyDefaultsThatElement()
    {
        var data = Obj("HydBehaviour",
            ("Items", L(Obj("HydItem", ("Count", 1)), "bad", Obj("HydItem", ("Count", 3)))));

        var (t, warnings, _) = Hydrate(data);

        Assert.Equal(3, t.Items!.Count);
        Assert.Equal(1, t.Items[0].Count);
        Assert.NotNull(t.Items[1]);               // element is never null for serializable classes
        Assert.Equal(3, t.Items[2].Count);
        Assert.Single(warnings);
        Assert.StartsWith("HydBehaviour.Items[1]: ", warnings[0]);
    }

    [Fact]
    public void UnsupportedTypes_WarnOnlyWhenDataIsPresent()
    {
        var (_, silent, _) = Hydrate(Obj("HydBehaviour"));
        Assert.Empty(silent);

        var (_, warnings, _) = Hydrate(Obj("HydBehaviour",
            ("Nested", L(L(1))),
            ("Dict", Obj("map")),
            ("NotSer", Obj("HydNotSerializable", ("X", 1)))));

        Assert.Equal(3, warnings.Count);
        Assert.Contains(warnings, w => w.StartsWith("HydBehaviour.Nested: ") && w.Contains("nested"));
        Assert.Contains(warnings, w => w.StartsWith("HydBehaviour.Dict: ") && w.Contains("not serializable"));
        Assert.Contains(warnings, w => w.StartsWith("HydBehaviour.NotSer: ") && w.Contains("not serializable"));
    }

    [Fact]
    public void ScriptableObject_IsHydratedWithoutCallingLifecycle()
    {
        var so = (HydScriptable)UnityEngine.ScriptableObject.CreateInstance(typeof(HydScriptable));
        var warnings = new List<string>();

        new MonoBehaviourHydrator().Populate(so, Obj("HydScriptable", ("Level", 9)), FakeFile(), new FakeResolver(), warnings);

        Assert.Empty(warnings);
        Assert.Equal(9, so.Level);
    }

    [Fact]
    public void Populate_NeverThrows_OnNullOrBrokenInputs()
    {
        var warnings = new List<string>();
        var hydrator = new MonoBehaviourHydrator();

        hydrator.Populate(null!, Obj("HydBehaviour"), FakeFile(), new FakeResolver(), warnings);
        hydrator.Populate(new HydBehaviour(), null!, FakeFile(), new FakeResolver(), warnings);

        var throwing = new ThrowingResolver();
        var w2 = new List<string>();
        hydrator.Populate(new HydBehaviour(), Obj("HydBehaviour", ("GO", PPtrData(1))), FakeFile(), throwing, w2);

        Assert.Empty(warnings);
        Assert.Single(w2);
        Assert.StartsWith("HydBehaviour.GO: ", w2[0]);
    }

    [Fact]
    public void FieldPlans_AreCachedPerType()
    {
        Hydrate(Obj("HydBehaviour", ("I", 1)));
        FieldPlan[] first = FieldPlanner.PlanFor(typeof(HydBehaviour));
        Hydrate(Obj("HydBehaviour", ("I", 2)));

        Assert.Same(first, FieldPlanner.PlanFor(typeof(HydBehaviour)));
        Assert.DoesNotContain(first, p => p.Field.Name == "skipped");
        Assert.Contains(first, p => p.Field.Name == "basePrivate");
    }

    [Fact]
    public void PopulateWithStats_CountsAssignedFieldsAndUnresolvedReferences()
    {
        var resolver = new FakeResolver();
        var warnings = new List<string>();
        var target = new HydBehaviour();
        var stats = new MonoBehaviourHydrator().PopulateWithStats(
            target,
            Obj("HydBehaviour", ("I", 5), ("GO", PPtrData(77)), ("Pt", Obj("HydPoint", ("X", 1f)))),
            FakeFile(),
            resolver,
            warnings);

        Assert.Empty(warnings);
        Assert.Equal(4, stats.FieldsSet);            // I, Pt, nested Pt.X, and GO (assigned null, unresolved)
        Assert.Equal(1, stats.UnresolvedReferences);
    }

    private sealed class ThrowingResolver : IObjectResolver
    {
        public UnityEngine.Object? Resolve(SerializedFile from, PPtr pptr) => throw new InvalidOperationException("boom");
    }

    // ---- Real-bundle check (skipped when testdata/ is missing) -----------------------------------------

    private sealed class NullResolver : IObjectResolver
    {
        public int Calls { get; private set; }

        public UnityEngine.Object? Resolve(SerializedFile from, PPtr pptr)
        {
            Calls++;
            return null;
        }
    }

    [SkippableTheory]
    [InlineData("slender-eight-pages.unity3d")]
    [InlineData("angry-bots.unity3d")]
    [InlineData("lego-star-wars-yoda-chronicles.unity3d")]
    [InlineData("tropical-skiing.unity3d")]
    public void RealBundle_MonoBehavioursHydrateFromTypeTrees(string bundleName)
    {
        string path = TestBundles.Require(bundleName);

        var entries = TestBundles.Cached(path).Entries.ToList();
        var loadContext = new GameAssemblyLoadContext(entries);
        var types = new Dictionary<string, Type>(StringComparer.Ordinal);
        foreach (Assembly asm in loadContext.GameAssemblies)
        {
            Type[] all;
            try
            {
                all = asm.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                all = ex.Types.Where(t => t is not null).Select(t => t!).ToArray();
            }

            foreach (Type t in all)
            {
                if (t.FullName is { } full)
                {
                    types.TryAdd(full, t);
                }
            }
        }

        var files = new Dictionary<string, SerializedFile>(StringComparer.Ordinal);
        foreach (var e in entries)
        {
            if (e.Name.EndsWith(".resS", StringComparison.Ordinal) || e.Name.EndsWith(".resource", StringComparison.Ordinal))
            {
                continue;
            }

            try
            {
                files[e.Name] = SerializedFile.Parse(e.Data, e.Name);
            }
            catch (Exception)
            {
                // Non-serialized entries (dll, resources) are not part of the scene data.
            }
        }

        int behaviours = 0, hydrated = 0, noScript = 0, noType = 0, abstractOrCtor = 0, fieldsSet = 0, unresolved = 0;
        int totalWarnings = 0;
        var warningKinds = new Dictionary<string, int>(StringComparer.Ordinal);
        var resolver = new NullResolver();
        var hydrator = new MonoBehaviourHydrator();

        foreach ((string name, SerializedFile file) in files)
        {
            foreach (ObjectInfo obj in file.Objects)
            {
                if (obj.ClassId != 114 || obj.Type?.Tree is null)
                {
                    continue;
                }

                behaviours++;
                if (file.ReadObject(obj) is not TypeTreeObject data)
                {
                    noScript++;
                    continue;
                }

                string? className = ResolveScriptClassName(file, files, data);
                if (className is null || !types.TryGetValue(className, out Type? type))
                {
                    noType++;
                    continue;
                }

                if (type.IsAbstract || !(typeof(UnityEngine.MonoBehaviour).IsAssignableFrom(type) || typeof(UnityEngine.ScriptableObject).IsAssignableFrom(type)))
                {
                    abstractOrCtor++;
                    continue;
                }

                UnityEngine.Object target;
                try
                {
                    target = typeof(UnityEngine.ScriptableObject).IsAssignableFrom(type)
                        ? UnityEngine.ScriptableObject.CreateInstance(type)
                        : new UnityEngine.GameObject("hydration-probe").AddComponent(type);
                }
                catch (Exception ex)
                {
                    abstractOrCtor++;
                    _out.WriteLine($"{name}#{obj.PathId} {className}: AddComponent failed: {ex.Message}");
                    continue;
                }

                var warnings = new List<string>();
                HydrationStats stats = hydrator.PopulateWithStats(target, data, file, resolver, warnings);
                hydrated++;
                fieldsSet += stats.FieldsSet;
                unresolved += stats.UnresolvedReferences;
                totalWarnings += warnings.Count;
                foreach (string w in warnings)
                {
                    string kind = Normalize(w);
                    warningKinds[kind] = warningKinds.GetValueOrDefault(kind) + 1;
                }
            }
        }

        var report = new System.Text.StringBuilder();
        report.AppendLine($"{bundleName}: MonoBehaviour objects={behaviours} hydrated={hydrated} noScriptRef={noScript} noTypeInAssemblies={noType} skipped={abstractOrCtor}");
        report.AppendLine($"  fields set={fieldsSet} unresolved PPtrs={unresolved} warnings={totalWarnings}");
        foreach (var kv in warningKinds.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key))
        {
            report.AppendLine($"  [{kv.Value}x] {kv.Key}");
        }
        File.AppendAllText(Path.Combine(Path.GetTempPath(), "uwp-hydration-report.txt"), report.ToString());
        _out.WriteLine($"{bundleName}: MonoBehaviour objects={behaviours} hydrated={hydrated} noScriptRef={noScript} " +
                       $"noTypeInAssemblies={noType} skippedAbstract/addFailed={abstractOrCtor}");
        _out.WriteLine($"  fields set={fieldsSet} unresolved PPtrs={unresolved} warnings={totalWarnings} " +
                       $"(null-resolver calls={resolver.Calls})");
        foreach (var kv in warningKinds.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).Take(10))
        {
            _out.WriteLine($"  [{kv.Value}x] {kv.Key}");
        }

        Assert.True(behaviours > 0, "expected MonoBehaviour objects in " + bundleName);
    }

    /// <summary>Replaces scalar values in warning text so identical problems group together.</summary>
    private static string Normalize(string warning)
    {
        int colon = warning.IndexOf(": ", StringComparison.Ordinal);
        string prefix = colon < 0 ? warning : warning.Substring(0, colon);
        string reason = colon < 0 ? string.Empty : warning.Substring(colon + 2);
        prefix = System.Text.RegularExpressions.Regex.Replace(prefix, @"\[\d+\]", "[]");
        reason = System.Text.RegularExpressions.Regex.Replace(reason, @"'[^']*'", "'...'");
        return prefix + ": " + reason;
    }

    /// <summary>m_Script -> MonoScript (same or external file) -> "namespace.class".</summary>
    private static string? ResolveScriptClassName(SerializedFile file, Dictionary<string, SerializedFile> files, TypeTreeObject mb)
    {
        if (mb.GetValueOrDefault("m_Script") is not TypeTreeObject scriptRef)
        {
            return null;
        }

        var pptr = TypeTreeDeserializer.ToPPtr(scriptRef);
        if (pptr.IsNull)
        {
            return null;
        }

        SerializedFile target = file;
        if (pptr.FileId != 0)
        {
            if (pptr.FileId - 1 >= file.Externals.Count)
            {
                return null;
            }

            string external = Path.GetFileName(file.Externals[pptr.FileId - 1].PathName);
            KeyValuePair<string, SerializedFile> hit = files.FirstOrDefault(kv => Path.GetFileName(kv.Key) == external);
            if (hit.Value is null)
            {
                return null;
            }

            target = hit.Value;
        }

        ObjectInfo? scriptObj = target.GetObject(pptr.PathId);
        if (scriptObj is null || target.ReadObject(scriptObj) is not TypeTreeObject script)
        {
            return null;
        }

        string cls = script.GetValueOrDefault("m_ClassName") as string ?? string.Empty;
        string ns = script.GetValueOrDefault("m_Namespace") as string ?? string.Empty;
        if (cls.Length == 0)
        {
            return null;
        }

        return ns.Length == 0 ? cls : ns + "." + cls;
    }
}
