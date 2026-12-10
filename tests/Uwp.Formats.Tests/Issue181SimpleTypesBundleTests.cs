using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Uwp.Cli;
using Xunit;
using UE = UnityEngine;

namespace Uwp.Formats.Tests;

/// <summary>
/// Issue #181 (simple types slice): the affected bundles must run 300 headless frames with no TypeLoad or missing-member
/// failure for the in-scope types, and a scene's RenderSettings object must overwrite the shim's static values.
/// Each case is skipped when testdata/ lacks the bundle.
/// </summary>
[Collection("PlayerLoop")] // headless runs share static runtime state; same serialized collection as PlayerLoopTests
public class Issue181SimpleTypesBundleTests
{
    /// <summary>Types this slice adds or completes. Other #181 types (Collider2D, Terrain, AssetBundle, ...) belong to other PRs.</summary>
    private static readonly string[] InScopeTypes =
    {
        "DeviceOrientation", "FogMode", "NetworkLogLevel", "RPCMode", "ScaleMode", "SkinQuality", "SystemLanguage",
        "FocusType", "AudioSpeakerMode",
        "PropertyAttribute", "RangeAttribute", "MultilineAttribute", "TooltipAttribute", "HeaderAttribute",
        "SpaceAttribute", "TextAreaAttribute",
        "JointSpring", "JointMotor2D", "NetworkPlayer", "WebCamDevice", "AudioSettings", "GUIUtility", "RenderSettings",
    };

    [SkippableTheory]
    [InlineData("blurst.com__raptorsafari__raptor-safari.unity3d")]
    [InlineData("img-hws.y8.com__cloud__y8-unity3d-game__contents__item_versions__unity3d_games__1299__original__technic_race_lego.unity3d")]
    [InlineData("img-hws.y8.com__cloud__y8-unity3d-game__contents__item_versions__unity3d_games__225__original__burnin_rubber_crash_n_burn.unity3d")]
    [InlineData("www.gamesxl.com__action__star-wars-the-new-yoda-chronicles__lego-star-wars-the-new-yoda-chronicles.unity3d")]
    [InlineData("blurst.com__crane-wars__crane-wars.unity3d")]
    [InlineData("blurst.com__i-hate-clowns__i-hate-clowns.unity3d")]
    [InlineData("blurst.com__jetpack-brontosaurus__jetpack-brontosaurus.unity3d")]
    [InlineData("blurst.com__minotaur-china-shop__minotaur-china-shop.unity3d")]
    public void Issue181_InScopeTypes_NoTypeLoadOrMissingMemberIn300Frames(string bundle)
    {
        JsonElement report = RunHeadless(TestBundles.Require(bundle));

        Assert.Equal(300, report.GetProperty("FramesCompleted").GetInt32());

        foreach (string message in FailureMessages(report))
        {
            if (!(message.Contains("TypeLoad", StringComparison.Ordinal) || message.Contains("Missing", StringComparison.Ordinal)))
            {
                continue;
            }

            foreach (string type in InScopeTypes)
            {
                Assert.False(Regex.IsMatch(message, @"UnityEngine\." + type + @"\b"),
                    $"{bundle}: in-scope type still fails to bind: {message}");
            }
        }
    }

    [SkippableFact]
    public void Issue181_SceneRenderSettings_OverwritesTheShimValuesOnLoad()
    {
        // turbodismount's 300-frame run loads mainData (RenderSettings: fog off, FogMode 3), then level1 (fog on,
        // FogMode 2, linear 5..50), level3 (fog off, FogMode 3) and level1 again. Each load overwrites the shim, so the
        // last one, level1, is what remains. Values below are read from those serialized objects.
        string path = TestBundles.Require("www.kongregate.com__turbodismount.unity3d");

        UE.RenderSettings.fog = false;
        UE.RenderSettings.fogDensity = 0.5f;
        UE.RenderSettings.fogStartDistance = 42f;
        UE.RenderSettings.fogEndDistance = 42f;
        UE.RenderSettings.haloStrength = 9f;
        UE.RenderSettings.flareStrength = 9f;
        UE.RenderSettings.ambientLight = new UE.Color(1f, 0f, 0f, 1f);
        UE.RenderSettings.fogMode = UE.FogMode.Linear;

        JsonElement report = RunHeadless(path);
        Assert.Equal(300, report.GetProperty("FramesCompleted").GetInt32());

        Assert.True(UE.RenderSettings.fog);
        Assert.Equal(UE.FogMode.Exponential, UE.RenderSettings.fogMode);
        Assert.True(Math.Abs(UE.RenderSettings.fogDensity - 0.01f) < 1e-5f, $"fogDensity {UE.RenderSettings.fogDensity}");
        Assert.True(Math.Abs(UE.RenderSettings.fogStartDistance - 5f) < 1e-5f, $"fogStart {UE.RenderSettings.fogStartDistance}");
        Assert.True(Math.Abs(UE.RenderSettings.fogEndDistance - 50f) < 1e-3f, $"fogEnd {UE.RenderSettings.fogEndDistance}");
        Assert.True(Math.Abs(UE.RenderSettings.haloStrength - 0.5f) < 1e-5f, $"halo {UE.RenderSettings.haloStrength}");
        Assert.True(Math.Abs(UE.RenderSettings.flareStrength - 1f) < 1e-5f, $"flare {UE.RenderSettings.flareStrength}");
        Assert.False(UE.RenderSettings.ambientLight.r == 1f && UE.RenderSettings.ambientLight.g == 0f, "ambient light was not overwritten");
        Assert.Null(UE.RenderSettings.skybox);
    }

    private static JsonElement RunHeadless(string path)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        int exit = CliApp.Run(new[] { "run-headless", path, "--frames", "300", "--json" }, stdout, stderr);
        Assert.Equal(0, exit);

        using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
        return doc.RootElement.GetProperty("Report").Clone();
    }

    private static string[] FailureMessages(JsonElement report)
    {
        var messages = report.GetProperty("Warnings").EnumerateArray().Select(w => w.GetString() ?? string.Empty).ToList();
        foreach (JsonElement bucket in report.GetProperty("Exceptions").EnumerateArray())
        {
            string type = bucket.TryGetProperty("ExceptionType", out JsonElement t) ? t.GetString() ?? string.Empty : string.Empty;
            string message = bucket.TryGetProperty("Message", out JsonElement m) ? m.GetString() ?? string.Empty : string.Empty;
            messages.Add(type + ": " + message);
        }

        return messages.ToArray();
    }
}
