// Issue #179: IMGUI members the shim lacked (GUI.Box/DrawTexture/TextArea/BringWindowToFront, GUILayout.BeginArea/Window,
// Graphics.DrawTexture, GUIStyle.none, Rect edge shorthands). Covers overload binding, scale-mode and 9-slice math,
// Repaint-only drawing, multi-line editing, and layout regions.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Xunit;

namespace UnityEngine.Tests
{
    public sealed class GuiMembersTests : IDisposable
    {
        private readonly IGuiBackend _previousGui;
        private readonly GUISkin _previousSkin;

        public GuiMembersTests()
        {
            Screen.SetSize(800, 600);
            _previousGui = RenderHooks.Gui;
            _previousSkin = GUI.skin;
            GUI.skin = new GUISkin();
        }

        public void Dispose()
        {
            RenderHooks.Gui = _previousGui;
            GUI.skin = _previousSkin;
        }

        private sealed class RecordingGui : IGuiBackend
        {
            public readonly List<Rect> Filled = new List<Rect>();
            public readonly List<Rect> Textures = new List<Rect>();
            public readonly List<Rect> TextureUvs = new List<Rect>();
            public readonly List<string> Text = new List<string>();

            public void FillRect(Rect rect, Color color, Texture texture) { Filled.Add(rect); }
            public void DrawTexture(Rect rect, Texture texture, Color tint) { Textures.Add(rect); }
            public void DrawTextureUv(Rect rect, Texture texture, Rect uv, Color tint)
            {
                Textures.Add(rect);
                TextureUvs.Add(uv);
            }
            public void DrawText(Rect rect, string text, Font font, int fontSize, FontStyle fontStyle,
                                 TextAnchor anchor, Color color, bool wordWrap)
            {
                Text.Add(text);
            }
            public Vector2 MeasureText(string text, Font font, int fontSize, FontStyle fontStyle)
            {
                return FixedAdvanceFontMetrics.Measure(text, fontSize);
            }
            public void SetClip(Rect? clip) { }
        }

        private static Event Key(KeyCode key, char character)
        {
            Event e = new Event(EventType.KeyDown);
            e.keyCode = key;
            e.character = character;
            return e;
        }

        private static Event MouseUpAt(float x, float y)
        {
            Event e = new Event(EventType.MouseUp);
            e.mousePosition = new Vector2(x, y);
            e.button = 0;
            return e;
        }

        private static bool HasMethod(Type owner, string name, params Type[] parameters)
        {
            return owner.GetMethod(name, BindingFlags.Public | BindingFlags.Static, null, parameters, null) != null;
        }

        private static void AssertRect(float x, float y, float w, float h, Rect actual)
        {
            Assert.Equal(x, actual.x, 3);
            Assert.Equal(y, actual.y, 3);
            Assert.Equal(w, actual.width, 3);
            Assert.Equal(h, actual.height, 3);
        }

        // ---- Rect edge shorthands ----

        [Fact]
        public void Rect_EdgeShorthands_ReadEdgesAndResizeOppositeEdge()
        {
            Rect r = new Rect(10f, 20f, 30f, 40f);
            Assert.Equal(10f, r.left);
            Assert.Equal(40f, r.right);
            Assert.Equal(20f, r.top);
            Assert.Equal(60f, r.bottom);

            r.top = 5f;                      // moves yMin, keeps yMax
            Assert.Equal(5f, r.yMin);
            Assert.Equal(60f, r.yMax);
            Assert.Equal(55f, r.height);

            r.right = 100f;                  // moves xMax, keeps xMin
            Assert.Equal(10f, r.xMin);
            Assert.Equal(90f, r.width);
        }

        [Fact]
        public void Rect_EdgeShorthands_ExistOnType()
        {
            Assert.True(typeof(Rect).GetProperty("top") != null);
            Assert.True(typeof(Rect).GetProperty("bottom") != null);
            Assert.True(typeof(Rect).GetProperty("left") != null);
            Assert.True(typeof(Rect).GetProperty("right") != null);
        }

        // ---- GUIStyle.none ----

        [Fact]
        public void GUIStyle_None_IsDecorationFree()
        {
            GUIStyle none = GUIStyle.none;
            Assert.NotNull(none);
            Assert.Null(none.normal.background);
            Assert.Equal(0, none.padding.horizontal);
            Assert.Equal(0, none.padding.vertical);
            Assert.Equal(0, none.fontSize);
            Assert.Equal(FontStyle.Normal, none.fontStyle);
            Assert.Equal(TextAnchor.UpperLeft, none.alignment);
        }

        [Fact]
        public void GUIStyle_None_ReturnsIndependentInstances()
        {
            GUIStyle first = GUIStyle.none;
            first.padding.left = 9;
            first.normal.background = new Texture2D(1, 1);
            GUIStyle second = GUIStyle.none;
            Assert.NotSame(first, second);
            Assert.Equal(0, second.padding.left);
            Assert.Null(second.normal.background);
        }

        // ---- ScaleMode and scale-mode math ----

        [Fact]
        public void ScaleMode_ValuesMatchUnityNumbering()
        {
            Assert.Equal(0, (int)ScaleMode.StretchToFill);
            Assert.Equal(1, (int)ScaleMode.ScaleAndCrop);
            Assert.Equal(2, (int)ScaleMode.ScaleToFit);
        }

        [Fact]
        public void FitScaleMode_StretchToFill_FillsAreaWithFullUv()
        {
            TexturePatch p = GuiTextureMath.FitScaleMode(new Rect(10, 20, 100, 50), 2f, ScaleMode.StretchToFill);
            AssertRect(10, 20, 100, 50, p.Screen);
            AssertRect(0, 0, 1, 1, p.Uv);
        }

        [Fact]
        public void FitScaleMode_ScaleToFit_WideImageLeavesBands()
        {
            // 100x100 area, 2:1 image: full width, height 50, centred vertically.
            TexturePatch p = GuiTextureMath.FitScaleMode(new Rect(0, 0, 100, 100), 2f, ScaleMode.ScaleToFit);
            AssertRect(0, 25, 100, 50, p.Screen);
            AssertRect(0, 0, 1, 1, p.Uv);
        }

        [Fact]
        public void FitScaleMode_ScaleToFit_TallImageLeavesSides()
        {
            // 1:2 image: full height 100, width 50, centred horizontally.
            TexturePatch p = GuiTextureMath.FitScaleMode(new Rect(0, 0, 100, 100), 0.5f, ScaleMode.ScaleToFit);
            AssertRect(25, 0, 50, 100, p.Screen);
        }

        [Fact]
        public void FitScaleMode_ScaleAndCrop_WideImageCropsSidesEvenly()
        {
            // 2:1 image into a square: the visible part is the middle half of the width.
            TexturePatch p = GuiTextureMath.FitScaleMode(new Rect(0, 0, 100, 100), 2f, ScaleMode.ScaleAndCrop);
            AssertRect(0, 0, 100, 100, p.Screen);
            AssertRect(0.25f, 0f, 0.5f, 1f, p.Uv);
        }

        [Fact]
        public void FitScaleMode_ScaleAndCrop_TallImageCropsTopAndBottom()
        {
            TexturePatch p = GuiTextureMath.FitScaleMode(new Rect(0, 0, 100, 100), 0.5f, ScaleMode.ScaleAndCrop);
            AssertRect(0, 0, 100, 100, p.Screen);
            AssertRect(0f, 0.25f, 1f, 0.5f, p.Uv);
        }

        [Fact]
        public void FitScaleMode_NonPositiveAspect_Stretches()
        {
            TexturePatch p = GuiTextureMath.FitScaleMode(new Rect(0, 0, 40, 20), 0f, ScaleMode.ScaleToFit);
            AssertRect(0, 0, 40, 20, p.Screen);
        }

        // ---- 9-slice math ----

        [Fact]
        public void Slice9_ZeroBorders_SinglePatchCoveringSource()
        {
            var patches = GuiTextureMath.Slice9(new Rect(5, 6, 200, 100), new Rect(0, 0, 1, 1), 64, 64, 0, 0, 0, 0);
            Assert.Single(patches);
            AssertRect(5, 6, 200, 100, patches[0].Screen);
            AssertRect(0, 0, 1, 1, patches[0].Uv);
        }

        [Fact]
        public void Slice9_TenTexelBorders_ProducesNineCornersEdgesAndCentre()
        {
            // 100-texel texture, 10-texel borders on every side, drawn at 200x200.
            var patches = GuiTextureMath.Slice9(new Rect(0, 0, 200, 200), new Rect(0, 0, 1, 1), 100, 100, 10, 10, 10, 10);
            Assert.Equal(9, patches.Count);

            // Top-left corner: screen (0,0,10,10); uv at the top-left of the texture (v in [0.9, 1]).
            TexturePatch topLeft = patches.Single(p => p.Screen.x == 0 && p.Screen.y == 0);
            AssertRect(0, 0, 10, 10, topLeft.Screen);
            AssertRect(0f, 0.9f, 0.1f, 0.1f, topLeft.Uv);

            // Bottom-right corner: screen (190,190,10,10); uv (0.9,0,0.1,0.1).
            TexturePatch bottomRight = patches.Single(p => p.Screen.x == 190 && p.Screen.y == 190);
            AssertRect(190, 190, 10, 10, bottomRight.Screen);
            AssertRect(0.9f, 0f, 0.1f, 0.1f, bottomRight.Uv);

            // Centre stretches to fill the middle; its uv is the inner 80%.
            TexturePatch centre = patches.Single(p => p.Screen.x == 10 && p.Screen.y == 10);
            AssertRect(10, 10, 180, 180, centre.Screen);
            AssertRect(0.1f, 0.1f, 0.8f, 0.8f, centre.Uv);
        }

        [Fact]
        public void Slice9_BordersLargerThanRect_ClampWithoutOverlap()
        {
            var patches = GuiTextureMath.Slice9(new Rect(0, 0, 10, 10), new Rect(0, 0, 1, 1), 100, 100, 20, 20, 20, 20);
            Assert.NotEmpty(patches);
            foreach (TexturePatch p in patches)
            {
                Assert.True(p.Screen.width > 0f && p.Screen.height > 0f);
                Assert.True(p.Screen.x >= 0f && p.Screen.xMax <= 10f + 1e-4f);
                Assert.True(p.Screen.y >= 0f && p.Screen.yMax <= 10f + 1e-4f);
            }
            // The clamped corners cover the whole 10x10 rect exactly once.
            float area = patches.Sum(p => p.Screen.width * p.Screen.height);
            Assert.Equal(100f, area, 3);
        }

        // ---- overload binding by reflection signature ----

        [Fact]
        public void GUI_BoxOverloads_Bind()
        {
            Assert.True(HasMethod(typeof(GUI), "Box", typeof(Rect), typeof(string)));
            Assert.True(HasMethod(typeof(GUI), "Box", typeof(Rect), typeof(Texture)));
            Assert.True(HasMethod(typeof(GUI), "Box", typeof(Rect), typeof(GUIContent)));
            Assert.True(HasMethod(typeof(GUI), "Box", typeof(Rect), typeof(string), typeof(GUIStyle)));
            Assert.True(HasMethod(typeof(GUI), "Box", typeof(Rect), typeof(Texture), typeof(GUIStyle)));
            Assert.True(HasMethod(typeof(GUI), "Box", typeof(Rect), typeof(GUIContent), typeof(GUIStyle)));
        }

        [Fact]
        public void GUI_DrawTextureAndWindowOverloads_Bind()
        {
            Assert.True(HasMethod(typeof(GUI), "DrawTexture", typeof(Rect), typeof(Texture), typeof(ScaleMode)));
            Assert.True(HasMethod(typeof(GUI), "DrawTexture", typeof(Rect), typeof(Texture), typeof(ScaleMode), typeof(bool)));
            Assert.True(HasMethod(typeof(GUI), "DrawTexture", typeof(Rect), typeof(Texture), typeof(ScaleMode), typeof(bool), typeof(float)));
            Assert.True(HasMethod(typeof(GUI), "DrawTexture", typeof(Rect), typeof(Texture), typeof(ScaleMode), typeof(bool), typeof(float),
                                  typeof(Color), typeof(float), typeof(float)));
            Assert.True(HasMethod(typeof(GUI), "DrawTexture", typeof(Rect), typeof(Texture), typeof(ScaleMode), typeof(bool), typeof(float),
                                  typeof(Color), typeof(Vector4), typeof(Vector4)));
            Assert.True(HasMethod(typeof(GUI), "BringWindowToFront", typeof(int)));
            Assert.True(HasMethod(typeof(GUI), "TextArea", typeof(Rect), typeof(string)));
            Assert.True(HasMethod(typeof(GUI), "TextArea", typeof(Rect), typeof(string), typeof(int)));
            Assert.True(HasMethod(typeof(GUI), "TextArea", typeof(Rect), typeof(string), typeof(GUIStyle)));
            Assert.True(HasMethod(typeof(GUI), "TextArea", typeof(Rect), typeof(string), typeof(int), typeof(GUIStyle)));
        }

        [Fact]
        public void GUILayout_BeginAreaAndWindowOverloads_Bind()
        {
            Assert.True(HasMethod(typeof(GUILayout), "BeginArea", typeof(Rect)));
            Assert.True(HasMethod(typeof(GUILayout), "BeginArea", typeof(Rect), typeof(GUIStyle)));
            Assert.True(HasMethod(typeof(GUILayout), "BeginArea", typeof(Rect), typeof(string), typeof(GUIStyle)));
            Assert.True(HasMethod(typeof(GUILayout), "BeginArea", typeof(Rect), typeof(Texture)));
            Assert.True(HasMethod(typeof(GUILayout), "BeginArea", typeof(Rect), typeof(Texture), typeof(GUIStyle)));
            Assert.True(HasMethod(typeof(GUILayout), "BeginArea", typeof(Rect), typeof(GUIContent), typeof(GUIStyle)));

            // Bundle signature: Window(Int32, Rect, WindowFunction, String, GUILayoutOption[]).
            Assert.True(HasMethod(typeof(GUILayout), "Window", typeof(int), typeof(Rect), typeof(GUI.WindowFunction),
                                  typeof(string), typeof(GUILayoutOption[])));
            Assert.True(HasMethod(typeof(GUILayout), "Window", typeof(int), typeof(Rect), typeof(GUI.WindowFunction),
                                  typeof(Texture), typeof(GUILayoutOption[])));
            Assert.True(HasMethod(typeof(GUILayout), "Window", typeof(int), typeof(Rect), typeof(GUI.WindowFunction),
                                  typeof(GUIContent), typeof(GUILayoutOption[])));
            Assert.True(HasMethod(typeof(GUILayout), "Window", typeof(int), typeof(Rect), typeof(GUI.WindowFunction),
                                  typeof(string), typeof(GUIStyle), typeof(GUILayoutOption[])));
            Assert.True(HasMethod(typeof(GUILayout), "Window", typeof(int), typeof(Rect), typeof(GUI.WindowFunction),
                                  typeof(Texture), typeof(GUIStyle), typeof(GUILayoutOption[])));
            Assert.True(HasMethod(typeof(GUILayout), "Window", typeof(int), typeof(Rect), typeof(GUI.WindowFunction),
                                  typeof(GUIContent), typeof(GUIStyle), typeof(GUILayoutOption[])));
        }

        [Fact]
        public void Graphics_DrawTextureOverloads_BindIncludingBundleSignature()
        {
            // Bundle signature: DrawTexture(Rect, Texture, Rect, Int32, Int32, Int32, Int32).
            Assert.True(HasMethod(typeof(Graphics), "DrawTexture", typeof(Rect), typeof(Texture), typeof(Rect),
                                  typeof(int), typeof(int), typeof(int), typeof(int)));
            Assert.True(HasMethod(typeof(Graphics), "DrawTexture", typeof(Rect), typeof(Texture), typeof(Rect),
                                  typeof(int), typeof(int), typeof(int), typeof(int), typeof(Color)));
            Assert.True(HasMethod(typeof(Graphics), "DrawTexture", typeof(Rect), typeof(Texture), typeof(Rect),
                                  typeof(int), typeof(int), typeof(int), typeof(int), typeof(Color), typeof(Material)));
            Assert.True(HasMethod(typeof(Graphics), "DrawTexture", typeof(Rect), typeof(Texture), typeof(Rect),
                                  typeof(int), typeof(int), typeof(int), typeof(int), typeof(Color), typeof(Material), typeof(int)));
            Assert.True(HasMethod(typeof(Graphics), "DrawTexture", typeof(Rect), typeof(Texture), typeof(Material)));
            Assert.True(HasMethod(typeof(Graphics), "DrawTexture", typeof(Rect), typeof(Texture)));
        }

        // ---- behaviour through the IMGUI pass ----

        [Fact]
        public void GUI_BoxWithTexture_DrawsBackgroundAndImage()
        {
            RecordingGui gui = new RecordingGui();
            RenderHooks.Gui = gui;
            Texture2D image = new Texture2D(2, 2);
            GUIStyle style = new GUIStyle();
            GuiPass.Run(() => GUI.Box(new Rect(0, 0, 50, 40), image, style));

            Assert.Contains(new Rect(0, 0, 50, 40), gui.Filled);   // background from the style
            Assert.Contains(new Rect(0, 0, 50, 40), gui.Textures); // image content
        }

        [Fact]
        public void GUI_DrawTextureScaleToFit_DrawsLetterboxedRect()
        {
            RecordingGui gui = new RecordingGui();
            RenderHooks.Gui = gui;
            Texture2D image = new Texture2D(4, 2); // aspect 2
            GuiPass.Run(() => GUI.DrawTexture(new Rect(0, 0, 100, 100), image, ScaleMode.ScaleToFit));

            Assert.Single(gui.Textures);
            AssertRect(0, 25, 100, 50, gui.Textures[0]);
        }

        [Fact]
        public void GUI_DrawTextureScaleAndCrop_UsesCroppedUv()
        {
            RecordingGui gui = new RecordingGui();
            RenderHooks.Gui = gui;
            Texture2D image = new Texture2D(4, 2);
            GuiPass.Run(() => GUI.DrawTexture(new Rect(0, 0, 100, 100), image, ScaleMode.ScaleAndCrop, true, 0f));

            Assert.Single(gui.TextureUvs);
            AssertRect(0.25f, 0f, 0.5f, 1f, gui.TextureUvs[0]);
        }

        [Fact]
        public void GraphicsDrawTexture_NineSlice_DrawsOncePerRepaintNotPerLayout()
        {
            RecordingGui gui = new RecordingGui();
            RenderHooks.Gui = gui;
            Texture2D image = new Texture2D(100, 100);
            // Layout and Repaint both run OnGUI; only Repaint may record quads (9 slices, not 18).
            GuiPass.Run(() => Graphics.DrawTexture(new Rect(0, 0, 200, 200), image, new Rect(0, 0, 1, 1), 10, 10, 10, 10));
            Assert.Equal(9, gui.Textures.Count);
        }

        [Fact]
        public void GraphicsDrawTexture_NonRepaintEvent_RecordsNothing()
        {
            RecordingGui gui = new RecordingGui();
            RenderHooks.Gui = gui;
            Event previous = Event.current;
            try
            {
                Event.current = new Event(EventType.Layout);
                Graphics.DrawTexture(new Rect(0, 0, 10, 10), new Texture2D(2, 2), new Rect(0, 0, 1, 1), 0, 0, 0, 0);
                Assert.Empty(gui.Textures);
            }
            finally
            {
                Event.current = previous;
            }
        }

        [Fact]
        public void GUILayout_BeginAreaWithStyleBackground_DrawsAreaRect()
        {
            RecordingGui gui = new RecordingGui();
            RenderHooks.Gui = gui;
            GUIStyle style = new GUIStyle { normal = { background = new Texture2D(1, 1) } };
            GuiPass.Run(() =>
            {
                GUILayout.BeginArea(new Rect(30, 40, 200, 100), style);
                GUILayout.EndArea();
            });
            Assert.Contains(new Rect(30, 40, 200, 100), gui.Filled);
        }

        [Fact]
        public void GUILayout_BeginAreaWithoutStyle_DrawsNothing()
        {
            RecordingGui gui = new RecordingGui();
            RenderHooks.Gui = gui;
            GuiPass.Run(() =>
            {
                GUILayout.BeginArea(new Rect(30, 40, 200, 100));
                GUILayout.EndArea();
            });
            Assert.Empty(gui.Filled);
        }

        [Fact]
        public void GUILayout_WindowWithWidthOption_SizesAndCallsFunctionWithId()
        {
            RecordingGui gui = new RecordingGui();
            RenderHooks.Gui = gui;
            List<int> ids = new List<int>();
            Rect returned = default;
            Action draw = () =>
            {
                returned = GUILayout.Window(7, new Rect(100, 50, 300, 200),
                    id => { ids.Add(id); GUILayout.Button("Inside"); },
                    "Title", GUILayout.Width(120f));
            };
            GuiPass.Run(draw);

            AssertRect(100, 50, 120, 200, returned);
            Assert.NotEmpty(ids);
            Assert.All(ids, id => Assert.Equal(7, id));
        }

        [Fact]
        public void GUI_BringWindowToFront_IsAcceptedInsidePass()
        {
            RecordingGui gui = new RecordingGui();
            RenderHooks.Gui = gui;
            GuiPass.Run(() => { GUI.BringWindowToFront(3); GUI.BringWindowToBack(3); GUI.FocusWindow(3); });
            // Accepted and not drawn: no shim-visible output.
            Assert.Empty(gui.Filled);
        }

        [Fact]
        public void GUI_TextArea_InsertsNewlineOnReturnAndRespectsMaxLength()
        {
            RecordingGui gui = new RecordingGui();
            RenderHooks.Gui = gui;
            try
            {
                string value = "x";
                Action draw = () => { value = GUI.TextArea(new Rect(0, 0, 200, 60), value, 4); };

                GuiPass.Inject(MouseUpAt(10, 10));           // focus
                GuiPass.Run(draw);
                GuiPass.Inject(Key(KeyCode.Return, '\n'));
                GuiPass.Run(draw);
                Assert.Equal("x\n", value);

                GuiPass.Inject(Key(KeyCode.A, 'a'));
                GuiPass.Run(draw);
                Assert.Equal("x\na", value);

                GuiPass.Inject(Key(KeyCode.Return, '\n'));   // length 3 -> 4, still within maxLength
                GuiPass.Run(draw);
                Assert.Equal("x\na\n", value);

                GuiPass.Inject(Key(KeyCode.Return, '\n'));   // length 4 reached: ignored
                GuiPass.Run(draw);
                Assert.Equal("x\na\n", value);
            }
            finally
            {
                RenderHooks.Gui = null;
            }
        }

        [Fact]
        public void GUIStyle_ContentOffset_DefaultsToZeroAndShiftsContent()
        {
            GUIStyle style = new GUIStyle();
            Assert.Equal(Vector2.zero, style.contentOffset);
            style.contentOffset = new Vector2(3f, 4f);
            Assert.Equal(new Vector2(3f, 4f), style.contentOffset);
        }

        [Fact]
        public void GUI_RepeatButton_ReportsHeldOncePerFrame()
        {
            RecordingGui gui = new RecordingGui();
            RenderHooks.Gui = gui;
            try
            {
                // Hot control is static shim state; an earlier slider test may have left it set.
                GuiState.HotControl = 0;
                int held = 0;
                Action draw = () => { if (GUI.RepeatButton(new Rect(10, 10, 100, 30), "Hold")) held++; };

                // Layout + repaint of a frame with no input: not held.
                GuiPass.Run(draw);
                Assert.Equal(0, held);

                // Press inside, then the held state is reported once per frame on the repaint pass.
                GuiPass.Inject(new Event(EventType.MouseDown) { mousePosition = new Vector2(20, 20), button = 0 });
                GuiPass.Run(draw);
                Assert.Equal(1, held);
                GuiPass.Run(draw);
                Assert.Equal(2, held);

                // Release: no longer held.
                GuiPass.Inject(MouseUpAt(20, 20));
                GuiPass.Run(draw);
                int before = held;
                GuiPass.Run(draw);
                Assert.Equal(before, held);
            }
            finally
            {
                RenderHooks.Gui = null;
            }
        }

        [Fact]
        public void GUI_TextField_StaysSingleLine()
        {
            RecordingGui gui = new RecordingGui();
            RenderHooks.Gui = gui;
            try
            {
                string value = "ab";
                Action draw = () => { value = GUI.TextField(new Rect(0, 0, 200, 20), value); };
                GuiPass.Inject(MouseUpAt(10, 10));
                GuiPass.Run(draw);
                GuiPass.Inject(Key(KeyCode.Return, '\n'));
                GuiPass.Run(draw);
                Assert.Equal("ab", value);
            }
            finally
            {
                RenderHooks.Gui = null;
            }
        }
    }
}
