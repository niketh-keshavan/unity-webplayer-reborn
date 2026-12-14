using System;
using System.Collections.Generic;

namespace UnityEngine
{
    /// <summary>
    /// Hierarchy and spatial state. Stores local position/rotation/scale; world values are composed up the parent chain.
    /// lossyScale is the component-wise product of local scales (exact for hierarchies without rotated parents).
    /// </summary>
    public partial class Transform : System.Collections.IEnumerable
    {
        internal Vector3 m_LocalPosition;
        internal Quaternion m_LocalRotation = Quaternion.identity;
        internal Vector3 m_LocalScale = Vector3.one;
        internal Transform m_Parent;
        internal readonly List<Transform> m_Children = new List<Transform>();
        // Docs: instantiation assigns position, which sets the flag, so new transforms start true.
        internal bool m_HasChanged = true;

        internal Transform() { }

        /// <summary>
        /// Marks this transform and its descendants as changed. Called by every pose or parent change, including
        /// assignments that store the value already held (the docs: pose writes set hasChanged "regardless of there
        /// being any actual change"). A change in any parent also flags the children.
        /// </summary>
        private void MarkChanged()
        {
            m_HasChanged = true;
            foreach (Transform child in m_Children) child.MarkChanged();
        }

        /// <summary>
        /// Unity: "Has the transform changed since the last time the flag was set to 'false'?" Set by changes to
        /// position, rotation, scale and parent. Only user code clears it. Setting it true is allowed.
        /// </summary>
        public bool hasChanged
        {
            get { return m_HasChanged; }
            set { m_HasChanged = value; }
        }

        // ----- composed world state -----

        internal Vector3 WorldPosition()
        {
            return (object)m_Parent == null ? m_LocalPosition : m_Parent.TransformPoint(m_LocalPosition);
        }

        internal Quaternion WorldRotation()
        {
            return (object)m_Parent == null ? m_LocalRotation : m_Parent.WorldRotation() * m_LocalRotation;
        }

        internal Vector3 LossyScale()
        {
            return (object)m_Parent == null ? m_LocalScale : Vector3.Scale(m_Parent.LossyScale(), m_LocalScale);
        }

        private static Vector3 DivideScale(Vector3 a, Vector3 b)
        {
            return new Vector3(b.x != 0f ? a.x / b.x : 0f, b.y != 0f ? a.y / b.y : 0f, b.z != 0f ? a.z / b.z : 0f);
        }

        // ----- properties -----

        public Vector3 position
        {
            get { return WorldPosition(); }
            set
            {
                Vector3 local = (object)m_Parent == null ? value : m_Parent.InverseTransformPoint(value);
                MarkChanged();
                if (local == m_LocalPosition) return;
                m_LocalPosition = local;
                PhysicsRegistry.Touch(); // pose moves: physics mirrors teleport or rebuild (shape scale/child layout)
            }
        }

        public Vector3 localPosition
        {
            get { return m_LocalPosition; }
            set
            {
                MarkChanged();
                if (value == m_LocalPosition) return;
                m_LocalPosition = value;
                PhysicsRegistry.Touch();
            }
        }

        public Quaternion rotation
        {
            get { return WorldRotation(); }
            set
            {
                Quaternion local = (object)m_Parent == null ? value : Quaternion.Inverse(m_Parent.WorldRotation()) * value;
                MarkChanged();
                if (local == m_LocalRotation) return;
                m_LocalRotation = local;
                PhysicsRegistry.Touch();
            }
        }

        public Quaternion localRotation
        {
            get { return m_LocalRotation; }
            set
            {
                MarkChanged();
                if (value == m_LocalRotation) return;
                m_LocalRotation = value;
                PhysicsRegistry.Touch();
            }
        }

        public Vector3 eulerAngles
        {
            get { return WorldRotation().eulerAngles; }
            set { rotation = Quaternion.Euler(value); }
        }

        public Vector3 localEulerAngles
        {
            get { return m_LocalRotation.eulerAngles; }
            set
            {
                Quaternion local = Quaternion.Euler(value);
                MarkChanged();
                if (local == m_LocalRotation) return;
                m_LocalRotation = local;
                PhysicsRegistry.Touch();
            }
        }

        public Vector3 localScale
        {
            get { return m_LocalScale; }
            set
            {
                MarkChanged();
                if (value == m_LocalScale) return;
                m_LocalScale = value;
                PhysicsRegistry.Touch(); // scale changes collider shape dimensions
            }
        }

        public Vector3 lossyScale
        {
            get { return LossyScale(); }
        }

        public Vector3 forward
        {
            get { return WorldRotation() * Vector3.forward; }
            set
            {
                if (value.sqrMagnitude < 1e-12f) return;
                rotation = Quaternion.LookRotation(value);
            }
        }

        public Vector3 right
        {
            get { return WorldRotation() * Vector3.right; }
        }

        public Vector3 up
        {
            get { return WorldRotation() * Vector3.up; }
            set
            {
                Vector3 f = forward;
                if (value.sqrMagnitude < 1e-12f || f.sqrMagnitude < 1e-12f) return;
                rotation = Quaternion.LookRotation(f, value);
            }
        }

        public Matrix4x4 localToWorldMatrix
        {
            get { return Matrix4x4.TRS(WorldPosition(), WorldRotation(), LossyScale()); }
        }

        public Matrix4x4 worldToLocalMatrix
        {
            get { return localToWorldMatrix.inverse; }
        }

        // ----- hierarchy -----

        /// <summary>
        /// Setting parent keeps the local values (the object may move in world space), matching Unity's parent setter.
        /// SetParent(p) keeps the world transform.
        /// </summary>
        public Transform parent
        {
            get { return m_Parent; }
            set { SetParentCore(value, false); }
        }

        public void SetParent(Transform parent)
        {
            SetParentCore(parent, true);
        }

        public void SetParent(Transform parent, bool worldPositionStays)
        {
            SetParentCore(parent, worldPositionStays);
        }

        public Transform root
        {
            get
            {
                Transform t = this;
                while ((object)t.m_Parent != null) t = t.m_Parent;
                return t;
            }
        }

        public int childCount
        {
            get { return m_Children.Count; }
        }

        public int GetChildCount()
        {
            return m_Children.Count;
        }

        public Transform GetChild(int index)
        {
            if (index < 0 || index >= m_Children.Count) throw new ArgumentOutOfRangeException("index");
            return m_Children[index];
        }

        public Transform Find(string name)
        {
            return FindPath(this, name);
        }

        public Transform FindChild(string name)
        {
            return FindPath(this, name);
        }

        /// <summary>Walks "a/b/c" from start through child names. Returns null if any segment is missing.</summary>
        internal static Transform FindPath(Transform start, string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            Transform cur = start;
            foreach (string part in path.Split('/'))
            {
                if (part.Length == 0) continue;
                Transform next = null;
                foreach (Transform c in cur.m_Children)
                {
                    if (c.m_GameObject.name == part)
                    {
                        next = c;
                        break;
                    }
                }
                if ((object)next == null) return null;
                cur = next;
            }
            return (object)cur == (object)start ? null : cur;
        }

        /// <summary>True if parent is this transform or one of its ancestors.</summary>
        public bool IsChildOf(Transform parent)
        {
            for (Transform t = this; (object)t != null; t = t.m_Parent)
            {
                if ((object)t == (object)parent) return true;
            }
            return false;
        }

        public void DetachChildren()
        {
            foreach (Transform child in m_Children.ToArray())
            {
                Vector3 wp = child.WorldPosition();
                Quaternion wr = child.WorldRotation();
                Vector3 ws = child.LossyScale();
                child.SetParentCore(null, false);
                child.m_LocalPosition = wp;
                child.m_LocalRotation = wr;
                child.m_LocalScale = ws;
            }
        }

        public int GetSiblingIndex()
        {
            if ((object)m_Parent == null) return 0;
            return m_Parent.m_Children.IndexOf(this);
        }

        public void SetSiblingIndex(int index)
        {
            if ((object)m_Parent == null) return;
            List<Transform> siblings = m_Parent.m_Children;
            siblings.Remove(this);
            index = Math.Max(0, Math.Min(index, siblings.Count));
            siblings.Insert(index, this);
        }

        public void SetAsFirstSibling()
        {
            SetSiblingIndex(0);
        }

        public void SetAsLastSibling()
        {
            SetSiblingIndex(int.MaxValue);
        }

        /// <summary>Iterates direct children (for foreach over a Transform).</summary>
        public System.Collections.IEnumerator GetEnumerator()
        {
            for (int i = 0; i < m_Children.Count; i++)
            {
                yield return m_Children[i];
            }
        }

        private void SetParentCore(Transform value, bool worldPositionStays)
        {
            if ((object)value == (object)this) throw new ArgumentException("Setting the parent of a transform to itself is not allowed");
            if ((object)value != null && value.IsChildOf(this)) throw new ArgumentException("Setting the parent would create a hierarchy loop");
            if ((object)value == (object)m_Parent) return;

            Vector3 wp = WorldPosition();
            Quaternion wr = WorldRotation();
            Vector3 ws = LossyScale();
            GameObject go = m_GameObject;
            bool wasActive = (object)go != null && go.activeInHierarchy;

            if ((object)m_Parent != null) m_Parent.m_Children.Remove(this);
            m_Parent = value;
            if ((object)value != null) value.m_Children.Add(this);
            PhysicsRegistry.Touch();
            MarkChanged();

            if (worldPositionStays)
            {
                if ((object)value == null)
                {
                    m_LocalPosition = wp;
                    m_LocalRotation = wr;
                    m_LocalScale = ws;
                }
                else
                {
                    m_LocalPosition = value.InverseTransformPoint(wp);
                    m_LocalRotation = Quaternion.Inverse(value.WorldRotation()) * wr;
                    m_LocalScale = DivideScale(ws, value.LossyScale());
                }
            }

            if ((object)go != null)
            {
                bool nowActive = go.activeInHierarchy;
                if (nowActive != wasActive) Internal.Lifecycle.Propagate(go, nowActive);
            }
        }

        // ----- spatial helpers -----

        public Vector3 TransformPoint(Vector3 localPoint)
        {
            return WorldPosition() + WorldRotation() * Vector3.Scale(LossyScale(), localPoint);
        }

        /// <summary>Unity's float overload: equal to TransformPoint(new Vector3(x, y, z)).</summary>
        public Vector3 TransformPoint(float x, float y, float z)
        {
            return TransformPoint(new Vector3(x, y, z));
        }

        public Vector3 InverseTransformPoint(Vector3 worldPoint)
        {
            Vector3 d = worldPoint - WorldPosition();
            Vector3 q = Quaternion.Inverse(WorldRotation()) * d;
            return DivideScale(q, LossyScale());
        }

        public Vector3 TransformDirection(Vector3 localDirection)
        {
            return WorldRotation() * localDirection;
        }

        public Vector3 InverseTransformDirection(Vector3 worldDirection)
        {
            return Quaternion.Inverse(WorldRotation()) * worldDirection;
        }

        public Vector3 TransformVector(Vector3 localVector)
        {
            return WorldRotation() * Vector3.Scale(LossyScale(), localVector);
        }

        public Vector3 InverseTransformVector(Vector3 worldVector)
        {
            return DivideScale(Quaternion.Inverse(WorldRotation()) * worldVector, LossyScale());
        }

        // ----- movement and rotation -----

        // Unity: omitting relativeTo means Space.Self (the transform's local axes).
        public void Translate(Vector3 translation)
        {
            Translate(translation, Space.Self);
        }

        public void Translate(Vector3 translation, Space relativeTo)
        {
            if (relativeTo == Space.World) position = position + translation;
            else position = position + TransformDirection(translation);
        }

        public void Translate(float x, float y, float z)
        {
            Translate(new Vector3(x, y, z), Space.Self);
        }

        public void Translate(float x, float y, float z, Space relativeTo)
        {
            Translate(new Vector3(x, y, z), relativeTo);
        }

        public void Rotate(float xAngle, float yAngle, float zAngle)
        {
            RotateBy(Quaternion.Euler(xAngle, yAngle, zAngle), Space.Self);
        }

        public void Rotate(float xAngle, float yAngle, float zAngle, Space relativeTo)
        {
            RotateBy(Quaternion.Euler(xAngle, yAngle, zAngle), relativeTo);
        }

        public void Rotate(Vector3 eulerAngles)
        {
            RotateBy(Quaternion.Euler(eulerAngles), Space.Self);
        }

        public void Rotate(Vector3 eulerAngles, Space relativeTo)
        {
            RotateBy(Quaternion.Euler(eulerAngles), relativeTo);
        }

        public void Rotate(Vector3 axis, float angle)
        {
            RotateBy(Quaternion.AngleAxis(angle, axis), Space.Self);
        }

        public void Rotate(Vector3 axis, float angle, Space relativeTo)
        {
            RotateBy(Quaternion.AngleAxis(angle, axis), relativeTo);
        }

        private void RotateBy(Quaternion q, Space relativeTo)
        {
            if (relativeTo == Space.Self)
            {
                m_LocalRotation = m_LocalRotation * q;
                MarkChanged();
            }
            else rotation = q * rotation;
        }

        public void RotateAround(Vector3 point, Vector3 axis, float angle)
        {
            Quaternion q = Quaternion.AngleAxis(angle, axis);
            Vector3 p = WorldPosition();
            position = q * (p - point) + point;
            rotation = q * WorldRotation();
        }

        public void LookAt(Transform target)
        {
            if ((object)target != null) LookAt(target.WorldPosition(), Vector3.up);
        }

        public void LookAt(Transform target, Vector3 worldUp)
        {
            if ((object)target != null) LookAt(target.WorldPosition(), worldUp);
        }

        public void LookAt(Vector3 worldPosition)
        {
            LookAt(worldPosition, Vector3.up);
        }

        public void LookAt(Vector3 worldPosition, Vector3 worldUp)
        {
            Vector3 dir = worldPosition - WorldPosition();
            if (dir.sqrMagnitude < 1e-12f) return;
            rotation = Quaternion.LookRotation(dir, worldUp);
        }
    }
}
