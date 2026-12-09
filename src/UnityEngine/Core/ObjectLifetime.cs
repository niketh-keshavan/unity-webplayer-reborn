using System;
using System.Collections.Generic;

namespace UnityEngine.Internal
{
    /// <summary>
    /// Destroy / DestroyImmediate / DontDestroyOnLoad / Instantiate implementation.
    /// Destroying a GameObject destroys its children and components; destroying a Transform destroys its GameObject.
    /// </summary>
    internal static class ObjectLifetime
    {
        internal static void DestroyNow(Object o)
        {
            if ((object)o == null || o.m_IsDestroyed) return;
            if (o is GameObject go) { DestroyGameObject(go); return; }
            if (o is Transform tr) { DestroyGameObject(tr.m_GameObject); return; }
            if (o is Component c) { DestroyComponent(c); return; }
            MarkDestroyed(o);
        }

        private static void DestroyGameObject(GameObject go)
        {
            if ((object)go == null || go.m_IsDestroyed) return;
            Transform tr = go.m_Transform;
            foreach (Transform child in tr.m_Children.ToArray())
            {
                DestroyGameObject(child.m_GameObject);
            }
            if ((object)tr.m_Parent != null)
            {
                tr.m_Parent.m_Children.Remove(tr);
                tr.m_Parent = null;
            }
            foreach (Component c in go.m_Components.ToArray())
            {
                DestroyComponent(c);
            }
            go.m_Components.Clear();
            MarkDestroyed(go);
        }

        private static void DestroyComponent(Component c)
        {
            if ((object)c == null || c.m_IsDestroyed) return;
            MonoBehaviour mb = c as MonoBehaviour;
            if ((object)mb != null) Lifecycle.Destroying(mb);
            if (!(c is Transform) && (object)c.m_GameObject != null)
            {
                c.m_GameObject.m_Components.Remove(c);
            }
            MarkDestroyed(c);
        }

        private static void MarkDestroyed(Object o)
        {
            o.m_IsDestroyed = true;
            ObjectRegistry.Unregister(o);
            if (o is Camera cam) Camera.Unregister(cam);
            if (o is Texture tex) RenderHooks.NotifyTextureDestroyed(tex);
        }

        internal static void MarkPersistent(Object target)
        {
            if ((object)target == null) return;
            if (target is Component comp && (object)comp.m_GameObject != null) target = comp.m_GameObject;
            GameObject go = target as GameObject;
            if ((object)go == null)
            {
                target.m_DontDestroyOnLoad = true;
                return;
            }
            Transform t = go.m_Transform;
            while ((object)t.m_Parent != null) t = t.m_Parent;
            t.m_GameObject.m_DontDestroyOnLoad = true;
        }

        /// <summary>
        /// Scene unload hook for the runtime: destroys every root GameObject not marked by DontDestroyOnLoad.
        /// Assets (ScriptableObjects, Resources objects) are left alone.
        /// </summary>
        internal static void DestroyNonPersistent()
        {
            foreach (Object o in ObjectRegistry.Snapshot())
            {
                GameObject go = o as GameObject;
                if ((object)go == null || go.m_IsDestroyed) continue;
                if ((object)go.m_Transform.m_Parent != null) continue;
                if (go.m_DontDestroyOnLoad) continue;
                DestroyGameObject(go);
            }
        }

        internal static Object Instantiate(Object original, bool hasPose, Vector3 position, Quaternion rotation)
        {
            if ((object)original == null) throw new ArgumentException("Instantiate: the object to instantiate is null");
            if (original.m_IsDestroyed) throw new ArgumentException("Instantiate: the object to instantiate has been destroyed");

            var map = new Dictionary<Object, Object>(ReferenceEqualityComparer.Instance);
            Object result = ObjectCloner.Clone(original, map);

            if (hasPose)
            {
                Transform root = null;
                if (result is GameObject rg) root = rg.m_Transform;
                else if (result is Component rc && (object)rc.m_GameObject != null) root = rc.m_GameObject.m_Transform;
                if ((object)root != null)
                {
                    root.position = position;
                    root.rotation = rotation;
                }
            }

            ObjectCloner.CompleteClone(map);
            return result;
        }
    }
}
