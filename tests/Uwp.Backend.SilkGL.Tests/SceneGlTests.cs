using System;
using System.Runtime.InteropServices;
using Silk.NET.Core.Contexts;
using Silk.NET.OpenGL;
using Uwp.Backend.SilkGL.Gui;
using UnityEngine;
using Xunit;
using GL = Silk.NET.OpenGL.GL;
using Shader = UnityEngine.Shader;

namespace Uwp.Backend.SilkGL.Tests
{
    /// <summary>
    /// Marks a test that requires an offscreen OpenGL core context. On platforms or hosts where
    /// no context can be created (e.g. headless Linux CI), xUnit reports the test as Skipped
    /// rather than silently passing.
    /// </summary>
    public sealed class OffscreenGlFactAttribute : FactAttribute
    {
        private static readonly Lazy<string> UnavailableReason = new Lazy<string>(() =>
        {
            using OffscreenGlProbe probe = OffscreenGlProbe.TryCreate(out string reason);
            return probe == null ? (reason ?? "No offscreen OpenGL core context available") : null;
        });

        public OffscreenGlFactAttribute()
        {
            string reason = UnavailableReason.Value;
            if (reason != null) Skip = reason;
        }

        private sealed class OffscreenGlProbe : IDisposable
        {
            private readonly IntPtr _ctx;
            private const string Framework = "/System/Library/Frameworks/OpenGL.framework/OpenGL";
            private const int kCGLPFAAccelerated = 73;
            private const int kCGLPFAOpenGLProfile = 99;
            private const int kCGLOGLPVersion_GL4_Core = 0x4100;

            [DllImport(Framework)] private static extern int CGLChoosePixelFormat(int[] attribs, out IntPtr pix, out int npix);
            [DllImport(Framework)] private static extern int CGLCreateContext(IntPtr pix, IntPtr share, out IntPtr ctx);
            [DllImport(Framework)] private static extern int CGLSetCurrentContext(IntPtr ctx);
            [DllImport(Framework)] private static extern int CGLDestroyContext(IntPtr ctx);
            [DllImport(Framework)] private static extern int CGLDestroyPixelFormat(IntPtr pix);

            private OffscreenGlProbe(IntPtr ctx) { _ctx = ctx; }

            public static OffscreenGlProbe TryCreate(out string reason)
            {
                reason = null;
                if (!OperatingSystem.IsMacOS())
                {
                    reason = "Offscreen CGL test requires macOS";
                    return null;
                }
                try
                {
                    int[] attribs = { kCGLPFAAccelerated, kCGLPFAOpenGLProfile, kCGLOGLPVersion_GL4_Core, 0 };
                    if (CGLChoosePixelFormat(attribs, out IntPtr pix, out int npix) != 0 || pix == IntPtr.Zero || npix == 0)
                    {
                        reason = "CGLChoosePixelFormat failed (no GL core renderer)";
                        return null;
                    }
                    int err = CGLCreateContext(pix, IntPtr.Zero, out IntPtr ctx);
                    CGLDestroyPixelFormat(pix);
                    if (err != 0 || ctx == IntPtr.Zero)
                    {
                        reason = "CGLCreateContext failed, error " + err;
                        return null;
                    }
                    return new OffscreenGlProbe(ctx);
                }
                catch (Exception ex)
                {
                    reason = "No GL context (" + ex.GetType().Name + ": " + ex.Message + ")";
                    return null;
                }
            }

            public void Dispose()
            {
                CGLSetCurrentContext(IntPtr.Zero);
                CGLDestroyContext(_ctx);
            }
        }
    }

    /// <summary>
    /// Offscreen GL core rendering tests. Runs in the non-parallel UnityEngineScene collection and
    /// cleans up all created UnityEngine objects so ObjectRegistry state never leaks across tests.
    /// </summary>
    [Collection("UnityEngineScene")]
    public class SceneGlTests : IDisposable
    {
        private const int Size = 128;
        private readonly SceneTestScope _scope = new SceneTestScope();

        public void Dispose()
        {
            _scope.Dispose();
        }

        [OffscreenGlFact]
        public void Cube_RendersLitGreenPixelAtCenter_AndDimsWithoutLight()
        {
            using OffscreenGl gl = OffscreenGl.Create(Size);
            GL api = gl.Gl;
            using WhiteTextures textures = new WhiteTextures(api);
            GlContext ctx = new GlContext(api, textures) { FramebufferWidth = Size, FramebufferHeight = Size };

            Camera cam = MakeDefaultCamera(new Color(1f, 0f, 0f, 1f));

            // Directional light shining along +Z, i.e. toward the camera-facing -Z side of the cube.
            GameObject lightGo = _scope.CreateGameObject("scene-test-light");
            Light light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1f, 1f, 1f, 1f);
            light.intensity = 1f;
            light.transform.rotation = Quaternion.identity;

            GameObject cubeGo = _scope.CreateGameObject("scene-test-cube");
            MeshFilter filter = cubeGo.AddComponent<MeshFilter>();
            filter.sharedMesh = _scope.Track(MakeCube(1f));
            MeshRenderer renderer = cubeGo.AddComponent<MeshRenderer>();
            Material mat = _scope.Track(new Material(Shader.Find("Diffuse")));
            mat.color = new Color(0.2f, 0.9f, 0.3f, 1f);
            renderer.sharedMaterial = mat;

            using GlSceneRenderer scene = new GlSceneRenderer();
            Assert.True(scene.DrawCamera(ctx, cam));
            api.Finish();
            byte[] litPixels = ReadCenter(api, Size);

            // Render again with the directional light disabled (ambient only = 0.2).
            light.enabled = false;
            Assert.True(scene.DrawCamera(ctx, cam));
            api.Finish();
            byte[] ambientPixels = ReadCenter(api, Size);

            // Lit pixel should be tinted green (not red clear color, not untinted white) and much brighter than ambient-only.
            Assert.InRange(litPixels[0], 20, 80);
            Assert.True(litPixels[1] > 140, $"expected lit green > 140, got {litPixels[0]},{litPixels[1]},{litPixels[2]}");
            Assert.InRange(litPixels[2], 30, 100);
            Assert.True(ambientPixels[1] < 80, $"expected ambient-only green < 80, got {ambientPixels[0]},{ambientPixels[1]},{ambientPixels[2]}");
            Assert.True(litPixels[1] - ambientPixels[1] > 80,
                $"expected directional light contribution > 80, got lit={litPixels[1]}, ambient={ambientPixels[1]}");
        }

        [OffscreenGlFact]
        public void Camera_ClearFlagsNothing_LeavesPreviousContents()
        {
            using OffscreenGl gl = OffscreenGl.Create(Size);
            GL api = gl.Gl;
            using WhiteTextures textures = new WhiteTextures(api);
            GlContext ctx = new GlContext(api, textures) { FramebufferWidth = Size, FramebufferHeight = Size };
            api.ClearColor(0f, 0f, 1f, 1f);
            api.Clear((uint)ClearBufferMask.ColorBufferBit);

            Camera cam = MakeDefaultCamera(new Color(1f, 0f, 0f, 1f));
            cam.clearFlags = CameraClearFlags.Nothing;

            using GlSceneRenderer scene = new GlSceneRenderer();
            Assert.True(scene.DrawCamera(ctx, cam));
            api.Finish();

            byte[] pixels = ReadCenter(api, Size);
            Assert.True(pixels[2] > 240, $"blue from the previous contents should survive a Nothing clear, got {pixels[0]},{pixels[1]},{pixels[2]}");
        }

        [OffscreenGlFact]
        public void FrameRenderer_FallbackClear_ClearsWhenAllCamerasSkipped()
        {
            using OffscreenGl gl = OffscreenGl.Create(Size);
            GL api = gl.Gl;
            using WhiteTextures textures = new WhiteTextures(api);
            GlContext ctx = new GlContext(api, textures) { FramebufferWidth = Size, FramebufferHeight = Size };

            // Pre-fill framebuffer with bright magenta.
            api.ClearColor(1f, 0f, 1f, 1f);
            api.Clear((uint)ClearBufferMask.ColorBufferBit);

            // Camera 1 targets a RenderTexture (skipped).
            Camera rtCam = MakeDefaultCamera(new Color(0f, 1f, 0f, 1f));
            rtCam.targetTexture = _scope.Track(new RenderTexture(64, 64, 16));

            // Camera 2 has a zero-sized rect (skipped).
            Camera zeroCam = MakeDefaultCamera(new Color(0f, 1f, 0f, 1f));
            zeroCam.rect = new Rect(0f, 0f, 0f, 0f);

            using GlSceneRenderer scene = new GlSceneRenderer();
            using GlFrameRenderer frame = new GlFrameRenderer(scene);
            frame.RenderFrame(ctx);
            api.Finish();

            byte[] pixels = ReadCenter(api, Size);
            Assert.True(pixels[0] < 5 && pixels[1] < 5 && pixels[2] < 5,
                $"expected fallback black clear when all cameras are skipped, got {pixels[0]},{pixels[1]},{pixels[2]}");
        }

        [OffscreenGlFact]
        public void MeshFilter_InstanceMesh_IsRenderedInsteadOfSharedMesh()
        {
            using OffscreenGl gl = OffscreenGl.Create(Size);
            GL api = gl.Gl;
            using WhiteTextures textures = new WhiteTextures(api);
            GlContext ctx = new GlContext(api, textures) { FramebufferWidth = Size, FramebufferHeight = Size };

            Camera cam = MakeDefaultCamera(new Color(0f, 0f, 0f, 1f));

            GameObject quadGo = _scope.CreateGameObject("instance-mesh-quad");
            MeshFilter filter = quadGo.AddComponent<MeshFilter>();
            // Shared mesh is empty; instance mesh set via filter.mesh is a visible quad.
            filter.sharedMesh = _scope.Track(new Mesh());
            filter.mesh = _scope.Track(MakeQuad(1.5f, 0f));

            MeshRenderer renderer = quadGo.AddComponent<MeshRenderer>();
            Material mat = _scope.Track(new Material(Shader.Find("Unlit/Color")));
            mat.color = new Color(0f, 1f, 0f, 1f);
            renderer.sharedMaterial = mat;

            using GlSceneRenderer scene = new GlSceneRenderer();
            Assert.True(scene.DrawCamera(ctx, cam));
            api.Finish();

            byte[] pixels = ReadCenter(api, Size);
            Assert.True(pixels[1] > 240, $"expected green from instance mesh, got {pixels[0]},{pixels[1]},{pixels[2]}");
        }

        [OffscreenGlFact]
        public void MeshCache_Prune_EvictsDestroyedMesh()
        {
            using OffscreenGl gl = OffscreenGl.Create(Size);
            using GlMeshCache cache = new GlMeshCache(gl.Gl);

            Mesh mesh = _scope.Track(MakeQuad(1f, 0f));
            GpuMesh gpu = cache.Get(mesh);
            Assert.Equal(1, cache.Count);
            Assert.Equal(6, gpu.Submeshes[0].IndexCount);
            Assert.Equal(0, cache.Prune());

            UnityEngine.Object.DestroyImmediate(mesh);
            Assert.Equal(1, cache.Prune());
            Assert.Equal(0, cache.Count);
        }

        [OffscreenGlFact]
        public void GlProgram_FragmentCompileFailure_ThrowsCleanly()
        {
            using OffscreenGl gl = OffscreenGl.Create(Size);
            Assert.Throws<InvalidOperationException>(() =>
                new GlProgram(gl.Gl, GlShaderSources.Vertex, "#version 330 core\nvoid main() { syntax error"));
        }

        [OffscreenGlFact]
        public void Spotlight_IlluminatesInsideCone_AndNotOutsideBeam()
        {
            using OffscreenGl gl = OffscreenGl.Create(Size);
            GL api = gl.Gl;
            using WhiteTextures textures = new WhiteTextures(api);
            GlContext ctx = new GlContext(api, textures) { FramebufferWidth = Size, FramebufferHeight = Size };

            Camera cam = MakeDefaultCamera(new Color(0f, 0f, 0f, 1f));

            GameObject quadGo = _scope.CreateGameObject("spot-target");
            MeshFilter filter = quadGo.AddComponent<MeshFilter>();
            // Small quad whose vertices lie well within the 60-degree cone from z = -3.
            filter.sharedMesh = _scope.Track(MakeQuad(0.5f, 0f));
            MeshRenderer renderer = quadGo.AddComponent<MeshRenderer>();
            Material mat = _scope.Track(new Material(Shader.Find("Diffuse")));
            mat.color = new Color(1f, 1f, 1f, 1f);
            renderer.sharedMaterial = mat;

            GameObject spotGo = _scope.CreateGameObject("spot-light");
            Light spot = spotGo.AddComponent<Light>();
            spot.type = LightType.Spot;
            spot.color = new Color(1f, 1f, 1f, 1f);
            spot.intensity = 1f;
            spot.range = 20f;
            spot.spotAngle = 60f;
            spot.transform.position = new Vector3(0f, 0f, -3f);
            // Aim straight at the quad (+Z).
            spot.transform.rotation = Quaternion.identity;

            using GlSceneRenderer scene = new GlSceneRenderer();
            scene.DrawCamera(ctx, cam);
            api.Finish();
            byte[] inside = ReadCenter(api, Size);

            // Rotate spotlight 90 degrees away so the quad is outside the 30-degree cone.
            spot.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            scene.DrawCamera(ctx, cam);
            api.Finish();
            byte[] outside = ReadCenter(api, Size);

            // Inside beam should be significantly brighter than ambient-only outside beam (~51).
            Assert.True(inside[0] > 140, $"expected spotlight inside cone > 140, got {inside[0]}");
            Assert.InRange(outside[0], 40, 65);
        }

        [OffscreenGlFact]
        public void ReplacementShader_OverridesMaterialAndRespectsTag()
        {
            using OffscreenGl gl = OffscreenGl.Create(Size);
            GL api = gl.Gl;
            using WhiteTextures textures = new WhiteTextures(api);
            GlContext ctx = new GlContext(api, textures) { FramebufferWidth = Size, FramebufferHeight = Size };

            Camera cam = MakeDefaultCamera(new Color(0f, 0f, 0f, 1f));

            GameObject quadGo = _scope.CreateGameObject("replacement-quad");
            MeshFilter filter = quadGo.AddComponent<MeshFilter>();
            filter.sharedMesh = _scope.Track(MakeQuad(1.5f, 0f));
            MeshRenderer renderer = quadGo.AddComponent<MeshRenderer>();
            // Lit Diffuse with no lights -> ambient-only (~51).
            Material mat = _scope.Track(new Material(Shader.Find("Diffuse")));
            mat.color = new Color(1f, 1f, 1f, 1f);
            mat.SetOverrideTag("RenderType", "Opaque");
            renderer.sharedMaterial = mat;

            using GlSceneRenderer scene = new GlSceneRenderer(ctx);
            using GlFrameRenderer frame = new GlFrameRenderer(scene);

            // Normal render: ambient-only (~51).
            cam.Render();
            api.Finish();
            byte[] normal = ReadCenter(api, Size);
            Assert.InRange(normal[0], 40, 65);

            // Replacement with Unlit/Color (empty tag -> replaces all): full brightness (~255).
            cam.RenderWithShader(Shader.Find("Unlit/Color"), string.Empty);
            api.Finish();
            byte[] replacedAll = ReadCenter(api, Size);
            Assert.True(replacedAll[0] > 240, $"expected full unlit brightness, got {replacedAll[0]}");

            // Replacement with matching tag "RenderType": still rendered with Unlit/Color (~255).
            cam.RenderWithShader(Shader.Find("Unlit/Color"), "RenderType");
            api.Finish();
            byte[] replacedTagged = ReadCenter(api, Size);
            Assert.True(replacedTagged[0] > 240, $"expected matching-tag replacement brightness, got {replacedTagged[0]}");

            // Replacement with unmatched tag: object is skipped, leaving black clear color.
            cam.RenderWithShader(Shader.Find("Unlit/Color"), "NonExistentTag");
            api.Finish();
            byte[] skipped = ReadCenter(api, Size);
            Assert.True(skipped[0] < 5, $"expected skipped object under unmatched tag, got {skipped[0]}");
        }

        [OffscreenGlFact]
        public void VertexColors_AppliedToLitAndUnlitMeshes()
        {
            using OffscreenGl gl = OffscreenGl.Create(Size);
            GL api = gl.Gl;
            using WhiteTextures textures = new WhiteTextures(api);
            GlContext ctx = new GlContext(api, textures) { FramebufferWidth = Size, FramebufferHeight = Size };

            Camera cam = MakeDefaultCamera(new Color(0f, 0f, 0f, 1f));

            Mesh quad = _scope.Track(MakeQuad(1.5f, 0f));
            quad.colors = new[]
            {
                new Color(1f, 0f, 0f, 1f),
                new Color(1f, 0f, 0f, 1f),
                new Color(1f, 0f, 0f, 1f),
                new Color(1f, 0f, 0f, 1f),
            };

            GameObject quadGo = _scope.CreateGameObject("vcolor-quad");
            quadGo.AddComponent<MeshFilter>().sharedMesh = quad;
            MeshRenderer renderer = quadGo.AddComponent<MeshRenderer>();
            Material unlitMat = _scope.Track(new Material(Shader.Find("Unlit/Color")));
            unlitMat.color = new Color(1f, 1f, 1f, 1f);
            renderer.sharedMaterial = unlitMat;

            using GlSceneRenderer scene = new GlSceneRenderer();
            scene.DrawCamera(ctx, cam);
            api.Finish();
            byte[] unlitPx = ReadCenter(api, Size);
            Assert.True(unlitPx[0] > 240 && unlitPx[1] < 10 && unlitPx[2] < 10,
                $"expected red vertex color on Unlit mesh, got {unlitPx[0]},{unlitPx[1]},{unlitPx[2]}");

            // Also verify on Lit shader with a directional light.
            GameObject lightGo = _scope.CreateGameObject("vcolor-light");
            Light light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1f;
            light.transform.rotation = Quaternion.identity;

            Material litMat = _scope.Track(new Material(Shader.Find("Diffuse")));
            litMat.color = new Color(1f, 1f, 1f, 1f);
            renderer.sharedMaterial = litMat;

            scene.DrawCamera(ctx, cam);
            api.Finish();
            byte[] litPx = ReadCenter(api, Size);
            Assert.True(litPx[0] > 200 && litPx[1] < 10 && litPx[2] < 10,
                $"expected red vertex color on Lit mesh, got {litPx[0]},{litPx[1]},{litPx[2]}");
        }

        [OffscreenGlFact]
        public void ParticleCutout_DiscardsBelowCutoff()
        {
            using OffscreenGl gl = OffscreenGl.Create(Size);
            GL api = gl.Gl;
            using WhiteTextures textures = new WhiteTextures(api);
            GlContext ctx = new GlContext(api, textures) { FramebufferWidth = Size, FramebufferHeight = Size };

            Camera cam = MakeDefaultCamera(new Color(0f, 0f, 1f, 1f));

            GameObject quadGo = _scope.CreateGameObject("particle-cutout-quad");
            quadGo.AddComponent<MeshFilter>().sharedMesh = _scope.Track(MakeQuad(1.5f, 0f));
            MeshRenderer renderer = quadGo.AddComponent<MeshRenderer>();
            Material mat = _scope.Track(new Material(Shader.Find("Particles/Cutout")));
            mat.color = new Color(1f, 0f, 0f, 0.2f);
            mat.SetFloat("_Cutoff", 0.5f);
            renderer.sharedMaterial = mat;

            using GlSceneRenderer scene = new GlSceneRenderer();
            scene.DrawCamera(ctx, cam);
            api.Finish();

            byte[] pixels = ReadCenter(api, Size);
            // Alpha 0.2 < cutoff 0.5 -> discarded, leaving pure blue background.
            Assert.True(pixels[0] < 5 && pixels[2] > 240,
                $"expected particle cutout discard leaving blue background, got {pixels[0]},{pixels[1]},{pixels[2]}");
        }

        [OffscreenGlFact]
        public void SetPass_BindsProgramAndReturnsFalseForOutOfRangePass()
        {
            using OffscreenGl gl = OffscreenGl.Create(Size);
            GL api = gl.Gl;
            using WhiteTextures textures = new WhiteTextures(api);
            GlContext ctx = new GlContext(api, textures) { FramebufferWidth = Size, FramebufferHeight = Size };

            Material mat = _scope.Track(new Material(Shader.Find("Unlit/Color")));
            using GlSceneRenderer scene = new GlSceneRenderer(ctx);

            Assert.True(scene.SetPass(mat, 0));
            api.GetInteger(GetPName.CurrentProgram, out int boundProgram);
            Assert.True(boundProgram > 0, "SetPass(0) should bind a GL program");

            Assert.False(scene.SetPass(mat, -1));
            Assert.False(scene.SetPass(mat, 1));
        }

        [OffscreenGlFact]
        public void TransparentSorting_UsesCameraDepthNotRadialDistance()
        {
            using OffscreenGl gl = OffscreenGl.Create(Size);
            GL api = gl.Gl;
            using WhiteTextures textures = new WhiteTextures(api);
            GlContext ctx = new GlContext(api, textures) { FramebufferWidth = Size, FramebufferHeight = Size };

            Camera cam = MakeDefaultCamera(new Color(0f, 0f, 0f, 1f));
            cam.transform.position = new Vector3(0f, 0f, 0f);
            cam.orthographic = true;
            cam.orthographicSize = 5f;

            // Nearer-in-Z quad (z = 2) with large lateral offset (x = 4): radial^2 = 16 + 4 = 20, cameraDepth = 2.
            // Farther-in-Z quad (z = 4) centered at (x = 0): radial^2 = 0 + 16 = 16, cameraDepth = 4.
            // Both overlap the center pixel (0, 0). Camera-depth sorting must draw the farther blue quad FIRST
            // and the nearer red quad SECOND so red blends on top of blue.
            GameObject nearGo = _scope.CreateGameObject("near-lateral-red");
            nearGo.transform.position = new Vector3(4f, 0f, 2f);
            nearGo.AddComponent<MeshFilter>().sharedMesh = _scope.Track(MakeQuad(6f, 0f));
            Material redMat = _scope.Track(new Material(Shader.Find("Unlit/Transparent")));
            redMat.color = new Color(1f, 0f, 0f, 0.5f);
            nearGo.AddComponent<MeshRenderer>().sharedMaterial = redMat;

            GameObject farGo = _scope.CreateGameObject("far-center-blue");
            farGo.transform.position = new Vector3(0f, 0f, 4f);
            farGo.AddComponent<MeshFilter>().sharedMesh = _scope.Track(MakeQuad(6f, 0f));
            Material blueMat = _scope.Track(new Material(Shader.Find("Unlit/Transparent")));
            blueMat.color = new Color(0f, 0f, 1f, 0.5f);
            farGo.AddComponent<MeshRenderer>().sharedMaterial = blueMat;

            using GlSceneRenderer scene = new GlSceneRenderer();
            scene.DrawCamera(ctx, cam);
            api.Finish();

            byte[] px = ReadCenter(api, Size);
            // Expected: black(0) -> blue(0.5) -> (0, 0, 0.5) -> red(0.5) on top -> (0.5, 0, 0.25) => R ~ 128, B ~ 64.
            // If radial distance were used, blue would be drawn on top => R ~ 64, B ~ 128.
            Assert.True(px[0] > px[2] + 30,
                $"expected nearer red quad on top of farther blue quad (R > B), got R={px[0]}, G={px[1]}, B={px[2]}");
        }

        private Camera MakeDefaultCamera(Color clearColor)
        {
            Camera cam = _scope.CreateCamera("scene-test-camera");
            cam.transform.position = new Vector3(0f, 0f, -5f);
            cam.transform.rotation = Quaternion.identity;
            cam.aspect = 1f;
            cam.fieldOfView = 60f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 100f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = clearColor;
            return cam;
        }

        [OffscreenGlFact]
        public void FrameRenderer_OwnedScene_IsDisposedWithFrameRenderer_AndBorrowedSceneIsNot()
        {
            using OffscreenGl gl = OffscreenGl.Create(Size);
            GL api = gl.Gl;
            using WhiteTextures textures = new WhiteTextures(api);
            GlContext ctx = new GlContext(api, textures) { FramebufferWidth = Size, FramebufferHeight = Size };
            Camera cam = MakeDefaultCamera(new Color(1f, 0f, 0f, 1f));

            // Factory path: the frame renderer owns the scene it was handed.
            var owned = new GlSceneRenderer(ctx);
            var frame = new GlFrameRenderer(owned, new GuiFramePass((Action)null, clearCameras: false));
            Assert.True(owned.DrawCamera(ctx, cam));
            Assert.True(owned.HasGlResources);
            frame.Dispose();
            Assert.False(owned.HasGlResources, "owned scene GL objects must be released on frame renderer Dispose");
            Assert.Null(owned.Context);

            // Borrowed path: the caller keeps the scene alive after the frame renderer is gone.
            var borrowed = new GlSceneRenderer(ctx);
            using (new GlFrameRenderer(borrowed))
            {
                Assert.True(borrowed.DrawCamera(ctx, cam));
            }
            Assert.True(borrowed.HasGlResources, "a borrowed scene must not be disposed by the frame renderer");
            borrowed.Dispose();
        }

        [OffscreenGlFact]
        public void FrameRenderer_RestoresColorMask_WhenOverlayThrows()
        {
            using OffscreenGl gl = OffscreenGl.Create(Size);
            GL api = gl.Gl;
            using WhiteTextures textures = new WhiteTextures(api);
            GlContext ctx = new GlContext(api, textures) { FramebufferWidth = Size, FramebufferHeight = Size };

            using var scene = new GlSceneRenderer(ctx);
            using var frame = new GlFrameRenderer(scene, _ => throw new InvalidOperationException("overlay boom"));
            Assert.Throws<InvalidOperationException>(() => frame.RenderFrame(ctx));

            // If the frame left alpha writes masked off, this clear cannot change alpha (it stays 1 from the frame).
            api.ClearColor(0f, 0f, 0f, 0f);
            api.Clear((uint)ClearBufferMask.ColorBufferBit);
            api.Finish();
            Assert.Equal(0, ReadCenterAlpha(api, Size));
        }

        private static int ReadCenterAlpha(GL gl, int size)
        {
            byte[] all = new byte[size * size * 4];
            gl.ReadPixels(0, 0, (uint)size, (uint)size, PixelFormat.Rgba, PixelType.UnsignedByte, all.AsSpan());
            return all[((size / 2) * size + size / 2) * 4 + 3];
        }

        private static byte[] ReadCenter(GL gl, int size)
        {
            byte[] all = new byte[size * size * 4];
            gl.ReadPixels(0, 0, (uint)size, (uint)size, PixelFormat.Rgba, PixelType.UnsignedByte, all.AsSpan());
            int o = ((size / 2) * size + size / 2) * 4;
            return new[] { all[o], all[o + 1], all[o + 2] };
        }

        /// <summary>CW-wound quad facing -Z (toward a camera at z &lt; 0).</summary>
        private static Mesh MakeQuad(float halfSize, float z)
        {
            Mesh mesh = new Mesh();
            mesh.vertices = new[]
            {
                new Vector3(-halfSize, -halfSize, z),
                new Vector3(halfSize, -halfSize, z),
                new Vector3(halfSize, halfSize, z),
                new Vector3(-halfSize, halfSize, z),
            };
            mesh.normals = new[]
            {
                new Vector3(0f, 0f, -1f),
                new Vector3(0f, 0f, -1f),
                new Vector3(0f, 0f, -1f),
                new Vector3(0f, 0f, -1f),
            };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            return mesh;
        }

        /// <summary>Unit cube with 8 shared corners; smooth normals are computed by the mesh cache.</summary>
        private static Mesh MakeCube(float h)
        {
            Mesh mesh = new Mesh();
            mesh.vertices = new[]
            {
                new Vector3(-h, -h, -h), new Vector3(h, -h, -h), new Vector3(h, h, -h), new Vector3(-h, h, -h),
                new Vector3(-h, -h, h), new Vector3(h, -h, h), new Vector3(h, h, h), new Vector3(-h, h, h),
            };
            mesh.triangles = new[]
            {
                0, 2, 1, 0, 3, 2,
                4, 5, 6, 4, 6, 7,
                0, 4, 7, 0, 7, 3,
                1, 2, 6, 1, 6, 5,
                3, 7, 6, 3, 6, 2,
                0, 1, 5, 0, 5, 4,
            };
            return mesh;
        }

        private sealed class WhiteTextures : IGlTextureCache
        {
            private readonly GL _gl;
            private readonly uint _white;

            public WhiteTextures(GL gl)
            {
                _gl = gl;
                _white = _gl.GenTexture();
                _gl.BindTexture(TextureTarget.Texture2D, _white);
                byte[] px = { 255, 255, 255, 255 };
                _gl.TexImage2D<byte>(TextureTarget.Texture2D, 0, (int)InternalFormat.Rgba8, 1, 1, 0,
                                     PixelFormat.Rgba, PixelType.UnsignedByte, px);
                _gl.BindTexture(TextureTarget.Texture2D, 0);
            }

            public uint White => _white;

            public uint Get(UnityEngine.Texture texture) => _white;

            public void Invalidate(UnityEngine.Texture texture)
            {
            }

            public void Dispose()
            {
                _gl.DeleteTexture(_white);
            }
        }

        /// <summary>
        /// Offscreen GL 4.1 core context (GLSL 330 is a subset) via CGL, with a color+depth FBO as the target.
        /// CGL contexts need no window and work on any thread, unlike GLFW which must create windows on the main thread.
        /// </summary>
        private sealed class OffscreenGl : IDisposable
        {
            private const string Framework = "/System/Library/Frameworks/OpenGL.framework/OpenGL";
            private const int kCGLPFAAccelerated = 73;
            private const int kCGLPFAOpenGLProfile = 99;
            private const int kCGLOGLPVersion_GL4_Core = 0x4100;
            private const int kCGLPFAColorSize = 8;
            private const int kCGLPFADepthSize = 12;

            [DllImport(Framework)] private static extern int CGLChoosePixelFormat(int[] attribs, out IntPtr pix, out int npix);
            [DllImport(Framework)] private static extern int CGLCreateContext(IntPtr pix, IntPtr share, out IntPtr ctx);
            [DllImport(Framework)] private static extern int CGLSetCurrentContext(IntPtr ctx);
            [DllImport(Framework)] private static extern int CGLDestroyContext(IntPtr ctx);
            [DllImport(Framework)] private static extern int CGLDestroyPixelFormat(IntPtr pix);

            private readonly IntPtr _context;
            private readonly uint _fbo;
            private readonly uint _color;
            private readonly uint _depth;

            private OffscreenGl(IntPtr context, GL gl, int size)
            {
                _context = context;
                Gl = gl;
                _color = gl.GenTexture();
                gl.BindTexture(TextureTarget.Texture2D, _color);
                gl.TexImage2D<byte>(TextureTarget.Texture2D, 0, (int)InternalFormat.Rgba8, (uint)size, (uint)size, 0,
                                    PixelFormat.Rgba, PixelType.UnsignedByte, ReadOnlySpan<byte>.Empty);
                gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)GLEnum.Linear);
                gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)GLEnum.Linear);

                _depth = gl.GenRenderbuffer();
                gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _depth);
                gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.DepthComponent24, (uint)size, (uint)size);

                _fbo = gl.GenFramebuffer();
                gl.BindFramebuffer(FramebufferTarget.Framebuffer, _fbo);
                gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0,
                                        TextureTarget.Texture2D, _color, 0);
                gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment,
                                           RenderbufferTarget.Renderbuffer, _depth);
                gl.Viewport(0, 0, (uint)size, (uint)size);
            }

            public GL Gl { get; }

            public static OffscreenGl Create(int size)
            {
                int[] attribs =
                {
                    kCGLPFAAccelerated,
                    kCGLPFAOpenGLProfile, kCGLOGLPVersion_GL4_Core,
                    kCGLPFAColorSize, 24,
                    kCGLPFADepthSize, 24,
                    0,
                };
                if (CGLChoosePixelFormat(attribs, out IntPtr pix, out int npix) != 0 || pix == IntPtr.Zero || npix == 0)
                    throw new InvalidOperationException("CGLChoosePixelFormat failed");
                int err = CGLCreateContext(pix, IntPtr.Zero, out IntPtr ctx);
                CGLDestroyPixelFormat(pix);
                if (err != 0 || ctx == IntPtr.Zero)
                    throw new InvalidOperationException("CGLCreateContext failed, error " + err);
                if (CGLSetCurrentContext(ctx) != 0)
                {
                    CGLDestroyContext(ctx);
                    throw new InvalidOperationException("CGLSetCurrentContext failed");
                }
                IntPtr lib = NativeLibrary.Load(Framework);
                GL gl = GL.GetApi(new LamdaNativeContext(name =>
                    NativeLibrary.TryGetExport(lib, name, out IntPtr proc) ? proc : IntPtr.Zero));
                return new OffscreenGl(ctx, gl, size);
            }

            public void Dispose()
            {
                Gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
                Gl.DeleteFramebuffer(_fbo);
                Gl.DeleteRenderbuffer(_depth);
                Gl.DeleteTexture(_color);
                CGLSetCurrentContext(IntPtr.Zero);
                CGLDestroyContext(_context);
            }
        }
    }
}
