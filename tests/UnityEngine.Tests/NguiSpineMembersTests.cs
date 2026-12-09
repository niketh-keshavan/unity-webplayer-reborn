// Issue #178: members NGUI and Spine bind that the shim lacked. Covers Transform.hasChanged (every kind of change,
// no-op assignments, parent-to-child propagation), Transform.TransformPoint(float,float,float), Camera.eventMask,
// Camera.GetAllCameras, Font.textureRebuildCallback, Mesh.colors32 and MarkDynamic, Color32 conversions, Renderer.sortingOrder,
// Camera.isOrthoGraphic and Material.CopyPropertiesFromMaterial.

using System;
using Xunit;

namespace UnityEngine.Tests
{
    public class NguiSpineMembersTests
    {
        private static Transform NewTransform(string name)
        {
            return new GameObject(name).transform;
        }

        private static Transform Cleared(string name)
        {
            Transform t = NewTransform(name);
            t.hasChanged = false;
            return t;
        }

        // ---- Transform.hasChanged ----

        [Fact]
        public void HasChanged_DefaultsToTrue_AndSetterRoundTrips()
        {
            Transform t = NewTransform("hc-default");
            Assert.True(t.hasChanged); // UNVERIFIED initial value

            t.hasChanged = false;
            Assert.False(t.hasChanged);

            t.hasChanged = true;
            Assert.True(t.hasChanged);
        }

        [Theory]
        [InlineData("position")]
        [InlineData("localPosition")]
        [InlineData("rotation")]
        [InlineData("localRotation")]
        [InlineData("eulerAngles")]
        [InlineData("localEulerAngles")]
        [InlineData("localScale")]
        [InlineData("Translate")]
        [InlineData("Rotate")]
        [InlineData("RotateAround")]
        [InlineData("parent")]
        [InlineData("SetParent")]
        [InlineData("SetParentKeepLocal")]
        public void HasChanged_SetByEachKindOfChange(string kind)
        {
            Transform t = Cleared("hc-" + kind);
            Transform p = NewTransform("hc-parent-" + kind);

            switch (kind)
            {
                case "position": t.position = new Vector3(1f, 2f, 3f); break;
                case "localPosition": t.localPosition = new Vector3(1f, 2f, 3f); break;
                case "rotation": t.rotation = Quaternion.Euler(0f, 90f, 0f); break;
                case "localRotation": t.localRotation = Quaternion.Euler(0f, 90f, 0f); break;
                case "eulerAngles": t.eulerAngles = new Vector3(0f, 45f, 0f); break;
                case "localEulerAngles": t.localEulerAngles = new Vector3(0f, 45f, 0f); break;
                case "localScale": t.localScale = new Vector3(2f, 2f, 2f); break;
                case "Translate": t.Translate(new Vector3(1f, 0f, 0f)); break;
                case "Rotate": t.Rotate(0f, 45f, 0f); break;
                case "RotateAround": t.RotateAround(Vector3.zero, Vector3.up, 30f); break;
                case "parent": t.parent = p; break;
                case "SetParent": t.SetParent(p); break;
                case "SetParentKeepLocal": t.SetParent(p, false); break;
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }

            Assert.True(t.hasChanged, kind);
        }

        [Fact]
        public void HasChanged_NotSetByReadsOrNoOpAssignments()
        {
            Transform t = NewTransform("hc-noop");
            t.position = new Vector3(4f, 0f, 0f);
            t.localScale = new Vector3(2f, 2f, 2f);
            t.hasChanged = false;

            // Reads (world conversions, matrices, the TransformPoint overloads) must not touch the flag.
            _ = t.position;
            _ = t.rotation;
            _ = t.lossyScale;
            _ = t.localToWorldMatrix;
            _ = t.TransformPoint(1f, 2f, 3f);
            _ = t.InverseTransformPoint(Vector3.one);
            Assert.False(t.hasChanged);

            // Assigning the value already stored is not a change (the setters return early on equality).
            t.position = t.position;
            t.localScale = t.localScale;
            t.localRotation = t.localRotation;
            Assert.False(t.hasChanged);
        }

        [Fact]
        public void HasChanged_ClearedOnlyByUserCode()
        {
            Transform t = NewTransform("hc-user");
            t.position = new Vector3(1f, 0f, 0f);
            Assert.True(t.hasChanged);

            // Another change re-raises the flag; nothing else resets it.
            t.hasChanged = false;
            _ = t.TransformPoint(Vector3.one);
            Assert.False(t.hasChanged);
            t.Translate(new Vector3(0f, 1f, 0f));
            Assert.True(t.hasChanged);
        }

        [Fact]
        public void HasChanged_ParentMoveFlagsChildren_ChildMoveDoesNotFlagParent()
        {
            // UNVERIFIED: the shim flags descendants when an ancestor's pose changes, because their world pose moves.
            Transform parent = NewTransform("hc-tree-parent");
            Transform child = NewTransform("hc-tree-child");
            child.parent = parent;
            parent.hasChanged = false;
            child.hasChanged = false;

            parent.position = new Vector3(5f, 0f, 0f);
            Assert.True(parent.hasChanged);
            Assert.True(child.hasChanged);

            parent.hasChanged = false;
            child.hasChanged = false;
            child.position = new Vector3(0f, 1f, 0f);
            Assert.True(child.hasChanged);
            Assert.False(parent.hasChanged);
        }

        // ---- Transform.TransformPoint(float, float, float) ----

        [Fact]
        public void TransformPoint_FloatOverload_EqualsVector3Overload_OnPosedScaledRotatedChild()
        {
            Transform root = NewTransform("tp-root");
            root.position = new Vector3(10f, -3f, 2f);
            root.rotation = Quaternion.Euler(10f, 20f, 30f);
            root.localScale = new Vector3(2f, 3f, 4f);

            Transform child = NewTransform("tp-child");
            child.parent = root;
            child.localPosition = new Vector3(1f, -2f, 0.5f);
            child.localRotation = Quaternion.Euler(0f, 45f, 0f);
            child.localScale = new Vector3(0.5f, 2f, 1f);

            Vector3 viaVector = child.TransformPoint(new Vector3(1f, 2f, 3f));
            Vector3 viaFloats = child.TransformPoint(1f, 2f, 3f);
            Assert.True(viaVector == viaFloats, $"{viaVector} != {viaFloats}");

            Vector3 origin = root.TransformPoint(0f, 0f, 0f);
            Assert.True(origin == root.TransformPoint(Vector3.zero));
        }

        // ---- Camera.eventMask and Camera.GetAllCameras ----

        [Fact]
        public void Camera_EventMask_DefaultsToEverything_AndRoundTrips()
        {
            Camera cam = new GameObject("cam-eventmask").AddComponent<Camera>();
            Assert.Equal(-1, cam.eventMask); // UNVERIFIED default

            cam.eventMask = 0x12;
            Assert.Equal(0x12, cam.eventMask);
        }

        [Fact]
        public void Camera_GetAllCameras_FillsArrayWithLiveCamerasAndReturnsCount()
        {
            new GameObject("cam-all-a").AddComponent<Camera>();
            new GameObject("cam-all-b").AddComponent<Camera>();

            Camera[] live = Camera.allCameras;
            Assert.True(live.Length >= 2);

            var exact = new Camera[live.Length];
            Assert.Equal(live.Length, Camera.GetAllCameras(exact));
            Assert.Equal(live, exact);
        }

        [Fact]
        public void Camera_GetAllCameras_ShortArrayIsFilledFromTheFront()
        {
            new GameObject("cam-short").AddComponent<Camera>();
            Camera[] live = Camera.allCameras;

            var one = new Camera[1];
            int n = Camera.GetAllCameras(one);
            Assert.Equal(1, n); // UNVERIFIED: overflow result
            Assert.Same(live[0], one[0]);
        }

        [Fact]
        public void Camera_GetAllCameras_NullArrayThrows()
        {
            Assert.Throws<ArgumentNullException>(() => Camera.GetAllCameras(null));
        }

        // ---- Camera.isOrthoGraphic (alias of orthographic) ----

        [Fact]
        public void Camera_IsOrthoGraphic_AliasesOrthographic()
        {
            Camera cam = new GameObject("cam-ortho").AddComponent<Camera>();
            cam.isOrthoGraphic = true;
            Assert.True(cam.orthographic);
            Assert.True(cam.isOrthoGraphic);

            cam.orthographic = false;
            Assert.False(cam.isOrthoGraphic);
        }

        // ---- Font.textureRebuildCallback ----

        [Fact]
        public void Font_TextureRebuildCallback_StoresDelegate_AndNeverInvokesIt()
        {
            var font = new Font();
            Assert.Null(font.textureRebuildCallback);

            int calls = 0;
            Font.FontTextureRebuildCallback callback = () => calls++;
            font.textureRebuildCallback = callback;

            Assert.Same(callback, font.textureRebuildCallback);
            Assert.Equal(0, calls); // the shim never rebuilds a Font's texture into the Font object (documented in Font)

            font.textureRebuildCallback = null;
            Assert.Null(font.textureRebuildCallback);
        }

        // ---- Mesh.colors32, Mesh.colors, Mesh.MarkDynamic ----

        [Fact]
        public void Mesh_Colors32_RoundTripsExactly()
        {
            var mesh = new Mesh();
            Color32[] src =
            {
                new Color32(0, 1, 127, 128),
                new Color32(254, 255, 10, 200),
                new Color32(64, 192, 33, 9),
            };

            mesh.colors32 = src;
            Assert.Equal(src, mesh.colors32);
        }

        [Fact]
        public void Mesh_Colors32_AndColorsShareOneStore()
        {
            var mesh = new Mesh();
            mesh.colors32 = new[] { new Color32(255, 0, 51, 128) };

            Color[] asFloat = mesh.colors;
            Assert.Single(asFloat);
            Assert.Equal(1f, asFloat[0].r, 5);
            Assert.Equal(0f, asFloat[0].g, 5);
            Assert.Equal(0.2f, asFloat[0].b, 2);
            Assert.Equal(128f / 255f, asFloat[0].a, 5);

            mesh.colors = new[] { new Color(0f, 0.25f, 1f, 1f) };
            Color32[] asBytes = mesh.colors32;
            Assert.Equal(new Color32(0, 64, 255, 255), asBytes[0]);
        }

        [Fact]
        public void Mesh_Colors32_NullClearsAndEmptyReadsAsEmpty()
        {
            var mesh = new Mesh();
            mesh.colors32 = new[] { new Color32(1, 2, 3, 4) };
            mesh.colors32 = null;
            Assert.Empty(mesh.colors32);
            Assert.Empty(mesh.colors);
        }

        [Fact]
        public void Mesh_MarkDynamic_IsANoOpThatKeepsColours()
        {
            var mesh = new Mesh();
            mesh.colors = new[] { new Color(1f, 0f, 0f, 1f) };

            mesh.MarkDynamic();

            Assert.Single(mesh.colors);
            Assert.Equal(1f, mesh.colors[0].r, 5);
        }

        // ---- Color32 conversions (bound on Color32 by the game) ----

        [Fact]
        public void Color32_ImplicitFromColor_RoundsAndClamps()
        {
            Color32 c = new Color(1f, 0.2f, 0f, 0.25f);
            Assert.Equal(new Color32(255, 51, 0, 64), c);

            Color32 clamped = new Color(2f, -1f, 0.5f, 1.5f);
            Assert.Equal(255, clamped.r);
            Assert.Equal(0, clamped.g);
            Assert.Equal(255, clamped.a);
        }

        [Fact]
        public void Color32_ImplicitToColor_ScalesBytesToUnitRange()
        {
            Color c = new Color32(255, 0, 51, 128);
            Assert.Equal(1f, c.r, 5);
            Assert.Equal(0f, c.g, 5);
            Assert.Equal(0.2f, c.b, 2);
            Assert.Equal(128f / 255f, c.a, 5);
        }

        // ---- Renderer.sortingOrder ----

        [Fact]
        public void Renderer_SortingOrder_StoresValue()
        {
            MeshRenderer r = new GameObject("renderer-sorting").AddComponent<MeshRenderer>();
            Assert.Equal(0, r.sortingOrder);

            r.sortingOrder = -7;
            Assert.Equal(-7, r.sortingOrder);
        }

        // ---- Material.CopyPropertiesFromMaterial ----

        [Fact]
        public void Material_CopyPropertiesFromMaterial_CopiesValuesAndKeepsShader()
        {
            var source = new Material(new Shader());
            source.color = new Color(1f, 0f, 0f, 1f);
            var target = new Material(new Shader());
            Shader targetShader = target.shader;

            target.CopyPropertiesFromMaterial(source);

            Assert.Equal(source.color, target.color);
            Assert.Same(targetShader, target.shader);
        }

        [Fact]
        public void Material_CopyPropertiesFromMaterial_NullSourceThrows()
        {
            var target = new Material(new Shader());
            Assert.Throws<ArgumentNullException>(() => target.CopyPropertiesFromMaterial(null));
        }
    }
}
