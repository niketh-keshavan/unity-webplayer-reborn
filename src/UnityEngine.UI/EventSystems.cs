using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

namespace UnityEngine.EventSystems
{
    /// <summary>Marker base for uGUI event interfaces.</summary>
    public interface IEventSystemHandler
    {
    }

    public interface IPointerClickHandler : IEventSystemHandler
    {
        void OnPointerClick(PointerEventData eventData);
    }

    public interface IPointerEnterHandler : IEventSystemHandler
    {
        void OnPointerEnter(PointerEventData eventData);
    }

    public interface IPointerExitHandler : IEventSystemHandler
    {
        void OnPointerExit(PointerEventData eventData);
    }

    public interface IBeginDragHandler : IEventSystemHandler
    {
        void OnBeginDrag(PointerEventData eventData);
    }

    public interface IDragHandler : IEventSystemHandler
    {
        void OnDrag(PointerEventData eventData);
    }

    public interface IEndDragHandler : IEventSystemHandler
    {
        void OnEndDrag(PointerEventData eventData);
    }

    public interface IDropHandler : IEventSystemHandler
    {
        void OnDrop(PointerEventData eventData);
    }

    public interface IScrollHandler : IEventSystemHandler
    {
        void OnScroll(PointerEventData eventData);
    }

    /// <summary>Base of every uGUI component. Lifecycle methods exist for binding; input dispatch is not implemented yet.</summary>
    public abstract partial class UIBehaviour : MonoBehaviour
    {
        protected virtual void Awake()
        {
        }
    }

    /// <summary>Base of the event-system input modules. Input is not dispatched yet.</summary>
    public abstract partial class BaseInputModule : UIBehaviour
    {
    }

    /// <summary>Pointer-driven input module base.</summary>
    public abstract partial class PointerInputModule : BaseInputModule
    {
    }

    /// <summary>Mouse, keyboard and joystick input module. Stored only.</summary>
    public partial class StandaloneInputModule : PointerInputModule
    {
    }

    /// <summary>Touch input module. Stored only.</summary>
    public partial class TouchInputModule : PointerInputModule
    {
    }

    /// <summary>Common payload for event-system callbacks.</summary>
    public partial class BaseEventData
    {
        public BaseEventData(EventSystem eventSystem)
        {
            this.eventSystem = eventSystem;
        }

        public EventSystem eventSystem { get; private set; }
        public virtual bool used { get; protected set; }

        public virtual void Use()
        {
            used = true;
        }
    }

    /// <summary>Pointer state for one pointer (mouse, touch). Fields are set by the caller.</summary>
    public partial class PointerEventData : BaseEventData
    {
        public enum InputButton
        {
            Left = 0,
            Right = 1,
            Middle = 2,
        }

        public PointerEventData(EventSystem eventSystem) : base(eventSystem)
        {
        }

        public int pointerId { get; set; }
        public Vector2 position { get; set; }
        public Vector2 delta { get; set; }
        public Vector2 scrollDelta { get; set; }
        public GameObject pointerEnter { get; set; }
        public GameObject pointerPress { get; set; }
        public GameObject pointerDrag { get; set; }
        public Camera pressEventCamera { get; set; }
        public InputButton button { get; set; }
        public int clickCount { get; set; }
        public bool dragging { get; set; }
    }

    /// <summary>One raycast hit reported by a <see cref="BaseRaycaster"/>.</summary>
    public struct RaycastResult
    {
        public GameObject gameObject { get; set; }
        public BaseRaycaster module;
        public float distance;
        public float index;
        public int depth;
        public int sortingOrder;
    }

    /// <summary>Base raycaster that feeds hits to the event system.</summary>
    public abstract partial class BaseRaycaster : UIBehaviour
    {
    }

    /// <summary>Owns the current selection and pointer hit-testing. Queries return empty results until input dispatch lands.</summary>
    public partial class EventSystem : UIBehaviour
    {
        private static EventSystem _current;

        public static EventSystem current
        {
            get { return _current; }
            set { _current = value; }
        }

        public GameObject currentSelectedGameObject { get; set; }

        public bool IsPointerOverGameObject() => false;

        public bool IsPointerOverGameObject(int pointerId) => false;

        public void RaycastAll(PointerEventData eventData, List<RaycastResult> raycastResults)
        {
            raycastResults?.Clear();
        }
    }

    /// <summary>Event categories an <see cref="EventTrigger"/> entry can listen to.</summary>
    public enum EventTriggerType
    {
        PointerEnter = 0,
        PointerExit = 1,
        Drag = 2,
        Drop = 3,
        PointerDown = 4,
        PointerUp = 5,
        PointerClick = 6,
        Scroll = 7,
        UpdateSelected = 8,
        Select = 9,
        Deselect = 10,
        Move = 11,
        InitializePotentialDrag = 12,
        BeginDrag = 13,
        EndDrag = 14,
        Submit = 15,
        Cancel = 16,
    }

    /// <summary>Routes event-system callbacks to listeners registered per <see cref="EventTriggerType"/>.</summary>
    public partial class EventTrigger : UIBehaviour
    {
        public List<Entry> delegates = new List<Entry>();

        [System.Serializable]
        public partial class TriggerEvent : UnityEvent<BaseEventData>
        {
            public TriggerEvent()
            {
            }
        }

        [System.Serializable]
        public partial class Entry
        {
            public EventTriggerType eventID = EventTriggerType.PointerClick;
            public TriggerEvent callback = new TriggerEvent();
        }
    }
}
