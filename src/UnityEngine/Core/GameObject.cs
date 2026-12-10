using System;
using System.Collections.Generic;
using UnityEngine.Internal;

namespace UnityEngine
{
    /// <summary>
    /// A node in the scene: always owns a Transform (m_Transform, first entry of m_Components) plus any components.
    /// Activation follows Unity: activeSelf is local; activeInHierarchy requires every ancestor to be active.
    /// </summary>
    public partial class GameObject
    {
        internal Transform m_Transform;
        internal readonly List<Component> m_Components = new List<Component>();
        internal bool m_ActiveSelf = true;
        internal string m_Tag = "Untagged";
        internal int m_Layer;

        /// <summary>Animation backend hook for GameObject.SampleAnimation. Default: no-op.</summary>
        internal static Action<GameObject, AnimationClip, float> SampleAnimationHook;

        public GameObject() : this("GameObject") { }

        public GameObject(string name)
        {
            m_Name = name;
            m_Transform = new Transform();
            m_Transform.m_GameObject = this;
            m_Components.Add(m_Transform);
        }

        public GameObject(string name, params Type[] components) : this(name)
        {
            if (components == null) return;
            foreach (Type t in components) AddComponentInternal(t, 0);
        }

        public Transform transform
        {
            get { return m_Transform; }
        }

        /// <summary>Self-reference, so code typed as GameObject can read the Component-style accessor.</summary>
        public GameObject gameObject
        {
            get { return this; }
        }

        public int layer
        {
            get { return m_Layer; }
            set { m_Layer = value; }
        }

        public string tag
        {
            get { return m_Tag; }
            set { m_Tag = value; }
        }

        public bool CompareTag(string compareTag)
        {
            return string.Equals(m_Tag, compareTag);
        }

        public bool active
        {
            get { return m_ActiveSelf; }
            set { SetActive(value); }
        }

        public bool activeSelf
        {
            get { return m_ActiveSelf; }
        }

        /// <summary>
        /// True when this GameObject and every ancestor are locally active and not assets.
        /// Assets (such as prefabs loaded through Resources) are never part of the active scene hierarchy,
        /// so neither they nor any descendants parented beneath them are active in the hierarchy.
        /// </summary>
        public bool activeInHierarchy
        {
            get
            {
                if (!m_ActiveSelf || m_IsAsset) return false;
                for (Transform t = m_Transform.m_Parent; (object)t != null; t = t.m_Parent)
                {
                    if (!t.m_GameObject.m_ActiveSelf || t.m_GameObject.m_IsAsset) return false;
                }
                return true;
            }
        }

        public void SetActive(bool value)
        {
            Lifecycle.SetActiveSelf(this, value);
        }

        public void SetActiveRecursively(bool state)
        {
            Lifecycle.SetActiveSelf(this, state);
            foreach (Transform child in m_Transform.m_Children.ToArray())
            {
                child.m_GameObject.SetActiveRecursively(state);
            }
        }

        // ----- finding -----

        /// <summary>Finds an active GameObject by name, or by "root/child/..." path from an active root.</summary>
        public static GameObject Find(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            int slash = name.IndexOf('/');
            if (slash < 0)
            {
                foreach (GameObject go in ObjectRegistry.OfType<GameObject>())
                {
                    if (!go.m_IsDestroyed && go.m_Name == name && go.activeInHierarchy) return go;
                }
                return null;
            }

            string rootName = name.Substring(0, slash);
            string rest = name.Substring(slash + 1);
            foreach (GameObject go in ObjectRegistry.OfType<GameObject>())
            {
                if (go.m_IsDestroyed || go.m_Name != rootName) continue;
                if ((object)go.m_Transform.m_Parent != null || !go.activeInHierarchy) continue;
                Transform t = Transform.FindPath(go.m_Transform, rest);
                if ((object)t != null) return t.m_GameObject;
            }
            return null;
        }

        public static GameObject FindWithTag(string tag)
        {
            GameObject[] all = FindGameObjectsWithTag(tag);
            return all.Length > 0 ? all[0] : null;
        }

        /// <summary>Unity 4/5 spelling of <see cref="FindWithTag"/>.</summary>
        public static GameObject FindGameObjectWithTag(string tag)
        {
            return FindWithTag(tag);
        }

        public static GameObject[] FindGameObjectsWithTag(string tag)
        {
            var list = new List<GameObject>();
            if (tag == null) return list.ToArray();
            foreach (GameObject go in ObjectRegistry.OfType<GameObject>())
            {
                if (!go.m_IsDestroyed && go.m_Tag == tag && go.activeInHierarchy) list.Add(go);
            }
            return list.ToArray();
        }

        /// <summary>Creates a GameObject with a procedural primitive mesh, MeshRenderer, and matching collider.</summary>
        public static GameObject CreatePrimitive(PrimitiveType type)
        {
            string name;
            Type colliderType;
            switch (type)
            {
                case PrimitiveType.Sphere: name = "Sphere"; colliderType = typeof(SphereCollider); break;
                case PrimitiveType.Capsule: name = "Capsule"; colliderType = typeof(CapsuleCollider); break;
                case PrimitiveType.Cylinder: name = "Cylinder"; colliderType = typeof(CapsuleCollider); break;
                case PrimitiveType.Plane: name = "Plane"; colliderType = typeof(MeshCollider); break;
                case PrimitiveType.Quad: name = "Quad"; colliderType = typeof(MeshCollider); break;
                default: name = "Cube"; colliderType = typeof(BoxCollider); break;
            }
            var go = new GameObject(name);
            var mf = (MeshFilter)go.AddComponentInternal(typeof(MeshFilter), 0);
            mf.sharedMesh = PrimitiveMeshes.Create(type);
            go.AddComponentInternal(typeof(MeshRenderer), 0);
            go.AddComponentInternal(colliderType, 0);
            return go;
        }

        // ----- components -----

        public T AddComponent<T>() where T : Component
        {
            return AddComponentInternal(typeof(T), 0) as T;
        }

        public Component AddComponent(Type componentType)
        {
            return AddComponentInternal(componentType, 0);
        }

        public Component AddComponent(string className)
        {
            Type t = TypeLookup.Find(className, typeof(Component));
            return t == null ? null : AddComponentInternal(t, 0);
        }

        private Component AddComponentInternal(Type type, int depth)
        {
            if (type == null || !typeof(Component).IsAssignableFrom(type) || type.IsAbstract)
            {
                Debug.LogError("AddComponent: '" + (type == null ? "null" : type.Name) + "' is not a concrete Component type", this);
                return null;
            }
            if (type == typeof(Transform))
            {
                Debug.LogError("AddComponent: a GameObject already has a Transform", this);
                return null;
            }
            if (depth > 8)
            {
                Debug.LogError("AddComponent: RequireComponent chain too deep for " + type.Name, this);
                return null;
            }

            foreach (object attr in type.GetCustomAttributes(typeof(RequireComponent), true))
            {
                foreach (Type required in ((RequireComponent)attr).RequiredTypes)
                {
                    if (ComponentQuery.FirstOfType(m_Components, required) == null)
                    {
                        AddComponentInternal(required, depth + 1);
                    }
                }
            }

            Component c;
            try
            {
                c = (Component)Activator.CreateInstance(type, true);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex, this);
                return null;
            }
            c.m_GameObject = this;
            m_Components.Add(c);
            if (c is MonoBehaviour mb) Lifecycle.Attached(mb);
            return c;
        }

        public Component GetComponent(Type type)
        {
            return ComponentQuery.FirstOfType(m_Components, type);
        }

        public Component GetComponent(string type)
        {
            return ComponentQuery.FirstNamed(m_Components, type);
        }

        public T GetComponent<T>()
        {
            return ComponentQuery.FirstOf<T>(m_Components);
        }

        public Component[] GetComponents(Type type)
        {
            return ComponentQuery.AllOfType(m_Components, type);
        }

        public T[] GetComponents<T>()
        {
            return ComponentQuery.AllOf<T>(m_Components);
        }

        public Component GetComponentInChildren(Type type)
        {
            return ComponentQuery.FirstInTreeOfType(this, type, true);
        }

        public T GetComponentInChildren<T>()
        {
            return ComponentQuery.FirstInTree<T>(this, true);
        }

        public Component[] GetComponentsInChildren(Type type)
        {
            return ComponentQuery.AllInTreeOfType(this, type, true);
        }

        public Component[] GetComponentsInChildren(Type type, bool includeInactive)
        {
            return ComponentQuery.AllInTreeOfType(this, type, includeInactive);
        }

        public T[] GetComponentsInChildren<T>()
        {
            return ComponentQuery.AllInTree<T>(this, true);
        }

        public T[] GetComponentsInChildren<T>(bool includeInactive)
        {
            return ComponentQuery.AllInTree<T>(this, includeInactive);
        }

        // ----- messages -----

        public void SendMessage(string methodName)
        {
            Messaging.Send(this, methodName, false, null, DeliveryMode.Self, true);
        }

        public void SendMessage(string methodName, SendMessageOptions options)
        {
            Messaging.Send(this, methodName, false, null, DeliveryMode.Self, options == SendMessageOptions.RequireReceiver);
        }

        public void SendMessage(string methodName, object value)
        {
            Messaging.Send(this, methodName, true, value, DeliveryMode.Self, true);
        }

        public void SendMessage(string methodName, object value, SendMessageOptions options)
        {
            Messaging.Send(this, methodName, true, value, DeliveryMode.Self, options == SendMessageOptions.RequireReceiver);
        }

        public void BroadcastMessage(string methodName)
        {
            Messaging.Send(this, methodName, false, null, DeliveryMode.Broadcast, true);
        }

        public void BroadcastMessage(string methodName, SendMessageOptions options)
        {
            Messaging.Send(this, methodName, false, null, DeliveryMode.Broadcast, options == SendMessageOptions.RequireReceiver);
        }

        public void BroadcastMessage(string methodName, object value)
        {
            Messaging.Send(this, methodName, true, value, DeliveryMode.Broadcast, true);
        }

        public void BroadcastMessage(string methodName, object value, SendMessageOptions options)
        {
            Messaging.Send(this, methodName, true, value, DeliveryMode.Broadcast, options == SendMessageOptions.RequireReceiver);
        }

        public void SendMessageUpwards(string methodName)
        {
            Messaging.Send(this, methodName, false, null, DeliveryMode.Upwards, true);
        }

        public void SendMessageUpwards(string methodName, SendMessageOptions options)
        {
            Messaging.Send(this, methodName, false, null, DeliveryMode.Upwards, options == SendMessageOptions.RequireReceiver);
        }

        public void SendMessageUpwards(string methodName, object value)
        {
            Messaging.Send(this, methodName, true, value, DeliveryMode.Upwards, true);
        }

        public void SendMessageUpwards(string methodName, object value, SendMessageOptions options)
        {
            Messaging.Send(this, methodName, true, value, DeliveryMode.Upwards, options == SendMessageOptions.RequireReceiver);
        }

        // ----- animation hook -----

        public void SampleAnimation(AnimationClip clip, float time)
        {
            Action<GameObject, AnimationClip, float> hook = SampleAnimationHook;
            if (hook != null) hook(this, clip, time);
        }

        // ----- shortcut properties -----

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
}
