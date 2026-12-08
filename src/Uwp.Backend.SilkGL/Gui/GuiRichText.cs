// Parser for Unity rich-text markup supported by GUIText / IMGUI:
//   <b>...</b>, <i>...</i>, <color=name|#RRGGBB|#RRGGBBAA>...</color>, <size=N>...</size>.
// Unrecognized or malformed tags are preserved as literal text, matching Unity behavior.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Uwp.Backend.SilkGL.Gui
{
    internal readonly struct RichTextSpan
    {
        public RichTextSpan(string text, FontStyle style, Color color, int fontSize)
        {
            Text = text;
            Style = style;
            Color = color;
            FontSize = fontSize;
        }

        public string Text { get; }
        public FontStyle Style { get; }
        public Color Color { get; }
        public int FontSize { get; }
    }

    internal static class GuiRichText
    {
        public static List<RichTextSpan> Parse(string text, FontStyle baseStyle, Color baseColor, int baseFontSize)
        {
            var spans = new List<RichTextSpan>();
            if (string.IsNullOrEmpty(text)) return spans;

            int boldDepth = (baseStyle == FontStyle.Bold || baseStyle == FontStyle.BoldAndItalic) ? 1 : 0;
            int italicDepth = (baseStyle == FontStyle.Italic || baseStyle == FontStyle.BoldAndItalic) ? 1 : 0;
            var colors = new Stack<Color>();
            colors.Push(baseColor);
            var sizes = new Stack<int>();
            sizes.Push(baseFontSize);

            var buf = new StringBuilder();
            void Flush()
            {
                if (buf.Length == 0) return;
                FontStyle style = MakeStyle(boldDepth > 0, italicDepth > 0);
                spans.Add(new RichTextSpan(buf.ToString(), style, colors.Peek(), sizes.Peek()));
                buf.Clear();
            }

            int i = 0;
            while (i < text.Length)
            {
                if (text[i] == '<')
                {
                    int close = text.IndexOf('>', i + 1);
                    if (close > i + 1)
                    {
                        string tag = text.Substring(i + 1, close - i - 1).Trim();
                        if (TryApplyTag(tag, ref boldDepth, ref italicDepth, colors, sizes, Flush))
                        {
                            i = close + 1;
                            continue;
                        }
                    }
                }
                buf.Append(text[i]);
                i++;
            }

            Flush();
            return spans;
        }

        public static string StripTags(string text)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('<') < 0) return text ?? string.Empty;
            var spans = Parse(text, FontStyle.Normal, Color.white, 12);
            var sb = new StringBuilder(text.Length);
            foreach (RichTextSpan s in spans) sb.Append(s.Text);
            return sb.ToString();
        }

        private static bool TryApplyTag(string tag, ref int boldDepth, ref int italicDepth,
                                        Stack<Color> colors, Stack<int> sizes, Action flush)
        {
            if (tag.Equals("b", StringComparison.OrdinalIgnoreCase))
            {
                flush();
                boldDepth++;
                return true;
            }
            if (tag.Equals("/b", StringComparison.OrdinalIgnoreCase))
            {
                if (boldDepth > 0) { flush(); boldDepth--; }
                return true;
            }
            if (tag.Equals("i", StringComparison.OrdinalIgnoreCase))
            {
                flush();
                italicDepth++;
                return true;
            }
            if (tag.Equals("/i", StringComparison.OrdinalIgnoreCase))
            {
                if (italicDepth > 0) { flush(); italicDepth--; }
                return true;
            }
            if (tag.Equals("/color", StringComparison.OrdinalIgnoreCase))
            {
                if (colors.Count > 1) { flush(); colors.Pop(); }
                return true;
            }
            if (tag.Equals("/size", StringComparison.OrdinalIgnoreCase))
            {
                if (sizes.Count > 1) { flush(); sizes.Pop(); }
                return true;
            }
            if (tag.StartsWith("color=", StringComparison.OrdinalIgnoreCase))
            {
                string val = tag.Substring(6).Trim().Trim('"', '\'');
                if (TryParseColor(val, out Color c))
                {
                    flush();
                    colors.Push(c);
                    return true;
                }
                return false;
            }
            if (tag.StartsWith("size=", StringComparison.OrdinalIgnoreCase))
            {
                string val = tag.Substring(5).Trim().Trim('"', '\'');
                if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int sz) && sz > 0)
                {
                    flush();
                    sizes.Push(sz);
                    return true;
                }
                return false;
            }
            return false;
        }

        private static FontStyle MakeStyle(bool bold, bool italic)
        {
            if (bold && italic) return FontStyle.BoldAndItalic;
            if (bold) return FontStyle.Bold;
            if (italic) return FontStyle.Italic;
            return FontStyle.Normal;
        }

        internal static bool TryParseColor(string value, out Color color)
        {
            color = Color.white;
            if (string.IsNullOrEmpty(value)) return false;

            if (value[0] == '#')
            {
                string hex = value.Substring(1);
                if (hex.Length == 6 && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
                {
                    color = new Color(
                        ((rgb >> 16) & 0xFF) / 255f,
                        ((rgb >> 8) & 0xFF) / 255f,
                        (rgb & 0xFF) / 255f,
                        1f);
                    return true;
                }
                if (hex.Length == 8 && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgba))
                {
                    color = new Color(
                        ((rgba >> 24) & 0xFF) / 255f,
                        ((rgba >> 16) & 0xFF) / 255f,
                        ((rgba >> 8) & 0xFF) / 255f,
                        (rgba & 0xFF) / 255f);
                    return true;
                }
                return false;
            }

            switch (value.ToLowerInvariant())
            {
                case "aqua": case "cyan": color = Color.cyan; return true;
                case "black": color = Color.black; return true;
                case "blue": color = Color.blue; return true;
                case "brown": color = new Color(0.647f, 0.165f, 0.165f, 1f); return true;
                case "darkblue": color = new Color(0f, 0f, 0.627f, 1f); return true;
                case "fuchsia": case "magenta": color = Color.magenta; return true;
                case "green": color = new Color(0f, 0.502f, 0f, 1f); return true;
                case "grey": case "gray": color = Color.grey; return true;
                case "lightblue": color = new Color(0.678f, 0.847f, 0.902f, 1f); return true;
                case "lime": color = Color.green; return true;
                case "maroon": color = new Color(0.502f, 0f, 0f, 1f); return true;
                case "navy": color = new Color(0f, 0f, 0.502f, 1f); return true;
                case "olive": color = new Color(0.502f, 0.502f, 0f, 1f); return true;
                case "orange": color = new Color(1f, 0.647f, 0f, 1f); return true;
                case "purple": color = new Color(0.502f, 0f, 0.502f, 1f); return true;
                case "red": color = Color.red; return true;
                case "silver": color = new Color(0.753f, 0.753f, 0.753f, 1f); return true;
                case "teal": color = new Color(0f, 0.502f, 0.502f, 1f); return true;
                case "white": color = Color.white; return true;
                case "yellow": color = Color.yellow; return true;
                case "clear": color = Color.clear; return true;
                default: return false;
            }
        }
    }
}
