// UnityEngine shim: Time (documented Unity API semantics).
// Runtime hooks (internal, driven by Uwp.Runtime):
//   Time.BeginFrame(float unscaledDeltaSeconds)  - call once per frame before Update.
//   Time.BeginFixedStep()                        - call once per FixedUpdate step.
//   Time.OnLevelLoaded()                         - resets timeSinceLevelLoad.
// Semantics: deltaTime = unscaledDeltaTime * timeScale (clamped to maximumDeltaTime);
// time and timeSinceLevelLoad accumulate scaled deltas; realtimeSinceStartup accumulates unscaled.
using System;

namespace UnityEngine
{
    public static partial class Time
    {
        private static float _time;
        private static float _deltaTime;
        private static float _unscaledTime;
        private static float _unscaledDeltaTime;
        private static float _realtimeSinceStartup;
        private static float _timeSinceLevelLoad;
        private static float _smoothDeltaTime;
        private static float _fixedTime;
        private static float _timeScale = 1f;
        private static float _fixedDeltaTime = 0.02f;
        private static float _maximumDeltaTime = 1f / 3f;
        private static float _maximumParticleDeltaTime = 1f / 3f;
        private static int _frameCount;
        private static int _renderedFrameCount;
        private static bool _started;

        public static float time { get { return _time; } internal set { _time = value; } }
        public static float deltaTime { get { return _deltaTime; } internal set { _deltaTime = value; } }
        public static float unscaledTime { get { return _unscaledTime; } internal set { _unscaledTime = value; } }
        public static float unscaledDeltaTime { get { return _unscaledDeltaTime; } internal set { _unscaledDeltaTime = value; } }
        public static float realtimeSinceStartup { get { return _realtimeSinceStartup; } internal set { _realtimeSinceStartup = value; } }
        public static float timeSinceLevelLoad { get { return _timeSinceLevelLoad; } internal set { _timeSinceLevelLoad = value; } }
        public static float smoothDeltaTime { get { return _smoothDeltaTime; } internal set { _smoothDeltaTime = value; } }
        public static float fixedTime { get { return _fixedTime; } internal set { _fixedTime = value; } }
        public static int frameCount { get { return _frameCount; } internal set { _frameCount = value; } }
        public static int renderedFrameCount { get { return _renderedFrameCount; } internal set { _renderedFrameCount = value; } }

        /// <summary>Scale applied to deltaTime/time. Settable by game code.</summary>
        public static float timeScale
        {
            get { return _timeScale; }
            set { _timeScale = value < 0f ? 0f : value; }
        }

        /// <summary>Fixed step length in seconds. Settable by game code.</summary>
        public static float fixedDeltaTime
        {
            get { return _fixedDeltaTime; }
            set { _fixedDeltaTime = value; }
        }

        public static float maximumDeltaTime
        {
            get { return _maximumDeltaTime; }
            set { _maximumDeltaTime = value; }
        }

        public static float maximumParticleDeltaTime
        {
            get { return _maximumParticleDeltaTime; }
            set { _maximumParticleDeltaTime = value; }
        }

        /// <summary>Runtime hook: advance the clock by one frame.</summary>
        internal static void BeginFrame(float unscaledDeltaSeconds)
        {
            if (unscaledDeltaSeconds < 0f) unscaledDeltaSeconds = 0f;
            float clamped = unscaledDeltaSeconds > _maximumDeltaTime ? _maximumDeltaTime : unscaledDeltaSeconds;

            _unscaledDeltaTime = clamped;
            _deltaTime = clamped * _timeScale;
            _unscaledTime += clamped;
            _time += _deltaTime;
            _timeSinceLevelLoad += _deltaTime;
            _realtimeSinceStartup += unscaledDeltaSeconds;

            // Simple exponential smoothing; first frame takes the raw value.
            _smoothDeltaTime = _started ? _smoothDeltaTime * 0.9f + _deltaTime * 0.1f : _deltaTime;
            _started = true;
            _frameCount++;
        }

        /// <summary>Runtime hook: called once per FixedUpdate step.</summary>
        internal static void BeginFixedStep()
        {
            _fixedTime += _fixedDeltaTime;
        }

        /// <summary>Runtime hook: called when a level finishes loading.</summary>
        internal static void OnLevelLoaded()
        {
            _timeSinceLevelLoad = 0f;
        }

        /// <summary>
        /// Runtime hook: reset the clock to its initial state at boot. The timing settings are per game (each game
        /// starts with its own TimeManager values), so a second boot in the same process must not keep the first
        /// game's fixedDeltaTime or maximum deltas. The defaults are the shim's initial values.
        /// </summary>
        internal static void Reset()
        {
            _time = _deltaTime = _unscaledTime = _unscaledDeltaTime = 0f;
            _realtimeSinceStartup = _timeSinceLevelLoad = _smoothDeltaTime = _fixedTime = 0f;
            _frameCount = _renderedFrameCount = 0;
            _timeScale = 1f;
            _fixedDeltaTime = 0.02f;
            _maximumDeltaTime = 1f / 3f;
            _maximumParticleDeltaTime = 1f / 3f;
            _started = false;
        }
    }
}
