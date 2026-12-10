// UnityEngine shim: inspector property attributes (issue #181, #156). Games apply them to serialized fields; the
// player only has to let the metadata bind. Constructor shapes follow the ScriptReference pages.

using System;

namespace UnityEngine
{
    /// <summary>Base class for the inspector property attributes.</summary>
    public class PropertyAttribute : Attribute
    {
        /// <summary>Sort order among the attributes applied to one field.</summary>
        public int order;

        public PropertyAttribute()
        {
        }
    }

    /// <summary>Shows a float or int field as a slider between min and max.</summary>
    public class RangeAttribute : PropertyAttribute
    {
        public float min;
        public float max;

        public RangeAttribute(float min, float max)
        {
            this.min = min;
            this.max = max;
        }
    }

    /// <summary>Shows a string field as a multi-line text area.</summary>
    public class MultilineAttribute : PropertyAttribute
    {
        /// <summary>Number of lines shown. The parameterless default of 3 is UNVERIFIED.</summary>
        public int lines;

        public MultilineAttribute()
            : this(3)
        {
        }

        public MultilineAttribute(int lines)
        {
            this.lines = lines;
        }
    }

    /// <summary>Shows a string field as a text area with a line range.</summary>
    public class TextAreaAttribute : PropertyAttribute
    {
        public int minLines;
        public int maxLines;

        public TextAreaAttribute(int minLines, int maxLines)
        {
            this.minLines = minLines;
            this.maxLines = maxLines;
        }
    }

    /// <summary>Shows a tooltip when the field is hovered in the inspector.</summary>
    public class TooltipAttribute : PropertyAttribute
    {
        public string tooltip;

        public TooltipAttribute(string tooltip)
        {
            this.tooltip = tooltip;
        }
    }

    /// <summary>Draws a header above the field in the inspector.</summary>
    public class HeaderAttribute : PropertyAttribute
    {
        public string header;

        public HeaderAttribute(string header)
        {
            this.header = header;
        }
    }

    /// <summary>Adds vertical space above the field in the inspector.</summary>
    public class SpaceAttribute : PropertyAttribute
    {
        /// <summary>Height in pixels. The parameterless default of 8 is UNVERIFIED.</summary>
        public float height;

        public SpaceAttribute()
            : this(8f)
        {
        }

        public SpaceAttribute(float height)
        {
            this.height = height;
        }
    }
}
