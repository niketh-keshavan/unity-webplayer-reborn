// Level layout detection: bundles without mainData/levelN must either boot through a documented rule or fail
// with a message that says what the bundle actually contains. Issue #68.
using System;
using System.Collections.Generic;
using Uwp.Runtime.Player;
using Xunit;

namespace Uwp.Formats.Tests
{
    public class LevelLayoutTests
    {
        private static byte[] SampleSerializedFile() =>
            SerializedFileBuilder.Build(SerializedSpec.Standard(17, bigEndian: true, trees: true));

        private static SceneLoader Open(int declaredLevelCount, params (string Name, byte[] Data)[] entries) =>
            new SceneLoader(entries, alc: null, new StubHydrator(), log: null, declaredLevelCount);

        private static byte[] MzHeader() => new byte[] { (byte)'M', (byte)'Z', 0, 0 };

        [Fact]
        public void AssetOnlyBundle_ReportsThatItHasNoMainData()
        {
            SceneLoader loader = Open(0, ("Assembly-CSharp.dll", MzHeader()));

            Assert.Equal(0, loader.LevelCount);
            Assert.Contains("asset-only", loader.LevelLayout);
        }

        [Fact]
        public void UnreadableMainData_ReportsTheParseFailure()
        {
            SceneLoader loader = Open(0, ("mainData", new byte[64]));

            Assert.Equal(0, loader.LevelCount);
            Assert.Contains("mainData is present but is not a readable SerializedFile", loader.LevelLayout);
        }

        [Fact]
        public void SceneFileNamedAfterTheBuild_IsAcceptedWhenTheHeaderDeclaresOneLevel()
        {
            byte[] scene = SampleSerializedFile();
            SceneLoader loader = Open(1,
                ("BuildPlayer-demo", scene),
                ("BuildPlayer-demo.sharedAssets", SampleSerializedFile()));

            Assert.Equal(1, loader.LevelCount);
            LoadedScene loaded = loader.LoadLevel(0);
            Assert.Equal("BuildPlayer-demo", loaded.FileName);
            Assert.Empty(loaded.RootObjects);
        }

        [Fact]
        public void UnnamedSceneFiles_AreNotAcceptedWhenTheyDisagreeWithTheHeader()
        {
            SceneLoader loader = Open(1,
                ("BuildPlayer-demo", SampleSerializedFile()),
                ("BuildPlayer-demo2", SampleSerializedFile()));

            Assert.Equal(0, loader.LevelCount);
            Assert.Contains("header declares 1", loader.LevelLayout);
        }

        [Fact]
        public void SharedAssetPayloadAlone_IsNotMistakenForALevel()
        {
            SceneLoader loader = Open(1, ("BuildPlayer-demo.sharedAssets", SampleSerializedFile()));

            Assert.Equal(0, loader.LevelCount);
            Assert.Contains("asset-only", loader.LevelLayout);
        }

        [Fact]
        public void NoLevels_BootFailureExplainsTheLayout()
        {
            var loop = new PlayerLoop();
            var loader = new EmptyLevelLoader("no mainData SerializedFile (asset-only bundle)");

            PlayerBootException ex = Assert.Throws<PlayerBootException>(() => loop.Boot(loader));
            Assert.Contains("bundle has no levels", ex.Message);
            Assert.Contains("asset-only", ex.Message);
        }

        private sealed class EmptyLevelLoader : ISceneLoader, ISceneLoaderLevelInfo
        {
            public EmptyLevelLoader(string layout) => LevelLayout = layout;

            public int LevelCount => 0;

            public string LevelLayout { get; }

            public LoadedScene LoadLevel(int index) => throw new InvalidOperationException("no levels");
        }
    }
}
