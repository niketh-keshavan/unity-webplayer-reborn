using System;
using System.Collections.Generic;
using Uwp.Backend.SilkGL.Gui;
using UnityEngine;
using Xunit;

namespace Uwp.Backend.SilkGL.Tests
{
    /// <summary>
    /// GUITexture placement and tint through the frame pass (#185): the Blurst splash logos have a zero pixel inset
    /// and get their size from the transform scale, and their 0.5 grey colour is the neutral tint.
    /// </summary>
    [Collection("UnityEngineScene")]
    public class GuiTextureDrawTests
    {
        private sealed class Recorder : IGuiBackend
        {
            public readonly List<(Rect Rect, Color Tint, string Name)> Textures = new List<(Rect, Color, string)>();

            public void FillRect(Rect rect, Color color, Texture texture) { }
            public void DrawTexture(Rect rect, Texture texture, Color tint) => Textures.Add((rect, tint, texture?.name));
            public void DrawText(Rect rect, string text, Font font, int fontSize, FontStyle fontStyle,
                                 TextAnchor anchor, Color color, bool wordWrap) { }
            public Vector2 MeasureText(string text, Font font, int fontSize, FontStyle fontStyle) => Vector2.zero;
            public void SetClip(Rect? clip) { }
        }

        private static (Rect Rect, Color Tint) DrawOne(Vector3 position, Vector3 scale, Rect inset, Color color)
        {
            Screen.SetSize(800, 600);
            var go = new GameObject("gui-texture-under-test");
            try
            {
                go.transform.position = position;
                go.transform.localScale = scale;
                GUITexture gt = go.AddComponent<GUITexture>();
                gt.texture = new Texture2D(4, 4) { name = "probe-texture" };
                gt.pixelInset = inset;
                gt.color = color;

                var backend = new Recorder();
                using var pass = new GuiFramePass((Action)null, clearCameras: false);
                pass.DrawWithBackend(backend, 600f);
                (Rect rect, Color tint, _) = Assert.Single(backend.Textures, t => t.Name == "probe-texture");
                return (rect, tint);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Fact]
        public void ScaleIsAFractionOfTheScreenCentredOnThePosition()
        {
            // Full-screen fader: scale (1, 1) at the centre, no inset.
            (Rect full, _) = DrawOne(new Vector3(0.5f, 0.5f, 0f), Vector3.one, new Rect(0f, 0f, 0f, 0f), Color.gray);
            Assert.Equal(new Rect(0f, 0f, 800f, 600f), full);

            // Scale and inset add: a quarter-screen box grown by a 10 px inset on each side.
            (Rect grown, _) = DrawOne(new Vector3(0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 1f),
                                      new Rect(-10f, -10f, 20f, 20f), Color.gray);
            Assert.Equal(new Rect(190f, 140f, 420f, 320f), grown);
        }

        [Fact]
        public void LogoSetupWithZeroScaleUsesTheInsetOnly()
        {
            // Unity's GUITexture menu item: scale 0, inset = texture size centred on the position.
            (Rect logo, _) = DrawOne(new Vector3(0.25f, 0.75f, 0f), new Vector3(0f, 0f, 1f),
                                     new Rect(-64f, -32f, 128f, 64f), Color.gray);
            // Bottom-left (136, 418) size 128x64 becomes top-left y = 600 - 418 - 64 = 118.
            Assert.Equal(new Rect(136f, 118f, 128f, 64f), logo);
        }

        [Fact]
        public void ColourIsDoubledSoHalfGreyIsNeutral()
        {
            (_, Color neutral) = DrawOne(new Vector3(0.5f, 0.5f, 0f), Vector3.zero, new Rect(0f, 0f, 8f, 8f),
                                          new Color(0.5f, 0.5f, 0.5f, 0.5f));
            Assert.Equal(new Color(1f, 1f, 1f, 1f), neutral);

            (_, Color faded) = DrawOne(new Vector3(0.5f, 0.5f, 0f), Vector3.zero, new Rect(0f, 0f, 8f, 8f),
                                        new Color(0.25f, 0.5f, 1f, 0.8f));
            Assert.Equal(new Color(0.5f, 1f, 2f, 1f), faded);
        }

        [Fact]
        public void NewGuiTextureDefaultsToNeutralGrey()
        {
            var go = new GameObject("gui-texture-default");
            try
            {
                Assert.Equal(new Color(0.5f, 0.5f, 0.5f, 0.5f), go.AddComponent<GUITexture>().color);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
