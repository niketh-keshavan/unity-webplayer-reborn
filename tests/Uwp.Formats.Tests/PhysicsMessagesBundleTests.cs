// Real-bundle check for OnCollision*/OnTrigger* dispatch (#44 part 2).
// psycop's Assembly-CSharp defines OnTriggerEnter and OnCollisionEnter. Skipped when testdata/ is absent.
using System.IO;
using System.Text.Json;
using Uwp.Cli;
using Xunit;

namespace Uwp.Formats.Tests
{
    [Collection("PlayerLoop")]
    public class PhysicsMessagesBundleTests
    {
        private const string Bundle = "cdn.nitrome.com__jam__games__collection__psycop__assets__psycop-game.unity3d";

        [SkippableFact]
        public void RunHeadless_PhysicsMessageBundle_RunsWithoutNewExceptions()
        {
            string path = TestBundles.Require(Bundle);
            var stdout = new StringWriter();
            var stderr = new StringWriter();

            int exit = CliApp.Run(new[] { "run-headless", path, "--frames", "60", "--json" }, stdout, stderr);

            Assert.True(exit == 0, "stderr: " + stderr);
            using JsonDocument doc = JsonDocument.Parse(stdout.ToString());
            JsonElement report = doc.RootElement.GetProperty("Report");
            Assert.Equal(60, report.GetProperty("FramesCompleted").GetInt32());
            // Baseline on main for this bundle: ExceptionTotal 0.
            Assert.Equal(0, report.GetProperty("ExceptionTotal").GetInt32());
            // Dispatch must not be a silent no-op: psycop's Assembly-CSharp defines OnTriggerEnter
            // and OnCollisionEnter, so at least one handler must have run. The count is exposed
            // through the report (PhysicsCallbacks, from the dispatcher's invocation counter).
            long callbacks = report.GetProperty("PhysicsCallbacks").GetInt64();
            Assert.True(callbacks > 0, $"expected at least one dispatched physics handler, got {callbacks}");
        }
    }
}
