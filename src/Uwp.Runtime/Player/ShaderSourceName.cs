#nullable enable

using System;

namespace Uwp.Runtime.Player;

/// <summary>
/// Reads the shader name a ShaderLab source declares (<c>Shader "Transparent/Diffuse" { ... }</c>). Unity reports this
/// name as Shader.name; the asset's m_Name can differ (issue #71: asset 'Alpha-Diffuse' declares 'Transparent/Diffuse').
/// </summary>
public static class ShaderSourceName
{
    /// <summary>
    /// The quoted name of the first <c>Shader</c> declaration outside comments and strings, or null when the source
    /// has none (compiled shaders, empty m_Script, malformed declaration). Accepts a leading BOM, any whitespace
    /// (tabs, CRLF) between the keyword and the name, and names with slashes or spaces.
    /// </summary>
    public static string? DeclaredName(string? source)
    {
        if (string.IsNullOrEmpty(source))
        {
            return null;
        }

        int i = source[0] == '\uFEFF' ? 1 : 0;
        int n = source.Length;
        while (i < n)
        {
            char c = source[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
            }
            else if (c == '/' && i + 1 < n && source[i + 1] == '/')
            {
                int eol = source.IndexOf('\n', i);
                if (eol < 0)
                {
                    return null;
                }

                i = eol + 1;
            }
            else if (c == '/' && i + 1 < n && source[i + 1] == '*')
            {
                int end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0)
                {
                    return null;
                }

                i = end + 2;
            }
            else if (c == '"')
            {
                // A string literal that is not the Shader name (e.g. Fallback "Diffuse"); skip it whole.
                i = SkipString(source, i);
                if (i < 0)
                {
                    return null;
                }
            }
            else if (IsWordChar(c))
            {
                int start = i;
                while (i < n && IsWordChar(source[i]))
                {
                    i++;
                }

                if (i - start != 6 || string.CompareOrdinal(source, start, "Shader", 0, 6) != 0)
                {
                    continue;
                }

                int j = i;
                while (j < n && char.IsWhiteSpace(source[j]))
                {
                    j++;
                }

                if (j < n && source[j] == '"')
                {
                    return ReadString(source, j);
                }

                // A bare 'Shader' word not followed by a name: keep scanning for a later declaration.
            }
            else
            {
                i++;
            }
        }

        return null;
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    /// <summary>Index just past the string literal starting at <paramref name="open"/>, or -1 when unterminated on its line.</summary>
    private static int SkipString(string source, int open)
    {
        for (int k = open + 1; k < source.Length; k++)
        {
            if (source[k] == '\n' || source[k] == '\r')
            {
                return -1;
            }

            if (source[k] == '"')
            {
                return k + 1;
            }
        }

        return -1;
    }

    /// <summary>The non-empty contents of the string literal at <paramref name="open"/>, or null when unterminated or empty.</summary>
    private static string? ReadString(string source, int open)
    {
        int end = SkipString(source, open);
        if (end < 0)
        {
            return null;
        }

        string name = source.Substring(open + 1, end - open - 2);
        return name.Length > 0 ? name : null;
    }
}
