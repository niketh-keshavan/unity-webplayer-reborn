#nullable enable

using System.Collections.Generic;
using Uwp.Formats.Serialized;
using UE = UnityEngine;

namespace Uwp.Runtime.Player;

/// <summary>
/// Applies a scene's RenderSettings object (class 104) to the static <see cref="UE.RenderSettings"/> shim.
/// Only the fields the shim stores are read; a missing field keeps the shim's current value.
/// </summary>
internal static class SceneRenderSettings
{
    /// <summary>Built-in class ID of RenderSettings.</summary>
    internal const int ClassId = 104;

    /// <summary>Copies the serialized values of one RenderSettings object onto the shim's static settings.</summary>
    internal static void Apply(TypeTreeObject raw, ValueBinder binder)
    {
        if (TreeValues.Get(raw, "m_Fog") is { } fog)
        {
            UE.RenderSettings.fog = TreeValues.Bool(fog, UE.RenderSettings.fog);
        }

        if (binder.TryConvert(TreeValues.Get(raw, "m_FogColor"), typeof(UE.Color), out object? fogColor))
        {
            UE.RenderSettings.fogColor = (UE.Color)fogColor!;
        }

        if (TreeValues.Get(raw, "m_FogMode") is { } fogMode)
        {
            UE.RenderSettings.fogMode = (UE.FogMode)TreeValues.Int(fogMode, (int)UE.RenderSettings.fogMode);
        }

        if (TreeValues.Get(raw, "m_FogDensity") is { } fogDensity)
        {
            UE.RenderSettings.fogDensity = TreeValues.Float(fogDensity, UE.RenderSettings.fogDensity);
        }

        if (TreeValues.Get(raw, "m_LinearFogStart") is { } fogStart)
        {
            UE.RenderSettings.fogStartDistance = TreeValues.Float(fogStart, UE.RenderSettings.fogStartDistance);
        }

        if (TreeValues.Get(raw, "m_LinearFogEnd") is { } fogEnd)
        {
            UE.RenderSettings.fogEndDistance = TreeValues.Float(fogEnd, UE.RenderSettings.fogEndDistance);
        }

        if (binder.TryConvert(TreeValues.Get(raw, "m_AmbientLight"), typeof(UE.Color), out object? ambient))
        {
            UE.RenderSettings.ambientLight = (UE.Color)ambient!;
        }

        if (TreeValues.Get(raw, "m_HaloStrength") is { } halo)
        {
            UE.RenderSettings.haloStrength = TreeValues.Float(halo, UE.RenderSettings.haloStrength);
        }

        if (TreeValues.Get(raw, "m_FlareStrength") is { } flare)
        {
            UE.RenderSettings.flareStrength = TreeValues.Float(flare, UE.RenderSettings.flareStrength);
        }

        // A null PPtr means the scene has no skybox: the scene replaces the previous scene's skybox, as Unity does.
        PPtr skyboxRef = TreeValues.PPtrField(raw, "m_SkyboxMaterial");
        UE.RenderSettings.skybox = skyboxRef.IsNull ? null : binder.Resolve(skyboxRef) as UE.Material;
    }
}
