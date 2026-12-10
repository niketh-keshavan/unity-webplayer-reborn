// UnityEngine shim: immediate-mode GUI (GUI class).
// Controls draw in the Repaint pass and respond to mouse/keyboard events in input passes.
// Button returns true on MouseUp inside its rect (and consumes the event), as in Unity.

using System;

namespace UnityEngine
{
    public static partial class GUI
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

        public static void Box(Rect position, Texture image)
        {
            DrawBox(position, new GUIContent(image), skin.box);
        }

        public static void Box(Rect position, Texture image, GUIStyle style)
        {
            DrawBox(position, new GUIContent(image), style ?? skin.box);
        }

        public static void Box(Rect position, GUIContent content, GUIStyle style)
        {
            DrawBox(position, content, style ?? skin.box);
        }

        public static void DrawTexture(Rect position, Texture image)
        {
            if (image == null) return;
            if (IsRepaint())
                RenderHooks.Gui.DrawTexture(Adjust(position), image, GuiState.Color);
        }

        public static void DrawTexture(Rect position, Texture image, ScaleMode scaleMode)
        {
            DrawTexture(position, image, scaleMode, true, 0f);
        }

        public static void DrawTexture(Rect position, Texture image, ScaleMode scaleMode, bool alphaBlend)
        {
            DrawTexture(position, image, scaleMode, alphaBlend, 0f);
        }

        /// <summary>
        /// Scale-mode draw (see GuiTextureMath.FitScaleMode). imageAspect of 0 uses the texture's width/height.
        /// UNVERIFIED: alphaBlend=false is drawn with alpha blending as well; the shim has no opaque GUI blend mode.
        /// </summary>
        public static void DrawTexture(Rect position, Texture image, ScaleMode scaleMode, bool alphaBlend, float imageAspect)
        {
            if (image == null || !IsRepaint()) return;
            float aspect = imageAspect > 0f ? imageAspect : (image.height > 0 ? (float)image.width / image.height : 0f);
            TexturePatch patch = GuiTextureMath.FitScaleMode(Adjust(position), aspect, scaleMode);
            RenderHooks.Gui.DrawTextureUv(patch.Screen, image, patch.Uv, GuiState.Color);
        }

        // UNVERIFIED: rounded corners and border widths are accepted and ignored; the image is drawn as a plain rectangle.
        public static void DrawTexture(Rect position, Texture image, ScaleMode scaleMode, bool alphaBlend, float imageAspect,
                                       Color color, float borderWidth, float cornerRadius)
        {
            Color previous = GuiState.Color;
            GuiState.Color = Mul(previous, color);
            try { DrawTexture(position, image, scaleMode, alphaBlend, imageAspect); }
            finally { GuiState.Color = previous; }
        }

        public static void DrawTexture(Rect position, Texture image, ScaleMode scaleMode, bool alphaBlend, float imageAspect,
                                       Color color, Vector4 borderWidths, Vector4 borderRadiuses)
        {
            Color previous = GuiState.Color;
            GuiState.Color = Mul(previous, color);
            try { DrawTexture(position, image, scaleMode, alphaBlend, imageAspect); }
            finally { GuiState.Color = previous; }
        }

        // ---- window z-order ----
        // UNVERIFIED: windows are drawn in call order in this shim, so the bring-to-front/back and focus calls
        // are accepted and do not change draw order or focus. Games that only call them keep running.

        public static void BringWindowToFront(int windowID)
        {
        }

        public static void BringWindowToBack(int windowID)
        {
        }

        public static void FocusWindow(int windowID)
        {
        }

        public static void UnfocusWindow()
        {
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

        // ---- repeat buttons ----

        /// <summary>
        /// Returns true once per frame while the button is held (Unity: every frame the mouse stays down on it).
        /// The press is taken on the input pass and the held state is reported on the Repaint pass, so OnGUI
        /// code that acts on the return value runs once per frame, not once per pass.
        /// </summary>
        public static bool RepeatButton(Rect position, string text)
        {
            return DoRepeatButton(position, new GUIContent(text), skin.button);
        }

        public static bool RepeatButton(Rect position, Texture image)
        {
            return DoRepeatButton(position, new GUIContent(image), skin.button);
        }

        public static bool RepeatButton(Rect position, GUIContent content)
        {
            return DoRepeatButton(position, content, skin.button);
        }

        public static bool RepeatButton(Rect position, string text, GUIStyle style)
        {
            return DoRepeatButton(position, new GUIContent(text), style ?? skin.button);
        }

        public static bool RepeatButton(Rect position, Texture image, GUIStyle style)
        {
            return DoRepeatButton(position, new GUIContent(image), style ?? skin.button);
        }

        public static bool RepeatButton(Rect position, GUIContent content, GUIStyle style)
        {
            return DoRepeatButton(position, content, style ?? skin.button);
        }

        // ---- text input and toggles ----

        public static string TextField(Rect position, string text)
        {
            return TextField(position, text, 0, skin.textField, false);
        }

        public static string TextField(Rect position, string text, int maxLength)
        {
            return TextField(position, text, maxLength, skin.textField, false);
        }

        public static string TextField(Rect position, string text, GUIStyle style)
        {
            return TextField(position, text, 0, style ?? skin.textField, false);
        }

        public static string TextField(Rect position, string text, int maxLength, GUIStyle style)
        {
            return TextField(position, text, maxLength, style ?? skin.textField, false);
        }

        /// <summary>Multi-line text field: Return inserts a newline (see TextField for single-line editing).</summary>
        public static string TextArea(Rect position, string text)
        {
            return TextField(position, text, 0, skin.textArea, true);
        }

        public static string TextArea(Rect position, string text, int maxLength)
        {
            return TextField(position, text, maxLength, skin.textArea, true);
        }

        public static string TextArea(Rect position, string text, GUIStyle style)
        {
            return TextField(position, text, 0, style ?? skin.textArea, true);
        }

        public static string TextArea(Rect position, string text, int maxLength, GUIStyle style)
        {
            return TextField(position, text, maxLength, style ?? skin.textArea, true);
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
            return DoWindow(id, clientRect, func, text, null);
        }

        /// <summary>Shared window body. A null windowStyle uses the skin's window style.</summary>
        internal static Rect DoWindow(int id, Rect clientRect, WindowFunction func, string text, GUIStyle windowStyle)
        {
            NextId();
            Rect abs = Adjust(clientRect);
            if (IsRepaint())
            {
                GUIStyle style = windowStyle ?? skin.window;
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

        /// <summary>Enter/Return, or a newline/carriage-return character (injected events may carry only the character).</summary>
        private static bool IsNewlineKey(Event ev)
        {
            return ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter
                || ev.character == '\n' || ev.character == '\r';
        }

        /// <summary>Background and content of a BeginArea/BeginGroup-style region, drawn at Repaint. Null or empty style draws nothing.</summary>
        internal static void DrawAreaBackground(Rect position, GUIContent content, GUIStyle style)
        {
            if (style == null || !IsRepaint()) return;
            bool hasBackground = style.normal.background != null;
            bool hasContent = content != null && (content.image != null || !string.IsNullOrEmpty(content.text));
            if (!hasBackground && !hasContent) return;

            Rect abs = Adjust(position);
            if (hasBackground)
                RenderHooks.Gui.FillRect(abs, Mul(GuiState.BackgroundColor, GuiState.Color), style.normal.background);
            if (hasContent)
                DrawContent(Padded(abs, style.padding), content, style);
        }

        /// <summary>GUIStyle.Draw: background of the state picked from the flags, then the content. Repaint only.</summary>
        internal static void DrawStyleState(Rect position, GUIContent content, GUIStyle style,
                                            bool isHover, bool isActive, bool on, bool hasKeyboardFocus)
        {
            if (style == null || !IsRepaint()) return;
            GUIStyleState state;
            if (on)
                state = isActive ? style.onActive : (isHover ? style.onHover : style.onNormal);
            else if (isActive)
                state = style.active;
            else if (isHover)
                state = style.hover;
            else if (hasKeyboardFocus)
                state = style.focused;
            else
                state = style.normal;

            Rect abs = Adjust(position);
            if (state != null && state.background != null)
                RenderHooks.Gui.FillRect(abs, Mul(GuiState.BackgroundColor, GuiState.Color), state.background);
            Color tint = state == null ? GuiState.ContentColor : Mul(state.textColor, GuiState.ContentColor);
            DrawContent(Padded(abs, style.padding), content, style, tint);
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

        internal static bool DoRepeatButton(Rect position, GUIContent content, GUIStyle style)
        {
            int id = NextId();
            Rect abs = Adjust(position);
            Event ev = Event.current;
            if (GuiState.Enabled)
            {
                if (ev.type == EventType.MouseDown && ev.button == 0 && Inside(abs, ev.mousePosition))
                {
                    GuiState.HotControl = id;
                    ev.Use();
                }
                else if (ev.type == EventType.MouseUp && GuiState.HotControl == id)
                {
                    GuiState.HotControl = 0;
                    ev.Use();
                }
            }
            bool held = false;
            if (ev.type == EventType.Repaint)
            {
                held = GuiState.Enabled && GuiState.HotControl == id;
                DrawStyled(abs, content, style, GuiState.Enabled);
            }
            return held;
        }

        internal static void DrawLabel(Rect position, GUIContent content, GUIStyle style)
        {
            NextId();
            if (!IsRepaint()) return;
            // The background-less plate stands in for skin art the shim does not have, so it only makes sense behind
            // something: an empty label (a HUD that clears its message, often full screen) draws nothing in Unity.
            bool hasContent = content != null && (content.image != null || !string.IsNullOrEmpty(content.text));
            DrawStyled(Adjust(position), content, style, false, fillWhenNoBackground: hasContent);
        }

        internal static void DrawBox(Rect position, GUIContent content, GUIStyle style)
        {
            NextId();
            if (!IsRepaint()) return;
            if (style?.normal == null) return;
            Rect abs = Adjust(position);
            RenderHooks.Gui.FillRect(abs, Mul(GuiState.BackgroundColor, GuiState.Color), style.normal.background);
            DrawContent(Padded(abs, style.padding), content, style);
        }

        private static void DrawStyled(Rect abs, GUIContent content, GUIStyle style, bool enabled, bool fillWhenNoBackground = true)
        {
            if (style == null) return;
            GUIStyleState state = style.normal;
            if (state == null) return;
            // A style without a background texture normally draws no fill (Unity leaves the framebuffer untouched).
            // Labels keep the legacy white plate: a few games rely on it to make dark text legible.
            if (state.background != null)
                RenderHooks.Gui.FillRect(abs, Mul(GuiState.BackgroundColor, GuiState.Color), state.background);
            else if (fillWhenNoBackground)
                RenderHooks.Gui.FillRect(abs, Mul(GuiState.BackgroundColor, GuiState.Color), null);
            Color tint = Mul(state.textColor, GuiState.ContentColor);
            if (!enabled) tint.a *= 0.5f;
            DrawContent(Padded(abs, style.padding), content, style, tint);
        }

        private static void DrawContent(Rect area, GUIContent content, GUIStyle style, Color? tint = null)
        {
            if (content == null) return;
            area = new Rect(area.x + style.contentOffset.x, area.y + style.contentOffset.y, area.width, area.height);
            Color text = tint ?? Mul(style.normal.textColor, GuiState.ContentColor);
            Rect? clipPrevious = GuiState.Clip;
            if (style.clipping == TextClipping.Clip)
            {
                GuiState.Clip = clipPrevious.HasValue ? IntersectRects(clipPrevious.Value, area) : area;
                RenderHooks.Gui.SetClip(GuiState.Clip);
            }
            if (content.image != null)
                RenderHooks.Gui.DrawTexture(area, content.image, GuiState.Color);
            if (!string.IsNullOrEmpty(content.text))
                RenderHooks.Gui.DrawText(area, content.text, style.font, style.EffectiveFontSize, style.fontStyle,
                                         style.alignment, Mul(text, GuiState.Color), style.wordWrap);
            if (style.clipping == TextClipping.Clip)
            {
                GuiState.Clip = clipPrevious;
                RenderHooks.Gui.SetClip(clipPrevious);
            }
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

        private static string TextField(Rect position, string text, int maxLength, GUIStyle style, bool multiline = false)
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
                else if (multiline && IsNewlineKey(ev) && (maxLength <= 0 || text.Length < maxLength))
                {
                    text += '\n';
                    GuiState.Changed = true;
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

        private static Rect IntersectRects(Rect a, Rect b)
        {
            float x0 = Math.Max(a.x, b.x), y0 = Math.Max(a.y, b.y);
            float x1 = Math.Min(a.x + a.width, b.x + b.width), y1 = Math.Min(a.y + a.height, b.y + b.height);
            return new Rect(x0, y0, Math.Max(0f, x1 - x0), Math.Max(0f, y1 - y0));
        }

        private static Color Mul(Color a, Color b)
        {
            return GuiState.Multiply(a, b);
        }

        private static int NextId()
        {
            return GuiState.NextId();
        }

        // GUI.Window / GUI.ModalWindow remain generated stubs. A faithful window needs per-window rects,
        // drag/raise state and a layout area around the callback; the shim has none of those, and the only
        // bundle that reaches them does not draw a window in the frames we run. Invoking WindowFunction
        // without that state would place the contents at the origin and paint over the scene, so the stub
        // is the honest behaviour until window state is modelled.
    }
}
