using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace UnityEngine.Internal
{
    /// <summary>
    /// Deep-clone engine behind Instantiate.
    ///
    /// Clone builds the copy of a GameObject hierarchy (or of a single Component's GameObject). Built-in components
    /// start from Object.CreateClone (a MemberwiseClone that already carries all engine state) and only have their
    /// mutable containers (materials array, animation state list, line positions, ...) deep-copied. User scripts are
    /// constructed normally so non-serialized fields get their initializers, then receive a copy of their serialized
    /// fields. CompleteClone remaps UnityEngine.Object references that point inside the cloned hierarchy, invokes the
    /// OnCloned hook, and wakes active clones.
    /// </summary>
    internal static class ObjectCloner
    {
        private const int MaxDepth = 32;

        private static readonly MethodInfo s_MemberwiseClone =
            typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);

        /// <summary>Engine bookkeeping that is never copied from the original: identity, destruction and lifecycle state.</summary>
        private static readonly HashSet<string> s_EngineOwned = new HashSet<string>
        {
            "m_InstanceID", "m_IsDestroyed", "m_IsAsset", "m_DontDestroyOnLoad", "m_GameObject",
            "m_Awake", "m_Started", "m_OnEnableCalled",
        };

        private static readonly Dictionary<Type, FieldInfo[]> s_Fields = new Dictionary<Type, FieldInfo[]>();

        // ----- entry points -----

        /// <summary>
        /// Clones <paramref name="original"/>. Returns the clone root: the new GameObject for a GameObject or Component
        /// input (the matching component for a Component input), or the copied asset otherwise. Every original ->
        /// clone pair produced is recorded in <paramref name="map"/>.
        /// </summary>
        internal static Object Clone(Object original, Dictionary<Object, Object> map)
        {
            if (original is GameObject go)
            {
                GameObject root = CloneGameObject(go, map);
                root.m_Name = go.name + " (Clone)";
                return root;
            }

            if (original is Component comp)
            {
                GameObject owner = comp.m_GameObject;
                if ((object)owner == null) throw new ArgumentException("Instantiate: component has no GameObject");
                GameObject ownerRoot = CloneGameObject(owner, map);
                ownerRoot.m_Name = owner.name + " (Clone)";
                return map[comp];
            }

            return CloneAsset(original, map);
        }

        /// <summary>
        /// Finishes an Instantiate once the whole copy exists: remaps internal references in the cloned scripts,
        /// invokes the OnCloned hook, and wakes active clones (Awake/OnEnable now, Start on the next tick).
        /// </summary>
        internal static void CompleteClone(Dictionary<Object, Object> map)
        {
            foreach (KeyValuePair<Object, Object> kv in map)
            {
                if (!IsEngineType(kv.Value.GetType())) RemapFields(kv.Value, map);
            }

            Action<Object, Object> hook = Object.OnCloned;
            if (hook != null)
            {
                foreach (KeyValuePair<Object, Object> kv in map) hook(kv.Key, kv.Value);
            }

            foreach (Object clone in map.Values)
            {
                MonoBehaviour mb = clone as MonoBehaviour;
                if ((object)mb != null) Lifecycle.Attached(mb);
            }
        }

        // ----- GameObject hierarchy -----

        private static GameObject CloneGameObject(GameObject src, Dictionary<Object, Object> map)
        {
            var dst = new GameObject(src.name)
            {
                m_HideFlags = src.m_HideFlags,
                m_ActiveSelf = src.m_ActiveSelf,
                m_Tag = src.m_Tag,
                m_Layer = src.m_Layer,
            };
            map[src] = dst;

            Transform sT = src.m_Transform;
            Transform dT = dst.m_Transform;
            dT.m_LocalPosition = sT.m_LocalPosition;
            dT.m_LocalRotation = sT.m_LocalRotation;
            dT.m_LocalScale = sT.m_LocalScale;
            dT.m_HideFlags = sT.m_HideFlags;
            map[sT] = dT;

            foreach (Component c in src.m_Components)
            {
                if (c is Transform) continue;
                Component copy = CloneComponent(c);
                copy.m_GameObject = dst;
                dst.m_Components.Add(copy);
                map[c] = copy;
            }

            foreach (Transform childT in sT.m_Children.ToArray())
            {
                GameObject childCopy = CloneGameObject(childT.m_GameObject, map);
                childCopy.m_Transform.m_Parent = dT;
                dT.m_Children.Add(childCopy.m_Transform);
            }

            return dst;
        }

        private static Component CloneComponent(Component src)
        {
            Type type = src.GetType();
            Component copy;
            if (IsEngineType(type))
            {
                copy = (Component)src.CreateClone();
                CopyEngineContainers(copy);
                RegisterClone(copy);
            }
            else
            {
                copy = NewScriptInstance(type) ?? (Component)src.CreateClone();
                CopyScriptFields(src, copy);
            }

            copy.m_IsAsset = false; // clones are live scene objects
            return copy;
        }

        /// <summary>Constructs a user script through its constructor so non-serialized fields get their initializers.</summary>
        private static Component NewScriptInstance(Type type)
        {
            try
            {
                return Activator.CreateInstance(type, true) as Component;
            }
            catch (MissingMethodException)
            {
                return null; // no parameterless constructor: caller falls back to a shallow copy
            }
        }

        /// <summary>
        /// Re-registers a built-in component in the runtime registries its constructor would have joined. A clone made
        /// by MemberwiseClone skips constructors, so without this it would not be simulated, played or stepped.
        /// </summary>
        private static void RegisterClone(Component c)
        {
            if (c is Collider col) PhysicsRegistry.Register(col);
            else if (c is Rigidbody rb) PhysicsRegistry.Register(rb);
            else if (c is AudioSource audio) AudioRuntime.Register(audio);
            else if (c is Animation anim) AnimationRuntime.Register(anim);
            else if (c is Animator animator) AnimationRuntime.Register(animator);
            else if (c is NavMeshAgent agent) NavigationRuntime.Register(agent);
        }

        // ----- field copy -----

        /// <summary>Copies a user script's fields: serialized user fields deep, engine-owned state by value.</summary>
        private static void CopyScriptFields(Component src, Component dst)
        {
            foreach (FieldInfo f in InstanceFields(src.GetType()))
            {
                if (IsEngineType(f.DeclaringType))
                {
                    if (s_EngineOwned.Contains(f.Name)) continue;
                }
                else if (!IsSerialized(f))
                {
                    continue;
                }

                f.SetValue(dst, CopyValue(f.FieldType, f.GetValue(src), 0));
            }
        }

        /// <summary>
        /// Replaces the shared containers of a freshly MemberwiseCloned built-in component with deep copies.
        /// Scalars, strings and UnityEngine.Object references stay as they are.
        /// </summary>
        private static void CopyEngineContainers(Component dst)
        {
            foreach (FieldInfo f in InstanceFields(dst.GetType()))
            {
                if (s_EngineOwned.Contains(f.Name)) continue;
                f.SetValue(dst, CopyValue(f.FieldType, f.GetValue(dst), 0));
            }
        }

        private static object CopyValue(Type declared, object value, int depth)
        {
            if (value == null || depth > MaxDepth) return value;
            if (declared.IsPrimitive || declared.IsEnum || declared == typeof(string)) return value;
            if (typeof(Object).IsAssignableFrom(declared)) return value; // UnityEngine.Object references: remapped later
            if (value is Array array) return CopyArray(array, depth);
            if (value is IList list) return CopyList(list, depth);
            if (IsStructured(declared)) return CopyStructured(value, depth);
            return value; // other reference types (delegates, dictionaries) are shared
        }

        private static object CopyArray(Array src, int depth)
        {
            if (src.Rank != 1) return src;
            Type elem = src.GetType().GetElementType();
            Array dst = Array.CreateInstance(elem, src.Length);
            for (int i = 0; i < src.Length; i++)
            {
                dst.SetValue(CopyValue(elem, src.GetValue(i), depth + 1), i);
            }

            return dst;
        }

        private static object CopyList(IList src, int depth)
        {
            Type listType = src.GetType();
            Type elem = listType.IsGenericType ? listType.GetGenericArguments()[0] : typeof(object);
            IList dst;
            try
            {
                dst = (IList)Activator.CreateInstance(listType);
            }
            catch (MissingMethodException)
            {
                return src;
            }

            foreach (object item in src)
            {
                dst.Add(CopyValue(elem, item, depth + 1));
            }

            return dst;
        }

        /// <summary>Shallow MemberwiseClone of a structured value, then each copied field deep-copied.</summary>
        private static object CopyStructured(object value, int depth)
        {
            object dst = s_MemberwiseClone.Invoke(value, null);
            foreach (FieldInfo f in InstanceFields(value.GetType()))
            {
                if (!IsCopied(f)) continue;
                f.SetValue(dst, CopyValue(f.FieldType, f.GetValue(value), depth + 1));
            }

            return dst;
        }

        // ----- reference remapping -----

        /// <summary>Redirects serialized UnityEngine.Object fields of a cloned script that point into the clone set.</summary>
        private static void RemapFields(Object owner, Dictionary<Object, Object> map)
        {
            foreach (FieldInfo f in InstanceFields(owner.GetType()))
            {
                if (IsEngineType(f.DeclaringType) || !IsSerialized(f)) continue;
                f.SetValue(owner, Remap(f.FieldType, f.GetValue(owner), map, 0));
            }
        }

        /// <summary>
        /// Returns the value with internal references replaced. Mutates containers and boxed structs in place; callers
        /// always store the returned value back, so boxed structs are written to their owner.
        /// </summary>
        private static object Remap(Type declared, object value, Dictionary<Object, Object> map, int depth)
        {
            if (value == null || depth > MaxDepth) return value;
            if (typeof(Object).IsAssignableFrom(declared))
            {
                return map.TryGetValue((Object)value, out Object replacement) ? replacement : value;
            }

            if (declared.IsPrimitive || declared.IsEnum || declared == typeof(string)) return value;
            if (value is Array array)
            {
                RemapArray(array, map, depth);
                return value;
            }

            if (value is IList list)
            {
                RemapList(list, map, depth);
                return value;
            }

            if (IsStructured(declared))
            {
                foreach (FieldInfo f in InstanceFields(value.GetType()))
                {
                    if (!IsCopied(f)) continue;
                    f.SetValue(value, Remap(f.FieldType, f.GetValue(value), map, depth + 1));
                }
            }

            return value;
        }

        private static void RemapArray(Array arr, Dictionary<Object, Object> map, int depth)
        {
            if (arr.Rank != 1) return;
            Type elem = arr.GetType().GetElementType();
            for (int i = 0; i < arr.Length; i++)
            {
                arr.SetValue(Remap(elem, arr.GetValue(i), map, depth + 1), i);
            }
        }

        private static void RemapList(IList list, Dictionary<Object, Object> map, int depth)
        {
            if (list.IsReadOnly) return;
            Type listType = list.GetType();
            Type elem = listType.IsGenericType ? listType.GetGenericArguments()[0] : typeof(object);
            for (int i = 0; i < list.Count; i++)
            {
                list[i] = Remap(elem, list[i], map, depth + 1);
            }
        }

        // ----- assets -----

        /// <summary>
        /// Instantiate of a non-GameObject asset (Material, ScriptableObject, Texture, ...): a shallow copy with a fresh
        /// instance id, named '&lt;name&gt; (Clone)'. Its fields are shared with the original, as in a MemberwiseClone.
        /// </summary>
        private static Object CloneAsset(Object original, Dictionary<Object, Object> map)
        {
            Object clone = original.CreateClone();
            clone.name = (original.name ?? string.Empty) + " (Clone)";
            map[original] = clone;
            return clone;
        }

        // ----- reflection helpers -----

        private static bool IsEngineType(Type t) => t.Assembly == typeof(Object).Assembly;

        /// <summary>Value types and [Serializable]-style classes whose fields are copied by value into a clone.</summary>
        private static bool IsStructured(Type t) =>
            !t.IsAbstract && !t.IsInterface && !t.IsGenericType && !t.IsPrimitive && !t.IsEnum
            && t != typeof(string)
            && !typeof(Object).IsAssignableFrom(t)
            && !typeof(Delegate).IsAssignableFrom(t)
            && (IsEngineType(t) || t.IsDefined(typeof(SerializableAttribute), false));

        /// <summary>Fields of a structured value that are copied: all engine fields, serialized user fields only.</summary>
        private static bool IsCopied(FieldInfo f) => IsEngineType(f.DeclaringType) || IsSerialized(f);

        /// <summary>Unity's serialization rule: public or [SerializeField], not static, const, readonly or [NonSerialized].</summary>
        private static bool IsSerialized(FieldInfo f)
        {
            if (f.IsStatic || f.IsLiteral || f.IsInitOnly) return false;
            if (f.IsDefined(typeof(NonSerializedAttribute), false)) return false;
            return f.IsPublic || f.IsDefined(typeof(SerializeField), false);
        }

        /// <summary>Instance fields of a type and its base classes (base first), excluding System.Object.</summary>
        private static FieldInfo[] InstanceFields(Type type)
        {
            lock (s_Fields)
            {
                if (s_Fields.TryGetValue(type, out FieldInfo[] cached)) return cached;

                var chain = new List<Type>();
                for (Type t = type; t != null && t != typeof(object) && t != typeof(ValueType); t = t.BaseType)
                {
                    chain.Add(t);
                }

                chain.Reverse();
                var fields = new List<FieldInfo>();
                foreach (Type declaring in chain)
                {
                    fields.AddRange(declaring.GetFields(BindingFlags.Instance | BindingFlags.Public
                        | BindingFlags.NonPublic | BindingFlags.DeclaredOnly));
                }

                cached = fields.ToArray();
                s_Fields[type] = cached;
                return cached;
            }
        }
    }
}
