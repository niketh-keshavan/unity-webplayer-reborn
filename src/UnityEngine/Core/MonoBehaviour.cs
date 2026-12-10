using System.Collections;
using UnityEngine.Internal;

namespace UnityEngine
{
    /// <summary>
    /// User script base class. Lifecycle messages (Awake, OnEnable, Start, Update, FixedUpdate, LateUpdate,
    /// OnDisable, OnDestroy) are discovered by reflection on the subclass. Coroutines and Invoke timers are
    /// kept by Scheduler and advanced by the runtime's Scheduler.Tick (see Core/Scheduler.cs).
    /// </summary>
    public partial class MonoBehaviour
    {
        public bool useGUILayout { get; set; } = true;

        internal bool m_Awake;
        internal bool m_Started;
        internal bool m_OnEnableCalled;

        /// <summary>
        /// Set by the player at boot on behaviours whose script belongs to another game than the one booting
        /// (leftovers of an earlier loader in the same process). Messaging delivers nothing to them.
        /// </summary>
        internal bool m_Quarantined;

        public MonoBehaviour() { }

        internal override Object CreateClone()
        {
            var c = (MonoBehaviour)base.CreateClone();
            c.m_Awake = false;
            c.m_Started = false;
            c.m_OnEnableCalled = false;
            c.m_Quarantined = false;
            return c;
        }

        // ----- coroutines -----

        public Coroutine StartCoroutine(IEnumerator routine)
        {
            return Scheduler.StartCoroutine(this, routine, null);
        }

        public Coroutine StartCoroutine_Auto(IEnumerator routine)
        {
            return Scheduler.StartCoroutine(this, routine, null);
        }

        /// <summary>Calls the named method; if it returns an IEnumerator it is started as a coroutine.</summary>
        public Coroutine StartCoroutine(string methodName)
        {
            object result;
            if (Messaging.CallByName(this, methodName, false, null, true, out result) == 0)
            {
                Debug.LogError("Coroutine '" + methodName + "' not found on " + name, this);
                return null;
            }
            IEnumerator routine = result as IEnumerator;
            return routine == null ? null : Scheduler.StartCoroutine(this, routine, methodName);
        }

        public Coroutine StartCoroutine(string methodName, object value)
        {
            object result;
            if (Messaging.CallByName(this, methodName, true, value, true, out result) == 0)
            {
                Debug.LogError("Coroutine '" + methodName + "' not found on " + name, this);
                return null;
            }
            IEnumerator routine = result as IEnumerator;
            return routine == null ? null : Scheduler.StartCoroutine(this, routine, methodName);
        }

        public void StopCoroutine(string methodName)
        {
            Scheduler.StopByName(this, methodName);
        }

        public void StopCoroutine(IEnumerator routine)
        {
            Scheduler.StopByRoutine(this, routine);
        }

        public void StopCoroutine(Coroutine routine)
        {
            Scheduler.StopOne(routine);
        }

        public void StopAllCoroutines()
        {
            Scheduler.StopOwner(this);
        }

        // ----- Invoke -----

        public void Invoke(string methodName, float time)
        {
            Scheduler.Schedule(this, methodName, time, 0f, false);
        }

        public void InvokeRepeating(string methodName, float time, float repeatRate)
        {
            Scheduler.Schedule(this, methodName, time, repeatRate, true);
        }

        public void CancelInvoke()
        {
            Scheduler.CancelInvoke(this, null);
        }

        public void CancelInvoke(string methodName)
        {
            Scheduler.CancelInvoke(this, methodName);
        }

        public bool IsInvoking()
        {
            return Scheduler.IsInvoking(this, null);
        }

        public bool IsInvoking(string methodName)
        {
            return Scheduler.IsInvoking(this, methodName);
        }

        public static void print(object message)
        {
            Debug.Log(message);
        }
    }
}
