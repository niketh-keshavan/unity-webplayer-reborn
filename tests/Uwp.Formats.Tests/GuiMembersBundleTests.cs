using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Uwp.Cli;

namespace Uwp.Formats.Tests;

/// <summary>
/// Issue #179 regression: the nine bundles whose OnGUI called IMGUI members the shim lacked must run 300 headless
/// frames with no MissingMethod/MissingMember exception from the GUI/GUILayout/GUIStyle/GUIContent/Graphics.DrawTexture/
/// Rect/Event/GUIUtility/GUISkin families. Each case is skipped when testdata/ lacks the bundle.
/// Other exception families (physics, asset loading) are out of scope for this check; #175 tracks them.
/// </summary>
[Collection("PlayerLoop")] // headless runs share static runtime state; same serialized collection as PlayerLoopTests
public class GuiMembersBundleTests
{
    private static readonly string[] GuiFamilies =
    {
        "UnityEngine.GUI.", "UnityEngine.GUILayout", "UnityEngine.GUIStyle", "UnityEngine.GUIContent",
        "UnityEngine.GUISkin", "UnityEngine.GUIUtility", "UnityEngine.Graphics.DrawTexture",
        "UnityEngine.Rect.", "UnityEngine.Event.", "No method 'Box'", "No method 'TextArea'",
        "No method 'Window'", "No method 'BeginArea'", "No method 'DrawTexture'",
    };

    [SkippableTheory]
    [InlineData("a.dolimg.com__media__en-US__games__phf_spl_adv_themoviegame__phf_spl_adv_themoviegamev3.unity3d")]
    [InlineData("apps.warnerbros.com__journey2__greatbeeescape__us__unity__game.unity3d")]
    [InlineData("apps.warnerbros.com__wrathofthetitans__3dgame__WotT.unity3d")]
    [InlineData("img-cf.y8.com__cloud__y8-unity3d-game__contents__item_versions__unity3d_games__439__original__Lego_Technic_Pull_Back.unity3d")]
    [InlineData("local.unity__tugthetable__tug_the_table.unity3d")]
    [InlineData("www.arcadecabin.com__antimatiere.unity3d")]
    [InlineData("www.darkhorrorgames.com__games__black-rose.unity3d")]
    [InlineData("www.kongregate.com__FOTONICA_DEMO.unity3d")]
    [InlineData("www.kongregate.com__aurora.unity3d")]
    public void Issue179_GuiMembers_NoMissingMemberExceptionsIn300Frames(string bundle)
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
            if (!type.Contains("MissingMethod", StringComparison.Ordinal) && !type.Contains("MissingMember", StringComparison.Ordinal))
                continue;

            Assert.False(GuiFamilies.Any(f => message.Contains(f, StringComparison.Ordinal)),
                $"{bundle}: IMGUI member still missing: {message}");
        }
    }
}
