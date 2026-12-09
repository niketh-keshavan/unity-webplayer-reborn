// CPU-only quad batch for the 2D pass. Quads are appended as six interleaved vertices
// (x, y, u, v, r, g, b, a) in top-left pixel space. Consecutive quads that share a GL texture
// and clip rect merge into one draw command. No GL calls here, so it is unit-testable.

using System;
using System.Collections.Generic;
using UnityEngine;

namespace Uwp.Backend.SilkGL.Gui
{
    /// <summary>Axis-aligned rectangle in top-left-origin pixels.</summary>
    internal readonly struct PixelRect : IEquatable<PixelRect>
    {
        public PixelRect(float x, float y, float width, float height)
        {
            X = x; Y = y; Width = width; Height = height;
        }

        public float X { get; }
        public float Y { get; }
        public float Width { get; }
        public float Height { get; }

        public bool Equals(PixelRect other) =>
            X == other.X && Y == other.Y && Width == other.Width && Height == other.Height;

        public override bool Equals(object? obj) => obj is PixelRect r && Equals(r);

        public override int GetHashCode() => HashCode.Combine(X, Y, Width, Height);
    }

    /// <summary>Texture coordinates. V0 is used on the top edge, V1 on the bottom edge.</summary>
    internal readonly struct GuiUv
    {
        public GuiUv(float u0, float v0, float u1, float v1)
        {
            U0 = u0; V0 = v0; U1 = u1; V1 = v1;
        }

        public float U0 { get; }
        public float V0 { get; }
        public float U1 { get; }
        public float V1 { get; }

        /// <summary>Whole texture, row 0 at the bottom (Unity convention): top edge samples v = 1.</summary>
        public static GuiUv Full => new GuiUv(0f, 1f, 1f, 0f);

        /// <summary>
        /// UV for a normalized source region with (0,0) at the bottom-left (Unity sourceRect). The top edge of the
        /// quad samples the region's top (v = y + height), matching <see cref="Full"/>.
        /// </summary>
        public static GuiUv FromTextureRect(float x, float y, float width, float height)
        {
            return new GuiUv(x, y + height, x + width, y);
        }
    }

    internal sealed class GuiBatch
    {
        /// <summary>x, y, u, v, r, g, b, a.</summary>
        public const int FloatsPerVertex = 8;
        public const int VerticesPerQuad = 6;

        private readonly List<float> _vertices = new List<float>();
        private readonly List<GuiDrawCommand> _commands = new List<GuiDrawCommand>();

        /// <summary>Clip applied to quads added from now on. Null means unclipped.</summary>
        public PixelRect? Clip { get; set; }

        public int VertexCount => _vertices.Count / FloatsPerVertex;

        public IReadOnlyList<GuiDrawCommand> Commands => _commands;

        public void Clear()
        {
            _vertices.Clear();
            _commands.Clear();
            Clip = null;
        }

        /// <summary>Appends a textured, tinted quad. Empty rectangles are dropped.</summary>
        public void AddQuad(PixelRect dst, GuiUv uv, Color tint, uint texture)
        {
            if (!(dst.Width > 0f) || !(dst.Height > 0f)) return;

            float x0 = dst.X, y0 = dst.Y, x1 = dst.X + dst.Width, y1 = dst.Y + dst.Height;

            // Two triangles: (TL, BL, BR) and (TL, BR, TR).
            AddVertex(x0, y0, uv.U0, uv.V0, tint);
            AddVertex(x0, y1, uv.U0, uv.V1, tint);
            AddVertex(x1, y1, uv.U1, uv.V1, tint);
            AddVertex(x0, y0, uv.U0, uv.V0, tint);
            AddVertex(x1, y1, uv.U1, uv.V1, tint);
            AddVertex(x1, y0, uv.U1, uv.V0, tint);

            int first = VertexCount - VerticesPerQuad;
            if (_commands.Count > 0)
            {
                int last = _commands.Count - 1;
                GuiDrawCommand c = _commands[last];
                if (c.Texture == texture && Equals(c.Clip, Clip) && c.FirstVertex + c.VertexCount == first)
                {
                    c.VertexCount += VerticesPerQuad;
                    _commands[last] = c;
                    return;
                }
            }
            _commands.Add(new GuiDrawCommand(texture, first, VerticesPerQuad, Clip));
        }

        /// <summary>Copy of the interleaved vertex data for upload.</summary>
        public float[] ToVertexArray() => _vertices.ToArray();

        private void AddVertex(float x, float y, float u, float v, Color c)
        {
            _vertices.Add(x);
            _vertices.Add(y);
            _vertices.Add(u);
            _vertices.Add(v);
            _vertices.Add(c.r);
            _vertices.Add(c.g);
            _vertices.Add(c.b);
            _vertices.Add(c.a);
        }
    }

    internal struct GuiDrawCommand
    {
        public GuiDrawCommand(uint texture, int firstVertex, int vertexCount, PixelRect? clip)
        {
            Texture = texture;
            FirstVertex = firstVertex;
            VertexCount = vertexCount;
            Clip = clip;
        }

        public uint Texture { get; }
        public int FirstVertex { get; }
        public int VertexCount { get; set; }
        public PixelRect? Clip { get; }
    }
}
