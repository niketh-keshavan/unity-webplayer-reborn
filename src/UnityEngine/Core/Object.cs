using System;
using System.Collections.Generic;
using UnityEngine.Internal;

namespace UnityEngine
{
    /// <summary>
    /// Base of every engine object. Carries the instance id, name and hideFlags, and implements
    /// Unity's "fake null": a destroyed object compares equal to null and converts to false.
    /// Destroy/Instantiate/Find* live here; lifetime details are in Core/ObjectLifetime.cs.
    /// </summary>
    public partial class Object
    {
        internal int m_InstanceID;
        internal string m_Name;
        internal HideFlags m_HideFlags;
        internal bool m_IsDestroyed;
        internal bool m_IsAsset;
        internal bool m_DontDestroyOnLoad;

        /// <summary>
        /// Runtime hook invoked once per cloned object after Instantiate builds the whole copy: (original, clone).
        /// The runtime can deep-copy serialized fields or remap references to cloned objects here.
        /// </summary>
        internal static Action<Object, Object> OnCloned;

        protected internal Object()
        {
            m_InstanceID = ObjectRegistry.Register(this);
        }

        public string name
        {
            get { return m_Name ?? DefaultName(); }
            set { m_Name = value; }
        }

        internal virtual string DefaultName()
        {
            return string.Empty;
        }

        public HideFlags hideFlags
        {
            get { return m_HideFlags; }
            set { m_HideFlags = value; }
        }

        internal bool IsDestroyed
        {
            get { return m_IsDestroyed; }
        }

        public int GetInstanceID()
        {
            return m_InstanceID;
        }

        public override int GetHashCode()
        {
            return m_InstanceID;
        }

        public override bool Equals(object other)
        {
            return CompareBaseObjects(this, other as Object);
        }

        public override string ToString()
        {
            return name;
        }

        /// <summary>Shallow copy with a fresh instance id. Subclasses with per-instance state override and reset it.</summary>
        internal virtual Object CreateClone()
        {
            Object c = (Object)MemberwiseClone();
            c.m_IsDestroyed = false;
            if (c is GameObject || c is Component)
            {
                c.m_IsAsset = false; // cloned prefab GameObjects and Components become live scene objects
            }
            c.m_InstanceID = ObjectRegistry.Register(c);
            return c;
        }

        internal static bool CompareBaseObjects(Object x, Object y)
        {
            bool xNull = (object)x == null || x.m_IsDestroyed;
            bool yNull = (object)y == null || y.m_IsDestroyed;
            if (xNull && yNull) return true;
            if (xNull || yNull) return false;
            return ReferenceEquals(x, y);
        }

        public static bool operator ==(Object x, Object y)
        {
            return CompareBaseObjects(x, y);
        }

        public static bool operator !=(Object x, Object y)
        {
            return !CompareBaseObjects(x, y);
        }

        public static implicit operator bool(Object exists)
        {
            return !CompareBaseObjects(exists, null);
        }

        // ----- destruction -----

        /// <summary>Destroys at the end of the current frame (the runtime's scheduler tick processes the queue).</summary>
        public static void Destroy(Object obj)
        {
            Destroy(obj, 0f);
        }

        /// <summary>Destroys after t seconds of scheduler time (t &lt;= 0 means end of frame).</summary>
        public static void Destroy(Object obj, float t)
        {
            if ((object)obj == null) return;
            Scheduler.QueueDestroy(obj, t > 0f ? t : 0f);
        }

        public static void DestroyImmediate(Object obj)
        {
            ObjectLifetime.DestroyNow(obj);
        }

        /// <summary>Unity ignores the flag for the assets our runtime can hold; both overloads destroy immediately.</summary>
        public static void DestroyImmediate(Object obj, bool allowDestroyingAssets)
        {
            ObjectLifetime.DestroyNow(obj);
        }

        public static void DestroyObject(Object obj)
        {
            Destroy(obj, 0f);
        }

        public static void DestroyObject(Object obj, float t)
        {
            Destroy(obj, t);
        }

        public static void DontDestroyOnLoad(Object target)
        {
            ObjectLifetime.MarkPersistent(target);
        }

        // ----- instantiation -----

        public static Object Instantiate(Object original)
        {
            return ObjectLifetime.Instantiate(original, false, Vector3.zero, Quaternion.identity);
        }

        /// <summary>Generic Instantiate (the form Unity scripts normally call) keeps the static type.</summary>
        public static T Instantiate<T>(T original) where T : Object
        {
            return (T)ObjectLifetime.Instantiate(original, false, Vector3.zero, Quaternion.identity);
        }

        public static Object Instantiate(Object original, Vector3 position, Quaternion rotation)
        {
            return ObjectLifetime.Instantiate(original, true, position, rotation);
        }

        // ----- finding -----

        public static Object FindObjectOfType(Type type)
        {
            Object[] all = FindObjectsOfType(type);
            return all.Length > 0 ? all[0] : null;
        }

        public static T FindObjectOfType<T>() where T : Object
        {
            return FindObjectOfType(typeof(T)) as T;
        }

        public static Object[] FindObjectsOfType(Type type)
        {
            return TypedArray(type, FindInternal(type, false));
        }

        /// <summary>
        /// Unity returns an array of the requested type: FindObjectsOfType(typeof(T)) is a T[]. Compiled game code
        /// depends on that (BOXGAME's KongregateAPI.Awake does <c>isinst KongregateAPI[]</c>), and a plain Object[]
        /// would read as null there.
        /// </summary>
        private static Object[] TypedArray(Type type, Object[] found)
        {
            if (!typeof(Object).IsAssignableFrom(type)) return found;
            var typed = (Object[])Array.CreateInstance(type, found.Length);
            Array.Copy(found, typed, found.Length);
            return typed;
        }

        public static T[] FindObjectsOfType<T>() where T : Object
        {
            Object[] all = FindInternal(typeof(T), false);
            var list = new List<T>(all.Length);
            foreach (Object o in all) list.Add((T)o);
            return list.ToArray();
        }

        /// <summary>Like FindObjectsOfType but skips assets (ScriptableObjects, Resources objects).</summary>
        public static Object[] FindSceneObjectsOfType(Type type)
        {
            return FindInternal(type, true);
        }

        internal static Object[] FindInternal(Type type, bool sceneOnly)
        {
            if (type == null) throw new ArgumentNullException("type");
            var result = new List<Object>();
            foreach (Object o in ObjectRegistry.Snapshot())
            {
                if (!type.IsInstanceOfType(o)) continue;
                if (sceneOnly && o.m_IsAsset) continue;
                if (o is Component c && !c.IsActiveInHierarchy) continue;
                if (o is GameObject g && !g.activeInHierarchy) continue;
                result.Add(o);
            }
            return result.ToArray();
        }
    }
}
