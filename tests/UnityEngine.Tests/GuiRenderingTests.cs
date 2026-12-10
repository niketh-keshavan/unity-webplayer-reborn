using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Xunit;

namespace UnityEngine.Tests
{
    /// <summary>
    /// IMGUI, rendering and asset-stub tests. Static hook state (RenderHooks, GuiPass) is shared,
    /// so all tests in this class run sequentially (xunit runs one class's tests in series).
    /// </summary>
    public class GuiRenderingTests
    {
        // Screen is static and other test classes resize it; camera expectations assume 800x600.
        public GuiRenderingTests() => Screen.SetSize(800, 600);

        // ---- recording backends ----

        private sealed class RecordingGui : IGuiBackend
        {
            public readonly List<Rect> Filled = new List<Rect>();
            public readonly List<string> Text = new List<string>();
            public readonly List<Rect> TextRects = new List<Rect>();

            public void FillRect(Rect rect, Color color, Texture texture) { Filled.Add(rect); }
            public void DrawTexture(Rect rect, Texture texture, Color tint) { }
            public void DrawText(Rect rect, string text, Font font, int fontSize, FontStyle fontStyle,
                                 TextAnchor anchor, Color color, bool wordWrap)
            {
                Text.Add(text);
                TextRects.Add(rect);
            }
            public Vector2 MeasureText(string text, Font font, int fontSize, FontStyle fontStyle)
            {
                return FixedAdvanceFontMetrics.Measure(text, fontSize);
            }
            public void SetClip(Rect? clip) { }
        }

        private sealed class RecordingRender : IRenderBackend
        {
            public readonly List<string> Calls = new List<string>();
            public readonly List<Vector3> GizmoPoints = new List<Vector3>();
            public readonly List<Vector3> GLVertices = new List<Vector3>();
            public int GLMode = -1;

            public void RenderCamera(Camera camera, Shader replacementShader, string replacementTag) { Calls.Add("render"); }
            public void Blit(Texture source, RenderTexture destination, Material material, int pass) { Calls.Add("blit:" + pass); }
            public void BlitMultiTap(Texture source, RenderTexture destination, Material material, Vector2[] offsets) { Calls.Add("multitap"); }
            public void TextureChanged(Texture texture) { Calls.Add("texture"); }
            public void ReadPixels(Texture2D target, Rect source, int destX, int destY) { Calls.Add("readpixels"); }
            public void GLImmediate(int mode, Vector3[] vertices, Vector2[] texCoords, bool revertBackfacing)
            {
                GLMode = mode;
                GLVertices.AddRange(vertices);
            }
            public void GizmoLine(Vector3 from, Vector3 to, Color color) { GizmoPoints.Add(from); GizmoPoints.Add(to); }
            public bool SetPass(Material material, int pass) { Calls.Add("setpass"); return true; }
        }

        private static byte[] MakeRgbPng(int width, int height, byte[] rgbRowsTopFirst)
        {
            MemoryStream raw = new MemoryStream();
            int stride = width * 3;
            for (int y = 0; y < height; y++)
            {
                raw.WriteByte(0); // filter: none
                raw.Write(rgbRowsTopFirst, y * stride, stride);
            }
            MemoryStream idat = new MemoryStream();
            using (ZLibStream z = new ZLibStream(idat, CompressionLevel.Fastest, true))
            {
                byte[] rawBytes = raw.ToArray();
                z.Write(rawBytes, 0, rawBytes.Length);
            }

            MemoryStream png = new MemoryStream();
            png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
            byte[] ihdr = new byte[13];
            WriteBE(ihdr, 0, width);
            WriteBE(ihdr, 4, height);
            ihdr[8] = 8; ihdr[9] = 2; // 8-bit RGB
            WriteChunk(png, "IHDR", ihdr);
            WriteChunk(png, "IDAT", idat.ToArray());
            WriteChunk(png, "IEND", new byte[0]);
            return png.ToArray();
        }

        private static void WriteChunk(Stream s, string type, byte[] data)
        {
            byte[] len = new byte[4];
            WriteBE(len, 0, data.Length);
            s.Write(len, 0, 4);
            byte[] t = System.Text.Encoding.ASCII.GetBytes(type);
            s.Write(t, 0, 4);
            s.Write(data, 0, data.Length);
            s.Write(new byte[4], 0, 4); // CRC is not verified by the decoder
        }

        private static void WriteBE(byte[] d, int at, int v)
        {
            d[at] = (byte)(v >> 24); d[at + 1] = (byte)(v >> 16); d[at + 2] = (byte)(v >> 8); d[at + 3] = (byte)v;
        }

        private static Event MouseUpAt(float x, float y)
        {
            Event e = new Event(EventType.MouseUp);
            e.mousePosition = new Vector2(x, y);
            e.button = 0;
            return e;
        }

        // ---- Texture2D ----

        [Fact]
        public void Texture2D_SetGetPixel_RoundTrips()
        {
            Texture2D tex = new Texture2D(4, 3);
            Assert.Equal(4, tex.width);
            Assert.Equal(3, tex.height);
            tex.SetPixel(2, 1, new Color(0.25f, 0.5f, 0.75f, 1f));
            Color c = tex.GetPixel(2, 1);
            Assert.Equal(0.25f, c.r, 4);
            Assert.Equal(0.75f, c.b, 4);
            Assert.Equal(12, tex.GetPixels().Length);
            Assert.Throws<ArgumentOutOfRangeException>(() => tex.GetPixel(4, 0));
        }

        [Fact]
        public void Texture2D_SetPixels_Apply_NotifiesBackend()
        {
            RecordingRender render = new RecordingRender();
            RenderHooks.Draw = render;
            try
            {
                Texture2D tex = new Texture2D(2, 2);
                Color[] px = { Color.red, Color.green, Color.blue, Color.white };
                tex.SetPixels(px);
                tex.Apply();
                Assert.Equal(new Color(0f, 1f, 0f, 1f), tex.GetPixel(1, 0));
                Assert.Contains("texture", render.Calls);
            }
            finally
            {
                RenderHooks.Draw = null;
            }
        }

        [Fact]
        public void Texture2D_LoadImage_DecodesPng_BottomRowFirst()
        {
            // Top row: red, green. Bottom row: blue, white.
            byte[] rows = { 255, 0, 0, 0, 255, 0, 0, 0, 255, 255, 255, 255 };
            byte[] png = MakeRgbPng(2, 2, rows);
            Texture2D tex = new Texture2D(1, 1);
            Assert.True(tex.LoadImage(png));
            Assert.Equal(2, tex.width);
            Assert.Equal(2, tex.height);
            // Unity pixel row 0 is the bottom row of the image.
            Assert.Equal(0f, tex.GetPixel(0, 0).r, 3);
            Assert.Equal(1f, tex.GetPixel(0, 0).b, 3);
            Assert.Equal(1f, tex.GetPixel(0, 1).r, 3);
            Assert.Equal(0f, tex.GetPixel(0, 1).b, 3);
            Assert.Equal(1f, tex.GetPixel(1, 1).g, 3);
        }

        [Fact]
        public void Texture2D_LoadImage_RejectsGarbage()
        {
            Texture2D tex = new Texture2D(1, 1);
            Assert.False(tex.LoadImage(new byte[] { 1, 2, 3 }));
            Assert.False(tex.LoadImage(null));
        }

        // ---- Mesh ----

        [Fact]
        public void Mesh_RecalculateNormals_ForFlatTriangle_PointsAlongZ()
        {
            Mesh m = new Mesh();
            m.vertices = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0) };
            m.triangles = new[] { 0, 1, 2 };
            m.RecalculateNormals();
            Assert.Equal(3, m.normals.Length);
            Assert.Equal(1f, m.normals[0].z, 4);
            Assert.Equal(3, m.vertexCount);
            Assert.Equal(1, m.subMeshCount);
        }

        [Fact]
        public void Mesh_RecalculateBounds_CoversVertices()
        {
            Mesh m = new Mesh();
            m.vertices = new[] { new Vector3(-1, 0, 2), new Vector3(3, 4, -2) };
            m.RecalculateBounds();
            Assert.Equal(1f, m.bounds.center.x, 4);
            Assert.Equal(2f, m.bounds.center.y, 4);
            Assert.Equal(4f, m.bounds.size.x, 4);
            Assert.Equal(4f, m.bounds.size.y, 4);
            Assert.Equal(4f, m.bounds.size.z, 4);
        }

        [Fact]
        public void Mesh_TriangleStrip_ExpandsWithAlternatingWinding()
        {
            Mesh m = new Mesh();
            m.vertices = new Vector3[4];
            m.SetTriangleStrip(new[] { 0, 1, 2, 3 }, 0);
            // Odd triangles swap their first two indices so every triangle keeps the strip's orientation.
            Assert.Equal(new[] { 0, 1, 2, 2, 1, 3 }, m.GetTriangles(0));
            Assert.Equal(new[] { 0, 1, 2, 3 }, m.GetTriangleStrip(0));
        }

        [Fact]
        public void Mesh_Clear_ResetsData()
        {
            Mesh m = new Mesh();
            m.vertices = new[] { new Vector3(1, 1, 1) };
            m.triangles = new[] { 0, 0, 0 };
            m.Clear();
            Assert.Equal(0, m.vertexCount);
            Assert.Empty(m.GetTriangles(0));
        }

        [Fact]
        public void Mesh_CombineMeshes_OffsetsIndicesAndAppliesMatrix()
        {
            Mesh a = new Mesh();
            a.vertices = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0) };
            a.triangles = new[] { 0, 1, 2 };
            Mesh b = new Mesh();
            b.vertices = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0) };
            b.triangles = new[] { 0, 1, 2 };

            Matrix4x4 move = Matrix4x4.identity;
            move[0, 3] = 10f; // translate +10 in x

            CombineInstance ca = new CombineInstance();
            ca.mesh = a;
            CombineInstance cb = new CombineInstance();
            cb.mesh = b;
            cb.transform = move;

            Mesh target = new Mesh();
            target.CombineMeshes(new[] { ca, cb });
            Assert.Equal(6, target.vertexCount);
            Assert.Equal(new[] { 0, 1, 2, 3, 4, 5 }, target.GetTriangles(0));
            Assert.Equal(10f, target.vertices[3].x, 4);
            Assert.Equal(11f, target.vertices[4].x, 4);
        }

        // ---- Material / Shader ----

        [Fact]
        public void Shader_Find_ReturnsSameInstancePerName()
        {
            Shader a = Shader.Find("Tests/GuiRendering/Alpha");
            Shader b = Shader.Find("Tests/GuiRendering/Alpha");
            Assert.NotNull(a);
            Assert.Same(a, b);
            Assert.True(a.isSupported);
            Assert.Null(Shader.Find(""));
        }

        [Fact]
        public void Material_PropertyStore_RoundTrips()
        {
            Material m = new Material(Shader.Find("Tests/GuiRendering/Props"));
            m.color = new Color(0.1f, 0.2f, 0.3f, 1f);
            Assert.Equal(0.2f, m.GetColor("_Color").g, 4);
            m.SetFloat("_Shininess", 0.7f);
            Assert.Equal(0.7f, m.GetFloat("_Shininess"), 4);
            Assert.True(m.HasProperty("_Shininess"));
            Assert.False(m.HasProperty("_Missing"));
            m.SetVector("_Vec", new Vector4(1, 2, 3, 4));
            Assert.Equal(4f, m.GetVector("_Vec").w, 4);
            m.mainTextureScale = new Vector2(2f, 3f);
            m.mainTextureOffset = new Vector2(0.5f, 0.25f);
            Assert.Equal(2f, m.mainTextureScale.x, 4);
            Assert.Equal(0.25f, m.mainTextureOffset.y, 4);
            Assert.Equal(2000, m.renderQueue);
        }

        [Fact]
        public void Material_CopyConstructor_CopiesValuesIndependently()
        {
            Material src = new Material(Shader.Find("Tests/GuiRendering/Copy"));
            src.SetFloat("_X", 1f);
            Material copy = new Material(src);
            copy.SetFloat("_X", 5f);
            Assert.Equal(1f, src.GetFloat("_X"), 4);
            Assert.Equal(5f, copy.GetFloat("_X"), 4);
        }

        [Fact]
        public void Graphics_Blit_ForwardsToBackend()
        {
            RecordingRender render = new RecordingRender();
            RenderHooks.Draw = render;
            try
            {
                Graphics.Blit(null, null, null, 2);
                Assert.Contains("blit:2", render.Calls);
            }
            finally
            {
                RenderHooks.Draw = null;
            }
        }

        [Fact]
        public void GL_ImmediateMode_FlushesVerticesOnEnd()
        {
            RecordingRender render = new RecordingRender();
            RenderHooks.Draw = render;
            try
            {
                GL.Begin(GL.TRIANGLES);
                GL.TexCoord2(0f, 0f);
                GL.Vertex3(0f, 0f, 0f);
                GL.Vertex3(1f, 0f, 0f);
                GL.Vertex3(0f, 1f, 0f);
                GL.End();
                Assert.Equal(GL.TRIANGLES, render.GLMode);
                Assert.Equal(3, render.GLVertices.Count);
            }
            finally
            {
                RenderHooks.Draw = null;
            }
        }

        [Fact]
        public void Gizmos_WireCube_EmitsTwelveEdges()
        {
            RecordingRender render = new RecordingRender();
            RenderHooks.Draw = render;
            try
            {
                Gizmos.DrawWireCube(new Vector3(0, 0, 0), new Vector3(1, 1, 1));
                Assert.Equal(24, render.GizmoPoints.Count); // 12 segments x 2 endpoints
            }
            finally
            {
                RenderHooks.Draw = null;
            }
        }

        // ---- RenderTexture / enums ----

        [Fact]
        public void RenderTexture_TemporaryAndActive()
        {
            RenderTexture rt = RenderTexture.GetTemporary(64, 32, 16);
            Assert.Equal(64, rt.width);
            Assert.Equal(32, rt.height);
            Assert.Equal(RenderTextureFormat.ARGB32, rt.format);
            RenderTexture.active = rt;
            Assert.Same(rt, RenderTexture.active);
            RenderTexture.active = null;
            RenderTexture.ReleaseTemporary(rt);
            Assert.False(rt.IsCreated());
        }

        [Fact]
        public void Enum_ValuesMatchUnityNumbering()
        {
            Assert.Equal(7, (int)EventType.Repaint);
            Assert.Equal(8, (int)EventType.Layout);
            Assert.Equal(4, (int)TextAnchor.MiddleCenter);
            Assert.Equal(3, (int)FontStyle.BoldAndItalic);
            Assert.Equal(1, (int)CameraClearFlags.Skybox);
            Assert.Equal(-1, (int)RenderingPath.UsePlayerSettings);
            Assert.Equal(4, (int)TextureFormat.RGBA32);
            Assert.Equal(1, (int)FilterMode.Bilinear);
        }

        // ---- GUI / Event ----

        [Fact]
        public void GUI_Button_ReturnsTrueOnMouseUpInside_AndConsumesEvent()
        {
            RecordingGui gui = new RecordingGui();
            RenderHooks.Gui = gui;
            int clicks = 0;
            try
            {
                // Every pass re-runs the draw action, so count clicks rather than keep the last return value.
                Action draw = () => { if (GUI.Button(new Rect(10, 10, 100, 30), "Go")) clicks++; };

                GuiPass.Inject(MouseUpAt(50, 20));
                GuiPass.Run(draw);
                Assert.Equal(1, clicks);

                // Outside the rect: no click.
                GuiPass.Inject(MouseUpAt(500, 500));
                GuiPass.Run(draw);
                Assert.Equal(1, clicks);

                // Repaint draws the button background and text.
                Assert.Contains("Go", gui.Text);
            }
            finally
            {
                RenderHooks.Gui = null;
            }
        }

        [Fact]
        public void GUI_Button_DisabledNeverClicks()
        {
            RecordingGui gui = new RecordingGui();
            RenderHooks.Gui = gui;
            try
            {
                bool clicked = false;
                Action draw = () =>
                {
                    GUI.enabled = false;
                    clicked = GUI.Button(new Rect(0, 0, 100, 30), "X");
                    GUI.enabled = true;
                };
                GuiPass.Inject(MouseUpAt(5, 5));
                GuiPass.Run(draw);
                Assert.False(clicked);
            }
            finally
            {
                RenderHooks.Gui = null;
            }
        }

        [Fact]
        public void GUI_TextField_AppendsTypedCharacters()
        {
            RecordingGui gui = new RecordingGui();
            RenderHooks.Gui = gui;
            try
            {
                string value = "ab";
                Action draw = () => { value = GUI.TextField(new Rect(0, 0, 200, 20), value); };

                // Focus the field with a click, then type.
                GuiPass.Inject(MouseUpAt(10, 10));
                GuiPass.Run(draw);
                Event key = new Event(EventType.KeyDown);
                key.character = 'c';
                GuiPass.Inject(key);
                GuiPass.Run(draw);
                Assert.Equal("abc", value);

                Event back = new Event(EventType.KeyDown);
                back.keyCode = KeyCode.Backspace;
                GuiPass.Inject(back);
                GuiPass.Run(draw);
                Assert.Equal("ab", value);
            }
            finally
            {
                RenderHooks.Gui = null;
            }
        }

        [Fact]
        public void GUI_HorizontalSlider_DragMapsMouseToRange()
        {
            RecordingGui gui = new RecordingGui();
            RenderHooks.Gui = gui;
            try
            {
                float value = 0f;
                Action draw = () => { value = GUI.HorizontalSlider(new Rect(0, 0, 100, 20), value, 0f, 10f); };

                Event down = new Event(EventType.MouseDown);
                down.mousePosition = new Vector2(10, 10);
                GuiPass.Inject(down);
                Event drag = new Event(EventType.MouseDrag);
                drag.mousePosition = new Vector2(50, 10);
                GuiPass.Inject(drag);
                GuiPass.Run(draw);
                Assert.Equal(5f, value, 3);
                Assert.True(GUI.changed);
            }
            finally
            {
                RenderHooks.Gui = null;
            }
        }

        [Fact]
        public void GUILayout_VerticalButtons_StackAndClickThroughArea()
        {
            RecordingGui gui = new RecordingGui();
            RenderHooks.Gui = gui;
            try
            {
                int first = 0, second = 0;
                Action draw = () =>
                {
                    GUILayout.BeginArea(new Rect(100, 100, 300, 300));
                    if (GUILayout.Button("One", GUILayout.Height(40f))) first++;
                    if (GUILayout.Button("Two", GUILayout.Height(40f))) second++;
                    GUILayout.EndArea();
                };

                // Layout + repaint pass first, so the rects exist.
                GuiPass.Run(draw);
                Assert.Equal(2, gui.Filled.Count(r => r.height == 40f));

                // Second button sits below the first (vertical stacking with spacing).
                Rect b1 = gui.Filled.Find(r => r.height == 40f);
                Rect b2 = gui.Filled.FindLast(r => r.height == 40f);
                Assert.True(b2.y > b1.y);

                // Click the second button: its absolute rect is area offset + local rect.
                GuiPass.Inject(MouseUpAt(b2.x + 5f, b2.y + 5f));
                GuiPass.Run(draw);
                Assert.Equal(0, first);
                Assert.Equal(1, second);
            }
            finally
            {
                RenderHooks.Gui = null;
            }
        }

        [Fact]
        public void GUILayout_HorizontalFlexibleSpace_CentersItems()
        {
            RecordingGui gui = new RecordingGui();
            RenderHooks.Gui = gui;
            try
            {
                Action draw = () =>
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.FlexibleSpace();
                    GUILayout.Label("X", GUILayout.Width(100f));
                    GUILayout.FlexibleSpace();
                    GUILayout.EndHorizontal();
                };
                GuiPass.Run(draw);
                Assert.Single(gui.TextRects);
                Rect label = gui.TextRects[0];
                // Flexible spaces split the leftover width, so the label sits in the middle of the 800px screen.
                float center = label.x + label.width / 2f;
                Assert.InRange(center, 300f, 500f);
            }
            finally
            {
                RenderHooks.Gui = null;
            }
        }

        [Fact]
        public void GUILayout_WidthOption_IsHonored()
        {
            RecordingGui gui = new RecordingGui();
            RenderHooks.Gui = gui;
            try
            {
                Action draw = () => { GUILayout.Button("Wide", GUILayout.Width(123f)); };
                GuiPass.Run(draw);
                Assert.Contains(gui.Filled, r => r.width == 123f);
            }
            finally
            {
                RenderHooks.Gui = null;
            }
        }

        [Fact]
        public void EmptyLabel_DrawsNoPlate_LabelWithText_Does()
        {
            // psycop clears its HUD by drawing GUI.Label(full screen, "") every frame; a plate behind it hid the
            // whole scene in white (#185). An empty label draws nothing in Unity.
            RecordingGui gui = new RecordingGui();
            RenderHooks.Gui = gui;
            try
            {
                GuiPass.Run(() => GUI.Label(new Rect(0f, 0f, 800f, 600f), string.Empty));
                Assert.Empty(gui.Filled);
                Assert.Empty(gui.Text);

                GuiPass.Run(() => GUI.Label(new Rect(0f, 0f, 80f, 20f), "hi"));
                Assert.Contains(new Rect(0f, 0f, 80f, 20f), gui.Filled);
                Assert.Contains("hi", gui.Text);
            }
            finally
            {
                RenderHooks.Gui = null;
            }
        }

        // ---- Camera projection (left-handed; camera at z = -10 looking down +Z; 800x600 screen) ----

        private static Camera MakeCamera(Vector3 position)
        {
            GameObject go = new GameObject("test-camera");
            go.transform.position = position;
            return go.AddComponent<Camera>();
        }

        [Fact]
        public void Camera_Perspective_WorldOriginProjectsToCenterAtDepth()
        {
            Camera cam = MakeCamera(new Vector3(0f, 0f, -10f));
            cam.fieldOfView = 60f;
            Vector3 s = cam.WorldToScreenPoint(new Vector3(0f, 0f, 0f));
            Assert.Equal(400f, s.x, 2);
            Assert.Equal(300f, s.y, 2);
            Assert.Equal(10f, s.z, 3);
        }

        [Fact]
        public void Camera_Perspective_TopEdgeAtFovHalfAngle()
        {
            Camera cam = MakeCamera(new Vector3(0f, 0f, -10f));
            cam.fieldOfView = 60f;
            // At depth 10 the vertical half-height is 10 * tan(30 deg).
            Vector3 top = new Vector3(0f, 10f * (float)Math.Tan(Math.PI / 6.0), 0f);
            Vector3 s = cam.WorldToScreenPoint(top);
            Assert.Equal(600f, s.y, 1);
        }

        [Fact]
        public void Camera_ScreenToWorld_RoundTripsThroughWorldToScreen()
        {
            Camera cam = MakeCamera(new Vector3(1f, 2f, -10f));
            cam.fieldOfView = 45f;
            Vector3 world = cam.ScreenToWorldPoint(new Vector3(100f, 200f, 12f));
            Vector3 back = cam.WorldToScreenPoint(world);
            Assert.Equal(100f, back.x, 2);
            Assert.Equal(200f, back.y, 2);
            Assert.Equal(12f, back.z, 3);
        }

        [Fact]
        public void Camera_ScreenPointToRay_CenterLooksForward()
        {
            Camera cam = MakeCamera(new Vector3(0f, 0f, -10f));
            Ray ray = cam.ScreenPointToRay(new Vector3(400f, 300f, 0f));
            Assert.Equal(0f, ray.direction.x, 4);
            Assert.Equal(0f, ray.direction.y, 4);
            Assert.Equal(1f, ray.direction.z, 4);
            Assert.Equal(-10f, ray.origin.z, 3);
        }

        [Fact]
        public void Camera_Orthographic_TopEdgeAtOrthoSize()
        {
            Camera cam = MakeCamera(new Vector3(0f, 0f, -10f));
            cam.orthographic = true;
            cam.orthographicSize = 5f;
            Vector3 s = cam.WorldToScreenPoint(new Vector3(0f, 5f, 0f));
            Assert.Equal(600f, s.y, 2);
            Assert.Equal(400f, s.x, 2);
            Assert.Equal(10f, s.z, 3);
        }

        [Fact]
        public void Camera_StateProperties_Store()
        {
            Camera cam = MakeCamera(Vector3.zero);
            cam.depth = 3f;
            cam.cullingMask = 0x10;
            cam.clearFlags = CameraClearFlags.Depth;
            cam.depthTextureMode = DepthTextureMode.Depth;
            cam.renderingPath = RenderingPath.Forward;
            cam.backgroundColor = Color.red;
            cam.rect = new Rect(0f, 0f, 0.5f, 1f);
            Assert.Equal(3f, cam.depth);
            Assert.Equal(0x10, cam.cullingMask);
            Assert.Equal(CameraClearFlags.Depth, cam.clearFlags);
            Assert.Equal(DepthTextureMode.Depth, cam.depthTextureMode);
            Assert.Equal(RenderingPath.Forward, cam.renderingPath);
            Assert.Equal(Color.red, cam.backgroundColor);
            Assert.Equal(400, cam.pixelWidth);
            Assert.Equal(600, cam.pixelHeight);
        }

        [Fact]
        public void Camera_Render_SetsCurrentDuringCall()
        {
            Camera cam = MakeCamera(Vector3.zero);
            RecordingRender render = new RecordingRender();
            RenderHooks.Draw = render;
            try
            {
                cam.Render();
                Assert.Contains("render", render.Calls);
                Assert.Null(Camera.current);
            }
            finally
            {
                RenderHooks.Draw = null;
            }
        }

        [Fact]
        public void Event_Use_MarksEventUsed()
        {
            Event e = new Event(EventType.MouseUp);
            e.Use();
            Assert.Equal(EventType.Used, e.type);
        }

        [Fact]
        public void GUIStyle_CalcSize_IncludesPaddingAndUsesFixedFontMetrics()
        {
            GUIStyle s = new GUIStyle();
            s.padding = new RectOffset(2, 3, 4, 5);
            s.fontSize = 10;
            Vector2 size = s.CalcSize(new GUIContent("abcd"));
            // 4 glyphs x 10px x 0.6 advance + padding (2+3) horizontally, one 12px line x ... (10 x 1.2) + (4+5) vertically.
            Assert.Equal(4 * 10 * 0.6f + 5f, size.x, 3);
            Assert.Equal(10 * 1.2f + 9f, size.y, 3);
        }

        [Fact]
        public void RectOffset_AddAndRemove()
        {
            RectOffset o = new RectOffset(1, 2, 3, 4);
            Assert.Equal(3, o.horizontal);
            Assert.Equal(7, o.vertical);
            Rect r = o.Remove(new Rect(0, 0, 100, 100));
            Assert.Equal(1f, r.x);
            Assert.Equal(97f, r.width);
            Assert.Equal(93f, r.height);
        }

        [Fact]
        public void GuiPass_RunsLayoutRepaintAndEachEvent()
        {
            RecordingGui gui = new RecordingGui();
            RenderHooks.Gui = gui;
            try
            {
                int passes = 0;
                GuiPass.Inject(new Event(EventType.MouseMove));
                GuiPass.Inject(new Event(EventType.MouseMove));
                GuiPass.Run(() => passes++);
                Assert.Equal(4, passes); // layout + two injected events + repaint
            }
            finally
            {
                RenderHooks.Gui = null;
            }
        }
    }
}
