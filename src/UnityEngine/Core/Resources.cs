using System;
using System.Collections.Generic;
using UnityEngine.Internal;

namespace UnityEngine
{
    /// <summary>
    /// Resources.Load family. Actual asset decoding is done by the runtime via the internal hooks below;
    /// with no hook installed every load returns null. Successful loads are cached per (type, path) like Unity.
    /// </summary>
    public static partial class Resources
    {
        /// <summary>Runtime hook: (path, requested type) -> asset or null.</summary>
        internal static Func<string, Type, Object> LoadHook;

        /// <summary>Runtime hook: (path, requested type) -> all assets under the path.</summary>
        internal static Func<string, Type, Object[]> LoadAllHook;

        private static readonly Dictionary<string, Object> s_Cache = new Dictionary<string, Object>();

        public static Object Load(string path)
        {
            return Load(path, typeof(Object));
        }

        public static Object Load(string path, Type systemTypeInstance)
        {
            if (path == null) return null;
            Type type = systemTypeInstance ?? typeof(Object);
            string key = type.FullName + "|" + path;

            Object cached;
            if (s_Cache.TryGetValue(key, out cached) && !cached.IsDestroyed) return cached;

            Func<string, Type, Object> hook = LoadHook;
            Object loaded = hook == null ? null : hook(path, type);
            if ((object)loaded != null)
            {
                loaded.m_IsAsset = true;
                s_Cache[key] = loaded;
            }
            return loaded;
        }

        public static T Load<T>(string path) where T : Object
        {
            return Load(path, typeof(T)) as T;
        }

        public static Object[] LoadAll(string path)
        {
            return LoadAll(path, typeof(Object));
        }

        public static Object[] LoadAll(string path, Type systemTypeInstance)
        {
            Func<string, Type, Object[]> hook = LoadAllHook;
            if (hook == null || path == null) return new Object[0];
            return hook(path, systemTypeInstance ?? typeof(Object)) ?? new Object[0];
        }

        /// <summary>Drops the load cache; returns an already-completed AsyncOperation.</summary>
        public static AsyncOperation UnloadUnusedAssets()
        {
            s_Cache.Clear();
            var op = new AsyncOperation();
            op.Complete();
            return op;
        }

        public static void UnloadAsset(Object assetToUnload)
        {
            if ((object)assetToUnload == null) return;
            var keys = new List<string>();
            foreach (KeyValuePair<string, Object> kv in s_Cache)
            {
                if (ReferenceEquals(kv.Value, assetToUnload)) keys.Add(kv.Key);
            }
            foreach (string key in keys) s_Cache.Remove(key);
        }

        public static Object[] FindObjectsOfTypeAll(Type type)
        {
            var list = new List<Object>();
            if (type == null) return list.ToArray();
            foreach (Object o in ObjectRegistry.Snapshot())
            {
                if (type.IsInstanceOfType(o)) list.Add(o);
            }
            return list.ToArray();
        }
    }
}
