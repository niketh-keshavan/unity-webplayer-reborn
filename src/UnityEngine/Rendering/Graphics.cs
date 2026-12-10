// UnityEngine shim: Graphics (blits), GL (immediate mode), Gizmos (debug lines).
// All drawing is forwarded to RenderHooks.Draw; with the default backend these are no-ops.

using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public static partial class Graphics
    {
        public static void Blit(Texture source, RenderTexture dest)
        {
            RenderHooks.Draw.Blit(source, dest, null, 0);
        }

        public static void Blit(Texture source, RenderTexture dest, Material mat)
        {
            RenderHooks.Draw.Blit(source, dest, mat, 0);
        }

        public static void Blit(Texture source, RenderTexture dest, Material mat, int pass)
        {
            RenderHooks.Draw.Blit(source, dest, mat, pass);
        }

        public static void BlitMultiTap(Texture source, RenderTexture dest, Material mat, Vector2[] offsets)
        {
            if (offsets == null) throw new ArgumentNullException("offsets");
            RenderHooks.Draw.BlitMultiTap(source, dest, mat, offsets);
        }

        // ---- DrawTexture: screen-space quads (top-left pixels). Drawn only while the GUI/2D pass records a
        // Repaint event (Unity: call from OnGUI only in EventType.Repaint). Outside that pass the hook is a no-op.
        // UNVERIFIED: a custom Material and the pass index are accepted but ignored; the texture is drawn with
        // the GUI texture shader. The colour argument uses Unity's neutral value (0.5 = unchanged), see NeutralTint.

        private static readonly Rect FullSource = new Rect(0f, 0f, 1f, 1f);
        private static readonly Color NeutralColor = new Color(0.5f, 0.5f, 0.5f, 0.5f);

        public static void DrawTexture(Rect screenRect, Texture texture)
        {
            DrawTextureCore(screenRect, texture, FullSource, 0, 0, 0, 0, NeutralColor);
        }

        public static void DrawTexture(Rect screenRect, Texture texture, Material mat)
        {
            DrawTextureCore(screenRect, texture, FullSource, 0, 0, 0, 0, NeutralColor);
        }

        public static void DrawTexture(Rect screenRect, Texture texture, Material mat, int pass)
        {
            DrawTextureCore(screenRect, texture, FullSource, 0, 0, 0, 0, NeutralColor);
        }

        public static void DrawTexture(Rect screenRect, Texture texture, int leftBorder, int rightBorder, int topBorder, int bottomBorder)
        {
            DrawTextureCore(screenRect, texture, FullSource, leftBorder, rightBorder, topBorder, bottomBorder, NeutralColor);
        }

        public static void DrawTexture(Rect screenRect, Texture texture, int leftBorder, int rightBorder, int topBorder, int bottomBorder, Material mat)
        {
            DrawTextureCore(screenRect, texture, FullSource, leftBorder, rightBorder, topBorder, bottomBorder, NeutralColor);
        }

        public static void DrawTexture(Rect screenRect, Texture texture, int leftBorder, int rightBorder, int topBorder, int bottomBorder, Material mat, int pass)
        {
            DrawTextureCore(screenRect, texture, FullSource, leftBorder, rightBorder, topBorder, bottomBorder, NeutralColor);
        }

        public static void DrawTexture(Rect screenRect, Texture texture, Rect sourceRect, int leftBorder, int rightBorder, int topBorder, int bottomBorder)
        {
            DrawTextureCore(screenRect, texture, sourceRect, leftBorder, rightBorder, topBorder, bottomBorder, NeutralColor);
        }

        public static void DrawTexture(Rect screenRect, Texture texture, Rect sourceRect, int leftBorder, int rightBorder, int topBorder, int bottomBorder, Material mat)
        {
            DrawTextureCore(screenRect, texture, sourceRect, leftBorder, rightBorder, topBorder, bottomBorder, NeutralColor);
        }

        public static void DrawTexture(Rect screenRect, Texture texture, Rect sourceRect, int leftBorder, int rightBorder, int topBorder, int bottomBorder, Material mat, int pass)
        {
            DrawTextureCore(screenRect, texture, sourceRect, leftBorder, rightBorder, topBorder, bottomBorder, NeutralColor);
        }

        public static void DrawTexture(Rect screenRect, Texture texture, Rect sourceRect, int leftBorder, int rightBorder, int topBorder, int bottomBorder, Color color)
        {
            DrawTextureCore(screenRect, texture, sourceRect, leftBorder, rightBorder, topBorder, bottomBorder, color);
        }

        public static void DrawTexture(Rect screenRect, Texture texture, Rect sourceRect, int leftBorder, int rightBorder, int topBorder, int bottomBorder, Color color, Material mat)
        {
            DrawTextureCore(screenRect, texture, sourceRect, leftBorder, rightBorder, topBorder, bottomBorder, color);
        }

        public static void DrawTexture(Rect screenRect, Texture texture, Rect sourceRect, int leftBorder, int rightBorder, int topBorder, int bottomBorder, Color color, Material mat, int pass)
        {
            DrawTextureCore(screenRect, texture, sourceRect, leftBorder, rightBorder, topBorder, bottomBorder, color);
        }

        private static void DrawTextureCore(Rect screenRect, Texture texture, Rect sourceRect,
                                            int leftBorder, int rightBorder, int topBorder, int bottomBorder, Color color)
        {
            if (texture == null) return;
            if (Event.current == null || Event.current.type != EventType.Repaint) return;

            Color tint = NeutralTint(color);
            foreach (TexturePatch patch in GuiTextureMath.Slice9(screenRect, sourceRect, texture.width, texture.height,
                                                                 leftBorder, rightBorder, topBorder, bottomBorder))
            {
                RenderHooks.Gui.DrawTextureUv(patch.Screen, texture, patch.Uv, tint);
            }
        }

        /// <summary>Maps the documented neutral colour (0.5, 0.5, 0.5, 0.5) to an unmodified tint of 1. UNVERIFIED scaling.</summary>
        internal static Color NeutralTint(Color c)
        {
            return new Color(Math.Min(1f, c.r * 2f), Math.Min(1f, c.g * 2f), Math.Min(1f, c.b * 2f), Math.Min(1f, c.a * 2f));
        }
    }

    /// <summary>Immediate-mode geometry. Vertices recorded between Begin/End are flushed to the backend on End().</summary>
    public static partial class GL
    {
        public const int LINES = 1;
        public const int LINE_STRIP = 2;
        public const int TRIANGLES = 4;
        public const int TRIANGLE_STRIP = 5;
        public const int QUADS = 7;

        private static readonly List<Vector3> Vertices = new List<Vector3>();
        private static readonly List<Vector2> TexCoords = new List<Vector2>();
        private static readonly Stack<Matrix4x4> MatrixStack = new Stack<Matrix4x4>();
        private static Vector2 _currentUv = new Vector2(0f, 0f);
        private static int _mode = -1;
        private static bool _revertBackfacing;
        private static bool _ortho;
        private static Matrix4x4 _modelview = Matrix4x4.identity;
        private static Rect _viewport;

        /// <summary>
        /// The matrix GUI frameworks read back to place controls on screen. It is managed state: the immediate-mode
        /// backend draws the vertices it is given, so the value only has to round-trip what the caller stored.
        /// </summary>
        public static Matrix4x4 modelview
        {
            get { return _modelview; }
            set { _modelview = value; }
        }

        public static void LoadIdentity()
        {
            _modelview = Matrix4x4.identity;
        }

        /// <summary>Records the current viewport. Masked GUI groups read it back through this call only.</summary>
        public static void Viewport(Rect pixelRect)
        {
            _viewport = pixelRect;
        }

        internal static Rect ViewportRect
        {
            get { return _viewport; }
        }

        public static void Begin(int mode)
        {
            if (_mode != -1) End();
            _mode = mode;
            Vertices.Clear();
            TexCoords.Clear();
        }

        public static void End()
        {
            if (_mode == -1) return;
            RenderHooks.Draw.GLImmediate(_mode, Vertices.ToArray(), TexCoords.ToArray(), _revertBackfacing);
            _mode = -1;
            Vertices.Clear();
            TexCoords.Clear();
        }

        public static void Vertex3(float x, float y, float z)
        {
            Vertices.Add(new Vector3(x, y, z));
            TexCoords.Add(_currentUv);
        }

        public static void TexCoord2(float x, float y)
        {
            _currentUv = new Vector2(x, y);
        }

        public static void MultiTexCoord2(int unit, float x, float y)
        {
            if (unit == 0) _currentUv = new Vector2(x, y);
        }

        public static void PushMatrix()
        {
            MatrixStack.Push(_modelview);
        }

        public static void PopMatrix()
        {
            _modelview = MatrixStack.Count > 0 ? MatrixStack.Pop() : Matrix4x4.identity;
        }

        public static void LoadOrtho()
        {
            _ortho = true;
        }

        public static void SetRevertBackfacing(bool revertBackFaces)
        {
            _revertBackfacing = revertBackFaces;
        }

        public static void Clear(bool clearDepth, bool clearColor, Color backgroundColor)
        {
        }

        public static bool isOrthographic
        {
            get { return _ortho; }
        }
    }

    /// <summary>Editor gizmos. Lines are forwarded to the backend, transformed by Gizmos.matrix.</summary>
    public static partial class Gizmos
    {
        private static Color _color = new Color(1f, 1f, 1f, 1f);
        private static Matrix4x4 _matrix = Matrix4x4.identity;

        public static Color color
        {
            get { return _color; }
            set { _color = value; }
        }

        public static Matrix4x4 matrix
        {
            get { return _matrix; }
            set { _matrix = value; }
        }

        public static void DrawLine(Vector3 from, Vector3 to)
        {
            RenderHooks.Draw.GizmoLine(_matrix.MultiplyPoint(from), _matrix.MultiplyPoint(to), _color);
        }

        public static void DrawWireCube(Vector3 center, Vector3 size)
        {
            float hx = size.x * 0.5f, hy = size.y * 0.5f, hz = size.z * 0.5f;
            Vector3[] c = new Vector3[8];
            for (int i = 0; i < 8; i++)
            {
                float sx = (i & 1) == 0 ? -hx : hx;
                float sy = (i & 2) == 0 ? -hy : hy;
                float sz = (i & 4) == 0 ? -hz : hz;
                c[i] = new Vector3(center.x + sx, center.y + sy, center.z + sz);
            }
            // Edges connect corners whose index differs in exactly one bit.
            for (int i = 0; i < 8; i++)
                for (int bit = 1; bit <= 4; bit <<= 1)
                    if ((i & bit) == 0)
                        DrawLine(c[i], c[i | bit]);
        }

        /// <summary>Filled cubes are drawn as wireframes in M2 (no fill primitive in the gizmo backend).</summary>
        public static void DrawCube(Vector3 center, Vector3 size)
        {
            DrawWireCube(center, size);
        }

        public static void DrawWireSphere(Vector3 center, float radius)
        {
            const int segments = 24;
            for (int axis = 0; axis < 3; axis++)
            {
                Vector3 prev = Circle(center, radius, axis, 0, segments);
                for (int s = 1; s <= segments; s++)
                {
                    Vector3 next = Circle(center, radius, axis, s, segments);
                    DrawLine(prev, next);
                    prev = next;
                }
            }
        }

        public static void DrawSphere(Vector3 center, float radius)
        {
            DrawWireSphere(center, radius);
        }

        private static Vector3 Circle(Vector3 center, float radius, int axis, int step, int segments)
        {
            double a = 2.0 * Math.PI * step / segments;
            float c = (float)Math.Cos(a) * radius, s = (float)Math.Sin(a) * radius;
            switch (axis)
            {
                case 0: return new Vector3(center.x, center.y + c, center.z + s);
                case 1: return new Vector3(center.x + c, center.y, center.z + s);
                default: return new Vector3(center.x + c, center.y + s, center.z);
            }
        }
    }
}
