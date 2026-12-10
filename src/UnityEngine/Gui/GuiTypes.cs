// UnityEngine shim: IMGUI style/content types, GUI skin, and the GUI-based components
// (GUIElement / GUIText / GUITexture).

using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public enum TextAnchor
    {
        UpperLeft = 0,
        UpperCenter = 1,
        UpperRight = 2,
        MiddleLeft = 3,
        MiddleCenter = 4,
        MiddleRight = 5,
        LowerLeft = 6,
        LowerCenter = 7,
        LowerRight = 8
    }

    /// <summary>How GUI.DrawTexture fits an image into its rectangle.</summary>
    public enum ScaleMode
    {
        StretchToFill = 0,
        ScaleAndCrop = 1,
        ScaleToFit = 2
    }

    public enum FontStyle
    {
        Normal = 0,
        Bold = 1,
        Italic = 2,
        BoldAndItalic = 3
    }

    /// <summary>GUIStyle.clipping: whether content that overflows the style's rect is cut off.</summary>
    public enum TextClipping
    {
        Overflow = 0,
        Clip = 1
    }

    public enum TextAlignment
    {
        Left = 0,
        Center = 1,
        Right = 2
    }

    public class RectOffset
    {
        public RectOffset()
        {
        }

        public RectOffset(int left, int right, int top, int bottom)
        {
            this.left = left;
            this.right = right;
            this.top = top;
            this.bottom = bottom;
        }

        public int left { get; set; }

        public int right { get; set; }

        public int top { get; set; }

        public int bottom { get; set; }

        public int horizontal
        {
            get { return left + right; }
        }

        public int vertical
        {
            get { return top + bottom; }
        }

        /// <summary>Grows rect outward by the offsets.</summary>
        public Rect Add(Rect rect)
        {
            return new Rect(rect.x - left, rect.y - top, rect.width + horizontal, rect.height + vertical);
        }

        /// <summary>Shrinks rect inward by the offsets.</summary>
        public Rect Remove(Rect rect)
        {
            return new Rect(rect.x + left, rect.y + top, rect.width - horizontal, rect.height - vertical);
        }
    }

    public class GUIStyleState
    {
        public GUIStyleState()
        {
            textColor = new Color(0f, 0f, 0f, 1f);
        }

        public Texture2D background { get; set; }

        public Color textColor { get; set; }
    }

    public partial class GUIContent
    {
        private static readonly GUIContent NoneContent = new GUIContent();

        public GUIContent()
        {
            text = string.Empty;
        }

        public GUIContent(string text)
        {
            this.text = text ?? string.Empty;
        }

        public GUIContent(Texture image)
        {
            text = string.Empty;
            this.image = image;
        }

        public GUIContent(string text, Texture image)
        {
            this.text = text ?? string.Empty;
            this.image = image;
        }

        public GUIContent(string text, string tooltip)
        {
            this.text = text ?? string.Empty;
            this.tooltip = tooltip ?? string.Empty;
        }

        public static readonly GUIContent none = NoneContent;

        public string text { get; set; }

        public Texture image { get; set; }

        public string tooltip { get; set; }
    }

    public partial class GUIStyle
    {
        public GUIStyle()
        {
            normal = new GUIStyleState();
            hover = new GUIStyleState();
            active = new GUIStyleState();
            focused = new GUIStyleState();
            onNormal = new GUIStyleState();
            onHover = new GUIStyleState();
            onActive = new GUIStyleState();
            onFocused = new GUIStyleState();
            padding = new RectOffset();
            margin = new RectOffset();
            border = new RectOffset();
            overflow = new RectOffset();
            alignment = TextAnchor.UpperLeft;
            fontStyle = FontStyle.Normal;
            name = string.Empty;
        }

        public GUIStyle(GUIStyle other)
            : this()
        {
            if (other == null) throw new ArgumentNullException("other");
            name = other.name;
            font = other.font;
            fontSize = other.fontSize;
            fontStyle = other.fontStyle;
            alignment = other.alignment;
            wordWrap = other.wordWrap;
            richText = other.richText;
            stretchWidth = other.stretchWidth;
            stretchHeight = other.stretchHeight;
            fixedWidth = other.fixedWidth;
            fixedHeight = other.fixedHeight;
            padding = new RectOffset(other.padding.left, other.padding.right, other.padding.top, other.padding.bottom);
            margin = new RectOffset(other.margin.left, other.margin.right, other.margin.top, other.margin.bottom);
            normal.background = other.normal.background;
            normal.textColor = other.normal.textColor;
        }

        /// <summary>
        /// Resolves a style name through the current <see cref="GUI.skin"/>, so GUILayout.Label(text, "box") works.
        /// An unknown or null/empty name logs an error (once per name) and returns a blank fallback style; it never throws.
        /// [verify] The fallback (blank style named after the request) and the error wording are not confirmed against Unity.
        /// </summary>
        public static implicit operator GUIStyle(string str)
        {
            string name = str ?? string.Empty;
            GUIStyle style = GUI.skin.GetStyle(name);
            if (style != null) return style;

            ReportMissingStyleOnce(name);
            return new GUIStyle { name = name };
        }

        private static readonly HashSet<string> ReportedMissingStyles = new HashSet<string>();

        private static void ReportMissingStyleOnce(string name)
        {
            lock (ReportedMissingStyles)
            {
                if (!ReportedMissingStyles.Add(name)) return;
            }
            Debug.LogError("Unable to find style '" + name + "' in the current GUI skin.");
        }

        /// <summary>
        /// A style with no decoration: no background, default font, default text colour, zero padding.
        /// Each read returns a fresh instance so callers cannot change a shared style.
        /// UNVERIFIED: whether Unity hands out one shared instance; the documented contract (an empty style) is implemented.
        /// </summary>
        public static GUIStyle none
        {
            get { return new GUIStyle(); }
        }

        public string name { get; set; }

        public GUIStyleState normal { get; set; }

        public GUIStyleState hover { get; set; }

        public GUIStyleState active { get; set; }

        public GUIStyleState focused { get; set; }

        public GUIStyleState onNormal { get; set; }

        public GUIStyleState onHover { get; set; }

        public GUIStyleState onActive { get; set; }

        public GUIStyleState onFocused { get; set; }

        public Font font { get; set; }

        /// <summary>0 means "use the font default" (12 in the fixed-advance metrics).</summary>
        public int fontSize { get; set; }

        public FontStyle fontStyle { get; set; }

        public TextAnchor alignment { get; set; }

        public RectOffset padding { get; set; }

        public RectOffset margin { get; set; }

        public RectOffset border { get; set; }

        public RectOffset overflow { get; set; }

        public bool wordWrap { get; set; }

        public bool richText { get; set; }

        public bool stretchWidth { get; set; }

        public bool stretchHeight { get; set; }

        public float fixedWidth { get; set; }

        public float fixedHeight { get; set; }

        /// <summary>Shifts the content (text/image) inside the padded rect. Zero by default.</summary>
        public Vector2 contentOffset { get; set; }

        /// <summary>Overflow by default. Clip cuts the content off at the style's rect (see GUI.DrawContent).</summary>
        public TextClipping clipping { get; set; }

        internal int EffectiveFontSize
        {
            get { return fontSize > 0 ? fontSize : FixedAdvanceFontMetrics.DefaultFontSize; }
        }

        /// <summary>Preferred size of content including padding. Fixed width/height override the measured size.</summary>
        public Vector2 CalcSize(GUIContent content)
        {
            float w = 0f, h = 0f;
            if (content != null)
            {
                if (content.image != null && string.IsNullOrEmpty(content.text))
                {
                    w = content.image.width;
                    h = content.image.height;
                }
                else
                {
                    Vector2 m = RenderHooks.Gui.MeasureText(content.text ?? string.Empty, font, EffectiveFontSize, fontStyle);
                    w = m.x;
                    h = m.y;
                }
            }
            w += padding.horizontal;
            h += padding.vertical;
            if (fixedWidth > 0f) w = fixedWidth;
            if (fixedHeight > 0f) h = fixedHeight;
            return new Vector2(w, h);
        }

        public float CalcHeight(GUIContent content, float width)
        {
            return CalcSize(content).y;
        }

        // ---- Draw: paints the style's state-dependent background and content (Repaint only) ----
        // UNVERIFIED: the state priority (active > hover > focused, with the "on" variants taking the on* states)
        // follows the documented state names; Unity's exact precedence is not confirmed.

        public void Draw(Rect position, string text, bool isHover, bool isActive, bool on, bool hasKeyboardFocus)
        {
            GUI.DrawStyleState(position, new GUIContent(text), this, isHover, isActive, on, hasKeyboardFocus);
        }

        public void Draw(Rect position, Texture image, bool isHover, bool isActive, bool on, bool hasKeyboardFocus)
        {
            GUI.DrawStyleState(position, new GUIContent(image), this, isHover, isActive, on, hasKeyboardFocus);
        }

        public void Draw(Rect position, GUIContent content, bool isHover, bool isActive, bool on, bool hasKeyboardFocus)
        {
            GUI.DrawStyleState(position, content, this, isHover, isActive, on, hasKeyboardFocus);
        }

        /// <summary>Background only (no content), for the state picked from the flags.</summary>
        public void Draw(Rect position, bool isHover, bool isActive, bool on, bool hasKeyboardFocus)
        {
            GUI.DrawStyleState(position, GUIContent.none, this, isHover, isActive, on, hasKeyboardFocus);
        }

        public void Draw(Rect position, GUIContent content, int id)
        {
            GUI.DrawStyleState(position, content, this, GuiState.HotControl == id, false, false, GuiState.KeyboardControl == id);
        }

        public void Draw(Rect position, GUIContent content, int id, bool on)
        {
            GUI.DrawStyleState(position, content, this, GuiState.HotControl == id, false, on, GuiState.KeyboardControl == id);
        }
    }

    public partial class GUISkin
    {
        /// <summary>Optional provider for the default box background texture (installed by a GUI backend).</summary>
        internal static Func<Texture2D> DefaultBoxBackground;

        private GUIStyle _box, _button, _label, _textField, _textArea, _toggle, _window;
        private GUIStyle _horizontalSlider, _horizontalSliderThumb, _verticalSlider, _verticalSliderThumb;
        private GUIStyle[] _customStyles = new GUIStyle[0];

        public GUISkin()
        {
            _box = new GUIStyle { padding = new RectOffset(4, 4, 4, 4), alignment = TextAnchor.UpperLeft };
            if (DefaultBoxBackground != null) _box.normal.background = DefaultBoxBackground();
            _button = new GUIStyle { padding = new RectOffset(6, 6, 4, 4), alignment = TextAnchor.MiddleCenter, stretchWidth = true };
            _label = new GUIStyle { padding = new RectOffset(2, 2, 2, 2), alignment = TextAnchor.MiddleLeft, stretchWidth = true };
            _textField = new GUIStyle { padding = new RectOffset(4, 4, 2, 2), alignment = TextAnchor.MiddleLeft, stretchWidth = true };
            _textArea = new GUIStyle { padding = new RectOffset(4, 4, 2, 2), alignment = TextAnchor.UpperLeft, wordWrap = true, stretchWidth = true };
            _toggle = new GUIStyle { padding = new RectOffset(16, 4, 2, 2), alignment = TextAnchor.MiddleLeft, stretchWidth = true };
            _window = new GUIStyle { padding = new RectOffset(8, 8, 20, 8), alignment = TextAnchor.UpperCenter };
            _horizontalSlider = new GUIStyle { fixedHeight = 15f, stretchWidth = true };
            _horizontalSliderThumb = new GUIStyle { fixedWidth = 10f, fixedHeight = 15f };
            _verticalSlider = new GUIStyle { fixedWidth = 15f, stretchHeight = true };
            _verticalSliderThumb = new GUIStyle { fixedWidth = 15f, fixedHeight = 10f };
        }

        public GUIStyle box { get { return _box; } set { _box = value; } }
        public GUIStyle button { get { return _button; } set { _button = value; } }
        public GUIStyle label { get { return _label; } set { _label = value; } }
        public GUIStyle textField { get { return _textField; } set { _textField = value; } }
        public GUIStyle textArea { get { return _textArea; } set { _textArea = value; } }
        public GUIStyle toggle { get { return _toggle; } set { _toggle = value; } }
        public GUIStyle window { get { return _window; } set { _window = value; } }
        public GUIStyle horizontalSlider { get { return _horizontalSlider; } set { _horizontalSlider = value; } }
        public GUIStyle horizontalSliderThumb { get { return _horizontalSliderThumb; } set { _horizontalSliderThumb = value; } }
        public GUIStyle verticalSlider { get { return _verticalSlider; } set { _verticalSlider = value; } }
        public GUIStyle verticalSliderThumb { get { return _verticalSliderThumb; } set { _verticalSliderThumb = value; } }

        public Font font { get; set; }

        public GUIStyle[] customStyles
        {
            get { return _customStyles; }
            set { _customStyles = value ?? new GUIStyle[0]; }
        }

        /// <summary>
        /// Returns the style with this name, or null. Custom styles are searched first, then the built-in
        /// styles by their default-skin names ("box", "button", ...). Does not log; the GUIStyle string conversion does.
        /// [verify] Built-in names and their lowercase spelling follow Unity's default skin and are unconfirmed.
        /// </summary>
        public GUIStyle GetStyle(string styleName)
        {
            if (string.IsNullOrEmpty(styleName)) return null;
            foreach (GUIStyle s in _customStyles)
                if (s != null && s.name == styleName) return s;
            return FindBuiltInStyle(styleName);
        }

        private GUIStyle FindBuiltInStyle(string styleName)
        {
            switch (styleName)
            {
                case "box": return _box;
                case "button": return _button;
                case "label": return _label;
                case "textfield": return _textField;
                case "textarea": return _textArea;
                case "toggle": return _toggle;
                case "window": return _window;
                case "horizontalslider": return _horizontalSlider;
                case "horizontalsliderthumb": return _horizontalSliderThumb;
                case "verticalslider": return _verticalSlider;
                case "verticalsliderthumb": return _verticalSliderThumb;
                default: return null;
            }
        }
    }

    public partial class GUIElement : Behaviour
    {
        /// <summary>Hit test against screen coordinates (bottom-left origin). Uses the main camera when none is given.</summary>
        public bool HitTest(Vector3 screenPosition)
        {
            return HitTest(screenPosition, null);
        }

        public bool HitTest(Vector3 screenPosition, Camera camera)
        {
            Rect r = GetScreenRect(camera ?? Camera.main);
            return screenPosition.x >= r.x && screenPosition.x < r.x + r.width
                && screenPosition.y >= r.y && screenPosition.y < r.y + r.height;
        }

        /// <summary>Screen-space rectangle (bottom-left origin) occupied by this element.</summary>
        internal virtual Rect GetScreenRect(Camera camera)
        {
            return new Rect(0f, 0f, 0f, 0f);
        }

        /// <summary>GUI elements are positioned in viewport space: anchor = transform.position.xy * screen size.</summary>
        internal Vector2 ViewportAnchor()
        {
            Vector3 p = transform.position;
            return new Vector2(p.x * Screen.width, p.y * Screen.height);
        }
    }

    public partial class GUITexture : GUIElement
    {
        public GUITexture()
        {
            // Neutral grey: the renderer doubles GUITexture colour (see DrawTint), so this shows the texture as is.
            color = new Color(0.5f, 0.5f, 0.5f, 0.5f);
        }

        public Texture texture { get; set; }

        public Color color { get; set; }

        public Rect pixelInset { get; set; }

        /// <summary>
        /// Screen rect (bottom-left origin): the transform's x/y scale is a fraction of the screen, centred on the
        /// viewport position, and the pixel inset is added on top. Scale (1, 1) at (0.5, 0.5) fills the screen; the
        /// usual logo setup is scale 0 with an inset of the texture size.
        /// </summary>
        public Rect GetScreenRectForInset()
        {
            Vector2 a = ViewportAnchor();
            Vector3 s = transform.lossyScale;
            float w = s.x * Screen.width;
            float h = s.y * Screen.height;
            return new Rect(a.x - w * 0.5f + pixelInset.x, a.y - h * 0.5f + pixelInset.y,
                            w + pixelInset.width, h + pixelInset.height);
        }

        /// <summary>
        /// The tint the renderer applies. GUITexture colour is doubled (0.5 grey shows the texture unchanged, the
        /// default the editor gives new elements), with alpha capped at 1.
        /// </summary>
        internal Color DrawTint()
        {
            Color c = color;
            return new Color(c.r * 2f, c.g * 2f, c.b * 2f, Math.Min(1f, c.a * 2f));
        }

        internal override Rect GetScreenRect(Camera camera)
        {
            return GetScreenRectForInset();
        }
    }

    public partial class GUIText : GUIElement
    {
        public GUIText()
        {
            color = new Color(1f, 1f, 1f, 1f);
            fontSize = 0;
            lineSpacing = 1f;
            tabSize = 4f;
        }

        public string text { get; set; }

        public Font font { get; set; }

        public Material material { get; set; }

        public TextAnchor anchor { get; set; }

        public TextAlignment alignment { get; set; }

        public Vector2 pixelOffset { get; set; }

        public Color color { get; set; }

        public int fontSize { get; set; }

        public FontStyle fontStyle { get; set; }

        public bool richText { get; set; }

        public float lineSpacing { get; set; }

        public float tabSize { get; set; }

        public Rect pixelInset { get; set; }

        internal override Rect GetScreenRect(Camera camera)
        {
            Vector2 a = ViewportAnchor();
            Vector2 size = RenderHooks.Gui.MeasureText(text ?? string.Empty, font, fontSize > 0 ? fontSize : FixedAdvanceFontMetrics.DefaultFontSize, fontStyle);
            float x = a.x + pixelOffset.x;
            float y = a.y + pixelOffset.y;
            switch (anchor)
            {
                case TextAnchor.UpperCenter: case TextAnchor.MiddleCenter: case TextAnchor.LowerCenter:
                    x -= size.x * 0.5f; break;
                case TextAnchor.UpperRight: case TextAnchor.MiddleRight: case TextAnchor.LowerRight:
                    x -= size.x; break;
            }
            switch (anchor)
            {
                case TextAnchor.MiddleLeft: case TextAnchor.MiddleCenter: case TextAnchor.MiddleRight:
                    y -= size.y * 0.5f; break;
                case TextAnchor.UpperLeft: case TextAnchor.UpperCenter: case TextAnchor.UpperRight:
                    y -= size.y; break;
            }
            return new Rect(x, y, size.x, size.y);
        }
    }
}
