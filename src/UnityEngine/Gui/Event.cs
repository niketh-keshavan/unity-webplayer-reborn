// UnityEngine shim: IMGUI event model. Event.current is set by the IMGUI pass (GuiPass)
// before each OnGUI invocation; the runtime injects input through GuiPass.Inject.

using System;

namespace UnityEngine
{
    public enum EventType
    {
        MouseDown = 0,
        MouseUp = 1,
        MouseMove = 2,
        MouseDrag = 3,
        KeyDown = 4,
        KeyUp = 5,
        ScrollWheel = 6,
        Repaint = 7,
        Layout = 8,
        DragUpdated = 9,
        DragPerform = 10,
        Ignore = 11,
        Used = 12,
        ValidateCommand = 13,
        ExecuteCommand = 14,
        DragExited = 15,
        ContextClick = 16
    }

    [Flags]
    public enum EventModifiers
    {
        None = 0,
        Shift = 1,
        Control = 2,
        Alt = 4,
        Command = 8,
        Numeric = 16,
        CapsLock = 32,
        FunctionKey = 64
    }

    public partial class Event
    {
        private static Event _current = new Event(EventType.Repaint);

        public Event()
        {
            type = EventType.Ignore;
        }

        public Event(EventType eventType)
        {
            type = eventType;
        }

        public Event(Event other)
        {
            if (other == null) throw new ArgumentNullException("other");
            type = other.type;
            mousePosition = other.mousePosition;
            delta = other.delta;
            button = other.button;
            clickCount = other.clickCount;
            character = other.character;
            keyCode = other.keyCode;
            modifiers = other.modifiers;
        }

        public static Event current
        {
            get { return _current; }
            internal set { _current = value ?? new Event(); }
        }

        public EventType type { get; internal set; }

        public Vector2 mousePosition { get; internal set; }

        public Vector2 delta { get; internal set; }

        public int button { get; internal set; }

        public int clickCount { get; internal set; }

        public char character { get; internal set; }

        public KeyCode keyCode { get; internal set; }

        public EventModifiers modifiers { get; internal set; }

        public bool shift { get { return (modifiers & EventModifiers.Shift) != 0; } }

        public bool control { get { return (modifiers & EventModifiers.Control) != 0; } }

        public bool alt { get { return (modifiers & EventModifiers.Alt) != 0; } }

        public bool command { get { return (modifiers & EventModifiers.Command) != 0; } }

        public bool capsLock { get { return (modifiers & EventModifiers.CapsLock) != 0; } }

        public bool numeric { get { return (modifiers & EventModifiers.Numeric) != 0; } }

        public bool functionKey { get { return (modifiers & EventModifiers.FunctionKey) != 0; } }

        public bool isKey
        {
            get { return type == EventType.KeyDown || type == EventType.KeyUp; }
        }

        public bool isMouse
        {
            get
            {
                return type == EventType.MouseDown || type == EventType.MouseUp || type == EventType.MouseMove
                    || type == EventType.MouseDrag || type == EventType.ContextClick;
            }
        }

        public bool isScrollWheel
        {
            get { return type == EventType.ScrollWheel; }
        }

        /// <summary>Marks the event consumed so later controls in the same pass ignore it.</summary>
        public void Use()
        {
            type = EventType.Used;
        }

        public override string ToString()
        {
            return "Event: " + type;
        }
    }
}
