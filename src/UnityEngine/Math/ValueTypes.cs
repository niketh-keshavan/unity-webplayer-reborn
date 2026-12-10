// UnityEngine shim: LayerMask, RaycastHit, Resolution, Touch, TouchPhase.
using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public struct LayerMask
    {
        private int m_Mask;

        // Layer-name table. Filled by the runtime from TagManager via RegisterLayer/ClearLayers.
        private static readonly string[] s_LayerNames = new string[32];

        public int value
        {
            get { return m_Mask; }
            set { m_Mask = value; }
        }

        public static implicit operator int(LayerMask mask) { return mask.m_Mask; }

        public static implicit operator LayerMask(int intVal)
        {
            LayerMask lm = new LayerMask();
            lm.m_Mask = intVal;
            return lm;
        }

        public static int NameToLayer(string layerName)
        {
            if (layerName == null) return -1;
            for (int i = 0; i < s_LayerNames.Length; i++)
                if (s_LayerNames[i] != null && s_LayerNames[i] == layerName) return i;
            return -1;
        }

        public static string LayerToName(int layer)
        {
            if (layer < 0 || layer >= s_LayerNames.Length || s_LayerNames[layer] == null) return string.Empty;
            return s_LayerNames[layer];
        }

        public static int GetMask(params string[] layerNames)
        {
            int mask = 0;
            if (layerNames == null) return 0;
            foreach (string name in layerNames)
            {
                int layer = NameToLayer(name);
                if (layer >= 0) mask |= 1 << layer;
            }
            return mask;
        }

        // Runtime hooks (internal): populate the name table from TagManager.
        internal static void RegisterLayer(int index, string name)
        {
            if (index < 0 || index >= s_LayerNames.Length) throw new ArgumentOutOfRangeException("index");
            s_LayerNames[index] = name;
        }

        internal static void ClearLayers()
        {
            for (int i = 0; i < s_LayerNames.Length; i++) s_LayerNames[i] = null;
        }

        public override bool Equals(object other)
        {
            if (!(other is LayerMask)) return false;
            return m_Mask == ((LayerMask)other).m_Mask;
        }

        public override int GetHashCode() { return m_Mask; }

        public override string ToString() { return m_Mask.ToString(); }
    }

    public partial struct RaycastHit
    {
        private Vector3 m_Point;
        private Vector3 m_Normal;
        private float m_Distance;
        private int m_TriangleIndex;
        private Vector2 m_TextureCoord;
        private Vector2 m_TextureCoord2;
        private Collider m_Collider;
        private Transform m_Transform;
        private Rigidbody m_Rigidbody;

        public Vector3 point { get { return m_Point; } internal set { m_Point = value; } }
        public Vector3 normal { get { return m_Normal; } internal set { m_Normal = value; } }
        public float distance { get { return m_Distance; } internal set { m_Distance = value; } }
        public int triangleIndex { get { return m_TriangleIndex; } internal set { m_TriangleIndex = value; } }
        public Vector2 textureCoord { get { return m_TextureCoord; } internal set { m_TextureCoord = value; } }
        public Vector2 textureCoord2 { get { return m_TextureCoord2; } internal set { m_TextureCoord2 = value; } }
        public Collider collider { get { return m_Collider; } internal set { m_Collider = value; } }
        public Transform transform { get { return m_Transform; } internal set { m_Transform = value; } }
        public Rigidbody rigidbody { get { return m_Rigidbody; } internal set { m_Rigidbody = value; } }
    }
}
