using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;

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

        /// <summary>
        /// Unity 4 serializes [Serializable] classes inline: shared nodes are duplicated, not shared, and nesting
        /// deeper than 7 levels is cut (fields below the limit keep their default). Cycles terminate because the
        /// depth cap bounds the recursion; the cut is a silent null/default, never an exception.
        /// </summary>
        private const int MaxSerializeDepth = 7;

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
                // Built-in components are included: their Object fields (Joint.connectedBody, ...) are serialized
                // by Unity too. Fields already pointing at clones are unaffected, since the map only holds originals.
                RemapFields(kv.Value, map);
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
                copy = NewScriptInstance(type);
                CopyScriptFields(src, copy);
            }

            copy.m_IsAsset = false; // clones are live scene objects
            return copy;
        }

        /// <summary>
        /// Constructs a user script through its constructor so non-serialized fields get their initializers.
        /// Types without a parameterless constructor are created uninitialized (GetUninitializedObject); if the
        /// constructor throws, the exception is logged and the fallback is used as well. An uninitialized object
        /// skips the Object constructor, so its instance id is registered here, exactly as the ctor would.
        /// </summary>
        private static Component NewScriptInstance(Type type)
        {
            try
            {
                return Activator.CreateInstance(type, true) as Component;
            }
            catch (MissingMethodException)
            {
                return Uninitialized(type);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                return Uninitialized(type);
            }
        }

        private static Component Uninitialized(Type type)
        {
            var copy = (Component)RuntimeHelpers.GetUninitializedObject(type);
            copy.m_InstanceID = ObjectRegistry.Register(copy);
            return copy;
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
            else if (c is ParticleEmitter emitter)
            {
                emitter.ResetSimulationState();
                ParticleRuntime.Register(emitter);
            }
            else if (c is TrailRenderer trail)
            {
                trail.ResetSimulationState();
                ParticleRuntime.Register(trail);
            }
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
            if (value == null) return value;
            if (declared.IsPrimitive || declared.IsEnum || declared == typeof(string)) return value;
            if (typeof(Object).IsAssignableFrom(declared)) return value; // UnityEngine.Object references: remapped later
            if (value is Array array) return CopyArray(array, depth);
            if (value is IList list) return CopyList(list, depth);
            if (IsSerializedType(declared)) return CopyStructured(value, depth);
            return value; // other class types are not serialized by Unity: the clone keeps its own instance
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

        /// <summary>
        /// Inline copy of a [Serializable] class or UnityEngine value struct, Unity 4 style: every node is
        /// duplicated (shared references are not preserved) and nesting beyond MaxSerializeDepth is cut, leaving
        /// the deeper fields null/default. Cycles terminate at the depth cap instead of overflowing the stack.
        /// </summary>
        private static object CopyStructured(object value, int depth)
        {
            if (depth >= MaxSerializeDepth)
            {
                Type t = value.GetType();
                return t.IsValueType ? Activator.CreateInstance(t) : null;
            }

            object dst = s_MemberwiseClone.Invoke(value, null);
            foreach (FieldInfo f in InstanceFields(value.GetType()))
            {
                if (!IsCopied(f)) continue;
                f.SetValue(dst, CopyValue(f.FieldType, f.GetValue(value), depth + 1));
            }

            return dst;
        }

        // ----- reference remapping -----

        /// <summary>
        /// Redirects serialized UnityEngine.Object fields of a cloned script that point into the clone set, and
        /// the UnityEngine.Object fields engine components declare (e.g. Joint.connectedBody, Animation clips):
        /// those are serialized by Unity too, so references into the cloned hierarchy must be remapped as well.
        /// </summary>
        private static void RemapFields(Object owner, Dictionary<Object, Object> map)
        {
            foreach (FieldInfo f in InstanceFields(owner.GetType()))
            {
                if (!IsSerialized(f) && !IsEngineObjectField(f)) continue;
                f.SetValue(owner, Remap(f.FieldType, f.GetValue(owner), map, 0));
            }
        }

        /// <summary>
        /// True for fields declared by engine types whose value can hold UnityEngine.Object references that
        /// Unity serializes: Object references themselves, arrays or lists of them, and structured values
        /// (value structs or [Serializable] classes) that contain such fields.
        /// </summary>
        private static bool IsEngineObjectField(FieldInfo f)
        {
            if (!IsEngineType(f.DeclaringType)) return false;
            return CanHoldObjectRef(f.FieldType, 0);
        }

        private static bool CanHoldObjectRef(Type t, int depth)
        {
            if (t == null || depth > MaxSerializeDepth) return false;
            if (typeof(Object).IsAssignableFrom(t)) return true;
            if (t.IsArray) return CanHoldObjectRef(t.GetElementType(), depth + 1);
            if (typeof(IList).IsAssignableFrom(t))
            {
                Type elem = t.IsGenericType ? t.GetGenericArguments()[0] : typeof(object);
                return CanHoldObjectRef(elem, depth + 1);
            }

            return IsSerializedType(t) && HoldsObjectRefField(t, depth);
        }

        private static bool HoldsObjectRefField(Type t, int depth)
        {
            foreach (FieldInfo f in InstanceFields(t))
            {
                if (!IsCopied(f)) continue;
                if (CanHoldObjectRef(f.FieldType, depth + 1)) return true;
            }

            return false;
        }

        /// <summary>
        /// Returns the value with internal references replaced. Mutates containers and boxed structs in place; callers
        /// always store the returned value back, so boxed structs are written to their owner.
        /// </summary>
        private static object Remap(Type declared, object value, Dictionary<Object, Object> map, int depth)
        {
            if (value == null) return value;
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

            if (IsSerializedType(declared))
            {
                if (depth >= MaxSerializeDepth) return value; // inline serialization limit reached: deeper fields stay default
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

        /// <summary>Fields of a structured value that are copied: all engine fields, serialized user fields only.</summary>
        private static bool IsCopied(FieldInfo f) => IsEngineType(f.DeclaringType) || IsSerialized(f);

        /// <summary>
        /// Unity's serialization rule: a field is serialized when it is public or [SerializeField], not static,
        /// const, readonly or [NonSerialized], AND its type is one Unity serializes: primitives, enums, string,
        /// UnityEngine value structs, UnityEngine.Object references, arrays or lists of those, and classes or
        /// structs marked [System.Serializable]. Fields of any other class type are not copied: the clone keeps
        /// whatever its own constructor or initializer produced (or null), never the original's instance.
        /// </summary>
        private static bool IsSerialized(FieldInfo f)
        {
            if (f.IsStatic || f.IsLiteral || f.IsInitOnly) return false;
            if (f.IsDefined(typeof(NonSerializedAttribute), false)) return false;
            return (f.IsPublic || f.IsDefined(typeof(SerializeField), false)) && IsSerializedType(f.FieldType);
        }

        /// <summary>Types Unity serializes: primitives, enums, string, UnityEngine.Object, engine value structs, [Serializable] classes, and arrays or lists of those.</summary>
        private static bool IsSerializedType(Type t)
        {
            if (t == null || t.IsPrimitive || t.IsEnum || t == typeof(string)) return true;
            if (typeof(Object).IsAssignableFrom(t)) return true;
            if (t.IsArray) return IsSerializedType(t.GetElementType());
            if (typeof(IList).IsAssignableFrom(t))
            {
                Type elem = t.IsGenericType ? t.GetGenericArguments()[0] : typeof(object);
                return IsSerializedType(elem);
            }

            if (typeof(Delegate).IsAssignableFrom(t)) return false;
            if (IsEngineType(t)) return !t.IsAbstract && !t.IsInterface && !t.IsGenericType; // engine value structs
            return t.IsValueType || t.IsDefined(typeof(SerializableAttribute), false);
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
