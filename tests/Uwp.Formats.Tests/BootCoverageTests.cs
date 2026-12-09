// Real-bundle boot coverage for issue #68: bundles that failed on missing shim types, and bundles whose level
// layout is non-standard. Each case is skipped when testdata/ is absent.
using System.IO;
using Uwp.Cli;
using Xunit;

namespace Uwp.Formats.Tests
{
    [Collection("PlayerLoop")]
    public class BootCoverageTests
    {
        private static (int Exit, string Out, string Err) Run(string bundle, int frames)
        {
            string path = TestBundles.Require(bundle);
            var stdout = new StringWriter();
            var stderr = new StringWriter();
            int exit = CliApp.Run(new[] { "run-headless", path, "--frames", frames.ToString() }, stdout, stderr);
            return (exit, stdout.ToString(), stderr.ToString());
        }

        [SkippableTheory]
        // One representative bundle per shim type that used to fail at boot (issue #68 breakdown).
        [InlineData("darkhorrorgames.com__games__dark-deception.unity3d")]                              // CharacterInfo
        [InlineData("www8.agame.com__mirror__unity__Highway_rally__highwayrallywebA10_2.unity3d")]       // WheelFrictionCurve
        [InlineData("www.kongregate.com__soccerphysics.unity3d")]                                       // TransparencySortMode
        [InlineData("local.unity__tugthetable__tug_the_table.unity3d")]                                 // JointLimits
        [InlineData("sda.4399.com__4399swf__upload_swf__ftp16__gamehwq__20150522__06__game.unity3d")]   // ParticleSystem.Particle
        public void RunHeadless_BootsBundlesThatUsedToMissShimTypes(string bundle)
        {
            (int exit, string output, string error) = Run(bundle, frames: 1);

            Assert.True(exit == 0, "stderr: " + error);
            Assert.Contains("1/1 completed", output);
        }

        [SkippableFact]
        public void SingleSceneBuild_WithoutMainData_BootsTheSceneFile()
        {
            (int exit, string output, string error) = Run(
                "i.cdn.turner.com__toon__games__dragons__wild-skies__assets__village.unity3d", frames: 1);

            Assert.True(exit == 0, "stderr: " + error);
            Assert.Contains("'BuildPlayer-village' of 1", output);
        }

        [SkippableTheory]
        // Legacy Unity 2.x bundles (v5 and v7) that used to fail mainData parsing before issues #86 and #93.
        [InlineData("unity3d.com__gallery__live-demos__players__shadows.unity3d")]
        [InlineData("ht.cdn.turner.com__ff__big__beta-20111013__main.unity3d")]
        public void LegacyUnity2Bundles_BootMainData(string bundle)
        {
            (int exit, string output, string error) = Run(bundle, frames: 1);

            Assert.True(exit == 0, "stderr: " + error);
            Assert.Contains("1/1 completed", output);
        }
    }
}
