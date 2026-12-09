#nullable enable

using System;
using System.Globalization;
using UnityEngine;

namespace Uwp.Runtime.Player;

/// <summary>
/// A key the headless player reports as held for a fixed run of steps.
/// <see cref="Frame"/> is the 1-based step number counted from <see cref="PlayerLoop.Boot"/>; the key reads as held on
/// steps <see cref="Frame"/> through <c>Frame + HoldFrames - 1</c>. Input samples keys once per step, so a one-frame
/// hold gives GetKeyDown/GetKey exactly one step. A game that polls in FixedUpdate may miss a one-frame hold, because a
/// 60 Hz step runs only about 0.83 fixed steps (50 Hz fixed timestep); hold a few frames for those games.
/// </summary>
public sealed record ScriptedKeyPress(KeyCode Key, int Frame, int HoldFrames = 1)
{
    /// <summary>
    /// Parses <c>KEY@FRAME[:HOLD]</c>, for example <c>Return@400:6</c> or <c>Escape@900</c>. KEY is a
    /// <see cref="KeyCode"/> name (case-insensitive) or <c>Enter</c>. FRAME is at least 1; HOLD defaults to 1.
    /// </summary>
    public static bool TryParse(string? text, out ScriptedKeyPress? press, out string? error)
    {
        press = null;
        error = null;
        string spec = text?.Trim() ?? string.Empty;

        int at = spec.IndexOf('@');
        if (at <= 0)
        {
            error = $"'{spec}' must be KEY@FRAME[:HOLD], for example Return@400:6.";
            return false;
        }

        string keyName = spec.Substring(0, at).Trim();
        string timing = spec.Substring(at + 1);
        string framePart = timing;
        string? holdPart = null;
        int colon = timing.IndexOf(':');
        if (colon >= 0)
        {
            framePart = timing.Substring(0, colon);
            holdPart = timing.Substring(colon + 1);
        }

        if (!TryResolveKey(keyName, out KeyCode key))
        {
            error = string.Equals(keyName, nameof(KeyCode.None), StringComparison.OrdinalIgnoreCase)
                ? "key 'None' is not a pressable key (KeyCode.None means no key)."
                : $"unknown key '{keyName}'.";
            return false;
        }

        if (!TryPositiveInt(framePart, out int frame))
        {
            error = $"frame must be an integer of at least 1, not '{framePart}'.";
            return false;
        }

        int hold = 1;
        if (holdPart is not null && !TryPositiveInt(holdPart, out hold))
        {
            error = $"hold must be an integer of at least 1, not '{holdPart}'.";
            return false;
        }

        press = new ScriptedKeyPress(key, frame, hold);
        return true;
    }

    /// <summary>
    /// Resolves a key name: a <see cref="KeyCode"/> name (case-insensitive), or <c>Enter</c> for Return.
    /// <c>None</c> (KeyCode 0) is rejected: Input never samples it, so a press of it would silently do nothing.
    /// </summary>
    public static bool TryResolveKey(string name, out KeyCode key)
    {
        key = default;
        if (string.Equals(name, "Enter", StringComparison.OrdinalIgnoreCase))
        {
            key = KeyCode.Return;
            return true;
        }

        // Numeric strings are rejected so that only names, not raw key codes, are accepted.
        return name.Length > 0
            && !char.IsDigit(name[0])
            && Enum.TryParse(name, ignoreCase: true, out key)
            && key != KeyCode.None
            && Enum.IsDefined(key);
    }

    private static bool TryPositiveInt(string text, out int value) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out value) && value >= 1;
}
