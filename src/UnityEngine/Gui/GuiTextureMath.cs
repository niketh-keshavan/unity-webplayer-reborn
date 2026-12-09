// Pure rectangle math for GUI.DrawTexture scale modes and the Graphics.DrawTexture 9-slice.
// Screen rects use top-left origin pixels (Unity GUI space). Source rects are normalized UV with (0,0)
// at the bottom-left of the texture, as in Graphics.DrawTexture's sourceRect.

using System;
using System.Collections.Generic;

namespace UnityEngine
{
    /// <summary>One textured rectangle to draw: screen destination and the UV region it samples.</summary>
    internal readonly struct TexturePatch
    {
        public TexturePatch(Rect screen, Rect uv)
        {
            Screen = screen;
            Uv = uv;
        }

        public Rect Screen { get; }
        public Rect Uv { get; }
    }

    internal static class GuiTextureMath
    {
        private static readonly Rect FullUv = new Rect(0f, 0f, 1f, 1f);

        /// <summary>
        /// Destination and UV for GUI.DrawTexture(area, image, scaleMode, ..., imageAspect).
        /// StretchToFill fills the area. ScaleToFit keeps the aspect ratio and fits inside, centred.
        /// ScaleAndCrop keeps the aspect ratio, fills the area and crops the overflow evenly on both sides.
        /// A non-positive imageAspect or an empty area falls back to stretching.
        /// </summary>
        internal static TexturePatch FitScaleMode(Rect area, float imageAspect, ScaleMode mode)
        {
            if (mode == ScaleMode.StretchToFill || !(imageAspect > 0f) || !(area.width > 0f) || !(area.height > 0f))
                return new TexturePatch(area, FullUv);

            float areaAspect = area.width / area.height;
            if (mode == ScaleMode.ScaleToFit)
            {
                if (imageAspect > areaAspect)
                {
                    float h = area.width / imageAspect;
                    return new TexturePatch(new Rect(area.x, area.y + (area.height - h) * 0.5f, area.width, h), FullUv);
                }
                float w = area.height * imageAspect;
                return new TexturePatch(new Rect(area.x + (area.width - w) * 0.5f, area.y, w, area.height), FullUv);
            }

            if (mode == ScaleMode.ScaleAndCrop)
            {
                if (imageAspect > areaAspect)
                {
                    float frac = areaAspect / imageAspect;
                    return new TexturePatch(area, new Rect((1f - frac) * 0.5f, 0f, frac, 1f));
                }
                float fracY = imageAspect / areaAspect;
                return new TexturePatch(area, new Rect(0f, (1f - fracY) * 0.5f, 1f, fracY));
            }

            return new TexturePatch(area, FullUv);
        }

        /// <summary>
        /// Splits dst into a 3x3 grid for a 9-slice draw. Border widths are in texels of the full texture
        /// (UNVERIFIED: Unity's docs say "pixels ... not affected by scale"; texel units are assumed). Corners keep
        /// their texel size on screen; edges and centre stretch. Borders are clamped so they never overlap.
        /// Empty cells are dropped, so zero borders produce a single patch covering the whole source region.
        /// </summary>
        internal static List<TexturePatch> Slice9(Rect dst, Rect source, int texWidth, int texHeight,
                                                  int left, int right, int top, int bottom)
        {
            var patches = new List<TexturePatch>(9);
            if (!(dst.width > 0f) || !(dst.height > 0f) || !(source.width > 0f) || !(source.height > 0f))
                return patches;

            float tw = Math.Max(1, texWidth), th = Math.Max(1, texHeight);

            // Screen sizes of the corners (clamped so the rect is never overdrawn).
            float lw = Math.Min(Math.Max(0, left), dst.width);
            float rw = Math.Min(Math.Max(0, right), dst.width - lw);
            float th0 = Math.Min(Math.Max(0, top), dst.height);
            float bh = Math.Min(Math.Max(0, bottom), dst.height - th0);
            float cw = dst.width - lw - rw;
            float ch = dst.height - th0 - bh;

            // UV sizes of the corners inside the source region (border texels converted to UV units).
            float lu = Math.Min(Math.Max(0, left) / tw, source.width);
            float ru = Math.Min(Math.Max(0, right) / tw, source.width - lu);
            float tu = Math.Min(Math.Max(0, top) / th, source.height);
            float bu = Math.Min(Math.Max(0, bottom) / th, source.height - tu);

            float[] screenX = { dst.x, dst.x + lw, dst.xMax - rw };
            float[] screenW = { lw, cw, rw };
            float[] uvX = { source.x, source.x + lu, source.xMax - ru };
            float[] uvW = { lu, source.width - lu - ru, ru };

            // Row 0 is the top of the screen rect, which samples the top of the source (large v).
            float[] screenY = { dst.y, dst.y + th0, dst.yMax - bh };
            float[] screenH = { th0, ch, bh };
            float[] uvY = { source.yMax - tu, source.y + bu, source.y };
            float[] uvH = { tu, source.height - tu - bu, bu };

            for (int row = 0; row < 3; row++)
            {
                if (!(screenH[row] > 0f) || !(uvH[row] > 0f)) continue;
                for (int col = 0; col < 3; col++)
                {
                    if (!(screenW[col] > 0f) || !(uvW[col] > 0f)) continue;
                    patches.Add(new TexturePatch(
                        new Rect(screenX[col], screenY[row], screenW[col], screenH[row]),
                        new Rect(uvX[col], uvY[row], uvW[col], uvH[row])));
                }
            }
            return patches;
        }
    }
}
