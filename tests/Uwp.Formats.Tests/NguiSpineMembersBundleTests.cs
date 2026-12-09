using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Uwp.Cli;

namespace Uwp.Formats.Tests;

/// <summary>
/// Issue #178 regression: the ten NGUI/Spine bundles must run 300 headless frames with no MissingMethod/MissingMember/
/// TypeLoad exception for the members this change adds (Transform.hasChanged/TransformPoint, Camera.eventMask/GetAllCameras/
/// isOrthoGraphic, Font.textureRebuildCallback, Mesh.colors32/MarkDynamic, Color32 conversions, Renderer.sortingOrder,
/// Material.CopyPropertiesFromMaterial). Other missing members (Collider2D, FogMode, attributes, Mathf.SmoothDamp, ...) belong
/// to other issues and are not asserted here. Each case is skipped when testdata/ lacks the bundle.
/// </summary>
[Collection("PlayerLoop")] // headless runs share static runtime state; same serialized collection as PlayerLoopTests
public class NguiSpineMembersBundleTests
{
    private static readonly string[] ImplementedMembers =
    {
        "Transform.get_hasChanged", "Transform.set_hasChanged",
        "Transform.TransformPoint(Single, Single, Single)",
        "Camera.set_eventMask", "Camera.get_eventMask", "Camera.GetAllCameras",
        "Camera.get_isOrthoGraphic", "Camera.set_isOrthoGraphic",
        "Font.get_textureRebuildCallback", "Font.set_textureRebuildCallback", "FontTextureRebuildCallback",
        "Mesh.set_colors32", "Mesh.get_colors32", "Mesh.MarkDynamic",
        "Color32.op_Implicit",
        "Renderer.get_sortingOrder", "Renderer.set_sortingOrder",
        "Material.CopyPropertiesFromMaterial",
    };

    [SkippableTheory]
    [InlineData("a.dolimg.com__media__en-US__games__swr_spl_str_rebelstrike__web_player.unity3d")]
    [InlineData("cache.lego.com__r__catalogs__-__media__catalogs__games__city__deepsea__LegoCity_MyCity_DeepSeaExplorer.unity3d")]
    [InlineData("cdn.mahee.com__cnt_img__010__10219.unity3d")]
    [InlineData("cdn.nitrome.com__jam__games__collection__slumberland__slumberland-game.unity3d")]
    [InlineData("chat.kongregate.com__gamez__0020__8137__live__KONG-webversion.unity3d")]
    [InlineData("darkhorrorgames.com__games__dark-deception.unity3d")]
    [InlineData("f-cdn.gamejolt.net__data__games__0__25__12275__protected-files-cdn__5179d181a4784__eyes-2.1.unity3d")]
    [InlineData("www.agame.com__mirror__unity__CrashDriveGame__game.unity3d")]
    [InlineData("www.kongregate.com__turbodismount.unity3d")]
    [InlineData("www.starwhal.com__builds__Starwhal1_1_0__Starwhal1_1_0.unity3d")]
    public void Issue178_NguiSpineMembers_NoMissingImplementedMemberIn300Frames(string bundle)
    {
        string path = TestBundles.Require(bundle);

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        int exit = CliApp.Run(new[] { "run-headless", path, "--frames", "300", "--json" }, stdout, stderr);
        Assert.Equal(0, exit);

        using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
        JsonElement report = doc.RootElement.GetProperty("Report");
        Assert.Equal(300, report.GetProperty("FramesCompleted").GetInt32());

        foreach (JsonElement bucket in report.GetProperty("Exceptions").EnumerateArray())
        {
            string type = bucket.TryGetProperty("ExceptionType", out JsonElement t) ? t.GetString() ?? string.Empty : string.Empty;
            string message = bucket.TryGetProperty("Message", out JsonElement m) ? m.GetString() ?? string.Empty : string.Empty;
            bool binding = type.Contains("MissingMethod", StringComparison.Ordinal) ||
                           type.Contains("MissingMember", StringComparison.Ordinal) ||
                           type.Contains("TypeLoad", StringComparison.Ordinal);
            if (!binding) continue;

            Assert.False(ImplementedMembers.Any(f => message.Contains(f, StringComparison.Ordinal)),
                $"{bundle}: member implemented for #178 still missing: {type}: {message}");
        }
    }
}
