// UnityEngine shim: IMGUI state and the once-per-frame IMGUI pass.
//
// Per frame the runtime calls GuiPass.Run(drawAll) where drawAll invokes every MonoBehaviour.OnGUI.
// Run() executes, in order: a Layout pass, one pass per injected input event, and a Repaint pass.
// Control IDs are sequence numbers within a pass, so they are stable as long as OnGUI issues the
// same controls in the same order each pass (the same assumption Unity's IMGUI makes).

using System;
using System.Collections.Generic;
using System.Reflection;

namespace UnityEngine
{
    internal static class GuiState
    {
        internal static Color Color = new Color(1f, 1f, 1f, 1f);
        internal static Color ContentColor = new Color(1f, 1f, 1f, 1f);
        internal static Color BackgroundColor = new Color(1f, 1f, 1f, 1f);
        internal static bool Enabled = true;
        internal static int Depth;
        internal static Matrix4x4 Matrix = Matrix4x4.identity;
        internal static bool Changed;
        internal static string Tooltip = string.Empty;
        internal static GUISkin Skin;

        /// <summary>Current window/area offset (absolute). Controls add it to their rectangles.</summary>
        internal static Vector2 Offset = new Vector2(0f, 0f);
        internal static readonly Stack<Vector2> OffsetStack = new Stack<Vector2>();
        internal static Rect? Clip;
        internal static readonly Stack<Rect?> ClipStack = new Stack<Rect?>();

        internal static int ControlCounter;
        internal static int HotControl;
        internal static int KeyboardControl;
        internal static string NextControlName = string.Empty;
        internal static string FocusedControlName = string.Empty;

        internal static void ResetPass()
        {
            OffsetStack.Clear();
            Offset = new Vector2(0f, 0f);
            ClipStack.Clear();
            Clip = null;
            RenderHooks.Gui.SetClip(null);
            ControlCounter = 0;
        }

        /// <summary>
        /// Resets the per-call GUI state before one MonoBehaviour's OnGUI: colours, enabled and matrix start at their
        /// defaults for every script, so a fader that leaves GUI.color at alpha 0 or black does not tint the next
        /// script's controls (or its own next frame). Skin, depth, focus and hot control are not reset here.
        /// </summary>
        internal static void BeginOnGui()
        {
            Color = new Color(1f, 1f, 1f, 1f);
            ContentColor = new Color(1f, 1f, 1f, 1f);
            BackgroundColor = new Color(1f, 1f, 1f, 1f);
            Enabled = true;
            Matrix = Matrix4x4.identity;
        }

        internal static int NextId()
        {
            ControlCounter++;
            return ControlCounter;
        }

        internal static void PushOffset(Rect rect)
        {
            OffsetStack.Push(Offset);
            ClipStack.Push(Clip);
            Rect abs = new Rect(Offset.x + rect.x, Offset.y + rect.y, rect.width, rect.height);
            Offset = new Vector2(abs.x, abs.y);
            Clip = Clip.HasValue ? Intersect(Clip.Value, abs) : abs;
            RenderHooks.Gui.SetClip(Clip);
        }

        internal static void PopOffset()
        {
            if (OffsetStack.Count > 0) Offset = OffsetStack.Pop();
            if (ClipStack.Count > 0)
            {
                Clip = ClipStack.Pop();
                RenderHooks.Gui.SetClip(Clip);
            }
        }

        private static Rect Intersect(Rect a, Rect b)
        {
            float x0 = Math.Max(a.x, b.x);
            float y0 = Math.Max(a.y, b.y);
            float x1 = Math.Min(a.x + a.width, b.x + b.width);
            float y1 = Math.Min(a.y + a.height, b.y + b.height);
            return new Rect(x0, y0, Math.Max(0f, x1 - x0), Math.Max(0f, y1 - y0));
        }

        internal static Color Multiply(Color a, Color b)
        {
            return new Color(a.r * b.r, a.g * b.g, a.b * b.b, a.a * b.a);
        }
    }

    /// <summary>Drives the IMGUI passes. Runtime-facing entry points are internal (Uwp.Runtime has InternalsVisibleTo).</summary>
    internal static class GuiPass
    {
        private static readonly object Gate = new object();
        private static readonly List<Event> Queue = new List<Event>();

        /// <summary>Queue an input event for the next Run(). Events are delivered in injection order.</summary>
        internal static void Inject(Event e)
        {
            if (e == null) throw new ArgumentNullException("e");
            lock (Gate) Queue.Add(e);
        }

        internal static void InjectMouse(EventType type, Vector2 position, int button)
        {
            Event e = new Event(type);
            e.mousePosition = position;
            e.button = button;
            Inject(e);
        }

        internal static void InjectKey(EventType type, KeyCode key, char character)
        {
            Event e = new Event(type);
            e.keyCode = key;
            e.character = character;
            Inject(e);
        }

        /// <summary>Runs one IMGUI frame: Layout, each queued input event, then Repaint. drawAll must invoke all OnGUI callbacks.</summary>
        internal static void Run(Action drawAll)
        {
            if (drawAll == null) throw new ArgumentNullException("drawAll");

            List<Event> inputs;
            lock (Gate)
            {
                inputs = new List<Event>(Queue);
                Queue.Clear();
            }

            GuiState.Changed = false;
            try
            {
                if (!RunPass(true, drawAll, new Event(EventType.Layout))) return;
                foreach (Event e in inputs)
                    if (!RunPass(false, drawAll, e)) return;
                RunPass(false, drawAll, new Event(EventType.Repaint));
            }
            finally
            {
                Event.current = new Event(EventType.Repaint);
            }
        }

        private static bool RunPass(bool layout, Action drawAll, Event ev)
        {
            GuiState.ResetPass();
            GuiLayoutEngine.BeginPass(layout);
            Event.current = ev;
            bool completed = true;
            try
            {
                drawAll();
            }
            catch (TargetInvocationException ex) when (ex.InnerException is ExitGUIException)
            {
                // ExitGUI is IMGUI control flow: unwind this pass and suppress all remaining passes this frame.
                completed = false;
            }
            finally
            {
                GuiLayoutEngine.EndPass();
                GuiState.ResetPass();
            }
            return completed;
        }
    }
}
