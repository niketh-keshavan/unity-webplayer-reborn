// UnityEngine shim: GUIUtility (issue #181). Control IDs and hot/keyboard state come from the shim's IMGUI
// state (GuiState); the matrix helpers edit GUI.matrix, as Unity documents.

using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public static partial class GUIUtility
    {
        private static readonly Dictionary<Type, Dictionary<int, object>> s_stateObjects =
            new Dictionary<Type, Dictionary<int, object>>();
        private static string s_systemCopyBuffer = string.Empty;

        /// <summary>The control currently holding the mouse. Backed by the IMGUI state.</summary>
        public static int hotControl
        {
            get { return GuiState.HotControl; }
            set { GuiState.HotControl = value; }
        }

        /// <summary>The control that has keyboard focus. Backed by the IMGUI state.</summary>
        public static int keyboardControl
        {
            get { return GuiState.KeyboardControl; }
            set { GuiState.KeyboardControl = value; }
        }

        /// <summary>Text on the system clipboard. Headless: kept in memory, not shared with the OS.</summary>
        public static string systemCopyBuffer
        {
            get { return s_systemCopyBuffer; }
            set { s_systemCopyBuffer = value ?? string.Empty; }
        }

        /// <summary>Returns a new control ID for the current IMGUI pass. The focus type is not used here (UNVERIFIED).</summary>
        public static int GetControlID(FocusType focus)
        {
            return GuiState.NextId();
        }

        /// <summary>Overload with a hint. The hint is not used (UNVERIFIED).</summary>
        public static int GetControlID(int hint, FocusType focus)
        {
            return GuiState.NextId();
        }

        /// <summary>
        /// Per-control state object for a type. Created with the type's parameterless constructor on first use
        /// (UNVERIFIED: Unity's creation rule); null when the type has no such constructor.
        /// </summary>
        public static object GetStateObject(Type t, int controlID)
        {
            if (t == null) throw new ArgumentNullException("t");
            Dictionary<int, object> byId;
            if (!s_stateObjects.TryGetValue(t, out byId))
            {
                byId = new Dictionary<int, object>();
                s_stateObjects[t] = byId;
            }
            object state;
            if (!byId.TryGetValue(controlID, out state))
            {
                state = t.GetConstructor(Type.EmptyTypes) != null ? Activator.CreateInstance(t) : null;
                byId[controlID] = state;
            }
            return state;
        }

        /// <summary>Ends the current OnGUI call by throwing ExitGUIException. The player's OnGUI dispatch absorbs it.</summary>
        public static void ExitGUI()
        {
            throw new ExitGUIException();
        }

        /// <summary>Rotates GUI.matrix by angle (degrees) around pivot. Composition with a pre-existing non-identity matrix is UNVERIFIED.</summary>
        public static void RotateAroundPivot(float angle, Vector2 pivot)
        {
            GUI.matrix = Translate(pivot) * Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, angle)) * Translate(-pivot) * GUI.matrix;
        }

        /// <summary>Scales GUI.matrix by scale around pivot. Composition with a pre-existing non-identity matrix is UNVERIFIED.</summary>
        public static void ScaleAroundPivot(Vector2 scale, Vector2 pivot)
        {
            GUI.matrix = Translate(pivot) * Matrix4x4.Scale(new Vector3(scale.x, scale.y, 1f)) * Translate(-pivot) * GUI.matrix;
        }

        /// <summary>
        /// Converts a screen point (origin bottom-left) to GUI space (origin top-left), then through the inverse of
        /// GUI.matrix. UNVERIFIED for non-identity matrices.
        /// </summary>
        public static Vector2 ScreenToGUIPoint(Vector2 screenPoint)
        {
            Vector2 flipped = new Vector2(screenPoint.x, Screen.height - screenPoint.y);
            Matrix4x4 m = GUI.matrix;
            if (m == Matrix4x4.identity) return flipped;
            Vector3 p = Matrix4x4.Inverse(m).MultiplyPoint3x4(new Vector3(flipped.x, flipped.y, 0f));
            return new Vector2(p.x, p.y);
        }

        private static Matrix4x4 Translate(Vector2 v)
        {
            return Matrix4x4.Translate(new Vector3(v.x, v.y, 0f));
        }
    }

    /// <summary>Thrown by GUIUtility.ExitGUI to stop the current OnGUI call.</summary>
    public class ExitGUIException : Exception
    {
        public ExitGUIException()
            : base("ExitGUI")
        {
        }
    }
}
