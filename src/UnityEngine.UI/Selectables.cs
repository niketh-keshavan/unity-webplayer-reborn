// uGUI selectable controls. Each keeps the state the game reads and writes, and fires its UnityEvent
// when the value changes. Input dispatch and visual state transitions are not implemented yet.

using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Events;

namespace UnityEngine.UI
{
    /// <summary>Per-state tint for a selectable control.</summary>
    public struct ColorBlock
    {
        public Color normalColor { get; set; }
        public Color highlightedColor { get; set; }
        public Color pressedColor { get; set; }
        public Color disabledColor { get; set; }
        public float colorMultiplier { get; set; }
        public float fadeDuration { get; set; }
    }

    /// <summary>Per-state sprites for a selectable control.</summary>
    public struct SpriteState
    {
        public Sprite highlightedSprite { get; set; }
        public Sprite pressedSprite { get; set; }
        public Sprite disabledSprite { get; set; }
    }

    /// <summary>Base of interactive controls (buttons, toggles, sliders). Stores interactability and visuals.</summary>
    public partial class Selectable : UIBehaviour
    {
        // Serialized under Unity's name so scene data hydrates into it (SceneLoader, #96).
        [SerializeField]
        private bool m_Interactable = true;

        public bool interactable
        {
            get { return m_Interactable; }
            set { m_Interactable = value; }
        }
        public Image image { get; set; }
        public ColorBlock colors { get; set; }
        public SpriteState spriteState { get; set; }

        protected override void Awake()
        {
            base.Awake();
        }

        public Selectable FindSelectableOnDown() => null;

        public Selectable FindSelectableOnUp() => null;

        public Selectable FindSelectableOnLeft() => null;

        public Selectable FindSelectableOnRight() => null;

        public virtual void Select()
        {
        }
    }

    /// <summary>Button. Pointer clicks invoke <see cref="onClick"/> while the button is interactable.</summary>
    public partial class Button : Selectable, IPointerClickHandler
    {
        public ButtonClickedEvent onClick { get; set; } = new ButtonClickedEvent();

        public virtual void OnPointerClick(PointerEventData eventData)
        {
            if (interactable)
            {
                onClick.Invoke();
            }
        }

        [Serializable]
        public partial class ButtonClickedEvent : UnityEvent
        {
            public ButtonClickedEvent()
            {
            }
        }
    }

    /// <summary>Group that keeps at most one toggle on (behavior lands with the toggle group logic).</summary>
    public partial class ToggleGroup : UIBehaviour
    {
        public bool allowSwitchOff { get; set; }
    }

    /// <summary>On/off control. Setting <see cref="isOn"/> to a new value fires <see cref="onValueChanged"/>.</summary>
    public partial class Toggle : Selectable, IPointerClickHandler
    {
        private bool _isOn;

        // Public field, not a property: uGUI 4.6 declares it as a field and game assemblies bind it as one.
        public ToggleEvent onValueChanged = new ToggleEvent();

        public ToggleGroup group { get; set; }

        public bool isOn
        {
            get { return _isOn; }
            set
            {
                if (_isOn == value)
                {
                    return;
                }

                _isOn = value;
                onValueChanged.Invoke(value);
            }
        }

        public virtual void OnPointerClick(PointerEventData eventData)
        {
            if (interactable)
            {
                isOn = !isOn;
            }
        }

        [Serializable]
        public partial class ToggleEvent : UnityEvent<bool>
        {
            public ToggleEvent()
            {
            }
        }
    }

    /// <summary>Slider-like bar. Stores value and handle size.</summary>
    public partial class Scrollbar : Selectable
    {
        public float size { get; set; } = 0.2f;
        public float value { get; set; }
    }

    /// <summary>
    /// Value slider. Stores range and value (clamped, rounded when <see cref="wholeNumbers"/>) and fires
    /// <see cref="onValueChanged"/> when the value changes. Dragging and the fill/handle layout are not implemented.
    /// </summary>
    public partial class Slider : Selectable
    {
        public enum Direction
        {
            LeftToRight = 0,
            RightToLeft = 1,
            BottomToTop = 2,
            TopToBottom = 3,
        }

        [SerializeField]
        private RectTransform m_FillRect;

        [SerializeField]
        private RectTransform m_HandleRect;

        [SerializeField]
        private Direction m_Direction;

        [SerializeField]
        private float m_MinValue;

        [SerializeField]
        private float m_MaxValue = 1f;

        [SerializeField]
        private bool m_WholeNumbers;

        [SerializeField]
        private float m_Value;

        [SerializeField]
        private SliderEvent m_OnValueChanged = new SliderEvent();

        public RectTransform fillRect
        {
            get { return m_FillRect; }
            set { m_FillRect = value; }
        }

        public RectTransform handleRect
        {
            get { return m_HandleRect; }
            set { m_HandleRect = value; }
        }

        public Direction direction
        {
            get { return m_Direction; }
            set { m_Direction = value; }
        }

        public float minValue
        {
            get { return m_MinValue; }
            set { m_MinValue = value; Set(m_Value); }
        }

        public float maxValue
        {
            get { return m_MaxValue; }
            set { m_MaxValue = value; Set(m_Value); }
        }

        public bool wholeNumbers
        {
            get { return m_WholeNumbers; }
            set { m_WholeNumbers = value; Set(m_Value); }
        }

        public float value
        {
            get { return m_WholeNumbers ? Mathf.Round(m_Value) : m_Value; }
            set { Set(value); }
        }

        public float normalizedValue
        {
            get { return Mathf.Approximately(m_MinValue, m_MaxValue) ? 0f : Mathf.InverseLerp(m_MinValue, m_MaxValue, value); }
            set { this.value = Mathf.Lerp(m_MinValue, m_MaxValue, value); }
        }

        public SliderEvent onValueChanged
        {
            get { return m_OnValueChanged; }
            set { m_OnValueChanged = value; }
        }

        private void Set(float input)
        {
            float next = Mathf.Clamp(input, Mathf.Min(m_MinValue, m_MaxValue), Mathf.Max(m_MinValue, m_MaxValue));
            if (m_WholeNumbers)
            {
                next = Mathf.Round(next);
            }

            if (m_Value == next)
            {
                return;
            }

            m_Value = next;
            m_OnValueChanged?.Invoke(next);
        }

        [Serializable]
        public partial class SliderEvent : UnityEvent<float>
        {
            public SliderEvent()
            {
            }
        }
    }

    /// <summary>Text entry field. Stores the text; editing and caret handling are not implemented.</summary>
    public partial class InputField : Selectable
    {
        public string text { get; set; } = string.Empty;
    }

    /// <summary>Scrollable viewport. Stores normalized scroll position and fires <see cref="onValueChanged"/> when it changes.</summary>
    public partial class ScrollRect : UIBehaviour
    {
        private float _horizontal;
        private float _vertical = 1f;

        public RectTransform content { get; set; }

        public float horizontalNormalizedPosition
        {
            get { return _horizontal; }
            set { SetPosition(value, _vertical); }
        }

        public float verticalNormalizedPosition
        {
            get { return _vertical; }
            set { SetPosition(_horizontal, value); }
        }

        public Vector2 normalizedPosition
        {
            get { return new Vector2(_horizontal, _vertical); }
            set { SetPosition(value.x, value.y); }
        }

        public ScrollRectEvent onValueChanged { get; } = new ScrollRectEvent();

        private void SetPosition(float horizontal, float vertical)
        {
            if (_horizontal == horizontal && _vertical == vertical)
            {
                return;
            }

            _horizontal = horizontal;
            _vertical = vertical;
            onValueChanged.Invoke(normalizedPosition);
        }

        [Serializable]
        public partial class ScrollRectEvent : UnityEvent<Vector2>
        {
            public ScrollRectEvent()
            {
            }
        }
    }
}
