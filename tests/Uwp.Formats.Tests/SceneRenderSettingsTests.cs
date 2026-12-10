// Issue #181: a scene's RenderSettings object (class 104) is copied onto the static shim settings.
// Unit-level: hand-built TypeTree values, no bundle. The bundle-level checks live in Issue181SimpleTypesBundleTests.
using System;
using Uwp.Formats.Serialized;
using Uwp.Runtime.Player;
using Xunit;
using UE = UnityEngine;

namespace Uwp.Formats.Tests;

[Collection("PlayerLoop")] // writes the process-wide RenderSettings shim; same serialized collection as the headless runs
public class SceneRenderSettingsTests
{
    private static ValueBinder NewBinder() => new ValueBinder(_ => null, (_, _) => { });

    private static TypeTreeObject Rgba(float r, float g, float b, float a) => new TypeTreeObject
    {
        ["r"] = (double)r,
        ["g"] = (double)g,
        ["b"] = (double)b,
        ["a"] = (double)a,
    };

    private static TypeTreeObject NullPPtr() => new TypeTreeObject
    {
        ["m_FileID"] = 0L,
        ["m_PathID"] = 0L,
    };

    private static void Near(float expected, float actual)
    {
        Assert.True(Math.Abs(expected - actual) < 1e-5f, $"expected {expected}, got {actual}");
    }

    [Fact]
    public void Apply_CopiesEverySerializedField()
    {
        var snapshot = Snapshot();
        try
        {
            var raw = new TypeTreeObject
            {
                ["m_Fog"] = true,
                ["m_FogColor"] = Rgba(0.1f, 0.2f, 0.3f, 1f),
                ["m_FogMode"] = 2L,
                ["m_FogDensity"] = 0.25,
                ["m_LinearFogStart"] = 5.0,
                ["m_LinearFogEnd"] = 50.0,
                ["m_AmbientLight"] = Rgba(0.4f, 0.5f, 0.6f, 1f),
                ["m_SkyboxMaterial"] = NullPPtr(),
                ["m_HaloStrength"] = 0.75,
                ["m_FlareStrength"] = 2.0,
            };

            SceneRenderSettings.Apply(raw, NewBinder());

            Assert.True(UE.RenderSettings.fog);
            Near(0.1f, UE.RenderSettings.fogColor.r);
            Near(0.2f, UE.RenderSettings.fogColor.g);
            Near(0.3f, UE.RenderSettings.fogColor.b);
            Assert.Equal(UE.FogMode.Exponential, UE.RenderSettings.fogMode);
            Near(0.25f, UE.RenderSettings.fogDensity);
            Near(5f, UE.RenderSettings.fogStartDistance);
            Near(50f, UE.RenderSettings.fogEndDistance);
            Near(0.4f, UE.RenderSettings.ambientLight.r);
            Near(0.6f, UE.RenderSettings.ambientLight.b);
            Assert.Null(UE.RenderSettings.skybox);
            Near(0.75f, UE.RenderSettings.haloStrength);
            Near(2f, UE.RenderSettings.flareStrength);
        }
        finally
        {
            Restore(snapshot);
        }
    }

    [Fact]
    public void Apply_LeavesFieldsTheObjectDoesNotSerialize()
    {
        var snapshot = Snapshot();
        try
        {
            UE.RenderSettings.fogDensity = 0.9f;
            UE.RenderSettings.fogMode = UE.FogMode.Linear;

            // A pre-FogMode scene (raptor-safari style): no m_FogMode, no linear range.
            SceneRenderSettings.Apply(new TypeTreeObject { ["m_Fog"] = true }, NewBinder());

            Assert.True(UE.RenderSettings.fog);
            Near(0.9f, UE.RenderSettings.fogDensity);
            Assert.Equal(UE.FogMode.Linear, UE.RenderSettings.fogMode);
        }
        finally
        {
            Restore(snapshot);
        }
    }

    [Fact]
    public void ClassId_IsTheBuiltInRenderSettingsClass()
    {
        Assert.Equal(104, SceneRenderSettings.ClassId);
    }

    private static object[] Snapshot() => new object[]
    {
        UE.RenderSettings.fog, UE.RenderSettings.fogColor, UE.RenderSettings.fogMode, UE.RenderSettings.fogDensity,
        UE.RenderSettings.fogStartDistance, UE.RenderSettings.fogEndDistance, UE.RenderSettings.ambientLight,
        UE.RenderSettings.skybox, UE.RenderSettings.haloStrength, UE.RenderSettings.flareStrength,
    };

    private static void Restore(object[] s)
    {
        UE.RenderSettings.fog = (bool)s[0];
        UE.RenderSettings.fogColor = (UE.Color)s[1];
        UE.RenderSettings.fogMode = (UE.FogMode)s[2];
        UE.RenderSettings.fogDensity = (float)s[3];
        UE.RenderSettings.fogStartDistance = (float)s[4];
        UE.RenderSettings.fogEndDistance = (float)s[5];
        UE.RenderSettings.ambientLight = (UE.Color)s[6];
        UE.RenderSettings.skybox = (UE.Material)s[7];
        UE.RenderSettings.haloStrength = (float)s[8];
        UE.RenderSettings.flareStrength = (float)s[9];
    }
}
