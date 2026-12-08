// Fallback assets for the GL backend, shipped as embedded resources:
//   Fonts/LiberationSans-{Regular,Bold}.ttf  (SIL OFL 1.1, see Fonts/LICENSE-LiberationSans.txt)
//   Textures/gui_box.png, Textures/missing_texture.png (generated, licensed under AGPL-3.0)
//   Procedural primitive meshes (Cube, Quad, Plane, Sphere, Cylinder, Capsule)
// Resource names are "Uwp.Assets.<file name>" (see the EmbeddedResource item in the csproj).

using System;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace Uwp.Backend.SilkGL.Assets
{
    public static class DefaultAssets
    {
        private static readonly Lazy<byte[]> RegularFont = new Lazy<byte[]>(() => ReadResource("LiberationSans-Regular.ttf"));
        private static readonly Lazy<byte[]> BoldFont = new Lazy<byte[]>(() => ReadResource("LiberationSans-Bold.ttf"));
        private static Texture2D? _cachedGuiBox;

        /// <summary>TrueType bytes of the bundled regular UI font (Liberation Sans, SIL OFL 1.1).</summary>
        public static byte[] RegularFontBytes => RegularFont.Value;

        /// <summary>TrueType bytes of the bundled bold UI font. Italic styles fall back to regular.</summary>
        public static byte[] BoldFontBytes => BoldFont.Value;

        /// <summary>Raw bytes of an embedded asset by file name, e.g. "gui_box.png".</summary>
        public static byte[] ReadResource(string fileName)
        {
            string name = "Uwp.Assets." + fileName;
            using (Stream? s = typeof(DefaultAssets).GetTypeInfo().Assembly.GetManifestResourceStream(name))
            {
                if (s == null) throw new InvalidOperationException("Missing embedded asset: " + name);
                using (MemoryStream ms = new MemoryStream())
                {
                    s.CopyTo(ms);
                    return ms.ToArray();
                }
            }
        }

        /// <summary>Decodes an embedded PNG into a new shim Texture2D (row 0 = bottom, as in Unity).</summary>
        public static Texture2D CreateTexture(string fileName)
        {
            Texture2D texture = new Texture2D(1, 1);
            if (!texture.LoadImage(ReadResource(fileName)))
                throw new InvalidOperationException("Could not decode embedded texture " + fileName);
            return texture;
        }

        /// <summary>Default GUI box background (8x8, 1px border).</summary>
        public static Texture2D CreateGuiBox() => CreateTexture("gui_box.png");

        /// <summary>Checkerboard the shim substitutes for missing textures.</summary>
        public static Texture2D CreateMissingTexture() => CreateTexture("missing_texture.png");

        /// <summary>Creates a procedural mesh for a Unity primitive type.</summary>
        public static Mesh CreatePrimitiveMesh(PrimitiveType type) => PrimitiveMeshes.Create(type);

        /// <summary>
        /// Wires the bundled GUI box texture into <see cref="GUISkin"/> so default <c>GUI.Box</c>
        /// draws use the fallback box background.
        /// </summary>
        public static void InstallDefaultGuiSkin()
        {
            GUISkin.DefaultBoxBackground = GetOrCreateGuiBox;
            if (GuiState.Skin != null && GuiState.Skin.box != null && GuiState.Skin.box.normal.background == null)
            {
                GuiState.Skin.box.normal.background = GetOrCreateGuiBox();
            }
        }

        private static Texture2D GetOrCreateGuiBox()
        {
            if (_cachedGuiBox == null || _cachedGuiBox.m_IsDestroyed)
            {
                _cachedGuiBox = CreateGuiBox();
            }
            return _cachedGuiBox;
        }
    }
}
