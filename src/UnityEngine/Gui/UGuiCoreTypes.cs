// UnityEngine types that uGUI (UnityEngine.UI.dll) signatures reference: Canvas, RectTransform,
// TextGenerator, VerticalWrapMode, and the UnityEvent / UnityAction family. Data-holding only; no rendering or layout.

using System;
using System.Collections.Generic;
using UnityEngine.Events;

namespace UnityEngine
{
    /// <summary>How a canvas maps its elements to the screen.</summary>
    public enum RenderMode
    {
        ScreenSpaceOverlay = 0,
        ScreenSpaceCamera = 1,
        WorldSpace = 2,
    }

    /// <summary>Canvas root for uGUI elements. Holds its render mode and sorting data; nothing is drawn yet.</summary>
    public partial class Canvas : Behaviour
    {
        public RenderMode renderMode { get; set; } = RenderMode.ScreenSpaceOverlay;
        public int sortingOrder { get; set; }
        public float scaleFactor { get; set; } = 1f;
        public bool isRootCanvas => true;
    }

    /// <summary>Text layout generator. Placeholder: returns no characters until text layout is implemented.</summary>
    public partial class TextGenerator
    {
        public TextGenerator() { }
        public TextGenerator(int initialCapacity) { }
        public int characterCountVisible => 0;
        public int lineCount => 0;
    }

    /// <summary>What a text component does when its content does not fit.</summary>
    public enum VerticalWrapMode
    {
        Truncate = 0,
        Overflow = 1,
    }

    /// <summary>Horizontal wrapping mode for UI text.</summary>
    public enum HorizontalWrapMode
    {
        Wrap = 0,
        Overflow = 1,
    }

    /// <summary>Rectangle transform used by uGUI. Anchors, pivot and size are stored; world corners are approximated.</summary>
    public partial class RectTransform : Transform
    {
        public enum Axis
        {
            Horizontal = 0,
            Vertical = 1,
        }

        public Vector2 anchoredPosition { get; set; }
        public Vector3 anchoredPosition3D { get; set; }
        public Vector2 anchorMin { get; set; } = new Vector2(0f, 0f);
        public Vector2 anchorMax { get; set; } = new Vector2(1f, 1f);
        public Vector2 sizeDelta { get; set; }
        public Vector2 pivot { get; set; } = new Vector2(0.5f, 0.5f);
        public Vector2 offsetMin { get; set; }
        public Vector2 offsetMax { get; set; }

        public Rect rect
        {
            get
            {
                float w = sizeDelta.x;
                float h = sizeDelta.y;
                return new Rect(-pivot.x * w, -pivot.y * h, w, h);
            }
        }

        public void SetSizeWithCurrentAnchors(Axis axis, float size)
        {
            if (axis == Axis.Horizontal)
            {
                sizeDelta = new Vector2(size, sizeDelta.y);
            }
            else
            {
                sizeDelta = new Vector2(sizeDelta.x, size);
            }
        }

        public void GetWorldCorners(Vector3[] fourCornersArray)
        {
            if (fourCornersArray == null || fourCornersArray.Length < 4)
            {
                throw new ArgumentException("fourCornersArray must hold at least 4 elements.");
            }

            Rect r = rect;
            fourCornersArray[0] = new Vector3(r.xMin, r.yMin, 0f);
            fourCornersArray[1] = new Vector3(r.xMin, r.yMax, 0f);
            fourCornersArray[2] = new Vector3(r.xMax, r.yMax, 0f);
            fourCornersArray[3] = new Vector3(r.xMax, r.yMin, 0f);
        }
    }
}

namespace UnityEngine.Events
{
    /// <summary>Parameterless callback target.</summary>
    public delegate void UnityAction();

    /// <summary>One-argument callback target.</summary>
    public delegate void UnityAction<T0>(T0 arg0);

    /// <summary>Serializable event with no arguments. Listeners are invoked in registration order.</summary>
    public partial class UnityEvent
    {
        private readonly List<UnityAction> _listeners = new List<UnityAction>();

        public void AddListener(UnityAction call)
        {
            if (call != null)
            {
                _listeners.Add(call);
            }
        }

        public void RemoveListener(UnityAction call) => _listeners.Remove(call);

        public void RemoveAllListeners() => _listeners.Clear();

        public void Invoke()
        {
            foreach (UnityAction call in _listeners.ToArray())
            {
                call();
            }
        }
    }

    /// <summary>Serializable event with one argument.</summary>
    public partial class UnityEvent<T0>
    {
        private readonly List<UnityAction<T0>> _listeners = new List<UnityAction<T0>>();

        public void AddListener(UnityAction<T0> call)
        {
            if (call != null)
            {
                _listeners.Add(call);
            }
        }

        public void RemoveListener(UnityAction<T0> call) => _listeners.Remove(call);

        public void RemoveAllListeners() => _listeners.Clear();

        public void Invoke(T0 arg0)
        {
            foreach (UnityAction<T0> call in _listeners.ToArray())
            {
                call(arg0);
            }
        }
    }
}
