// UnityEngine shim: Input (documented Unity API semantics).
//
// Runtime hooks (internal):
//   Input.Source (IInputSource)     - runtime supplies raw device state each frame.
//   Input.BeginFrame()              - call once per frame AFTER Source has been updated. Does
//                                     per-frame edge detection (GetKeyDown/Up, GetMouseButtonDown/Up,
//                                     anyKeyDown) and samples every axis.
//   Input.LoadAxes(IEnumerable<InputAxisDefinition>) - replace the virtual axes with the game's
//                                     InputManager asset. Default set = Unity's stock axes.
//
// Coordinates: mousePosition is bottom-left origin in pixels. IInputSource reports the mouse in
// top-left origin pixels (as browsers do); Input converts using Screen.height.
// Per-frame edges use an internal held-state snapshot; nothing is latched between frames.
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace UnityEngine
{
    /// <summary>Raw device state supplied by the runtime. Implement in Uwp.Runtime.</summary>
    internal interface IInputSource
    {
        /// <summary>True while the key/mouse button/joystick button is physically held.</summary>
        bool IsKeyHeld(KeyCode key);
        /// <summary>Mouse position in pixels, top-left origin.</summary>
        float MouseX { get; }
        float MouseY { get; }
        /// <summary>Mouse movement since last frame, in pixels (Y positive = down, as browsers report).</summary>
        float MouseDeltaX { get; }
        float MouseDeltaY { get; }
        /// <summary>Scroll wheel delta since last frame (positive = scroll up).</summary>
        float ScrollDelta { get; }
        /// <summary>Text typed since last frame.</summary>
        string InputString { get; }
        /// <summary>Touch state for this frame.</summary>
        Touch[] Touches { get; }
        Vector3 Acceleration { get; }
        /// <summary>Joystick axis value in [-1,1]. joystick 0 = any; axis is the 0-based InputManager axis index (0 = X, 1 = Y, 3 = 4th).</summary>
        float JoystickAxis(int joystick, int axis);
    }

    internal sealed class NullInputSource : IInputSource
    {
        public bool IsKeyHeld(KeyCode key) { return false; }
        public float MouseX { get { return 0f; } }
        public float MouseY { get { return 0f; } }
        public float MouseDeltaX { get { return 0f; } }
        public float MouseDeltaY { get { return 0f; } }
        public float ScrollDelta { get { return 0f; } }
        public string InputString { get { return string.Empty; } }
        public Touch[] Touches { get { return new Touch[0]; } }
        public Vector3 Acceleration { get { return new Vector3(0f, 0f, 0f); } }
        public float JoystickAxis(int joystick, int axis) { return 0f; }
    }

    public enum InputAxisType
    {
        KeyOrMouseButton = 0,
        MouseMovement = 1,
        JoystickAxis = 2
    }

    /// <summary>One entry of the game's InputManager (Edit > Project Settings > Input).</summary>
    public sealed class InputAxisDefinition
    {
        public string name = string.Empty;
        public string descriptiveName = string.Empty;
        public string positiveButton = string.Empty;
        public string negativeButton = string.Empty;
        public string altPositiveButton = string.Empty;
        public string altNegativeButton = string.Empty;
        public float gravity = 3f;
        public float dead = 0.001f;
        public float sensitivity = 3f;
        public bool snap;
        public bool invert;
        public InputAxisType type = InputAxisType.KeyOrMouseButton;
        public int axis = 0;
        public int joyNum;
    }

    public static partial class Input
    {
        private const int KeyArraySize = 512;

        /// <summary>
        /// Device orientation. The headless player has no orientation sensor, so this is Unknown (as on desktop
        /// Unity). UNVERIFIED for mobile targets, which the player does not run.
        /// </summary>
        public static DeviceOrientation deviceOrientation { get { return DeviceOrientation.Unknown; } }

        private sealed class AxisState
        {
            public InputAxisDefinition Def;
            public KeyCode Pos, Neg, AltPos, AltNeg;
            public float Raw;
            public float Smooth;
        }

        private static readonly object _sync = new object();
        private static readonly bool[] _held = new bool[KeyArraySize];
        private static readonly bool[] _down = new bool[KeyArraySize];
        private static readonly bool[] _up = new bool[KeyArraySize];
        private static readonly int[] _keyList = BuildKeyList();
        // Unity allows several InputManager entries with the same name (e.g. a key axis and a joystick axis both
        // called "Horizontal"); every entry is kept, in definition order.
        private static readonly Dictionary<string, List<AxisState>> _axes = new Dictionary<string, List<AxisState>>(StringComparer.Ordinal);
        private static readonly HashSet<string> _warnedAxes = new HashSet<string>(StringComparer.Ordinal);

        private static IInputSource _source = new NullInputSource();
        private static bool _anyKey, _anyKeyDown;
        private static string _inputString = string.Empty;
        private static Touch[] _touches = new Touch[0];
        private static Vector3 _acceleration;
        private static float _mouseX, _mouseY, _mouseDeltaX, _mouseDeltaY, _scroll;
        private static bool _multiTouchEnabled = true;
        private static bool _compensateSensors = true;
        private static bool _mousePresent = true;
        private static bool _simulateMouseWithTouches;

        static Input()
        {
            LoadAxes(StockAxes());
        }

        // ---- Public properties ----

        public static bool anyKey
        {
            get { lock (_sync) { return _anyKey; } }
        }

        public static bool anyKeyDown
        {
            get { lock (_sync) { return _anyKeyDown; } }
        }

        public static string inputString
        {
            get { lock (_sync) { return _inputString; } }
        }

        public static Vector3 mousePosition
        {
            get
            {
                lock (_sync) { return new Vector3(_mouseX, Screen.height - _mouseY, 0f); }
            }
        }

        public static Vector2 mouseScrollDelta
        {
            get
            {
                lock (_sync) { return new Vector2(0f, _scroll); }
            }
        }

        public static bool mousePresent { get { return _mousePresent; } }

        public static Vector3 acceleration
        {
            get { lock (_sync) { return _acceleration; } }
        }

        public static int touchCount
        {
            get { lock (_sync) { return _touches.Length; } }
        }

        public static Touch[] touches
        {
            get { lock (_sync) { return (Touch[])_touches.Clone(); } }
        }

        public static bool multiTouchEnabled
        {
            get { return _multiTouchEnabled; }
            set { _multiTouchEnabled = value; }
        }

        public static bool simulateMouseWithTouches
        {
            get { return _simulateMouseWithTouches; }
            set { _simulateMouseWithTouches = value; }
        }

        public static bool compensateSensors
        {
            get { return _compensateSensors; }
            set { _compensateSensors = value; }
        }

        // ---- Keyboard ----

        public static bool GetKey(KeyCode key)
        {
            return IsHeld(key);
        }

        public static bool GetKey(string name)
        {
            KeyCode k;
            return TryParseKeyName(name, out k) && IsHeld(k);
        }

        public static bool GetKeyDown(KeyCode key)
        {
            return IsEdge(key, _down);
        }

        public static bool GetKeyDown(string name)
        {
            KeyCode k;
            return TryParseKeyName(name, out k) && IsEdge(k, _down);
        }

        public static bool GetKeyUp(KeyCode key)
        {
            return IsEdge(key, _up);
        }

        public static bool GetKeyUp(string name)
        {
            KeyCode k;
            return TryParseKeyName(name, out k) && IsEdge(k, _up);
        }

        // ---- Mouse ----

        public static bool GetMouseButton(int button)
        {
            return IsHeld(MouseKey(button));
        }

        public static bool GetMouseButtonDown(int button)
        {
            return IsEdge(MouseKey(button), _down);
        }

        public static bool GetMouseButtonUp(int button)
        {
            return IsEdge(MouseKey(button), _up);
        }

        // ---- Touch ----

        public static Touch GetTouch(int index)
        {
            lock (_sync)
            {
                if (index < 0 || index >= _touches.Length)
                    throw new ArgumentOutOfRangeException("index");
                return _touches[index];
            }
        }

        // ---- Axes ----

        // Like Unity, an axis name with several entries returns the entry with the largest absolute value.
        public static float GetAxis(string axisName)
        {
            lock (_sync)
            {
                List<AxisState> entries;
                if (!TryGetAxis(axisName, out entries)) return 0f;
                float best = 0f;
                foreach (AxisState a in entries)
                {
                    if (Math.Abs(a.Smooth) > Math.Abs(best)) best = a.Smooth;
                }
                return best;
            }
        }

        public static float GetAxisRaw(string axisName)
        {
            lock (_sync)
            {
                List<AxisState> entries;
                if (!TryGetAxis(axisName, out entries)) return 0f;
                float best = 0f;
                foreach (AxisState a in entries)
                {
                    if (Math.Abs(a.Raw) > Math.Abs(best)) best = a.Raw;
                }
                return best;
            }
        }

        public static bool GetButton(string buttonName)
        {
            return ButtonState(buttonName, 0);
        }

        public static bool GetButtonDown(string buttonName)
        {
            return ButtonState(buttonName, 1);
        }

        public static bool GetButtonUp(string buttonName)
        {
            return ButtonState(buttonName, 2);
        }

        // ---- Runtime hooks (internal) ----

        /// <summary>Runtime hook: install the device source. Null restores the null source.</summary>
        internal static void SetSource(IInputSource source)
        {
            lock (_sync) { _source = source ?? new NullInputSource(); }
        }

        /// <summary>
        /// Runtime hook: clears cached held/edge key state, mouse/scroll deltas, input string, and axis values
        /// (e.g. when a host detaches its input source so the next run does not observe stale held keys).
        /// </summary>
        internal static void ClearState()
        {
            lock (_sync)
            {
                Array.Clear(_held, 0, _held.Length);
                Array.Clear(_down, 0, _down.Length);
                Array.Clear(_up, 0, _up.Length);
                _anyKey = false;
                _anyKeyDown = false;
                _inputString = string.Empty;
                _touches = new Touch[0];
                _acceleration = default(Vector3);
                _mouseX = 0f;
                _mouseY = 0f;
                _mouseDeltaX = 0f;
                _mouseDeltaY = 0f;
                _scroll = 0f;
                foreach (List<AxisState> entries in _axes.Values)
                {
                    foreach (AxisState a in entries)
                    {
                        a.Raw = 0f;
                        a.Smooth = 0f;
                    }
                }
            }
        }

        /// <summary>
        /// Runtime hook: restores the default virtual axes (Horizontal, Vertical, Fire1..3, Jump, Mouse X/Y, ...).
        /// Level loads replace the table with the game's InputManager, so a host or test that needs the defaults
        /// calls this first.
        /// </summary>
        internal static void ResetAxesToDefaults()
        {
            LoadAxes(StockAxes());
        }

        /// <summary>Runtime hook: replace the virtual axes with the game's InputManager definitions.</summary>
        internal static void LoadAxes(IEnumerable<InputAxisDefinition> definitions)
        {
            lock (_sync)
            {
                _axes.Clear();
                _warnedAxes.Clear();
                if (definitions == null) return;
                foreach (InputAxisDefinition def in definitions)
                {
                    if (def == null || string.IsNullOrEmpty(def.name)) continue;
                    AxisState s = new AxisState();
                    s.Def = def;
                    s.Pos = ParseOrNone(def.positiveButton);
                    s.Neg = ParseOrNone(def.negativeButton);
                    s.AltPos = ParseOrNone(def.altPositiveButton);
                    s.AltNeg = ParseOrNone(def.altNegativeButton);
                    List<AxisState> entries;
                    if (!_axes.TryGetValue(def.name, out entries))
                    {
                        entries = new List<AxisState>(2);
                        _axes[def.name] = entries;
                    }
                    entries.Add(s);
                }
            }
        }

        /// <summary>
        /// Runtime hook: called once per frame after the source is up to date. Performs edge detection
        /// and advances smoothed axes using Time.unscaledDeltaTime.
        /// </summary>
        internal static void BeginFrame()
        {
            lock (_sync)
            {
                IInputSource src = _source;
                bool anyHeld = false, anyDown = false;

                for (int i = 0; i < _keyList.Length; i++)
                {
                    int k = _keyList[i];
                    bool now = src.IsKeyHeld((KeyCode)k);
                    _down[k] = now && !_held[k];
                    _up[k] = !now && _held[k];
                    _held[k] = now;
                    anyHeld |= now;
                    anyDown |= _down[k];
                }
                _anyKey = anyHeld;
                _anyKeyDown = anyDown;

                _inputString = src.InputString ?? string.Empty;
                _touches = src.Touches ?? new Touch[0];
                _acceleration = src.Acceleration;
                _mouseX = src.MouseX;
                _mouseY = src.MouseY;
                _mouseDeltaX = src.MouseDeltaX;
                _mouseDeltaY = src.MouseDeltaY;
                _scroll = src.ScrollDelta;

                float dt = Time.unscaledDeltaTime;
                foreach (List<AxisState> entries in _axes.Values)
                    foreach (AxisState a in entries)
                        SampleAxis(a, src, dt);
            }
        }

        // ---- Implementation ----

        private static bool IsHeld(KeyCode key)
        {
            int k = (int)key;
            lock (_sync) { return k > 0 && k < KeyArraySize && _held[k]; }
        }

        private static bool IsEdge(KeyCode key, bool[] table)
        {
            int k = (int)key;
            lock (_sync) { return k > 0 && k < KeyArraySize && table[k]; }
        }

        private static KeyCode MouseKey(int button)
        {
            return button >= 0 && button <= 6 ? (KeyCode)(323 + button) : KeyCode.None;
        }

        // Caller holds _sync.
        private static bool TryGetAxis(string name, out List<AxisState> entries)
        {
            if (name != null && _axes.TryGetValue(name, out entries) && entries.Count > 0) return true;
            entries = null;
            if (name != null && _warnedAxes.Add(name))
                Debug.LogError("Input: axis '" + name + "' is not set up. Add it to the InputManager.");
            return false;
        }

        // Caller holds _sync (for axes) or not (for buttons, which only read held state).
        // Buttons are evaluated across every entry with the name (key/mouse/joystick duplicates), as one button.
        // Each entry contributes all four of its bindings (positive, negative, alt positive, alt negative), as
        // Unity's GetButton does: BOXGAME's Jump is bound to up/W as the negative/alt negative buttons.
        //   GetButton     - some binding of any entry is held this frame.
        //   GetButtonDown - the button as a whole goes from not held to held this frame. A second binding pressed
        //                   while the first is still held is not a new press, so it reports no Down.
        //   GetButtonUp   - the button as a whole goes from held to not held this frame (symmetric to Down).
        private static bool ButtonState(string name, int mode)
        {
            List<AxisState> entries;
            lock (_sync)
            {
                if (!TryGetAxis(name, out entries)) return false;
                bool nowHeld = false, wasHeld = false;
                foreach (AxisState a in entries)
                {
                    ScanButtonBinding(a.Pos, ref nowHeld, ref wasHeld);
                    ScanButtonBinding(a.AltPos, ref nowHeld, ref wasHeld);
                    ScanButtonBinding(a.Neg, ref nowHeld, ref wasHeld);
                    ScanButtonBinding(a.AltNeg, ref nowHeld, ref wasHeld);
                }
                switch (mode)
                {
                    case 0: return nowHeld;
                    case 1: return nowHeld && !wasHeld;
                    default: return !nowHeld && wasHeld;
                }
            }
        }

        // Caller holds _sync. Folds one binding into the whole-button held/was-held flags (no allocation).
        private static void ScanButtonBinding(KeyCode key, ref bool nowHeld, ref bool wasHeld)
        {
            int k = (int)key;
            if (k <= 0 || k >= KeyArraySize) return;
            if (_held[k]) nowHeld = true;
            if (WasHeldLocked(k)) wasHeld = true;
        }

        private static bool IsHeldLocked(KeyCode key)
        {
            int k = (int)key;
            return k > 0 && k < KeyArraySize && _held[k];
        }

        // Held state of key k on the previous frame, recovered from this frame's edge tables.
        private static bool WasHeldLocked(int k)
        {
            return (_held[k] && !_down[k]) || _up[k];
        }

        private static bool IsEdgeLocked(KeyCode key, bool[] table)
        {
            int k = (int)key;
            return k > 0 && k < KeyArraySize && table[k];
        }

        // Caller holds _sync.
        private static void SampleAxis(AxisState a, IInputSource src, float dt)
        {
            InputAxisDefinition d = a.Def;
            float raw;
            float smooth;

            switch (d.type)
            {
                case InputAxisType.MouseMovement:
                    {
                        // IInputSource reports top-left-origin deltas (Y+ = down); Unity's Mouse Y axis is Y+ = up.
                        float delta = d.axis == 1 ? -_mouseDeltaY : d.axis == 2 ? _scroll : _mouseDeltaX;
                        if (d.invert) delta = -delta;
                        raw = delta;
                        smooth = delta * d.sensitivity;
                        break;
                    }
                case InputAxisType.JoystickAxis:
                    {
                        raw = src.JoystickAxis(d.joyNum, d.axis);
                        if (d.invert) raw = -raw;
                        smooth = Math.Abs(raw) < d.dead ? 0f : raw;
                        break;
                    }
                default:
                    {
                        float target = 0f;
                        if (IsHeldLocked(a.Pos) || IsHeldLocked(a.AltPos)) target += 1f;
                        if (IsHeldLocked(a.Neg) || IsHeldLocked(a.AltNeg)) target -= 1f;
                        if (d.invert) target = -target;
                        raw = target;
                        if (d.snap && a.Smooth != 0f && Math.Sign(a.Smooth) != Math.Sign(target)) a.Smooth = 0f;
                        float rate = target != 0f ? d.sensitivity : d.gravity;
                        smooth = MoveTowards(a.Smooth, target, rate * dt);
                        if (Math.Abs(smooth) < d.dead) smooth = 0f;
                        break;
                    }
            }

            a.Raw = raw;
            a.Smooth = smooth;
        }

        private static float MoveTowards(float current, float target, float maxDelta)
        {
            if (Math.Abs(target - current) <= maxDelta) return target;
            return current + Math.Sign(target - current) * maxDelta;
        }

        private static KeyCode ParseOrNone(string name)
        {
            KeyCode k;
            return TryParseKeyName(name, out k) ? k : KeyCode.None;
        }

        private static int[] BuildKeyList()
        {
            List<int> list = new List<int>();
            foreach (KeyCode k in Enum.GetValues(typeof(KeyCode)))
            {
                int v = (int)k;
                if (v > 0 && v < KeyArraySize) list.Add(v);
            }
            return list.ToArray();
        }

        // Stock InputManager axes, matching the InputManager Unity ships (verified against the class 13 data in the
        // angry-bots and paper-moon bundles and BOXGAME). Axis indices use the bundle convention: 0-based, 0 = X.
        internal static IEnumerable<InputAxisDefinition> StockAxes()
        {
            yield return Snapped(Axis("Horizontal", "right", "left", "d", "a", 0, 0, 3f, 3f));
            yield return Snapped(Axis("Vertical", "up", "down", "w", "s", 0, 0, 3f, 3f));
            // Unity's stock InputManager repeats Horizontal and Vertical as joystick axes (same name, see LoadAxes).
            yield return JoystickAxisDefault("Horizontal", 0, invert: false);
            yield return JoystickAxisDefault("Vertical", 1, invert: true);
            yield return Axis("Fire1", "left ctrl", string.Empty, "mouse 0", string.Empty, 0, 0, 1000f, 1000f);
            yield return Axis("Fire2", "left alt", string.Empty, "mouse 1", string.Empty, 0, 0, 1000f, 1000f);
            yield return Axis("Fire3", "left shift", string.Empty, "mouse 2", string.Empty, 0, 0, 1000f, 1000f);
            yield return Axis("Jump", "space", string.Empty, string.Empty, string.Empty, 0, 0, 1000f, 1000f);
            yield return Axis("Submit", "return", string.Empty, "enter", string.Empty, 0, 0, 1000f, 1000f);
            yield return Axis("Cancel", "escape", string.Empty, string.Empty, string.Empty, 0, 0, 1000f, 1000f);
            yield return MouseAxis("Mouse X", 0);
            yield return MouseAxis("Mouse Y", 1);
            yield return MouseAxis("Mouse ScrollWheel", 2);
        }

        private static InputAxisDefinition Axis(string name, string pos, string neg, string altPos, string altNeg,
            int joy, int axis, float sensitivity, float gravity)
        {
            return new InputAxisDefinition
            {
                name = name, descriptiveName = name,
                positiveButton = pos, negativeButton = neg,
                altPositiveButton = altPos, altNegativeButton = altNeg,
                type = InputAxisType.KeyOrMouseButton,
                axis = axis, joyNum = joy,
                sensitivity = sensitivity, gravity = gravity, dead = 0.001f
            };
        }

        private static InputAxisDefinition Snapped(InputAxisDefinition def)
        {
            def.snap = true;
            return def;
        }

        private static InputAxisDefinition JoystickAxisDefault(string name, int axis, bool invert)
        {
            return new InputAxisDefinition
            {
                name = name, descriptiveName = name,
                type = InputAxisType.JoystickAxis,
                axis = axis, joyNum = 0, invert = invert,
                sensitivity = 1f, gravity = 0f, dead = 0.19f
            };
        }

        private static InputAxisDefinition MouseAxis(string name, int axis)
        {
            return new InputAxisDefinition
            {
                name = name, descriptiveName = name,
                type = InputAxisType.MouseMovement,
                axis = axis, sensitivity = 0.1f, gravity = 0f, dead = 0f
            };
        }

        private static readonly Regex MouseRx = new Regex("^mouse (\\d)$", RegexOptions.Compiled);
        private static readonly Regex JoyBtnRx = new Regex("^joystick button (\\d+)$", RegexOptions.Compiled);
        private static readonly Regex JoyNumBtnRx = new Regex("^joystick (\\d) button (\\d+)$", RegexOptions.Compiled);
        private static readonly Regex FKeyRx = new Regex("^f(\\d{1,2})$", RegexOptions.Compiled);
        private static readonly Regex KeypadRx = new Regex("^keypad (\\d)$", RegexOptions.Compiled);

        private static readonly Dictionary<string, KeyCode> NamedKeys = new Dictionary<string, KeyCode>(StringComparer.Ordinal)
        {
            { "backspace", KeyCode.Backspace }, { "tab", KeyCode.Tab }, { "clear", KeyCode.Clear },
            { "return", KeyCode.Return }, { "enter", KeyCode.Return }, { "pause", KeyCode.Pause },
            { "escape", KeyCode.Escape }, { "space", KeyCode.Space }, { "delete", KeyCode.Delete },
            { "up", KeyCode.UpArrow }, { "down", KeyCode.DownArrow }, { "right", KeyCode.RightArrow },
            { "left", KeyCode.LeftArrow }, { "insert", KeyCode.Insert }, { "home", KeyCode.Home },
            { "end", KeyCode.End }, { "page up", KeyCode.PageUp }, { "page down", KeyCode.PageDown },
            { "num lock", KeyCode.Numlock }, { "caps lock", KeyCode.CapsLock }, { "scroll lock", KeyCode.ScrollLock },
            { "right shift", KeyCode.RightShift }, { "left shift", KeyCode.LeftShift },
            { "right ctrl", KeyCode.RightControl }, { "right control", KeyCode.RightControl },
            { "left ctrl", KeyCode.LeftControl }, { "left control", KeyCode.LeftControl },
            { "right alt", KeyCode.RightAlt }, { "left alt", KeyCode.LeftAlt },
            { "right cmd", KeyCode.RightCommand }, { "right command", KeyCode.RightCommand },
            { "left cmd", KeyCode.LeftCommand }, { "left command", KeyCode.LeftCommand },
            { "left windows", KeyCode.LeftWindows }, { "right windows", KeyCode.RightWindows },
            { "alt gr", KeyCode.AltGr }, { "help", KeyCode.Help }, { "print screen", KeyCode.Print },
            { "sys req", KeyCode.SysReq }, { "break", KeyCode.Break }, { "menu", KeyCode.Menu },
            { "keypad period", KeyCode.KeypadPeriod }, { "keypad .", KeyCode.KeypadPeriod },
            { "keypad divide", KeyCode.KeypadDivide }, { "keypad /", KeyCode.KeypadDivide },
            { "keypad multiply", KeyCode.KeypadMultiply }, { "keypad *", KeyCode.KeypadMultiply },
            { "keypad minus", KeyCode.KeypadMinus }, { "keypad -", KeyCode.KeypadMinus },
            { "keypad plus", KeyCode.KeypadPlus }, { "keypad +", KeyCode.KeypadPlus },
            { "keypad enter", KeyCode.KeypadEnter }, { "keypad equals", KeyCode.KeypadEquals },
            { "keypad =", KeyCode.KeypadEquals }
        };

        /// <summary>Maps a Unity key/button name ("a", "space", "left shift", "mouse 0", "joystick button 3") to a KeyCode.</summary>
        internal static bool TryParseKeyName(string name, out KeyCode key)
        {
            key = KeyCode.None;
            if (string.IsNullOrEmpty(name)) return false;
            string n = name.Trim().ToLowerInvariant();
            if (n.Length == 0) return false;

            if (n.Length == 1)
            {
                key = (KeyCode)(int)n[0];   // printable ASCII keys share Unity's character codes
                return true;
            }

            KeyCode named;
            if (NamedKeys.TryGetValue(n, out named)) { key = named; return true; }

            Match m = MouseRx.Match(n);
            if (m.Success) { key = (KeyCode)(323 + int.Parse(m.Groups[1].Value)); return key != KeyCode.None && (int)key <= 329; }

            m = JoyBtnRx.Match(n);
            if (m.Success)
            {
                int b = int.Parse(m.Groups[1].Value);
                if (b > 19) return false;
                key = (KeyCode)(330 + b);
                return true;
            }

            m = JoyNumBtnRx.Match(n);
            if (m.Success)
            {
                int j = int.Parse(m.Groups[1].Value);
                int b = int.Parse(m.Groups[2].Value);
                if (j < 1 || j > 8 || b > 19) return false;
                key = (KeyCode)(350 + (j - 1) * 20 + b);
                return true;
            }

            m = FKeyRx.Match(n);
            if (m.Success)
            {
                int f = int.Parse(m.Groups[1].Value);
                if (f < 1 || f > 15) return false;
                key = (KeyCode)(281 + f);
                return true;
            }

            m = KeypadRx.Match(n);
            if (m.Success) { key = (KeyCode)(256 + int.Parse(m.Groups[1].Value)); return true; }

            return false;
        }
    }
}
