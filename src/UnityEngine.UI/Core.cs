// uGUI graphic components. Properties hold the values the game sets; drawing, layout and text
// generation are not implemented yet (rendering comes later).

using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityEngine.UI
{
    /// <summary>Base class of every uGUI graphic. Holds color, material and texture; nothing is drawn yet.</summary>
    public abstract partial class Graphic : UIBehaviour
    {
        // Serialized under Unity's names so scene data hydrates into them (SceneLoader, #96).
        [SerializeField]
        private Color m_Color = Color.white;

        public Color color
        {
            get { return m_Color; }
            set { m_Color = value; }
        }
        public Material material { get; set; }
        public Material materialForRendering => material;
        public int depth => 0;
        public virtual Texture mainTexture => null;

        public RectTransform rectTransform => transform as RectTransform;

        /// <summary>Marks the graphic for rebuild. No-op until the renderer consumes dirty flags.</summary>
        public void SetAllDirty()
        {
        }

        /// <summary>Reports no hit; hit-testing lands with input dispatch.</summary>
        public virtual bool Raycast(Vector2 sp, Camera eventCamera) => false;

        public void CrossFadeAlpha(float alpha, float duration, bool ignoreTimeScale)
        {
            color = new Color(color.r, color.g, color.b, alpha);
        }
    }

    /// <summary>Graphic that participates in RectMask2D and Mask clipping.</summary>
    public abstract partial class MaskableGraphic : Graphic
    {
        protected virtual void OnEnable()
        {
        }

        protected virtual void OnDisable()
        {
        }
    }

    /// <summary>Displays a sprite. Sprite, fill and aspect are stored; no sprite is rasterized yet.</summary>
    public partial class Image : MaskableGraphic
    {
        public enum Type
        {
            Simple = 0,
            Sliced = 1,
            Tiled = 2,
            Filled = 3,
        }

        public enum FillMethod
        {
            Horizontal = 0,
            Vertical = 1,
            Radial90 = 2,
            Radial180 = 3,
            Radial360 = 4,
        }

        public Sprite sprite { get; set; }

        public Sprite overrideSprite
        {
            set { sprite = value; }
        }

        public Type type { get; set; }
        public FillMethod fillMethod { get; set; }
        public int fillOrigin { get; set; }
        public float fillAmount { get; set; } = 1f;
        public bool preserveAspect { get; set; }

        public float preferredWidth => sprite != null && sprite.texture != null ? sprite.texture.width : 0f;
        public float preferredHeight => sprite != null && sprite.texture != null ? sprite.texture.height : 0f;

        public override Texture mainTexture => sprite != null ? sprite.texture : null;

        public void SetNativeSize()
        {
        }
    }

    /// <summary>Base of the vertex-modifying effects. Stored only; no mesh is modified yet.</summary>
    public abstract partial class BaseMeshEffect : UIBehaviour
    {
    }

    /// <summary>Drop shadow effect. Stored only.</summary>
    public partial class Shadow : BaseMeshEffect
    {
    }

    /// <summary>Outline effect. Stored only.</summary>
    public partial class Outline : Shadow
    {
    }

    /// <summary>Displays a raw texture.</summary>
    public partial class RawImage : MaskableGraphic
    {
        public Texture texture { get; set; }

        public override Texture mainTexture => texture;
    }

    /// <summary>Text label. Stores the string and style; glyph layout is not implemented yet.</summary>
    public partial class Text : MaskableGraphic
    {
        public Font font { get; set; }
        public int fontSize { get; set; }
        // Serialized under Unity's name so scene data hydrates into it (SceneLoader, #96).
        [SerializeField]
        private string m_Text = string.Empty;

        public string text
        {
            get { return m_Text; }
            set { m_Text = value; }
        }

        public bool resizeTextForBestFit { get; set; }
        public int resizeTextMinSize { get; set; }
        public int resizeTextMaxSize { get; set; }
        public bool supportRichText { get; set; }
        public TextAnchor alignment { get; set; }
        public FontStyle fontStyle { get; set; }
        public HorizontalWrapMode horizontalOverflow { get; set; }
        public VerticalWrapMode verticalOverflow { get; set; }
        public float lineSpacing { get; set; } = 1f;

        public TextGenerator cachedTextGeneratorForLayout => new TextGenerator();

        protected override void OnEnable()
        {
            base.OnEnable();
        }

        protected override void OnDisable()
        {
            base.OnDisable();
        }
    }
}
