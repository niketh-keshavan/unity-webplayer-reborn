using System;
using Silk.NET.Core;
using Silk.NET.Core.Contexts;
using Silk.NET.Maths;
using Silk.NET.OpenGL;
using Silk.NET.Windowing;
using Uwp.Backend.SilkGL.Assets;
using Uwp.Backend.SilkGL.Gui;
using Uwp.Backend.SilkGL.Textures;
using UnityEngine;
using Xunit;
using GL = Silk.NET.OpenGL.GL;
using Texture = UnityEngine.Texture;
using UnityPrimitiveType = UnityEngine.PrimitiveType;

namespace Uwp.Backend.SilkGL.Tests
{
    /// <summary>Offscreen GL checks. Skipped via Xunit.SkippableFact when UWP_GL_SMOKE!=1 or no GL 3.3 context exists.</summary>
    public class GlSmokeTests
    {
        private const int Size = 64;

        private sealed class WhiteOnlyTextures : IGlTextureCache
        {
            private readonly uint _white;

            public WhiteOnlyTextures(GL gl)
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
                gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)GLEnum.Nearest);
                gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)GLEnum.Nearest);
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
        public void FillTextAndFramePassRenderOffscreen()
        {
            Skip.If(Environment.GetEnvironmentVariable("UWP_GL_SMOKE") != "1",
                    "Set UWP_GL_SMOKE=1 to run offscreen GL smoke tests.");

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
                    var ctx = new GlContext(gl, new WhiteOnlyTextures(gl))
                    {
                        FramebufferWidth = Size,
                        FramebufferHeight = Size
                    };

                    var dummyTex = new Texture2D(1, 1);
                    using (var pass = new GuiFramePass(() =>
                    {
                        GUI.color = new Color(1f, 0f, 0f, 1f);
                        GUI.DrawTexture(new Rect(0f, 0f, 10f, 10f), dummyTex);
                        GUI.color = Color.white;
                        var style = new GUIStyle { fontSize = 12 };
                        style.normal.textColor = new Color(0f, 1f, 0f, 1f);
                        GUI.Label(new Rect(20f, 20f, 40f, 20f), "Hi", style);
                    }, clearCameras: false))
                    {
                        pass.Draw(ctx);
                    }

                    byte[] top = ReadPixel(gl, 2, 2);      // top-left logical (2, 2)
                    byte[] bg = ReadPixel(gl, 60, 60);     // untouched corner
                    Assert.Equal(255, top[0]);
                    Assert.Equal(0, top[1]);
                    Assert.Equal(0, bg[0]);
                    Assert.Equal(0, bg[1]);

                    int greenGlyphTexels = CountGreenTexels(gl, 20, 20, 40, 20);
                    Assert.True(greenGlyphTexels > 0, "text quads did not reach the framebuffer");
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

        [SkippableFact]
        public void SpriteScenePassSamplesSubrectUprightAndAlphaBlendsTint()
        {
            Skip.If(Environment.GetEnvironmentVariable("UWP_GL_SMOKE") != "1", "Set UWP_GL_SMOKE=1.");
            using IWindow window = TryCreateWindow(out string reason);
            Skip.If(window == null, "No GL 3.3 context available: " + reason);
            window.GLContext?.MakeCurrent();
            using GL gl = GL.GetApi(window);
            using var cache = new GlTextureCache(gl);
            using var scene = new GlSceneRenderer();
            var ctx = new GlContext(gl, cache) { FramebufferWidth = Size, FramebufferHeight = Size };
            Screen.SetSize(Size, Size);
            var cameraGo = new GameObject("sprite-pixel-camera");
            var spriteGo = new GameObject("sprite-pixel-renderer");
            var texture = new Texture2D(2, 2) { filterMode = FilterMode.Point };
            Sprite sprite = Sprite.Create(texture, new Rect(1, 0, 1, 2), new Vector2(.5f, .5f), 1);
            try
            {
                texture.SetPixels(new[] { Color.blue, Color.red, Color.blue, Color.green });
                texture.Apply();
                var camera = cameraGo.AddComponent<Camera>();
                camera.orthographic = true;
                camera.orthographicSize = 1.5f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                cameraGo.transform.position = new Vector3(0, 0, -4);
                var renderer = spriteGo.AddComponent<SpriteRenderer>();
                renderer.sprite = sprite;
                renderer.color = new Color(.5f, 1, 1, .5f);
                Assert.True(scene.DrawCamera(ctx, camera));
                byte[] top = ReadPixel(gl, 32, 21);
                byte[] bottom = ReadPixel(gl, 32, 42);
                byte[] outside = ReadPixel(gl, 5, 32);
                Assert.Equal(0, top[0]); Assert.InRange(top[1], 127, 128); Assert.Equal(0, top[2]);
                Assert.InRange(bottom[0], 63, 64); Assert.Equal(0, bottom[1]); Assert.Equal(0, bottom[2]);
                Assert.Equal(new byte[] { 0, 0, 0 }, new[] { outside[0], outside[1], outside[2] });
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraGo);
                UnityEngine.Object.DestroyImmediate(spriteGo);
                UnityEngine.Object.DestroyImmediate(sprite);
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        [Fact]
        public void DefaultTexturesDecode()
        {
            Texture2D box = DefaultAssets.CreateGuiBox();
            Assert.Equal(8, box.width);
            Assert.Equal(8, box.height);

            Texture2D missing = DefaultAssets.CreateMissingTexture();
            Assert.Equal(8, missing.width);
            Assert.Equal(8, missing.height);
        }

        [Theory]
        [InlineData(UnityPrimitiveType.Cube)]
        [InlineData(UnityPrimitiveType.Quad)]
        [InlineData(UnityPrimitiveType.Plane)]
        [InlineData(UnityPrimitiveType.Sphere)]
        [InlineData(UnityPrimitiveType.Cylinder)]
        [InlineData(UnityPrimitiveType.Capsule)]
        public void DefaultPrimitivesHaveValidGeometry(UnityPrimitiveType type)
        {
            Mesh mesh = DefaultAssets.CreatePrimitiveMesh(type);
            Assert.True(mesh.vertexCount > 0);
            Assert.Equal(mesh.vertexCount, mesh.normals.Length);
            Assert.Equal(mesh.vertexCount, mesh.uv.Length);
            Assert.True(mesh.triangles.Length > 0);
            Assert.Equal(0, mesh.triangles.Length % 3);
            foreach (int idx in mesh.triangles)
            {
                Assert.InRange(idx, 0, mesh.vertexCount - 1);
            }

            GameObject go = GameObject.CreatePrimitive(type);
            try
            {
                MeshFilter mf = go.GetComponent<MeshFilter>();
                Assert.NotNull(mf);
                Assert.NotNull(mf.sharedMesh);
                Assert.Equal(mesh.vertexCount, mf.sharedMesh.vertexCount);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        private static unsafe byte[] ReadPixel(GL gl, int x, int topDownY)
        {
            byte[] px = new byte[4];
            int glY = Size - 1 - topDownY;
            fixed (byte* p = px)
                gl.ReadPixels(x, glY, 1, 1, PixelFormat.Rgba, PixelType.UnsignedByte, p);
            return px;
        }

        private static unsafe int CountGreenTexels(GL gl, int x, int topDownY, int w, int h)
        {
            byte[] buf = new byte[w * h * 4];
            int glY = Size - topDownY - h;
            fixed (byte* p = buf)
                gl.ReadPixels(x, glY, (uint)w, (uint)h, PixelFormat.Rgba, PixelType.UnsignedByte, p);
            int count = 0;
            for (int i = 0; i < buf.Length; i += 4)
                if (buf[i + 1] > 32) count++;
            return count;
        }
    }
}
