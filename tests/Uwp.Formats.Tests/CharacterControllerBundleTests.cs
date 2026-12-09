using System.IO;
using System.Text.Json;
using Uwp.Cli;

namespace Uwp.Formats.Tests;

/// <summary>
/// Real-bundle check for CharacterController (issue #44 part 3). darkhorrorgames fingerbones calls
/// CharacterController.Move about 50 times in its first 60 headless frames (instrumented locally).
/// Skipped when testdata/ lacks the bundle.
/// </summary>
[Collection("PlayerLoop")] // headless runs share static runtime state; same serialized collection as PlayerLoopTests
public class CharacterControllerBundleTests
{
    // Exception total for this bundle at 60 frames, re-measured on main 98e66d6: 60 Mathf.SmoothDamp +
    // 120 Event.KeyboardEvent, both unrelated shim gaps. It was 410 (doubled buckets plus 50 CharacterMotor)
    // until #150, when prefab assets from asset files stopped ticking alongside their scene copies.
    // Equality instead of a ceiling keeps any change in the total visible; the bucket check keeps a
    // CharacterController regression from hiding inside the unrelated buckets.
    private const int BaselineExceptionTotal = 180;

    [SkippableFact]
    public void Fingerbones_CharacterControllerMove_RunsHeadlessWithoutNewExceptions()
    {
        string path = TestBundles.Require("darkhorrorgames.com__games__fingerbones.unity3d");

        var stdout = new StringWriter();
        var stderr = new StringWriter();
        int exit = CliApp.Run(new[] { "run-headless", path, "--frames", "60", "--json" }, stdout, stderr);
        Assert.Equal(0, exit);

        using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
        JsonElement report = doc.RootElement.GetProperty("Report");
        Assert.Equal(60, report.GetProperty("FramesCompleted").GetInt32());

        // No exception bucket may come from the CharacterController work itself.
        foreach (JsonElement bucket in report.GetProperty("Exceptions").EnumerateArray())
        {
            string text = (bucket.TryGetProperty("ExceptionType", out JsonElement t) ? t.GetString() : null) + " "
                        + (bucket.TryGetProperty("Message", out JsonElement m) ? m.GetString() : null) + " "
                        + (bucket.TryGetProperty("BehaviourType", out JsonElement b) ? b.GetString() : null);
            Assert.DoesNotContain("CharacterController", text);
            Assert.DoesNotContain("ControllerColliderHit", text);
        }

        // And the total must stay exactly at the measured base, with no slack to hide in.
        Assert.Equal(BaselineExceptionTotal, report.GetProperty("ExceptionTotal").GetInt32());
    }
}
