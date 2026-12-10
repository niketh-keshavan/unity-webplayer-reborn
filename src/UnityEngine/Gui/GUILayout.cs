// UnityEngine shim: GUILayout with a two-phase layout engine.
//
// Layout pass: every GUILayout call records an entry (leaf or group) in creation order and, when an
// area or root group closes, solves rectangles for its subtree. Other passes replay the same call
// sequence and take rectangles from the same ordered list (cursor), so rects match the Layout pass.
// Rules: vertical children stretch to the group width; horizontal children stretch to its height;
// along the main axis fixed sizes apply, leftover space is shared by ExpandWidth/ExpandHeight and
// FlexibleSpace entries, and entries are separated by Spacing pixels.

using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public class GUILayoutOption
    {
        internal enum OptionKind
        {
            FixedWidth,
            FixedHeight,
            MinWidth,
            MaxWidth,
            MinHeight,
            MaxHeight,
            ExpandWidth,
            ExpandHeight
        }

        internal readonly OptionKind Kind;
        internal readonly float Value;

        internal GUILayoutOption(OptionKind kind, float value)
        {
            Kind = kind;
            Value = value;
        }
    }

    public static partial class GUILayout
    {
        // ---- groups ----

        public static void BeginHorizontal(params GUILayoutOption[] options)
        {
            GuiLayoutEngine.BeginGroup(true, options);
        }

        public static void BeginHorizontal(GUIStyle style, params GUILayoutOption[] options)
        {
            GuiLayoutEngine.BeginGroup(true, options);
        }

        public static void EndHorizontal()
        {
            GuiLayoutEngine.EndGroup();
        }

        public static void BeginVertical(params GUILayoutOption[] options)
        {
            GuiLayoutEngine.BeginGroup(false, options);
        }

        public static void BeginVertical(GUIStyle style, params GUILayoutOption[] options)
        {
            GuiLayoutEngine.BeginGroup(false, options);
        }

        public static void EndVertical()
        {
            GuiLayoutEngine.EndGroup();
        }

        public static void BeginArea(Rect screenRect)
        {
            GuiLayoutEngine.BeginArea(screenRect, null, null);
        }

        public static void BeginArea(Rect screenRect, Texture image)
        {
            GuiLayoutEngine.BeginArea(screenRect, new GUIContent(image), null);
        }

        public static void BeginArea(Rect screenRect, GUIStyle style)
        {
            GuiLayoutEngine.BeginArea(screenRect, null, style);
        }

        public static void BeginArea(Rect screenRect, Texture image, GUIStyle style)
        {
            GuiLayoutEngine.BeginArea(screenRect, new GUIContent(image), style);
        }

        public static void BeginArea(Rect screenRect, GUIContent content, GUIStyle style)
        {
            GuiLayoutEngine.BeginArea(screenRect, content, style);
        }

        public static void BeginArea(Rect screenRect, string text)
        {
            GuiLayoutEngine.BeginArea(screenRect, new GUIContent(text), null);
        }

        public static void BeginArea(Rect screenRect, GUIContent content)
        {
            GuiLayoutEngine.BeginArea(screenRect, content, null);
        }

        public static void BeginArea(Rect screenRect, string text, GUIStyle style)
        {
            GuiLayoutEngine.BeginArea(screenRect, new GUIContent(text), style);
        }

        public static void EndArea()
        {
            GuiLayoutEngine.EndArea();
        }

        /// <summary>Scroll views lay out as a vertical group; scrolling itself is not modelled in M2 (position is returned unchanged).</summary>
        public static Vector2 BeginScrollView(Vector2 scrollPosition, params GUILayoutOption[] options)
        {
            GuiLayoutEngine.BeginGroup(false, options);
            return scrollPosition;
        }

        public static void EndScrollView()
        {
            GuiLayoutEngine.EndGroup();
        }

        // ---- windows ----
        // The window body is laid out as an area the size of the window. The window size is screenRect's
        // width/height, overridden by Width/Height options (and clamped by Min/Max) as in the layout engine.
        // UNVERIFIED: Unity also shrinks an auto-sized window to its content; that is not modelled here.

        public static Rect Window(int id, Rect screenRect, GUI.WindowFunction func, string text, params GUILayoutOption[] options)
        {
            return LayoutWindow(id, screenRect, func, new GUIContent(text), null, options);
        }

        public static Rect Window(int id, Rect screenRect, GUI.WindowFunction func, Texture image, params GUILayoutOption[] options)
        {
            return LayoutWindow(id, screenRect, func, new GUIContent(image), null, options);
        }

        public static Rect Window(int id, Rect screenRect, GUI.WindowFunction func, GUIContent content, params GUILayoutOption[] options)
        {
            return LayoutWindow(id, screenRect, func, content, null, options);
        }

        public static Rect Window(int id, Rect screenRect, GUI.WindowFunction func, string text, GUIStyle style, params GUILayoutOption[] options)
        {
            return LayoutWindow(id, screenRect, func, new GUIContent(text), style, options);
        }

        public static Rect Window(int id, Rect screenRect, GUI.WindowFunction func, Texture image, GUIStyle style, params GUILayoutOption[] options)
        {
            return LayoutWindow(id, screenRect, func, new GUIContent(image), style, options);
        }

        public static Rect Window(int id, Rect screenRect, GUI.WindowFunction func, GUIContent content, GUIStyle style, params GUILayoutOption[] options)
        {
            return LayoutWindow(id, screenRect, func, content, style, options);
        }

        private static Rect LayoutWindow(int id, Rect screenRect, GUI.WindowFunction func, GUIContent content, GUIStyle style, GUILayoutOption[] options)
        {
            LayoutEntry size = new LayoutEntry { BaseW = screenRect.width, BaseH = screenRect.height };
            size.ApplyOptions(options);
            size.ResolvePref();
            Rect window = new Rect(screenRect.x, screenRect.y, size.PrefW, size.PrefH);

            GUI.WindowFunction inner = null;
            if (func != null)
            {
                inner = windowId =>
                {
                    GuiLayoutEngine.BeginArea(new Rect(0f, 0f, window.width, window.height), null, null);
                    try
                    {
                        func(windowId);
                    }
                    finally
                    {
                        GuiLayoutEngine.EndArea();
                    }
                };
            }
            return GUI.DoWindow(id, window, inner, content == null ? string.Empty : content.text, style);
        }

        // ---- spacing ----

        public static void Space(float pixels)
        {
            GUILayoutUtility.GetSpace(pixels);
        }

        public static void FlexibleSpace()
        {
            GUILayoutUtility.GetFlexibleSpace();
        }

        // ---- controls ----

        public static void Label(string text, params GUILayoutOption[] options)
        {
            GUIContent content = new GUIContent(text);
            GUI.DrawLabel(GUILayoutUtility.GetRect(content, GuiSkinLabel(), options), content, GuiSkinLabel());
        }

        public static void Label(Texture image, params GUILayoutOption[] options)
        {
            GUIContent content = new GUIContent(image);
            GUI.DrawLabel(GUILayoutUtility.GetRect(content, GuiSkinLabel(), options), content, GuiSkinLabel());
        }

        public static void Label(GUIContent content, params GUILayoutOption[] options)
        {
            GUI.DrawLabel(GUILayoutUtility.GetRect(content, GuiSkinLabel(), options), content, GuiSkinLabel());
        }

        // GUIStyle overloads: a style name in a call such as GUILayout.Label(text, "box") reaches these through GUIStyle's implicit conversion.
        public static void Label(string text, GUIStyle style, params GUILayoutOption[] options)
        {
            GUIContent content = new GUIContent(text);
            GUI.DrawLabel(GUILayoutUtility.GetRect(content, style, options), content, style);
        }

        public static bool Button(string text, GUIStyle style, params GUILayoutOption[] options)
        {
            GUIContent content = new GUIContent(text);
            return GUI.DoButton(GUILayoutUtility.GetRect(content, style, options), content, style);
        }

        public static bool Button(GUIContent content, GUIStyle style, params GUILayoutOption[] options)
        {
            return GUI.DoButton(GUILayoutUtility.GetRect(content, style, options), content, style);
        }

        public static void Box(string text, params GUILayoutOption[] options)
        {
            GUIStyle style = GUI.skin.box;
            GUIContent content = new GUIContent(text);
            GUI.DrawBox(GUILayoutUtility.GetRect(content, style, options), content, style);
        }

        public static bool Button(string text, params GUILayoutOption[] options)
        {
            GUIContent content = new GUIContent(text);
            GUIStyle style = GUI.skin.button;
            return GUI.DoButton(GUILayoutUtility.GetRect(content, style, options), content, style);
        }

        public static bool Button(Texture image, params GUILayoutOption[] options)
        {
            GUIContent content = new GUIContent(image);
            GUIStyle style = GUI.skin.button;
            return GUI.DoButton(GUILayoutUtility.GetRect(content, style, options), content, style);
        }

        public static bool Button(GUIContent content, params GUILayoutOption[] options)
        {
            GUIStyle style = GUI.skin.button;
            return GUI.DoButton(GUILayoutUtility.GetRect(content, style, options), content, style);
        }

        public static string TextField(string text, params GUILayoutOption[] options)
        {
            GUIStyle style = GUI.skin.textField;
            GUIContent content = new GUIContent(text ?? string.Empty);
            return GUI.TextField(GUILayoutUtility.GetRect(content, style, options), text, style);
        }

        public static bool Toggle(bool value, string text, params GUILayoutOption[] options)
        {
            GUIStyle style = GUI.skin.toggle;
            GUIContent content = new GUIContent(text);
            return GUI.Toggle(GUILayoutUtility.GetRect(content, style, options), value, text, style);
        }

        public static float HorizontalSlider(float value, float leftValue, float rightValue, params GUILayoutOption[] options)
        {
            GUIStyle style = GUI.skin.horizontalSlider;
            GUILayoutOption[] opts = WithExpand(options, true);
            Rect r = GUILayoutUtility.GetRect(0f, style.fixedHeight, style, opts);
            return GUI.HorizontalSlider(r, value, leftValue, rightValue);
        }

        public static float VerticalSlider(float value, float topValue, float bottomValue, params GUILayoutOption[] options)
        {
            GUIStyle style = GUI.skin.verticalSlider;
            GUILayoutOption[] opts = WithExpand(options, false);
            Rect r = GUILayoutUtility.GetRect(style.fixedWidth, 0f, style, opts);
            return GUI.VerticalSlider(r, value, topValue, bottomValue);
        }

        /// <summary>Appends an ExpandWidth (horizontal) or ExpandHeight (vertical) option so sliders take room on the main axis.</summary>
        private static GUILayoutOption[] WithExpand(GUILayoutOption[] options, bool horizontal)
        {
            GUILayoutOption[] source = options ?? new GUILayoutOption[0];
            GUILayoutOption[] result = new GUILayoutOption[source.Length + 1];
            Array.Copy(source, result, source.Length);
            result[source.Length] = horizontal ? ExpandWidth(true) : ExpandHeight(true);
            return result;
        }

        // ---- option factories ----

        public static GUILayoutOption Width(float width)
        {
            return new GUILayoutOption(GUILayoutOption.OptionKind.FixedWidth, width);
        }

        public static GUILayoutOption Height(float height)
        {
            return new GUILayoutOption(GUILayoutOption.OptionKind.FixedHeight, height);
        }

        public static GUILayoutOption MinWidth(float minWidth)
        {
            return new GUILayoutOption(GUILayoutOption.OptionKind.MinWidth, minWidth);
        }

        public static GUILayoutOption MaxWidth(float maxWidth)
        {
            return new GUILayoutOption(GUILayoutOption.OptionKind.MaxWidth, maxWidth);
        }

        public static GUILayoutOption MinHeight(float minHeight)
        {
            return new GUILayoutOption(GUILayoutOption.OptionKind.MinHeight, minHeight);
        }

        public static GUILayoutOption MaxHeight(float maxHeight)
        {
            return new GUILayoutOption(GUILayoutOption.OptionKind.MaxHeight, maxHeight);
        }

        public static GUILayoutOption ExpandWidth(bool expand)
        {
            return new GUILayoutOption(GUILayoutOption.OptionKind.ExpandWidth, expand ? 1f : 0f);
        }

        public static GUILayoutOption ExpandHeight(bool expand)
        {
            return new GUILayoutOption(GUILayoutOption.OptionKind.ExpandHeight, expand ? 1f : 0f);
        }

        private static GUIStyle GuiSkinLabel()
        {
            return GUI.skin.label;
        }
    }

    public static partial class GUILayoutUtility
    {
        public static Rect GetRect(float width, float height, params GUILayoutOption[] options)
        {
            return GuiLayoutEngine.Leaf(width, height, options, false, false);
        }

        public static Rect GetRect(float width, float height, GUIStyle style, params GUILayoutOption[] options)
        {
            return GuiLayoutEngine.Leaf(width, height, options, false, false);
        }

        public static Rect GetRect(GUIContent content, GUIStyle style, params GUILayoutOption[] options)
        {
            Vector2 size = style == null ? new Vector2(0f, 0f) : style.CalcSize(content);
            return GuiLayoutEngine.Leaf(size.x, size.y, options, false, false);
        }

        public static Rect GetLastRect()
        {
            return GuiLayoutEngine.LastRect();
        }

        internal static Rect GetSpace(float pixels)
        {
            return GuiLayoutEngine.Leaf(pixels, pixels, null, true, false);
        }

        internal static Rect GetFlexibleSpace()
        {
            return GuiLayoutEngine.Leaf(0f, 0f, null, false, true);
        }
    }

    /// <summary>One node of the layout tree. Groups hold children; leaves hold a base size.</summary>
    internal sealed class LayoutEntry
    {
        internal bool IsGroup;
        internal bool Horizontal;
        internal bool IsSpace;
        internal bool IsFlexible;
        internal bool IsArea;
        internal float AreaWidth, AreaHeight;

        internal float BaseW, BaseH;
        internal float PrefW, PrefH;
        internal float FixedW = -1f, FixedH = -1f;
        internal float MinW, MinH, MaxW, MaxH;
        internal bool ExpandW, ExpandH;

        internal Rect Rect;
        internal List<LayoutEntry> Children;

        internal void ApplyOptions(GUILayoutOption[] options)
        {
            if (options == null) return;
            foreach (GUILayoutOption o in options)
            {
                if (o == null) continue;
                switch (o.Kind)
                {
                    case GUILayoutOption.OptionKind.FixedWidth: FixedW = o.Value; break;
                    case GUILayoutOption.OptionKind.FixedHeight: FixedH = o.Value; break;
                    case GUILayoutOption.OptionKind.MinWidth: MinW = o.Value; break;
                    case GUILayoutOption.OptionKind.MaxWidth: MaxW = o.Value; break;
                    case GUILayoutOption.OptionKind.MinHeight: MinH = o.Value; break;
                    case GUILayoutOption.OptionKind.MaxHeight: MaxH = o.Value; break;
                    case GUILayoutOption.OptionKind.ExpandWidth: ExpandW = o.Value != 0f; break;
                    case GUILayoutOption.OptionKind.ExpandHeight: ExpandH = o.Value != 0f; break;
                }
            }
        }

        /// <summary>Computes PrefW/PrefH from the base size, fixed sizes and min/max clamps.</summary>
        internal void ResolvePref()
        {
            float w = FixedW >= 0f ? FixedW : BaseW;
            float h = FixedH >= 0f ? FixedH : BaseH;
            if (MinW > 0f && w < MinW) w = MinW;
            if (MaxW > 0f && w > MaxW) w = MaxW;
            if (MinH > 0f && h < MinH) h = MinH;
            if (MaxH > 0f && h > MaxH) h = MaxH;
            PrefW = w;
            PrefH = h;
        }
    }

    /// <summary>Records and solves the GUILayout tree. See the file header for the pass protocol.</summary>
    internal static class GuiLayoutEngine
    {
        internal const float Spacing = 4f;

        private static readonly List<LayoutEntry> All = new List<LayoutEntry>();
        private static readonly Stack<LayoutEntry> Open = new Stack<LayoutEntry>();
        private static int _cursor;
        private static bool _layoutPass;
        private static LayoutEntry _last;

        internal static void BeginPass(bool layout)
        {
            _layoutPass = layout;
            _cursor = 0;
            Open.Clear();
            if (layout) All.Clear();
        }

        internal static void EndPass()
        {
            if (_layoutPass)
            {
                while (Open.Count > 0) EndGroup();
            }
            Open.Clear();
        }

        internal static void BeginGroup(bool horizontal, GUILayoutOption[] options)
        {
            LayoutEntry e;
            if (_layoutPass)
            {
                e = new LayoutEntry { IsGroup = true, Horizontal = horizontal, Children = new List<LayoutEntry>() };
                e.ApplyOptions(options);
                Register(e);
            }
            else
            {
                e = Fetch();
            }
            Open.Push(e);
        }

        internal static void EndGroup()
        {
            if (Open.Count == 0) return;
            LayoutEntry e = Open.Pop();
            if (!_layoutPass) return;

            ComputeGroupBase(e);
            e.ResolvePref();
            if (e.IsArea)
                Solve(e, new Rect(0f, 0f, e.AreaWidth, e.AreaHeight)); // areas solve in area-local coordinates
            else if (Open.Count == 0)
                Solve(e, RootRect());
        }

        internal static void BeginArea(Rect area, GUIContent content, GUIStyle style)
        {
            GUI.DrawAreaBackground(area, content, style);
            LayoutEntry e;
            if (_layoutPass)
            {
                e = new LayoutEntry { IsGroup = true, IsArea = true, Horizontal = false, Children = new List<LayoutEntry>(),
                                      AreaWidth = area.width, AreaHeight = area.height };
                Register(e);
            }
            else
            {
                e = Fetch();
            }
            Open.Push(e);
            GuiState.PushOffset(area);
        }

        internal static void EndArea()
        {
            if (Open.Count == 0) return;
            GuiState.PopOffset();
            EndGroup();
        }

        /// <summary>Leaf control: records its size in the layout pass, returns its solved rect otherwise.</summary>
        internal static Rect Leaf(float baseW, float baseH, GUILayoutOption[] options, bool isSpace, bool isFlexible)
        {
            if (!_layoutPass)
            {
                LayoutEntry f = Fetch();
                _last = f;
                return f.Rect;
            }

            LayoutEntry e = new LayoutEntry { BaseW = baseW, BaseH = baseH, IsSpace = isSpace, IsFlexible = isFlexible };
            if (isSpace && Open.Count > 0)
            {
                // A space only takes room along the parent's main axis.
                if (Open.Peek().Horizontal) e.BaseH = 0f; else e.BaseW = 0f;
            }
            e.ApplyOptions(options);
            e.ResolvePref();
            Register(e);
            if (Open.Count == 0)
                Solve(e, new Rect(0f, 0f, e.PrefW, e.PrefH)); // a root control is just its own size
            _last = e;
            return new Rect(0f, 0f, 0f, 0f);
        }

        internal static Rect LastRect()
        {
            return _last == null ? new Rect(0f, 0f, 0f, 0f) : _last.Rect;
        }

        private static void Register(LayoutEntry e)
        {
            All.Add(e);
            _cursor++;
            if (Open.Count > 0)
            {
                if (Open.Peek().Children == null) Open.Peek().Children = new List<LayoutEntry>();
                Open.Peek().Children.Add(e);
            }
        }

        private static LayoutEntry Fetch()
        {
            LayoutEntry e = _cursor < All.Count ? All[_cursor] : new LayoutEntry { Rect = new Rect(0f, 0f, 0f, 0f) };
            _cursor++;
            _last = e;
            return e;
        }

        private static Rect RootRect()
        {
            return new Rect(0f, 0f, Screen.width, Screen.height);
        }

        private static void ComputeGroupBase(LayoutEntry g)
        {
            int n = g.Children == null ? 0 : g.Children.Count;
            float w = 0f, h = 0f;
            if (g.IsArea)
            {
                w = g.AreaWidth;
                h = g.AreaHeight;
            }
            else if (n > 0)
            {
                if (g.Horizontal)
                {
                    float sum = 0f, maxH = 0f;
                    foreach (LayoutEntry c in g.Children) { sum += c.PrefW; if (c.PrefH > maxH) maxH = c.PrefH; }
                    w = sum + Spacing * (n - 1);
                    h = maxH;
                }
                else
                {
                    float sum = 0f, maxW = 0f;
                    foreach (LayoutEntry c in g.Children) { sum += c.PrefH; if (c.PrefW > maxW) maxW = c.PrefW; }
                    w = maxW;
                    h = sum + Spacing * (n - 1);
                }
            }
            g.BaseW = w;
            g.BaseH = h;
        }

        private static float Main(LayoutEntry e, bool horizontal)
        {
            return horizontal ? e.PrefW : e.PrefH;
        }

        private static bool Expands(LayoutEntry e, bool horizontal)
        {
            return e.IsFlexible || (horizontal ? e.ExpandW : e.ExpandH);
        }

        /// <summary>Assigns rectangles to e and, recursively, to its children (rect is in the parent's local space).</summary>
        private static void Solve(LayoutEntry e, Rect rect)
        {
            e.Rect = rect;
            if (!e.IsGroup || e.Children == null || e.Children.Count == 0) return;

            bool h = e.Horizontal;
            int n = e.Children.Count;
            float available = h ? rect.width : rect.height;
            float used = 0f;
            int flexCount = 0;
            foreach (LayoutEntry c in e.Children)
            {
                used += Main(c, h);
                if (Expands(c, h)) flexCount++;
            }
            float leftover = available - used - Spacing * (n - 1);
            float extra = (flexCount > 0 && leftover > 0f) ? leftover / flexCount : 0f;

            float pos = h ? rect.x : rect.y;
            foreach (LayoutEntry c in e.Children)
            {
                float main = Main(c, h) + (Expands(c, h) ? extra : 0f);
                Rect r;
                if (h)
                {
                    float ch = c.FixedH >= 0f ? Math.Min(c.FixedH, rect.height) : rect.height;
                    r = new Rect(pos, rect.y, main, ch);
                }
                else
                {
                    float cw = c.FixedW >= 0f ? Math.Min(c.FixedW, rect.width) : rect.width;
                    r = new Rect(rect.x, pos, cw, main);
                }
                pos += main + Spacing;
                Solve(c, r);
            }
        }
    }
}
