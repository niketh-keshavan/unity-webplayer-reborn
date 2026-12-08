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
    // Exception total for this bundle at 60 frames on the pre-M5 base (62d7719). The game still throws
    // in unrelated shim gaps (Mathf.SmoothDamp, Event.KeyboardEvent, CharacterMotor), so this is a ceiling:
    // the CharacterController work must not add exceptions.
    private const int BaselineExceptionTotal = 410;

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
        Assert.True(report.GetProperty("ExceptionTotal").GetInt32() <= BaselineExceptionTotal,
            "CharacterController changes must not add exceptions to this bundle");
    }
}
