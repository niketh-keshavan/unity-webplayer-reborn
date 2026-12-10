using System;
using System.Collections.Generic;
using UnityEngine.Internal;

namespace UnityEngine
{
    public partial class Component
    {
        internal GameObject m_GameObject;

        protected internal Component() { }

        public GameObject gameObject
        {
            get { return m_GameObject; }
        }

        public Transform transform
        {
            get { return (object)m_GameObject == null ? null : m_GameObject.m_Transform; }
        }

        public string tag
        {
            get { return m_GameObject.tag; }
            set { m_GameObject.tag = value; }
        }

        public bool CompareTag(string compareTag)
        {
            return string.Equals(tag, compareTag);
        }

        internal bool IsActiveInHierarchy
        {
            get { return (object)m_GameObject != null && m_GameObject.activeInHierarchy; }
        }

        /// <summary>Components carry no name of their own in Unity: without an explicit one, <c>name</c> is the GameObject's.</summary>
        internal override string DefaultName()
        {
            return (object)m_GameObject == null ? GetType().Name : m_GameObject.name;
        }

        private List<Component> Own()
        {
            return (object)m_GameObject == null ? new List<Component>() : m_GameObject.m_Components;
        }

        // ----- GetComponent family (same GameObject) -----

        public Component GetComponent(Type type)
        {
            return ComponentQuery.FirstOfType(Own(), type);
        }

        public Component GetComponent(string type)
        {
            return ComponentQuery.FirstNamed(Own(), type);
        }

        public T GetComponent<T>()
        {
            return ComponentQuery.FirstOf<T>(Own());
        }

        public Component[] GetComponents(Type type)
        {
            return ComponentQuery.AllOfType(Own(), type);
        }

        public T[] GetComponents<T>()
        {
            return ComponentQuery.AllOf<T>(Own());
        }

        // ----- GetComponent family (this GameObject and its descendants) -----

        public Component GetComponentInChildren(Type type)
        {
            return ComponentQuery.FirstInTreeOfType(m_GameObject, type, true);
        }

        public T GetComponentInChildren<T>()
        {
            return ComponentQuery.FirstInTree<T>(m_GameObject, true);
        }

        public Component[] GetComponentsInChildren(Type type)
        {
            return ComponentQuery.AllInTreeOfType(m_GameObject, type, true);
        }

        public Component[] GetComponentsInChildren(Type type, bool includeInactive)
        {
            return ComponentQuery.AllInTreeOfType(m_GameObject, type, includeInactive);
        }

        public T[] GetComponentsInChildren<T>()
        {
            return ComponentQuery.AllInTree<T>(m_GameObject, true);
        }

        public T[] GetComponentsInChildren<T>(bool includeInactive)
        {
            return ComponentQuery.AllInTree<T>(m_GameObject, includeInactive);
        }

        // ----- messages -----

        public void SendMessage(string methodName)
        {
            Messaging.Send(m_GameObject, methodName, false, null, DeliveryMode.Self, true);
        }

        public void SendMessage(string methodName, SendMessageOptions options)
        {
            Messaging.Send(m_GameObject, methodName, false, null, DeliveryMode.Self, options == SendMessageOptions.RequireReceiver);
        }

        public void SendMessage(string methodName, object value)
        {
            Messaging.Send(m_GameObject, methodName, true, value, DeliveryMode.Self, true);
        }

        public void SendMessage(string methodName, object value, SendMessageOptions options)
        {
            Messaging.Send(m_GameObject, methodName, true, value, DeliveryMode.Self, options == SendMessageOptions.RequireReceiver);
        }

        public void BroadcastMessage(string methodName)
        {
            Messaging.Send(m_GameObject, methodName, false, null, DeliveryMode.Broadcast, true);
        }

        public void BroadcastMessage(string methodName, SendMessageOptions options)
        {
            Messaging.Send(m_GameObject, methodName, false, null, DeliveryMode.Broadcast, options == SendMessageOptions.RequireReceiver);
        }

        public void BroadcastMessage(string methodName, object value)
        {
            Messaging.Send(m_GameObject, methodName, true, value, DeliveryMode.Broadcast, true);
        }

        public void BroadcastMessage(string methodName, object value, SendMessageOptions options)
        {
            Messaging.Send(m_GameObject, methodName, true, value, DeliveryMode.Broadcast, options == SendMessageOptions.RequireReceiver);
        }

        public void SendMessageUpwards(string methodName)
        {
            Messaging.Send(m_GameObject, methodName, false, null, DeliveryMode.Upwards, true);
        }

        public void SendMessageUpwards(string methodName, SendMessageOptions options)
        {
            Messaging.Send(m_GameObject, methodName, false, null, DeliveryMode.Upwards, options == SendMessageOptions.RequireReceiver);
        }

        public void SendMessageUpwards(string methodName, object value)
        {
            Messaging.Send(m_GameObject, methodName, true, value, DeliveryMode.Upwards, true);
        }

        public void SendMessageUpwards(string methodName, object value, SendMessageOptions options)
        {
            Messaging.Send(m_GameObject, methodName, true, value, DeliveryMode.Upwards, options == SendMessageOptions.RequireReceiver);
        }

        // ----- shortcut properties (GetComponent<T>() on this GameObject) -----

        public Renderer renderer { get { return GetComponent<Renderer>(); } }
        public Collider collider { get { return GetComponent<Collider>(); } }
        public Rigidbody rigidbody { get { return GetComponent<Rigidbody>(); } }
        public AudioSource audio { get { return GetComponent<AudioSource>(); } }
        public Animation animation { get { return GetComponent<Animation>(); } }
        public Camera camera { get { return GetComponent<Camera>(); } }
        public Light light { get { return GetComponent<Light>(); } }
        public GUIText guiText { get { return GetComponent<GUIText>(); } }
        public GUITexture guiTexture { get { return GetComponent<GUITexture>(); } }
        public ParticleEmitter particleEmitter { get { return GetComponent<ParticleEmitter>(); } }
        public ParticleSystem particleSystem { get { return GetComponent<ParticleSystem>(); } }
    }

    /// <summary>Type/name matching and tree traversal shared by Component and GameObject queries.</summary>
    internal static class ComponentQuery
    {
        /// <summary>Pre-order list of root and its descendants. Inactive subtrees are skipped unless includeInactive.</summary>
        internal static void CollectTree(GameObject root, bool includeInactive, List<GameObject> into)
        {
            if ((object)root == null) return;
            into.Add(root);
            foreach (Transform child in root.m_Transform.m_Children)
            {
                if (includeInactive || child.m_GameObject.m_ActiveSelf)
                {
                    CollectTree(child.m_GameObject, includeInactive, into);
                }
            }
        }

        internal static Component FirstOfType(List<Component> list, Type type)
        {
            if (type == null) return null;
            foreach (Component c in list)
            {
                if (type.IsInstanceOfType(c)) return c;
            }
            return null;
        }

        internal static Component FirstNamed(List<Component> list, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            foreach (Component c in list)
            {
                for (Type t = c.GetType(); t != null && t != typeof(Object); t = t.BaseType)
                {
                    if (t.Name == name || t.FullName == name) return c;
                }
            }
            return null;
        }

        internal static T FirstOf<T>(List<Component> list)
        {
            foreach (Component c in list)
            {
                if (c is T t) return t;
            }
            return default(T);
        }

        internal static T[] AllOf<T>(List<Component> list)
        {
            var result = new List<T>();
            foreach (Component c in list)
            {
                if (c is T t) result.Add(t);
            }
            return result.ToArray();
        }

        internal static Component[] AllOfType(List<Component> list, Type type)
        {
            var result = new List<Component>();
            if (type != null)
            {
                foreach (Component c in list)
                {
                    if (type.IsInstanceOfType(c)) result.Add(c);
                }
            }
            return result.ToArray();
        }

        internal static Component FirstInTreeOfType(GameObject root, Type type, bool includeInactive)
        {
            var tree = new List<GameObject>();
            CollectTree(root, includeInactive, tree);
            foreach (GameObject go in tree)
            {
                Component c = FirstOfType(go.m_Components, type);
                if (c != null) return c;
            }
            return null;
        }

        internal static T FirstInTree<T>(GameObject root, bool includeInactive)
        {
            var tree = new List<GameObject>();
            CollectTree(root, includeInactive, tree);
            foreach (GameObject go in tree)
            {
                T t = FirstOf<T>(go.m_Components);
                if (t != null) return t;
            }
            return default(T);
        }

        internal static Component[] AllInTreeOfType(GameObject root, Type type, bool includeInactive)
        {
            var tree = new List<GameObject>();
            CollectTree(root, includeInactive, tree);
            var result = new List<Component>();
            foreach (GameObject go in tree) result.AddRange(AllOfType(go.m_Components, type));
            return result.ToArray();
        }

        internal static T[] AllInTree<T>(GameObject root, bool includeInactive)
        {
            var tree = new List<GameObject>();
            CollectTree(root, includeInactive, tree);
            var result = new List<T>();
            foreach (GameObject go in tree) result.AddRange(AllOf<T>(go.m_Components));
            return result.ToArray();
        }
    }
}
