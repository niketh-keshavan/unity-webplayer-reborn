// UnityEngine shim: animation per-frame hook (M2). M5 adds pose evaluation here.
using System;
using System.Collections.Generic;

namespace UnityEngine
{
    internal static class AnimationRuntime
    {
        private static readonly List<Animation> Animations = new List<Animation>();
        private static readonly List<Animator> Animators = new List<Animator>();

        internal static void Register(Animation a)
        {
            Animations.Add(a);
        }

        internal static void Register(Animator a)
        {
            Animators.Add(a);
        }

        /// <summary>Advances legacy animation and Animator state time/weights/transitions by dt seconds.</summary>
        internal static void Tick(float dt)
        {
            if (dt <= 0f) return;
            foreach (Animation a in Animations) a.Tick(dt);
            foreach (Animator a in Animators) a.Tick(dt);
        }
    }
}
