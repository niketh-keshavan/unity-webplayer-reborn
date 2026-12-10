using System;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;
using Uwp.Backend.SilkGL.Assets;
using UnityEngine;
using Xunit;
using GL = Silk.NET.OpenGL.GL;
using Shader = UnityEngine.Shader;
using Texture = UnityEngine.Texture;

namespace Uwp.Backend.SilkGL.Tests
{
    /// <summary>
    /// Legacy particle pass on a real GL context (issue #112 PR 2): the billboards reach the framebuffer with the right
    /// blend and colour. Skipped unless UWP_GL_SMOKE=1 and a GL 3.3 context can be created (same gate as GlSmokeTests).
    /// </summary>
    [Collection("UnityEngineScene")]
    public class ParticleGlSmokeTests : IDisposable
    {
        private const int Size = 128;
        private readonly SceneTestScope _scope = new SceneTestScope();

        public void Dispose()
        {
            _scope.Dispose();
        }

        private sealed class WhiteTextures : IGlTextureCache
        {
            private readonly uint _white;

            public WhiteTextures(GL gl)
            {
                _white = gl.GenTexture();
                gl.BindTexture(TextureTarget.Texture2D, _white);
                byte[] px = { 255, 255, 255, 255 };
                unsafe
                {
                    fixed (byte* p = px)
                        gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, 1, 1, 0,
                                      PixelFormat.Rgba, PixelType.UnsignedByte, p);
                }
                gl.BindTexture(TextureTarget.Texture2D, 0);
            }

            public uint White => _white;

            public uint Get(Texture texture) => _white;

            public void Invalidate(Texture texture) { }

            public void Dispose() { }
        }

        /// <summary>Creates a hidden GL 3.3 core context, or returns null when none is available.</summary>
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

        [SkippableFact]
        public void SkyboxUsesCameraMaterialThenFallsBackToSceneMaterial()
        {
            WithOffscreen((gl, ctx) =>
            {
                var texture = new Texture2D(1, 1);
                texture.SetPixel(0, 0, Color.white);
                texture.Apply();
                var blue = new Texture2D(1, 1);
                blue.SetPixel(0, 0, Color.blue);
                blue.Apply();
                var shader = Shader.Find("Skybox/6 Sided");
                var scene = new Material(shader);
                var local = new Material(shader);
                foreach (string face in new[] { "_FrontTex", "_BackTex", "_LeftTex", "_RightTex", "_UpTex", "_DownTex" })
                {
                    scene.SetTexture(face, texture);
                    local.SetTexture(face, texture);
                }
                local.SetTexture("_RightTex", blue);
                scene.SetColor("_Tint", new Color(0, 0.5f, 0, 1));
                local.SetColor("_Tint", new Color(0.5f, 0, 0, 1));
                Material previous = RenderSettings.skybox;
                try
                {
                    RenderSettings.skybox = scene;
                    Camera cam = MakeCamera();
                    cam.clearFlags = CameraClearFlags.Skybox;
                    var skybox = cam.gameObject.AddComponent<Skybox>();
                    skybox.material = local;
                    using var renderer = new GlSceneRenderer();
                    Assert.True(renderer.DrawCamera(ctx, cam));
                    byte[] p = ReadPixelAt(gl, Size / 2, Size / 2);
                    Assert.True(p[0] > 200 && p[1] < 10, $"Camera skybox pixel: {string.Join(',', p)}");
                    cam.transform.rotation = Quaternion.Euler(0, 90, 0);
                    local.SetColor("_Tint", new Color(0.5f, 0.5f, 0.5f));
                    Assert.True(renderer.DrawCamera(ctx, cam));
                    p = ReadPixelAt(gl, Size / 2, Size / 2);
                    Assert.True(p[2] > 200 && p[0] < 10, $"Rotated skybox pixel: {string.Join(',', p)}");
                    skybox.enabled = false;
                    Assert.True(renderer.DrawCamera(ctx, cam));
                    p = ReadPixelAt(gl, Size / 2, Size / 2);
                    Assert.True(p[1] > 200 && p[0] < 10, $"Scene skybox pixel: {string.Join(',', p)}");
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    Assert.True(renderer.DrawCamera(ctx, cam));
                    Assert.Equal(0, ReadPixelAt(gl, Size / 2, Size / 2)[1]);
                }
                finally
                {
                    RenderSettings.skybox = previous;
                    UnityEngine.Object.DestroyImmediate(scene);
                    UnityEngine.Object.DestroyImmediate(local);
                    UnityEngine.Object.DestroyImmediate(texture);
                    UnityEngine.Object.DestroyImmediate(blue);
                }
            }, useRealTextures: true);
        }

        [SkippableFact]
        public void MovingTrailReachesFramebufferAndExpires()
        {
            WithOffscreen((gl, ctx) =>
            {
                var cam = MakeCamera();
                var go = _scope.CreateGameObject("trail");
                var trail = go.AddComponent<TrailRenderer>();
                trail.time = 1;
                trail.startWidth = 1;
                trail.endWidth = 0.5f;
                trail.Colors = new[] { Color.green, Color.clear };
                go.transform.position = new Vector3(-1, 0, 0);
                ParticleRuntime.Tick(0.125f);
                go.transform.position = new Vector3(1, 0, 0);
                ParticleRuntime.Tick(0.125f);

                using var renderer = new GlSceneRenderer();
                Assert.True(renderer.DrawCamera(ctx, cam));
                byte[] p = ReadPixelAt(gl, Size / 2, Size / 2);
                Assert.True(p[1] > 150 && p[0] == 0 && p[2] == 0, $"Trail pixel: {string.Join(',', p)}");
                ParticleRuntime.Tick(1f);
                Assert.True(renderer.DrawCamera(ctx, cam));
                Assert.Equal(0, ReadPixelAt(gl, Size / 2, Size / 2)[1]);
            });
        }

        private Camera MakeCamera()
        {
            Camera cam = _scope.CreateCamera("particle-gl-camera");
            cam.transform.position = new Vector3(0f, 0f, -5f);
            cam.transform.rotation = Quaternion.identity;
            cam.aspect = 1f;
            cam.fieldOfView = 60f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 100f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 1f);
            return cam;
        }

        private void MakeParticleRenderer(string name, Material mat, Particle particle)
        {
            GameObject go = _scope.CreateGameObject(name);
            var emitter = go.AddComponent<ParticleEmitter>();
            emitter.particles = new[] { particle };
            var renderer = go.AddComponent<ParticleRenderer>();
            renderer.sharedMaterial = mat;
        }

        /// <summary>Reads one RGBA pixel; (x, y) is measured from the bottom-left, as GL does.</summary>
        private static unsafe byte[] ReadPixelAt(GL gl, int x, int y)
        {
            byte[] px = new byte[4];
            fixed (byte* p = px)
                gl.ReadPixels(x, y, 1, 1, PixelFormat.Rgba, PixelType.UnsignedByte, p);
            return px;
        }

        /// <summary>Runs body with a fresh offscreen framebuffer and a context, or skips the test.</summary>
        private void WithOffscreen(Action<GL, GlContext> body, bool useRealTextures = false)
        {
            Skip.If(Environment.GetEnvironmentVariable("UWP_GL_SMOKE") != "1",
                    "Set UWP_GL_SMOKE=1 to run offscreen GL particle tests.");
            IWindow window = TryCreateWindow(out string reason);
            Skip.If(window == null, "No GL 3.3 context available: " + reason);
            try
            {
                window.GLContext?.MakeCurrent();
                GL gl = GL.GetApi(window);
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
                    Assert.Equal(GLEnum.FramebufferComplete, gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer));
                    gl.Viewport(0, 0, Size, Size);
                    gl.ClearColor(0f, 0f, 0f, 1f);
                    gl.Clear(ClearBufferMask.ColorBufferBit);
                    Screen.SetSize(Size, Size);

                    using IGlTextureCache textures = useRealTextures
                        ? new Uwp.Backend.SilkGL.Textures.GlTextureCache(gl) : new WhiteTextures(gl);
                    var ctx = new GlContext(gl, textures) { FramebufferWidth = Size, FramebufferHeight = Size };
                    body(gl, ctx);
                }
                finally
                {
                    gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
                    gl.DeleteFramebuffer(fbo);
                    gl.DeleteTexture(color);
                }
            }
            finally
            {
                window.Dispose();
            }
        }

        /// <summary>
        /// An additive red billboard and an alpha-blended green one, both at depth 10 (camera at z = -5, particles at
        /// z = 5). The visible height at depth 10 with a 60 degree fov is 11.55 units, so the size-4 quads are about 44
        /// pixels across and centred at x = 64 +- 33. Checks the blend modes, the material colour and the vertex colour,
        /// and that the quads are not back-face culled.
        /// </summary>
        [SkippableFact]
        public void ParticleBillboards_AdditiveAndAlphaQuadsReachTheFramebuffer()
        {
            WithOffscreen((gl, ctx) =>
            {
                Camera cam = MakeCamera();

                Material additive = _scope.Track(new Material(Shader.Find("Particles/Additive")));
                additive.color = new Color(1f, 0f, 0f, 1f);
                Material alpha = _scope.Track(new Material(Shader.Find("Particles/Alpha Blended")));
                alpha.color = new Color(1f, 1f, 1f, 1f);

                MakeParticleRenderer("gl-additive-red", additive, new Particle
                {
                    position = new Vector3(-3f, 0f, 5f), size = 4f, energy = 1f, startEnergy = 1f, color = Color.white,
                });
                MakeParticleRenderer("gl-alpha-green", alpha, new Particle
                {
                    position = new Vector3(3f, 0f, 5f), size = 4f, energy = 1f, startEnergy = 1f,
                    color = new Color(0f, 1f, 0f, 0.5f),
                });

                using var scene = new GlSceneRenderer(ctx);
                Assert.True(scene.DrawCamera(ctx, cam));
                gl.Finish();

                // GL rows run bottom-up; the quads are centred on the middle row.
                byte[] red = ReadPixelAt(gl, Size / 2 - 33, Size / 2);
                byte[] green = ReadPixelAt(gl, Size / 2 + 33, Size / 2);
                byte[] corner = ReadPixelAt(gl, 4, 4);
                Assert.True(red[0] > 200 && red[1] < 30 && red[2] < 30, $"additive red quad: {red[0]},{red[1]},{red[2]}");
                Assert.True(green[1] > 100 && green[1] < 160 && green[0] < 30 && green[2] < 30,
                    $"alpha green quad at 50% alpha over black: {green[0]},{green[1]},{green[2]}");
                Assert.True(corner[0] < 5 && corner[1] < 5 && corner[2] < 5, "background must stay black");
            });
        }

        /// <summary>
        /// A particle renderer with no resolvable material (BOXGAME's built-in case) still draws, with the default
        /// alpha-blended white particle, so the particle's own colour is what reaches the screen.
        /// </summary>
        [SkippableFact]
        public void ParticleWithoutMaterial_UsesDefaultParticleAndStillDraws()
        {
            WithOffscreen((gl, ctx) =>
            {
                Camera cam = MakeCamera();
                MakeParticleRenderer("gl-no-material", null, new Particle
                {
                    position = new Vector3(0f, 0f, 5f), size = 4f, energy = 1f, startEnergy = 1f,
                    color = new Color(0f, 0f, 1f, 1f),
                });

                using var scene = new GlSceneRenderer(ctx);
                Assert.True(scene.DrawCamera(ctx, cam));
                gl.Finish();

                byte[] centre = ReadPixelAt(gl, Size / 2, Size / 2);
                Assert.True(centre[2] > 200 && centre[0] < 30 && centre[1] < 30,
                    $"blue default particle: {centre[0]},{centre[1]},{centre[2]}");
            });
        }
    }
}
