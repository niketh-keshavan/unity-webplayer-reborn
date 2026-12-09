// UnityEngine shim: legacy particle per-frame hook. PlayerLoop.Step calls Tick(dt) in the Subsystems block, after
// audio. Emitters register themselves in their constructor and in ObjectCloner.RegisterClone.
using System.Collections.Generic;

namespace UnityEngine
{
    internal static class ParticleRuntime
    {
        private static readonly List<ParticleEmitter> s_Emitters = new List<ParticleEmitter>();

        internal static void Register(ParticleEmitter emitter)
        {
            s_Emitters.Add(emitter);
        }

        /// <summary>Forgets every emitter. Called from PlayerLoop.ResetShim at boot, after the previous run's objects are destroyed.</summary>
        internal static void Reset()
        {
            s_Emitters.Clear();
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
        /// </summary>
        internal static void Tick(float dt)
        {
            if (!(dt > 0f)) return;

            s_Emitters.RemoveAll(e => e.m_IsDestroyed);
            foreach (ParticleEmitter e in s_Emitters.ToArray())
            {
                if (e.m_IsDestroyed || e.m_IsAsset || !e.enabled) continue;
                if ((object)e.m_GameObject == null || !e.m_GameObject.activeInHierarchy) continue;

                e.Simulate(dt);
                AutoDestruct(e);
            }
        }

        private static void AutoDestruct(ParticleEmitter e)
        {
            if (e.emit || e.particleCount != 0 || !e.HasEmitted) return;
            ParticleAnimator animator = e.GetComponent<ParticleAnimator>();
            if (animator is null || !animator.autodestruct) return;

            Object.Destroy(e.m_GameObject);
        }
    }
}
