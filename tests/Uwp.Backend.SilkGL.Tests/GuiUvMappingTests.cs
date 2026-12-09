using Uwp.Backend.SilkGL.Gui;
using Xunit;

namespace Uwp.Backend.SilkGL.Tests
{
    /// <summary>Issue #179: Graphics.DrawTexture source rects (bottom-left UV) map onto the GUI quad convention.</summary>
    public class GuiUvMappingTests
    {
        [Fact]
        public void FromTextureRect_WholeTexture_MatchesFullConvention()
        {
            GuiUv uv = GuiUv.FromTextureRect(0f, 0f, 1f, 1f);
            Assert.Equal(GuiUv.Full.U0, uv.U0);
            Assert.Equal(GuiUv.Full.V0, uv.V0);
            Assert.Equal(GuiUv.Full.U1, uv.U1);
            Assert.Equal(GuiUv.Full.V1, uv.V1);
        }

        [Fact]
        public void FromTextureRect_SubRegion_TopEdgeSamplesRegionTop()
        {
            // Lower-left quarter of the texture: v in [0, 0.5]. The screen top edge (V0) must sample v = 0.5.
            GuiUv uv = GuiUv.FromTextureRect(0f, 0f, 0.5f, 0.5f);
            Assert.Equal(0.5f, uv.V0, 5);
            Assert.Equal(0f, uv.V1, 5);
            Assert.Equal(0f, uv.U0, 5);
            Assert.Equal(0.5f, uv.U1, 5);
        }
    }
}
