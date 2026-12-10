using System;
using System.Collections.Generic;
using System.Linq;
using Uwp.Backend.SilkGL.Assets;
using Uwp.Backend.SilkGL.Gui;
using Uwp.Runtime.Player;
using UnityEngine;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Uwp.Backend.SilkGL.Tests
{
    public class GuiFramePassTests
    {
        private sealed class RecordingBackend : IGuiBackend
        {
            public readonly List<string> Events = new List<string>();
            public readonly List<Texture> FilledTextures = new List<Texture>();
            public readonly List<Rect?> Clips = new List<Rect?>();

            public void FillRect(Rect rect, Color color, Texture texture)
            {
                Events.Add("fill");
                FilledTextures.Add(texture);
            }

            public void DrawTexture(Rect rect, Texture texture, Color tint)
            {
                Events.Add("tex:" + texture?.name);
            }

            public void DrawText(Rect rect, string text, Font font, int fontSize, FontStyle fontStyle,
                                 TextAnchor anchor, Color color, bool wordWrap)
            {
                Events.Add("text:" + text);
            }

            public Vector2 MeasureText(string text, Font font, int fontSize, FontStyle fontStyle)
            {
                return FixedAdvanceFontMetrics.Measure(text, fontSize);
            }

            public void SetClip(Rect? clip)
            {
                Clips.Add(clip);
            }
        }

        private sealed class CountingOnGuiBehaviour : MonoBehaviour
        {
            public int RepaintCount;
            public int LayoutCount;

            private void OnGUI()
            {
                if (Event.current.type == EventType.Repaint) RepaintCount++;
                if (Event.current.type == EventType.Layout) LayoutCount++;
            }
        }

        private sealed class SingleSceneLoader : ISceneLoader
        {
            private readonly Func<LoadedScene> _factory;
            public SingleSceneLoader(Func<LoadedScene> factory) => _factory = factory;
            public int LevelCount => 1;
            public LoadedScene LoadLevel(int index) => _factory();
        }

        [Fact]
        public void DepthOrderIsAscendingAndStable()
        {
            var items = new[] { ("a", 2f), ("b", 0f), ("c", 2f), ("d", -1f) };
            var ordered = GuiFramePass.OrderByDepth(items, i => i.Item2).Select(i => i.Item1).ToArray();
            Assert.Equal(new[] { "d", "b", "a", "c" }, ordered);
        }

        [Fact]
        public void BottomLeftScreenRectBecomesTopLeftImguiRect()
        {
            // Screen height 100: a rect with bottom y = 10 and height 20 spans 10..30 from the bottom,
            // i.e. 70..90 from the top.
            Rect r = GuiFramePass.ToTopLeftOrigin(new Rect(5f, 10f, 40f, 20f), 100f);
            Assert.Equal(5f, r.x);
            Assert.Equal(70f, r.y);
            Assert.Equal(40f, r.width);
            Assert.Equal(20f, r.height);
        }

        [Fact]
        public void EqualDepthGuiTextAndGuiTexturePreserveSceneOrder()
        {
            Screen.SetSize(200, 100);
            var textGo = new GameObject("textFirst");
            var texGo = new GameObject("texSecond");
            try
            {
                var gt = textGo.AddComponent<GUIText>();
                gt.text = "<b>hello</b>";
                gt.richText = true;
                textGo.transform.position = new Vector3(0.5f, 0.5f, 1f);

                var gtex = texGo.AddComponent<GUITexture>();
                var tex = new Texture2D(4, 4) { name = "badge" };
                gtex.texture = tex;
                gtex.pixelInset = new Rect(0, 0, 10, 10);
                texGo.transform.position = new Vector3(0.5f, 0.5f, 1f);

                var backend = new RecordingBackend();
                using var pass = new GuiFramePass((Action)null, clearCameras: false);
                pass.DrawWithBackend(backend, 100f);

                int textIdx = backend.Events.IndexOf("text:hello");
                int texIdx = backend.Events.IndexOf("tex:badge");
                Assert.True(textIdx >= 0 && texIdx >= 0, "Both GUIText and GUITexture should draw");
                Assert.True(textIdx < texIdx, "GUIText created first at equal depth must draw before GUITexture");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(textGo);
                UnityEngine.Object.DestroyImmediate(texGo);
            }
        }

        [Fact]
        public void BeginGroupAppliesIntersectedClipAndBoxUsesDefaultAsset()
        {
            GuiState.Skin = null;
            var backend = new RecordingBackend();
            using var pass = new GuiFramePass(() =>
            {
                GUI.BeginGroup(new Rect(10f, 20f, 100f, 80f));
                GUI.BeginGroup(new Rect(50f, 40f, 100f, 80f));
                GUI.Box(new Rect(0f, 0f, 20f, 20f), "B");
                GUI.EndGroup();
                GUI.EndGroup();
            }, clearCameras: false);

            pass.DrawWithBackend(backend, 200f);

            // Outer clip: (10, 20, 100, 80). Inner rect: (60, 60, 100, 80). Intersected: (60, 60, 50, 40).
            Assert.Contains(new Rect(10f, 20f, 100f, 80f), backend.Clips);
            Assert.Contains(new Rect(60f, 60f, 50f, 40f), backend.Clips);
            Assert.Null(backend.Clips.Last());

            // Default box skin background should be the bundled 8x8 gui_box texture.
            Assert.NotEmpty(backend.FilledTextures);
            Assert.NotNull(backend.FilledTextures[0]);
            Assert.Equal(8, backend.FilledTextures[0].width);
            Assert.Equal(8, backend.FilledTextures[0].height);
        }

        [Fact]
        public void CallbackExceptionStillRestoresHooksAndEndsFrame()
        {
            IGuiBackend before = RenderHooks.Gui;
            bool ended = false;
            var backend = new RecordingBackend();
            using var pass = new GuiFramePass(() => throw new InvalidOperationException("boom"), clearCameras: false);

            Assert.Throws<InvalidOperationException>(() =>
                pass.DrawWithBackend(backend, 100f, onEndFrame: () => ended = true));

            Assert.Same(before, RenderHooks.Gui);
            Assert.True(ended);
        }

        private sealed class ExitGuiOnLayoutBehaviour : MonoBehaviour
        {
            public int LayoutCalls;
            public int RepaintCalls;

            private void OnGUI()
            {
                if (Event.current.type == EventType.Layout)
                {
                    LayoutCalls++;
                    GUIUtility.ExitGUI();
                }
                if (Event.current.type == EventType.Repaint) RepaintCalls++;
            }
        }

        private sealed class ThrowOnGuiBehaviour : MonoBehaviour
        {
            private void OnGUI() => throw new InvalidOperationException("ordinary OnGUI failure");
        }

        [Fact]
        public void WindowedPlayerLoop_ExitGUIStopsRemainingPassesWithoutRecordingFault()
        {
            var go = new GameObject("exitGuiHost");
            try
            {
                var probe = go.AddComponent<ExitGuiOnLayoutBehaviour>();
                var loader = new SingleSceneLoader(() => new LoadedScene(
                    FileName: "test",
                    RootObjects: new[] { go },
                    Behaviours: new MonoBehaviour[] { probe },
                    Warnings: Array.Empty<string>()));
                var loop = new PlayerLoop();
                loop.DeferImguiToRenderer();
                loop.Boot(loader, 0);
                loop.Step();

                using var pass = new GuiFramePass(loop, clearCameras: false);
                pass.DrawWithBackend(new RecordingBackend(), 100f);

                Assert.Equal(1, probe.LayoutCalls);
                Assert.Equal(0, probe.RepaintCalls);
                Assert.Equal(0, loop.Report().ExceptionTotal);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Fact]
        public void WindowedPlayerLoop_OrdinaryOnGUIExceptionIsStillRecorded()
        {
            var go = new GameObject("throwGuiHost");
            try
            {
                var probe = go.AddComponent<ThrowOnGuiBehaviour>();
                var loader = new SingleSceneLoader(() => new LoadedScene(
                    FileName: "test",
                    RootObjects: new[] { go },
                    Behaviours: new MonoBehaviour[] { probe },
                    Warnings: Array.Empty<string>()));
                var loop = new PlayerLoop();
                loop.DeferImguiToRenderer();
                loop.Boot(loader, 0);
                loop.Step();

                using var pass = new GuiFramePass(loop, clearCameras: false);
                pass.DrawWithBackend(new RecordingBackend(), 100f);

                Assert.True(loop.Report().ExceptionTotal > 0);
                Assert.Contains(loop.Report().Exceptions, ex => ex.Message == "ordinary OnGUI failure");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Fact]
        public void DeferredImguiPreventsDoubleInvocationWithPlayerLoop()
        {
            CountingOnGuiBehaviour probe = null;
            var loader = new SingleSceneLoader(() =>
            {
                var go = new GameObject("guiHost");
                probe = go.AddComponent<CountingOnGuiBehaviour>();
                return new LoadedScene(
                    FileName: "test",
                    RootObjects: new[] { go },
                    Behaviours: new MonoBehaviour[] { probe },
                    Warnings: Array.Empty<string>());
            });

            var loop = new PlayerLoop(new PlayerOptions());
            loop.DeferImguiToRenderer();
            loop.Boot(loader);
            loop.Step();

            // Step() alone must not have run OnGUI once IMGUI is deferred to the renderer.
            Assert.Equal(0, probe.RepaintCount);

            var backend = new RecordingBackend();
            using var pass = new GuiFramePass(loop, clearCameras: false);
            pass.DrawWithBackend(backend, 600f);

            // GuiFramePass runs OnGUI exactly once for the frame.
            Assert.Equal(1, probe.LayoutCount);
            Assert.Equal(1, probe.RepaintCount);
        }

        [Fact]
        public void CameraClearPlansRespectFlagsDepthViewportAndTargetTexture()
        {
            var goA = new GameObject("camA");
            var goB = new GameObject("camB");
            var goC = new GameObject("camC");
            var goD = new GameObject("camD");
            try
            {
                var camDepth = goA.AddComponent<Camera>();
                camDepth.depth = 1f;
                camDepth.clearFlags = CameraClearFlags.Depth;
                camDepth.rect = new Rect(0.5f, 0f, 0.5f, 0.5f);

                var camColor = goB.AddComponent<Camera>();
                camColor.depth = 0f;
                camColor.clearFlags = CameraClearFlags.SolidColor;
                camColor.backgroundColor = new Color(0.2f, 0.3f, 0.4f, 1f);

                var camNothing = goC.AddComponent<Camera>();
                camNothing.depth = 2f;
                camNothing.clearFlags = CameraClearFlags.Nothing;

                var camOffscreen = goD.AddComponent<Camera>();
                camOffscreen.depth = -1f;
                camOffscreen.clearFlags = CameraClearFlags.Skybox;
                camOffscreen.targetTexture = new RenderTexture(64, 64, 16);

                var plans = GuiFramePass.BuildCameraClearPlans(
                    new[] { camDepth, camColor, camNothing, camOffscreen }, 200, 100);

                Assert.Equal(2, plans.Count);
                // First: camColor (depth 0), full viewport, color + depth
                Assert.True(plans[0].ClearColor);
                Assert.True(plans[0].ClearDepth);
                Assert.False(plans[0].UseScissor);
                Assert.Equal(camColor.backgroundColor, plans[0].Color);

                // Second: camDepth (depth 1), sub-viewport scissor, depth only
                Assert.False(plans[1].ClearColor);
                Assert.True(plans[1].ClearDepth);
                Assert.True(plans[1].UseScissor);
                Assert.Equal(100, plans[1].ScissorX);
                Assert.Equal(0, plans[1].ScissorY);
                Assert.Equal(100, plans[1].ScissorWidth);
                Assert.Equal(50, plans[1].ScissorHeight);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(goA);
                UnityEngine.Object.DestroyImmediate(goB);
                UnityEngine.Object.DestroyImmediate(goC);
                UnityEngine.Object.DestroyImmediate(goD);
            }
        }
    }
}
