using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Silk.NET.Core.Contexts;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;
using Uwp.Backend.SilkGL.Gui;
using Uwp.Backend.SilkGL.Textures;
using UnityEngine;
using Xunit;
using GL = Silk.NET.OpenGL.GL;
using UnityPrimitiveType = UnityEngine.PrimitiveType;

namespace Uwp.Backend.SilkGL.Tests
{
    /// <summary>
    /// The --trace-draws diagnostics (#185). The GL case renders a real frame through GlFrameRenderer with a trace
    /// installed and checks every recorded decision; the others cover the GL-free pieces.
    /// </summary>
    [Collection("UnityEngineScene")]
    public class DrawTraceTests
    {
        private const int Size = 64;

        [Fact]
        public void SkipReasonNamesTheFirstFailingCondition()
        {
            Screen.SetSize(Size, Size);
            var cameraGo = new GameObject("trace-skip-camera");
            var cube = GameObject.CreatePrimitive(UnityPrimitiveType.Cube);
            try
            {
                Camera camera = cameraGo.AddComponent<Camera>();
                Renderer renderer = cube.GetComponent<MeshRenderer>();
                Assert.Null(GlSceneRenderer.SkipReason(camera, renderer));

                cube.layer = 8;
                camera.cullingMask = ~(1 << 8);
                Assert.Equal("layer not in culling mask", GlSceneRenderer.SkipReason(camera, renderer));

                renderer.enabled = false;
                Assert.Equal("renderer disabled", GlSceneRenderer.SkipReason(camera, renderer));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraGo);
                UnityEngine.Object.DestroyImmediate(cube);
            }
        }

        [Fact]
        public void OutsideFrustumNeedsAllCornersBeyondOnePlane()
        {
            Screen.SetSize(Size, Size);
            var cameraGo = new GameObject("trace-frustum-camera");
            try
            {
                Camera camera = cameraGo.AddComponent<Camera>();
                cameraGo.transform.position = new Vector3(0f, 0f, -10f);
                float[] viewProj = SceneMath.ViewProjection(camera);
                var unitBox = new Bounds(Vector3.zero, new Vector3(1f, 1f, 1f));

                float[] inFront = SceneMath.Identity();
                Assert.False(DrawTraceRecorder.OutsideFrustum(unitBox, inFront, viewProj));

                float[] behind = SceneMath.Identity();
                behind[11] = -30f; // translate z: 20 units behind the camera
                Assert.True(DrawTraceRecorder.OutsideFrustum(unitBox, behind, viewProj));

                float[] farLeft = SceneMath.Identity();
                farLeft[3] = -500f;
                Assert.True(DrawTraceRecorder.OutsideFrustum(unitBox, farLeft, viewProj));

                // Straddling the left plane is still visible.
                float[] straddle = SceneMath.Identity();
                straddle[3] = -5.6f;
                Assert.False(DrawTraceRecorder.OutsideFrustum(new Bounds(Vector3.zero, new Vector3(4f, 1f, 1f)), straddle, viewProj));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraGo);
            }
        }

        [Fact]
        public void TraceSerializesToJsonWithCamerasAndGuiRows()
        {
            var trace = new DrawTrace { Frame = 7, ScreenWidth = 960, ScreenHeight = 600 };
            var cam = new CameraTrace { Name = "Main Camera", Enabled = true, Rendered = true, ClearFlags = "Skybox" };
            cam.Skip("inactive");
            cam.Skip("inactive");
            trace.Cameras.Add(cam);
            trace.GuiSource = "GUITexture Logo";
            trace.AddGui("texture", new Rect(1f, 2f, 3f, 4f), null, "none", Color.white);

            using JsonDocument doc = JsonDocument.Parse(trace.ToJson());
            JsonElement root = doc.RootElement;
            Assert.Equal(7, root.GetProperty("Frame").GetInt32());
            JsonElement c = root.GetProperty("Cameras")[0];
            Assert.Equal("Main Camera", c.GetProperty("Name").GetString());
            Assert.Equal(2, c.GetProperty("Skipped").GetProperty("inactive").GetInt32());
            JsonElement g = root.GetProperty("Gui")[0];
            Assert.Equal("GUITexture Logo", g.GetProperty("Source").GetString());
            Assert.Equal(new[] { 1f, 2f, 3f, 4f }, g.GetProperty("Rect").EnumerateArray().Select(e => e.GetSingle()));
            Assert.Equal(1, root.GetProperty("GuiDrawTotal").GetInt32());
            Assert.False(root.TryGetProperty("CurrentCamera", out _));
        }

        /// <summary>
        /// One real frame through GlFrameRenderer with a trace installed: cameras (enabled and disabled), every mesh
        /// renderer's skip reason or draw flags, the GUITexture draw with its screen rect and the white-fallback state.
        /// </summary>
        [SkippableFact]
        public void TracedFrameRecordsCamerasRenderersAndGuiDraws()
        {
            Skip.If(Environment.GetEnvironmentVariable("UWP_GL_SMOKE") != "1", "Set UWP_GL_SMOKE=1.");
            using IWindow window = TryCreateWindow(out string reason);
            Skip.If(window == null, "No GL 3.3 context available: " + reason);
            window.GLContext?.MakeCurrent();
            using GL gl = GL.GetApi(window);
            using var cache = new GlTextureCache(gl);
            var ctx = new GlContext(gl, cache) { FramebufferWidth = Size, FramebufferHeight = Size };
            Screen.SetSize(Size, Size);

            var objects = new List<GameObject>();
            GameObject Make(string name, UnityPrimitiveType? primitive = null)
            {
                GameObject go = primitive.HasValue ? GameObject.CreatePrimitive(primitive.Value) : new GameObject();
                go.name = name;
                objects.Add(go);
                return go;
            }

            uint fbo = gl.GenFramebuffer();
            uint color = gl.GenTexture();
            try
            {
                gl.BindTexture(TextureTarget.Texture2D, color);
                unsafe
                {
                    gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, Size, Size, 0,
                                  PixelFormat.Rgba, PixelType.UnsignedByte, null);
                }
                gl.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
                gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
                                        TextureTarget.Texture2D, color, 0);

                GameObject camGo = Make("TraceCam");
                camGo.transform.position = new Vector3(0f, 0f, -10f);
                Camera cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.25f, 0.5f, 0.75f, 1f);
                cam.cullingMask = ~(1 << 8);

                Camera off = Make("OffCam").AddComponent<Camera>();
                off.enabled = false;

                Make("Visible", UnityPrimitiveType.Cube);
                Make("Hidden", UnityPrimitiveType.Cube).layer = 8;
                Make("Off", UnityPrimitiveType.Cube).GetComponent<MeshRenderer>().enabled = false;
                Make("Behind", UnityPrimitiveType.Cube).transform.position = new Vector3(0f, 0f, -40f);
                GameObject noFilter = Make("NoFilter");
                noFilter.AddComponent<MeshRenderer>();

                GameObject guiGo = Make("Logo");
                guiGo.transform.position = new Vector3(0.5f, 0.5f, 0f);
                guiGo.transform.localScale = new Vector3(0.5f, 0.25f, 1f);
                GUITexture gt = guiGo.AddComponent<GUITexture>();
                gt.texture = new Texture2D(2, 2);

                var trace = new DrawTrace { Frame = 1 };
                using (var frame = new GlFrameRenderer(new GlSceneRenderer(), new GuiFramePass((Action)null, clearCameras: false)))
                {
                    frame.Trace = trace;
                    frame.RenderFrame(ctx);
                    frame.Trace = null;
                }

                Assert.True(trace.CamerasRendered >= 1);
                CameraTrace drawn = Assert.Single(trace.Cameras, c => c.Name == "TraceCam");
                Assert.True(drawn.Rendered);
                Assert.Equal("SolidColor", drawn.ClearFlags);
                Assert.Equal(~(1 << 8), drawn.CullingMask);
                Assert.Equal(new[] { 0f, 0f, -10f }, drawn.Position);
                CameraTrace disabled = Assert.Single(trace.Cameras, c => c.Name == "OffCam");
                Assert.False(disabled.Rendered);
                Assert.Equal("disabled", disabled.SkipReason);

                RendererTrace Row(string name) => Assert.Single(drawn.Renderers, r => r.Name == name);
                Assert.True(Row("Visible").Drawn);
                Assert.DoesNotContain("outside frustum", Row("Visible").Flags ?? new List<string>());
                Assert.Equal("layer not in culling mask", Row("Hidden").Reason);
                Assert.Equal("no MeshFilter", Row("NoFilter").Reason);
                Assert.Contains("outside frustum", Row("Behind").Flags!);
                Assert.DoesNotContain(drawn.Renderers, r => r.Name == "Off");
                Assert.True(drawn.Skipped["renderer disabled"] >= 1);
                Assert.True(drawn.Drawn >= 2);

                GuiDrawTrace logo = Assert.Single(trace.Gui, g => g.Source.StartsWith("GUITexture Logo", StringComparison.Ordinal));
                Assert.StartsWith("GUITexture Logo", logo.Source);
                Assert.Equal("ok", logo.TextureState);
                // Scale (0.5, 0.25) of a 64x64 screen, centred: 32x16 at (16, 24) top-left.
                Assert.Equal(new[] { 16f, 24f, 32f, 16f }, logo.Rect);
            }
            finally
            {
                foreach (GameObject go in objects) UnityEngine.Object.DestroyImmediate(go);
                gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
                gl.DeleteFramebuffer(fbo);
                gl.DeleteTexture(color);
            }
        }

        private static IWindow TryCreateWindow(out string reason)
        {
            reason = null;
            try
            {
                WindowOptions options = WindowOptions.Default;
                options.Size = new Vector2D<int>(Size, Size);
                options.IsVisible = false;
                options.ShouldSwapAutomatically = false;
                options.API = new GraphicsAPI(ContextAPI.OpenGL, ContextProfile.Core, ContextFlags.ForwardCompatible, new APIVersion(3, 3));
                IWindow window = Silk.NET.Windowing.Window.Create(options);
                window.Initialize();
                if (window.IsClosing) { reason = "window closed on creation"; return null; }
                return window;
            }
            catch (Exception ex)
            {
                reason = ex.GetType().Name + ": " + ex.Message;
                return null;
            }
        }
    }
}
