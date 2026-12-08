// UnityEngine shim: immediate-mode GUI (GUI class).
// Controls draw in the Repaint pass and respond to mouse/keyboard events in input passes.
// Button returns true on MouseUp inside its rect (and consumes the event), as in Unity.

using System;

namespace UnityEngine
{
    public static class GUI
    {
        public delegate void WindowFunction(int id);

        private const float WindowTitleHeight = 20f;
        private const float SliderThumbWidth = 10f;

        public static Color color
        {
            get { return GuiState.Color; }
            set { GuiState.Color = value; }
        }

        public static Color contentColor
        {
            get { return GuiState.ContentColor; }
            set { GuiState.ContentColor = value; }
        }

        public static Color backgroundColor
        {
            get { return GuiState.BackgroundColor; }
            set { GuiState.BackgroundColor = value; }
        }

        public static bool changed
        {
            get { return GuiState.Changed; }
            set { GuiState.Changed = value; }
        }

        public static bool enabled
        {
            get { return GuiState.Enabled; }
            set { GuiState.Enabled = value; }
        }

        public static int depth
        {
            get { return GuiState.Depth; }
            set { GuiState.Depth = value; }
        }

        public static Matrix4x4 matrix
        {
            get { return GuiState.Matrix; }
            set { GuiState.Matrix = value; }
        }

        public static string tooltip
        {
            get { return GuiState.Tooltip; }
            set { GuiState.Tooltip = value ?? string.Empty; }
        }

        public static GUISkin skin
        {
            get
            {
                if (GuiState.Skin == null) GuiState.Skin = new GUISkin();
                return GuiState.Skin;
            }
            set { GuiState.Skin = value; }
        }

        // ---- labels, boxes, textures ----

        public static void Label(Rect position, string text)
        {
            DrawLabel(position, new GUIContent(text), skin.label);
        }

        public static void Label(Rect position, Texture image)
        {
            DrawLabel(position, new GUIContent(image), skin.label);
        }

        public static void Label(Rect position, GUIContent content)
        {
            DrawLabel(position, content, skin.label);
        }

        public static void Label(Rect position, string text, GUIStyle style)
        {
            DrawLabel(position, new GUIContent(text), style ?? skin.label);
        }

        public static void Label(Rect position, GUIContent content, GUIStyle style)
        {
            DrawLabel(position, content, style ?? skin.label);
        }

        public static void Box(Rect position, string text)
        {
            DrawBox(position, new GUIContent(text), skin.box);
        }

        public static void Box(Rect position, GUIContent content)
        {
            DrawBox(position, content, skin.box);
        }

        public static void Box(Rect position, string text, GUIStyle style)
        {
            DrawBox(position, new GUIContent(text), style ?? skin.box);
        }

        public static void DrawTexture(Rect position, Texture image)
        {
            if (image == null) return;
            if (IsRepaint())
                RenderHooks.Gui.DrawTexture(Adjust(position), image, GuiState.Color);
        }

        // ---- buttons ----

        public static bool Button(Rect position, string text)
        {
            return DoButton(position, new GUIContent(text), skin.button);
        }

        public static bool Button(Rect position, Texture image)
        {
            return DoButton(position, new GUIContent(image), skin.button);
        }

        public static bool Button(Rect position, GUIContent content)
        {
            return DoButton(position, content, skin.button);
        }

        public static bool Button(Rect position, string text, GUIStyle style)
        {
            return DoButton(position, new GUIContent(text), style ?? skin.button);
        }

        public static bool Button(Rect position, GUIContent content, GUIStyle style)
        {
            return DoButton(position, content, style ?? skin.button);
        }

        // ---- text input and toggles ----

        public static string TextField(Rect position, string text)
        {
            return TextField(position, text, 0, skin.textField);
        }

        public static string TextField(Rect position, string text, int maxLength)
        {
            return TextField(position, text, maxLength, skin.textField);
        }

        public static string TextField(Rect position, string text, GUIStyle style)
        {
            return TextField(position, text, 0, style ?? skin.textField);
        }

        public static bool Toggle(Rect position, bool value, string text)
        {
            return DoToggle(position, value, new GUIContent(text), skin.toggle);
        }

        public static bool Toggle(Rect position, bool value, string text, GUIStyle style)
        {
            return DoToggle(position, value, new GUIContent(text), style ?? skin.toggle);
        }

        public static float HorizontalSlider(Rect position, float value, float leftValue, float rightValue)
        {
            return DoSlider(position, value, leftValue, rightValue, false);
        }

        public static float VerticalSlider(Rect position, float value, float topValue, float bottomValue)
        {
            return DoSlider(position, value, topValue, bottomValue, true);
        }

        // ---- windows and groups ----

        public static Rect Window(int id, Rect clientRect, WindowFunction func, string text)
        {
            NextId();
            Rect abs = Adjust(clientRect);
            if (IsRepaint())
            {
                GUIStyle style = skin.window;
                RenderHooks.Gui.FillRect(abs, Mul(GuiState.BackgroundColor, GuiState.Color), style.normal.background);
                if (!string.IsNullOrEmpty(text))
                {
                    Rect titleRect = new Rect(abs.x, abs.y, abs.width, WindowTitleHeight);
                    RenderHooks.Gui.DrawText(titleRect, text, style.font, style.EffectiveFontSize, FontStyle.Bold,
                                             TextAnchor.MiddleCenter, Mul(style.normal.textColor, GuiState.ContentColor), false);
                }
            }
            if (func != null)
            {
                GuiState.PushOffset(clientRect);
                try
                {
                    func(id);
                }
                finally
                {
                    GuiState.PopOffset();
                }
            }
            return clientRect;
        }

        public static void DragWindow()
        {
        }

        public static void DragWindow(Rect position)
        {
        }

        public static void BeginGroup(Rect position)
        {
            GuiState.PushOffset(position);
        }

        public static void BeginGroup(Rect position, string text)
        {
            GuiState.PushOffset(position);
        }

        public static void BeginGroup(Rect position, GUIContent content)
        {
            GuiState.PushOffset(position);
        }

        public static void BeginGroup(Rect position, GUIStyle style)
        {
            GuiState.PushOffset(position);
        }

        public static void EndGroup()
        {
            GuiState.PopOffset();
        }

        public static void SetNextControlName(string name)
        {
            GuiState.NextControlName = name ?? string.Empty;
        }

        public static string GetNameOfFocusedControl()
        {
            return GuiState.FocusedControlName;
        }

        public static void FocusControl(string name)
        {
            GuiState.FocusedControlName = name ?? string.Empty;
        }

        // ---- internals shared with GUILayout ----

        internal static Rect Adjust(Rect r)
        {
            Vector2 o = GuiState.Offset;
            return new Rect(r.x + o.x, r.y + o.y, r.width, r.height);
        }

        internal static bool IsRepaint()
        {
            return Event.current.type == EventType.Repaint;
        }

        internal static bool Inside(Rect r, Vector2 p)
        {
            return p.x >= r.x && p.x < r.x + r.width && p.y >= r.y && p.y < r.y + r.height;
        }

        internal static Rect Padded(Rect r, RectOffset padding)
        {
            return padding == null ? r : padding.Remove(r);
        }

        internal static bool DoButton(Rect position, GUIContent content, GUIStyle style)
        {
            NextId();
            Rect abs = Adjust(position);
            Event ev = Event.current;
            bool clicked = false;
            if (ev.type == EventType.MouseUp && GuiState.Enabled && ev.button == 0 && Inside(abs, ev.mousePosition))
            {
                clicked = true;
                ev.Use();
            }
            if (ev.type == EventType.Repaint)
                DrawStyled(abs, content, style, GuiState.Enabled);
            return clicked;
        }

        internal static void DrawLabel(Rect position, GUIContent content, GUIStyle style)
        {
            NextId();
            if (!IsRepaint()) return;
            DrawStyled(Adjust(position), content, style, false);
        }

        internal static void DrawBox(Rect position, GUIContent content, GUIStyle style)
        {
            NextId();
            if (!IsRepaint()) return;
            Rect abs = Adjust(position);
            RenderHooks.Gui.FillRect(abs, Mul(GuiState.BackgroundColor, GuiState.Color), style.normal.background);
            DrawContent(Padded(abs, style.padding), content, style);
        }

        private static void DrawStyled(Rect abs, GUIContent content, GUIStyle style, bool enabled)
        {
            GUIStyleState state = style.normal;
            RenderHooks.Gui.FillRect(abs, Mul(GuiState.BackgroundColor, GuiState.Color), state.background);
            Color tint = Mul(state.textColor, GuiState.ContentColor);
            if (!enabled) tint.a *= 0.5f;
            DrawContent(Padded(abs, style.padding), content, style, tint);
        }

        private static void DrawContent(Rect area, GUIContent content, GUIStyle style, Color? tint = null)
        {
            if (content == null) return;
            Color text = tint ?? Mul(style.normal.textColor, GuiState.ContentColor);
            if (content.image != null)
                RenderHooks.Gui.DrawTexture(area, content.image, GuiState.Color);
            if (!string.IsNullOrEmpty(content.text))
                RenderHooks.Gui.DrawText(area, content.text, style.font, style.EffectiveFontSize, style.fontStyle,
                                         style.alignment, Mul(text, GuiState.Color), style.wordWrap);
        }

        private static bool DoToggle(Rect position, bool value, GUIContent content, GUIStyle style)
        {
            NextId();
            Rect abs = Adjust(position);
            Event ev = Event.current;
            if (ev.type == EventType.MouseUp && GuiState.Enabled && ev.button == 0 && Inside(abs, ev.mousePosition))
            {
                value = !value;
                GuiState.Changed = true;
                ev.Use();
            }
            if (ev.type == EventType.Repaint)
                DrawStyled(abs, content, style, GuiState.Enabled);
            return value;
        }

        private static string TextField(Rect position, string text, int maxLength, GUIStyle style)
        {
            int id = NextId();
            Rect abs = Adjust(position);
            Event ev = Event.current;
            text = text ?? string.Empty;
            if (ev.type == EventType.MouseUp && GuiState.Enabled && ev.button == 0 && Inside(abs, ev.mousePosition))
            {
                GuiState.KeyboardControl = id;
                GuiState.FocusedControlName = GuiState.NextControlName;
                ev.Use();
            }
            if (GuiState.Enabled && GuiState.KeyboardControl == id && ev.type == EventType.KeyDown)
            {
                if (ev.keyCode == KeyCode.Backspace)
                {
                    if (text.Length > 0)
                    {
                        text = text.Substring(0, text.Length - 1);
                        GuiState.Changed = true;
                    }
                    ev.Use();
                }
                else if (ev.character >= ' ' && ev.character != 127 && (maxLength <= 0 || text.Length < maxLength))
                {
                    text += ev.character;
                    GuiState.Changed = true;
                    ev.Use();
                }
            }
            if (ev.type == EventType.Repaint)
                DrawStyled(abs, new GUIContent(text), style, GuiState.Enabled);
            return text;
        }

        private static float DoSlider(Rect position, float value, float from, float to, bool vertical)
        {
            int id = NextId();
            Rect abs = Adjust(position);
            Event ev = Event.current;
            float min = Math.Min(from, to), max = Math.Max(from, to);

            if (GuiState.Enabled)
            {
                if (ev.type == EventType.MouseDown && ev.button == 0 && Inside(abs, ev.mousePosition))
                {
                    GuiState.HotControl = id;
                    ev.Use();
                }
                else if (ev.type == EventType.MouseDrag && GuiState.HotControl == id)
                {
                    float t = vertical
                        ? (ev.mousePosition.y - abs.y) / Math.Max(abs.height, 1e-6f)
                        : (ev.mousePosition.x - abs.x) / Math.Max(abs.width, 1e-6f);
                    t = t < 0f ? 0f : (t > 1f ? 1f : t);
                    float next = from + t * (to - from);
                    next = next < min ? min : (next > max ? max : next);
                    if (next != value)
                    {
                        value = next;
                        GuiState.Changed = true;
                    }
                    ev.Use();
                }
                else if (ev.type == EventType.MouseUp && GuiState.HotControl == id)
                {
                    GuiState.HotControl = 0;
                    ev.Use();
                }
            }

            if (ev.type == EventType.Repaint)
            {
                GUIStyle track = vertical ? skin.verticalSlider : skin.horizontalSlider;
                RenderHooks.Gui.FillRect(abs, Mul(GuiState.BackgroundColor, GuiState.Color), track.normal.background);
                float span = to - from;
                float t = Math.Abs(span) < 1e-12f ? 0f : (value - from) / span;
                t = t < 0f ? 0f : (t > 1f ? 1f : t);
                Rect thumb = vertical
                    ? new Rect(abs.x, abs.y + t * (abs.height - SliderThumbWidth), abs.width, SliderThumbWidth)
                    : new Rect(abs.x + t * (abs.width - SliderThumbWidth), abs.y, SliderThumbWidth, abs.height);
                RenderHooks.Gui.FillRect(thumb, Mul(skin.horizontalSliderThumb.normal.textColor, GuiState.Color), null);
            }
            return value;
        }

        private static Color Mul(Color a, Color b)
        {
            return GuiState.Multiply(a, b);
        }

        private static int NextId()
        {
            return GuiState.NextId();
        }
    }
}
