// UnityEngine shim: legacy particle per-frame hook. PlayerLoop.Step calls Tick(dt) in the Subsystems block, after
// audio. Emitters register themselves in their constructor and in ObjectCloner.RegisterClone.
using System.Collections.Generic;

namespace UnityEngine
{
    internal static class ParticleRuntime
    {
        private static readonly List<ParticleEmitter> s_Emitters = new List<ParticleEmitter>();
        private static readonly List<TrailRenderer> s_Trails = new List<TrailRenderer>();

        internal static void Register(TrailRenderer trail) => s_Trails.Add(trail);

        internal static void Register(ParticleEmitter emitter)
        {
            s_Emitters.Add(emitter);
        }

        /// <summary>Forgets every emitter. Called from PlayerLoop.ResetShim at boot, after the previous run's objects are destroyed.</summary>
        internal static void Reset()
        {
            s_Emitters.Clear();
            s_Trails.Clear();
        }

        /// <summary>Number of registered emitters, live or not (diagnostics/tests).</summary>
        internal static int RegisteredCount
        {
            get { return s_Emitters.Count; }
        }

        /// <summary>
        /// Advances every live emitter by dt seconds. An emitter simulates only when it is enabled, its GameObject is
        /// active in the hierarchy, and it is a live scene object (not a prefab asset). Disabled or inactive emitters
        /// freeze with their particles. UNVERIFIED: whether the original freezes or keeps simulating them.
        /// Walks the list backwards so destroyed entries are removed in place, without copying the list.
        /// </summary>
        internal static void Tick(float dt)
        {
            if (!(dt > 0f)) return;

            for (int i = s_Emitters.Count - 1; i >= 0; i--)
            {
                ParticleEmitter e = s_Emitters[i];
                if (e.m_IsDestroyed)
                {
                    s_Emitters.RemoveAt(i);
                    continue;
                }

                if (e.m_IsAsset || !e.enabled) continue;
                if ((object)e.m_GameObject == null || !e.m_GameObject.activeInHierarchy) continue;

                // One animator lookup per emitter per tick, shared by the step and the autodestruct check.
                ParticleAnimator animator = e.GetComponent<ParticleAnimator>();
                e.Step(dt, animator);
                AutoDestruct(e, animator);
            }
            for (int i = s_Trails.Count - 1; i >= 0; i--)
            {
                TrailRenderer trail = s_Trails[i];
                if (trail.m_IsDestroyed) s_Trails.RemoveAt(i);
                else if (!trail.m_IsAsset && trail.m_GameObject != null && trail.m_GameObject.activeInHierarchy)
                    trail.Step(dt);
            }
        }

        private static void AutoDestruct(ParticleEmitter e, ParticleAnimator animator)
        {
            if (e.emit || e.particleCount != 0 || !e.HasEmitted) return;
            if (animator is null || !animator.autodestruct) return;

            Object.Destroy(e.m_GameObject);
        }
    }
}
