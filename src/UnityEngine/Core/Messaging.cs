using System;
using System.Collections.Generic;
using System.Reflection;

namespace UnityEngine.Internal
{
    internal enum DeliveryMode
    {
        Self,
        Broadcast,
        Upwards
    }

    /// <summary>
    /// Reflection-based message delivery (SendMessage family) and the lifecycle calls
    /// (Awake/OnEnable/OnDisable/OnDestroy) on MonoBehaviours. Only user-defined methods are
    /// candidates: methods declared in the shim assembly are never invoked as messages.
    /// </summary>
    internal static class Messaging
    {
        private const BindingFlags kFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Dictionary<(Type, string), MethodInfo[]> s_Methods = new Dictionary<(Type, string), MethodInfo[]>();

        internal static MethodInfo[] Candidates(Type type, string name)
        {
            var key = (type, name);
            MethodInfo[] methods;
            if (!s_Methods.TryGetValue(key, out methods))
            {
                var list = new List<MethodInfo>();
                Assembly shim = typeof(Messaging).Assembly;
                foreach (MethodInfo m in type.GetMethods(kFlags))
                {
                    if (m.Name != name) continue;
                    if (m.DeclaringType != null && m.DeclaringType.Assembly == shim) continue;
                    list.Add(m);
                }
                methods = list.ToArray();
                s_Methods[key] = methods;
            }
            return methods;
        }

        /// <summary>True for a behaviour the player has quarantined as another game's leftover (see MonoBehaviour.m_Quarantined).</summary>
        private static bool IsQuarantined(object target) => target is MonoBehaviour mb && mb.m_Quarantined;

        /// <summary>GUIUtility.ExitGUI ends an OnGUI call by throwing ExitGUIException; that is not a game fault.</summary>
        private static bool IsExitGui(Exception ex) =>
            ex is System.Reflection.TargetInvocationException tie && tie.InnerException is ExitGUIException;

        /// <summary>Calls a zero-argument lifecycle message if the target defines one. Returns false when absent.</summary>
        internal static bool CallLifecycle(object target, string name)
        {
            if (IsQuarantined(target)) return false;
            foreach (MethodInfo m in Candidates(target.GetType(), name))
            {
                if (m.GetParameters().Length != 0) continue;
                try { m.Invoke(target, new object[0]); }
                catch (Exception ex) when (!IsExitGui(ex)) { Report(ex, target); }
                return true;
            }
            return false;
        }

        /// <summary>
        /// Invokes every matching method named <paramref name="name"/> on target. A method with one parameter
        /// receives <paramref name="arg"/> (or null/default when hasArg is false); zero-parameter methods are called without it.
        /// Returns the number of methods invoked; firstResult receives the first return value.
        /// </summary>
        internal static int CallByName(object target, string name, bool hasArg, object arg, bool firstOnly, out object firstResult)
        {
            firstResult = null;
            if (IsQuarantined(target)) return 0;
            int n = 0;
            foreach (MethodInfo m in Candidates(target.GetType(), name))
            {
                ParameterInfo[] ps = m.GetParameters();
                object[] args;
                if (ps.Length == 0)
                {
                    args = new object[0];
                }
                else if (ps.Length == 1)
                {
                    Type pt = ps[0].ParameterType;
                    if (hasArg)
                    {
                        if (arg == null)
                        {
                            if (pt.IsValueType) continue;
                            args = new object[] { null };
                        }
                        else if (pt.IsInstanceOfType(arg))
                        {
                            args = new object[] { arg };
                        }
                        else continue;
                    }
                    else
                    {
                        args = new object[] { pt.IsValueType ? Activator.CreateInstance(pt) : null };
                    }
                }
                else continue;

                object result = null;
                try { result = m.Invoke(target, args); }
                catch (Exception ex) when (!IsExitGui(ex)) { Report(ex, target); }
                if (n == 0) firstResult = result;
                n++;
                if (firstOnly) break;
            }
            return n;
        }

        /// <summary>GameObject-level message delivery. Returns the number of receivers.</summary>
        internal static int Send(GameObject origin, string method, bool hasArg, object arg, DeliveryMode mode, bool requireReceiver)
        {
            if ((object)origin == null) return 0;
            if (string.IsNullOrEmpty(method)) return 0;
            int count = 0;
            switch (mode)
            {
                case DeliveryMode.Self:
                    count = DeliverTo(origin, method, hasArg, arg);
                    break;
                case DeliveryMode.Broadcast:
                    {
                        var tree = new List<GameObject>();
                        ComponentQuery.CollectTree(origin, true, tree);
                        foreach (GameObject g in tree) count += DeliverTo(g, method, hasArg, arg);
                        break;
                    }
                case DeliveryMode.Upwards:
                    for (Transform t = origin.m_Transform; (object)t != null; t = t.m_Parent)
                    {
                        count += DeliverTo(t.m_GameObject, method, hasArg, arg);
                    }
                    break;
            }
            if (count == 0 && requireReceiver)
            {
                Debug.LogError(method + " has no receiver!", origin);
            }
            return count;
        }

        private static int DeliverTo(GameObject go, string method, bool hasArg, object arg)
        {
            int n = 0;
            foreach (Component c in go.m_Components.ToArray())
            {
                MonoBehaviour mb = c as MonoBehaviour;
                if ((object)mb == null || mb.m_IsDestroyed) continue;
                object ignored;
                n += CallByName(mb, method, hasArg, arg, false, out ignored);
            }
            return n;
        }

        private static void Report(Exception ex, object context)
        {
            Exception inner = ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex;
            Debug.LogException(inner, context as Object);
        }
    }

    /// <summary>
    /// MonoBehaviour lifecycle state machine. Per GameObject: Awake runs once the object is active;
    /// OnEnable runs when the behaviour is enabled and its GameObject is active in the hierarchy;
    /// OnDisable runs on the reverse transitions. Start is driven by Scheduler.Tick.
    /// </summary>
    internal static class Lifecycle
    {
        internal static void Wake(MonoBehaviour mb)
        {
            if (mb.m_IsDestroyed || mb.m_IsAsset) return;
            if (!mb.m_Awake)
            {
                mb.m_Awake = true;
                Messaging.CallLifecycle(mb, "Awake");
            }
            if (mb.m_IsDestroyed) return;
            if (mb.m_Enabled && mb.IsActiveInHierarchy && !mb.m_OnEnableCalled)
            {
                mb.m_OnEnableCalled = true;
                Messaging.CallLifecycle(mb, "OnEnable");
            }
        }

        internal static void Sleep(MonoBehaviour mb)
        {
            if (mb.m_OnEnableCalled)
            {
                mb.m_OnEnableCalled = false;
                Messaging.CallLifecycle(mb, "OnDisable");
            }
        }

        /// <summary>Called by Behaviour.enabled setter.</summary>
        internal static void OnEnabledChanged(Behaviour b)
        {
            MonoBehaviour mb = b as MonoBehaviour;
            if ((object)mb == null || !b.IsActiveInHierarchy) return;
            if (b.m_Enabled) Wake(mb);
            else Sleep(mb);
        }

        /// <summary>Called when a MonoBehaviour is attached to a GameObject (AddComponent, Instantiate).</summary>
        internal static void Attached(MonoBehaviour mb)
        {
            if (mb.IsActiveInHierarchy) Wake(mb);
        }

        /// <summary>GameObject.SetActive / activeSelf change.</summary>
        internal static void SetActiveSelf(GameObject go, bool value)
        {
            bool was = go.activeInHierarchy;
            go.m_ActiveSelf = value;
            bool now = go.activeInHierarchy;
            if (was != now)
            {
                Propagate(go, now);
                PhysicsRegistry.Touch(); // active state changes what physics mirrors include
            }
        }

        /// <summary>Walks a subtree whose hierarchy-active state just changed.</summary>
        internal static void Propagate(GameObject go, bool active)
        {
            foreach (Component c in go.m_Components.ToArray())
            {
                MonoBehaviour mb = c as MonoBehaviour;
                if ((object)mb == null || mb.m_IsDestroyed) continue;
                if (active)
                {
                    Wake(mb);
                }
                else
                {
                    Sleep(mb);
                    Scheduler.StopOwner(mb);
                }
            }
            foreach (Transform child in go.m_Transform.m_Children.ToArray())
            {
                if (child.m_GameObject.m_ActiveSelf) Propagate(child.m_GameObject, active);
            }
        }

        internal static void Destroying(MonoBehaviour mb)
        {
            Sleep(mb);
            if (mb.m_Awake) Messaging.CallLifecycle(mb, "OnDestroy");
            Scheduler.StopOwner(mb);
            Scheduler.CancelInvoke(mb, null);
        }
    }
}
