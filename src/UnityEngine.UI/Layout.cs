// uGUI layout, canvas scaling and raycasting types. Values are stored for the game; layout passes and
// hit-testing are not implemented yet.

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityEngine.UI
{
    /// <summary>Scales a canvas to the screen. Stores the reference resolution and modes.</summary>
    public partial class CanvasScaler : UIBehaviour
    {
        public enum ScaleMode
        {
            ConstantPixelSize = 0,
            ScaleWithScreenSize = 1,
            ConstantPhysicalSize = 2,
        }

        public enum ScreenMatchMode
        {
            MatchWidthOrHeight = 0,
            Expand = 1,
            Shrink = 2,
        }

        // uGUI 4.6 declares these as protected serialized fields; game subclasses bind them directly.
        protected float m_ReferencePixelsPerUnit = 100f;
        protected Vector2 m_ReferenceResolution = new Vector2(800f, 600f);

        public float referencePixelsPerUnit
        {
            get { return m_ReferencePixelsPerUnit; }
            set { m_ReferencePixelsPerUnit = value; }
        }

        public Vector2 referenceResolution
        {
            get { return m_ReferenceResolution; }
            set { m_ReferenceResolution = value; }
        }

        public ScaleMode uiScaleMode { get; set; }
        public ScreenMatchMode screenMatchMode { get; set; }
        public float scaleFactor { get; private set; } = 1f;

        protected virtual void OnEnable()
        {
        }

        public void SetReferencePixelsPerUnit(float value)
        {
            m_ReferencePixelsPerUnit = value;
        }

        public void SetScaleFactor(float value)
        {
            scaleFactor = value;
        }
    }

    /// <summary>Base of components that position their children. Stores no layout state of its own.</summary>
    public abstract partial class LayoutGroup : UIBehaviour
    {
    }

    /// <summary>Lays children out on a grid. Stores cell size, spacing and constraint.</summary>
    public partial class GridLayoutGroup : LayoutGroup
    {
        public enum Constraint
        {
            Flexible = 0,
            FixedColumnCount = 1,
            FixedRowCount = 2,
        }

        public Vector2 cellSize { get; set; } = new Vector2(100f, 100f);
        public Vector2 spacing { get; set; }
        public int constraintCount { get; set; } = 2;
        public Constraint constraint { get; set; }
    }

    /// <summary>Base of the horizontal and vertical layout groups. Layout is not computed yet.</summary>
    public abstract partial class HorizontalOrVerticalLayoutGroup : LayoutGroup
    {
    }

    /// <summary>Stacks children vertically. Stored only; no layout pass runs.</summary>
    public partial class VerticalLayoutGroup : HorizontalOrVerticalLayoutGroup
    {
    }

    /// <summary>Stacks children horizontally. Stored only; no layout pass runs.</summary>
    public partial class HorizontalLayoutGroup : HorizontalOrVerticalLayoutGroup
    {
    }

    /// <summary>Keeps a rect at an aspect ratio. Stores the mode and ratio; no layout pass runs.</summary>
    public partial class AspectRatioFitter : UIBehaviour
    {
        public enum AspectMode
        {
            None = 0,
            WidthControlsHeight = 1,
            HeightControlsWidth = 2,
            FitInParent = 3,
            EnvelopeParent = 4,
        }

        [SerializeField]
        private AspectMode m_AspectMode;

        [SerializeField]
        private float m_AspectRatio = 1f;

        public AspectMode aspectMode
        {
            get { return m_AspectMode; }
            set { m_AspectMode = value; }
        }

        public float aspectRatio
        {
            get { return m_AspectRatio; }
            set { m_AspectRatio = value; }
        }
    }

    /// <summary>Sizes a rect to its content. Stored only; no layout pass runs.</summary>
    public partial class ContentSizeFitter : UIBehaviour
    {
    }

    /// <summary>Layout hints for a child of a layout group. Stored only.</summary>
    public partial class LayoutElement : UIBehaviour
    {
    }

    /// <summary>Clips children to the graphic's shape. Stored only; stencil clipping is not implemented.</summary>
    public partial class Mask : UIBehaviour
    {
    }

    /// <summary>Raycaster that reports hits on uGUI graphics. Stores its settings; hit-testing is not implemented yet.</summary>
    public partial class GraphicRaycaster : BaseRaycaster
    {
        public enum BlockingObjects
        {
            None = 0,
            TwoD = 1,
            ThreeD = 2,
            All = 3,
        }

        public LayerMask m_BlockingMask;

        public BlockingObjects blockingObjects { get; set; }
        public Camera eventCamera { get; set; }
        public bool ignoreReversedGraphics { get; set; } = true;
    }

    /// <summary>Lookup of the graphics that belong to a canvas.</summary>
    public static class GraphicRegistry
    {
        /// <summary>Returns the graphics registered for <paramref name="canvas"/>. The registry is empty until graphics are tracked.</summary>
        public static IList<Graphic> GetGraphicsForCanvas(Canvas canvas) => new List<Graphic>();
    }
}
