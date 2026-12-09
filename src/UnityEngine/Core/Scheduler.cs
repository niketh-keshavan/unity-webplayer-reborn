using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace UnityEngine.Internal
{
    /*
     * Frame scheduler for coroutines, Invoke timers, delayed Destroy and the Start/Update/FixedUpdate/LateUpdate
     * message pump. Owned by the UnityEngine shim; the runtime (Uwp.Runtime) drives it.
     *
     * RUNTIME CONTRACT (call from the main thread only):
     *   1. Once per rendered frame:   Scheduler.Tick(deltaSeconds)
     *        order inside Tick: fire due Invoke timers -> Start() on new enabled+active behaviours
     *        -> Update() -> resume coroutines (null, WaitForSeconds, AsyncOperation/isDone, nested
     *        coroutines) -> LateUpdate() -> resume WaitForEndOfFrame coroutines -> process Destroy queue.
     *   2. Once per physics step:     Scheduler.FixedTick()
     *        -> FixedUpdate() -> resume WaitForFixedUpdate coroutines.
     *   3. Scene unload:              ObjectLifetime.DestroyNonPersistent() (internal, same assembly).
     *
     * Yield values understood by coroutines:
     *   null                      resume next frame (after Update)
     *   WaitForSeconds            resume after the given scheduler time (Scheduler.Now, advanced by Tick)
     *   WaitForEndOfFrame         resume in the end-of-frame phase of the current Tick
     *   WaitForFixedUpdate        resume in FixedTick
     *   Coroutine                 resume when that coroutine has finished
     *   AsyncOperation            resume when isDone (polled each Tick)
     *   IEnumerator               run as a nested coroutine; the parent resumes when it finishes
     *   any object with bool isDone (e.g. WWW)   polled each Tick until true
     *   anything else             resume next frame
     *
     * Coroutines of a MonoBehaviour are stopped when its GameObject is deactivated or the behaviour is destroyed;
     * disabling a behaviour does not stop them (Unity semantics). Exceptions thrown by user code are logged and
     * end only the offending coroutine/message, never the pump.
     */
    internal enum CoroutineWait
    {
        None,
        NextFrame,
        Time,
        EndOfFrame,
        FixedUpdate,
        Poll,
        WaitCoroutine
    }

    internal enum ResumePhase
    {
        Frame,
        EndOfFrame,
        FixedUpdate
    }

    internal static class Scheduler
    {
        private sealed class InvokeEntry
        {
            public MonoBehaviour Owner;
            public string Method;
            public double FireAt;
            public double Interval;
            public bool Repeating;
            public bool Cancelled;
        }

        private sealed class DestroyEntry
        {
            public Object Target;
            public double Due;
        }

        private static readonly List<Coroutine> s_Coroutines = new List<Coroutine>();
        private static readonly List<InvokeEntry> s_Invokes = new List<InvokeEntry>();
        private static readonly List<DestroyEntry> s_Destroys = new List<DestroyEntry>();

        /// <summary>Scheduler time in seconds: the sum of Tick deltas since the last Reset.</summary>
        internal static double Now { get; private set; }

        internal static long TickCount { get; private set; }

        // ----- frame pump -----

        internal static void Tick(float deltaTime)
        {
            if (deltaTime > 0f) Now += deltaTime;
            TickCount++;
            FireInvokes();
            StartPending();
            CallEach("Update");
            ResumeCoroutines(ResumePhase.Frame);
            CallEach("LateUpdate");
            ResumeCoroutines(ResumePhase.EndOfFrame);
            ProcessDestroyQueue();
            Prune();
        }

        internal static void FixedTick()
        {
            CallEach("FixedUpdate");
            ResumeCoroutines(ResumePhase.FixedUpdate);
            Prune();
        }

        /// <summary>Clears all pending work and resets time. For tests and runtime restarts.</summary>
        internal static void Reset()
        {
            s_Coroutines.Clear();
            s_Invokes.Clear();
            s_Destroys.Clear();
            Now = 0;
            TickCount = 0;
        }

        private static void StartPending()
        {
            foreach (MonoBehaviour mb in ObjectRegistry.OfType<MonoBehaviour>())
            {
                if (mb.m_IsDestroyed || mb.m_Started || mb.m_Quarantined) continue;
                if (!mb.m_Enabled || !mb.IsActiveInHierarchy) continue;
                mb.m_Started = true;
                Messaging.CallLifecycle(mb, "Start");
            }
        }

        private static void CallEach(string message)
        {
            foreach (MonoBehaviour mb in ObjectRegistry.OfType<MonoBehaviour>())
            {
                if (mb.m_IsDestroyed || !mb.m_Started || !mb.m_Enabled || !mb.IsActiveInHierarchy) continue;
                Messaging.CallLifecycle(mb, message);
            }
        }

        // ----- coroutines -----

        internal static Coroutine StartCoroutine(MonoBehaviour owner, IEnumerator routine, string methodName)
        {
            if (routine == null)
            {
                Debug.LogError("StartCoroutine: routine is null", owner);
                return null;
            }
            if (!owner.IsActiveInHierarchy)
            {
                Debug.LogError("Coroutine couldn't be started because the game object '" + owner.name + "' is inactive!", owner);
                return null;
            }
            var co = new Coroutine(owner, methodName, routine);
            s_Coroutines.Add(co);
            Step(co);
            return co;
        }

        internal static void StopOwner(MonoBehaviour owner)
        {
            foreach (Coroutine co in s_Coroutines)
            {
                if (ReferenceEquals(co.Owner, owner)) Finish(co);
            }
        }

        internal static void StopByName(MonoBehaviour owner, string methodName)
        {
            foreach (Coroutine co in s_Coroutines)
            {
                if (ReferenceEquals(co.Owner, owner) && co.MethodName == methodName) Finish(co);
            }
        }

        internal static void StopByRoutine(MonoBehaviour owner, IEnumerator routine)
        {
            foreach (Coroutine co in s_Coroutines)
            {
                if (ReferenceEquals(co.Owner, owner) && ReferenceEquals(co.Root, routine)) Finish(co);
            }
        }

        internal static void StopOne(Coroutine co)
        {
            if ((object)co != null) Finish(co);
        }

        private static void Finish(Coroutine co)
        {
            co.Finished = true;
            co.Frames.Clear();
            co.Wait = CoroutineWait.None;
        }

        private static void Yield(Coroutine co, CoroutineWait kind)
        {
            co.Wait = kind;
            co.YieldedTick = TickCount;
        }

        private static void ResumeCoroutines(ResumePhase phase)
        {
            if (s_Coroutines.Count == 0) return;
            foreach (Coroutine co in s_Coroutines.ToArray())
            {
                if (co.Finished) continue;
                if (co.Owner.m_IsDestroyed)
                {
                    Finish(co);
                    continue;
                }
                if (!IsReady(co, phase)) continue;
                Step(co);
            }
        }

        private static bool IsReady(Coroutine co, ResumePhase phase)
        {
            switch (co.Wait)
            {
                case CoroutineWait.NextFrame:
                    return phase == ResumePhase.Frame && co.YieldedTick < TickCount;
                case CoroutineWait.Time:
                    return phase == ResumePhase.Frame && Now >= co.WakeAt;
                case CoroutineWait.EndOfFrame:
                    return phase == ResumePhase.EndOfFrame;
                case CoroutineWait.FixedUpdate:
                    return phase == ResumePhase.FixedUpdate;
                case CoroutineWait.Poll:
                    return phase == ResumePhase.Frame && co.Poll();
                case CoroutineWait.WaitCoroutine:
                    return phase == ResumePhase.Frame && co.WaitTarget.Finished;
                default:
                    return false;
            }
        }

        /// <summary>Advances a coroutine until it yields something that must wait, or finishes.</summary>
        private static void Step(Coroutine co)
        {
            while (true)
            {
                if (co.Finished) return;
                if (co.Frames.Count == 0)
                {
                    Finish(co);
                    return;
                }

                IEnumerator top = co.Frames.Peek();
                bool more;
                try
                {
                    more = top.MoveNext();
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex, co.Owner);
                    Finish(co);
                    return;
                }

                if (!more)
                {
                    co.Frames.Pop();
                    if (co.Frames.Count == 0)
                    {
                        Finish(co);
                        return;
                    }
                    continue;
                }

                object current = top.Current;
                if (current == null) { Yield(co, CoroutineWait.NextFrame); return; }
                if (current is IEnumerator nested) { co.Frames.Push(nested); continue; }
                if (current is WaitForSeconds ws)
                {
                    co.WakeAt = Now + ws.m_Seconds;
                    Yield(co, CoroutineWait.Time);
                    return;
                }
                if (current is WaitForEndOfFrame) { Yield(co, CoroutineWait.EndOfFrame); return; }
                if (current is WaitForFixedUpdate) { Yield(co, CoroutineWait.FixedUpdate); return; }
                if (current is Coroutine other)
                {
                    if (other.Finished) continue;
                    co.WaitTarget = other;
                    Yield(co, CoroutineWait.WaitCoroutine);
                    return;
                }

                Func<bool> probe = ProbeFor(current);
                if (probe != null)
                {
                    co.Poll = probe;
                    Yield(co, CoroutineWait.Poll);
                    return;
                }
                Yield(co, CoroutineWait.NextFrame);
                return;
            }
        }

        private static Func<bool> ProbeFor(object current)
        {
            AsyncOperation op = current as AsyncOperation;
            if (op != null) return () => op.isDone;
            PropertyInfo p = current.GetType().GetProperty("isDone", BindingFlags.Public | BindingFlags.Instance);
            if (p == null || p.PropertyType != typeof(bool) || !p.CanRead) return null;
            return () => (bool)p.GetValue(current, null);
        }

        // ----- Invoke / InvokeRepeating -----

        internal static void Schedule(MonoBehaviour owner, string method, float time, float interval, bool repeating)
        {
            if (string.IsNullOrEmpty(method))
            {
                Debug.LogError("Invoke: method name is empty", owner);
                return;
            }
            s_Invokes.Add(new InvokeEntry
            {
                Owner = owner,
                Method = method,
                FireAt = Now + Math.Max(0f, time),
                Interval = interval,
                Repeating = repeating
            });
        }

        internal static void CancelInvoke(MonoBehaviour owner, string method)
        {
            foreach (InvokeEntry e in s_Invokes)
            {
                if (ReferenceEquals(e.Owner, owner) && (method == null || e.Method == method)) e.Cancelled = true;
            }
        }

        internal static bool IsInvoking(MonoBehaviour owner, string method)
        {
            foreach (InvokeEntry e in s_Invokes)
            {
                if (!e.Cancelled && ReferenceEquals(e.Owner, owner) && (method == null || e.Method == method)) return true;
            }
            return false;
        }

        private static void FireInvokes()
        {
            if (s_Invokes.Count == 0) return;
            foreach (InvokeEntry e in s_Invokes.ToArray())
            {
                if (e.Cancelled) continue;
                if (e.Owner.m_IsDestroyed)
                {
                    e.Cancelled = true;
                    continue;
                }
                if (e.FireAt > Now) continue;

                if (e.Repeating)
                {
                    e.FireAt = e.Interval > 0 ? e.FireAt + e.Interval : Now;
                }
                else
                {
                    e.Cancelled = true;
                }

                object ignored;
                if (Messaging.CallByName(e.Owner, e.Method, false, null, true, out ignored) == 0)
                {
                    Debug.LogError("Invoke: no method '" + e.Method + "' on " + e.Owner.name, e.Owner);
                }
            }
            Prune();
        }

        // ----- delayed Destroy -----

        internal static void QueueDestroy(Object target, float delay)
        {
            s_Destroys.Add(new DestroyEntry { Target = target, Due = Now + delay });
        }

        private static void ProcessDestroyQueue()
        {
            if (s_Destroys.Count == 0) return;
            var due = new List<Object>();
            for (int i = s_Destroys.Count - 1; i >= 0; i--)
            {
                if (s_Destroys[i].Due <= Now)
                {
                    due.Add(s_Destroys[i].Target);
                    s_Destroys.RemoveAt(i);
                }
            }
            due.Reverse();
            foreach (Object o in due) ObjectLifetime.DestroyNow(o);
        }

        private static void Prune()
        {
            s_Coroutines.RemoveAll(c => c.Finished);
            s_Invokes.RemoveAll(e => e.Cancelled);
        }
    }
}
