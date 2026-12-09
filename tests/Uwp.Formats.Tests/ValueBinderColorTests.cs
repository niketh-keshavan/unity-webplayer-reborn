#nullable enable

using System.Collections.Generic;
using Uwp.Formats.Serialized;
using Uwp.Runtime.Player;
using Xunit;
using UE = UnityEngine;

namespace Uwp.Formats.Tests;

/// <summary>
/// Colour shapes in the TypeTree: 3.x trees give ColorRGBA as r/g/b/a float children, 4.x trees give one packed
/// UInt32 named rgba. Unknown shapes must be reported, not dropped silently (issue #114 review).
/// </summary>
public class ValueBinderColorTests
{
    private static ValueBinder NewBinder(List<string> warnings) =>
        new(_ => null, (_, message) => warnings.Add(message));

    private static TypeTreeObject Node(string type, params (string Key, object? Value)[] fields)
    {
        var o = new TypeTreeObject { TypeName = type };
        foreach ((string key, object? value) in fields)
        {
            o[key] = value;
        }

        return o;
    }

    private static void AssertColor(float r, float g, float b, float a, UE.Color actual)
    {
        Assert.Equal(r, actual.r, 4);
        Assert.Equal(g, actual.g, 4);
        Assert.Equal(b, actual.b, 4);
        Assert.Equal(a, actual.a, 4);
    }

    [Fact]
    public void PackedRgba_ConvertsToColor_RedInLowByteAlphaInTopByte()
    {
        var warnings = new List<string>();
        ValueBinder binder = NewBinder(warnings);

        bool ok = binder.TryConvert(Node("ColorRGBA", ("rgba", 0x80332211u)), typeof(UE.Color), out object? value);

        Assert.True(ok);
        AssertColor(0x11 / 255f, 0x22 / 255f, 0x33 / 255f, 0x80 / 255f, (UE.Color)value!);
        Assert.Empty(warnings);
    }

    [Fact]
    public void PackedRgba_OpaqueWhiteAndTranslucentWhite_Decode()
    {
        var binder = NewBinder(new List<string>());

        Assert.True(binder.TryConvert(Node("ColorRGBA", ("rgba", 0xFFFFFFFFu)), typeof(UE.Color), out object? white));
        AssertColor(1f, 1f, 1f, 1f, (UE.Color)white!);

        // The 4.x ParticleSystem value 0x5affffff: white at about 35% alpha.
        Assert.True(binder.TryConvert(Node("ColorRGBA", ("rgba", 0x5affffffu)), typeof(UE.Color), out object? faint));
        AssertColor(1f, 1f, 1f, 0x5a / 255f, (UE.Color)faint!);
    }

    [Fact]
    public void PackedRgba_Observed4xRedBlueSamples_DecodeToExpectedChannels()
    {
        var binder = NewBinder(new List<string>());

        // A Dance of Fire and Ice (4.5.2f1) mainData TrailRenderer colours:
        // PlanetRed m_Color[0] = 0x6D0000FF (LE bytes FF 00 00 6D) -> pure red, alpha 109.
        Assert.True(binder.TryConvert(Node("ColorRGBA", ("rgba", 0x6D0000FFu)), typeof(UE.Color), out object? planetRed));
        AssertColor(1f, 0f, 0f, 0x6D / 255f, (UE.Color)planetRed!);

        // PlanetBlue m_Color[0] = 0x6DFF0000 (LE bytes 00 00 FF 6D) -> pure blue, alpha 109.
        Assert.True(binder.TryConvert(Node("ColorRGBA", ("rgba", 0x6DFF0000u)), typeof(UE.Color), out object? planetBlue));
        AssertColor(0f, 0f, 1f, 0x6D / 255f, (UE.Color)planetBlue!);

        // Colossal Catastrophe (4.5.3f3) mainData Fire ParticleSystem three-key ramp (pale yellow -> orange -> red):
        // key0 = 0x0074F5FF -> pale yellow (255, 245, 116, 0) — also exercises a == 0 with non-zero RGB.
        Assert.True(binder.TryConvert(Node("ColorRGBA", ("rgba", 0x0074F5FFu)), typeof(UE.Color), out object? fireYellow));
        AssertColor(1f, 0xF5 / 255f, 0x74 / 255f, 0f, (UE.Color)fireYellow!);

        // key1 = 0xFF006FFF -> fiery orange (255, 111, 0, 255).
        Assert.True(binder.TryConvert(Node("ColorRGBA", ("rgba", 0xFF006FFFu)), typeof(UE.Color), out object? fireOrange));
        AssertColor(1f, 0x6F / 255f, 0f, 1f, (UE.Color)fireOrange!);

        // key2 = 0x000000FF -> pure red fading out (255, 0, 0, 0).
        Assert.True(binder.TryConvert(Node("ColorRGBA", ("rgba", 0x000000FFu)), typeof(UE.Color), out object? fireRed));
        AssertColor(1f, 0f, 0f, 0f, (UE.Color)fireRed!);
    }

    [Fact]
    public void FloatRgbaChildren_ConvertToColor_ThreeXShape()
    {
        var warnings = new List<string>();
        ValueBinder binder = NewBinder(warnings);

        bool ok = binder.TryConvert(Node("ColorRGBA", ("r", 0.5f), ("g", 0.25f), ("b", 0.125f), ("a", 1f)),
            typeof(UE.Color), out object? value);

        Assert.True(ok);
        AssertColor(0.5f, 0.25f, 0.125f, 1f, (UE.Color)value!);
        Assert.Empty(warnings);
    }

    [Fact]
    public void PackedColor_ThroughSet_BindsOntoShimMember()
    {
        var warnings = new List<string>();
        ValueBinder binder = NewBinder(warnings);
        var mesh = new UE.TextMesh();

        binder.Set(mesh, "color", Node("ColorRGBA", ("rgba", 0xFF0000FFu)));

        // Low byte 0xFF is red: (1, 0, 0, 1).
        AssertColor(1f, 0f, 0f, 1f, mesh.color);
        Assert.Empty(warnings);
    }

    [Fact]
    public void PackedColor_OutOfRange_IsReportedNotSilent()
    {
        var warnings = new List<string>();
        ValueBinder binder = NewBinder(warnings);
        var mesh = new UE.TextMesh();

        bool bound = binder.Set(mesh, "color", Node("ColorRGBA", ("rgba", -1.0)));

        Assert.False(bound);
        Assert.Contains(warnings, w => w.Contains("TextMesh.color", System.StringComparison.Ordinal));
    }

    [Fact]
    public void UnrecognizedShape_IsReported_AndLeavesDefault()
    {
        var warnings = new List<string>();
        ValueBinder binder = NewBinder(warnings);
        var mesh = new UE.TextMesh();

        Assert.False(binder.Set(mesh, "characterSize", "not a number"));

        Assert.Equal(0f, mesh.characterSize);
        Assert.Contains(warnings, w => w.Contains("TextMesh.characterSize", System.StringComparison.Ordinal));
    }

    [Fact]
    public void AbsentValue_IsNotReported()
    {
        var warnings = new List<string>();
        ValueBinder binder = NewBinder(warnings);
        var mesh = new UE.TextMesh();

        Assert.False(binder.Set(mesh, "color", null));

        Assert.Empty(warnings);
    }
}
