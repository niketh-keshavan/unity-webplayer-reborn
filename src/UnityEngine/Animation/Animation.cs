// UnityEngine shim: legacy Animation component. Clip/state bookkeeping only;
// pose evaluation is M5. Time, weights and queues advance in AnimationRuntime.Tick(dt).
using System;
using System.Collections;
using System.Collections.Generic;

namespace UnityEngine
{
    public partial class Animation : IEnumerable
    {
        private readonly List<AnimationState> _states = new List<AnimationState>();
        private readonly List<KeyValuePair<string, QueueMode>> _queue = new List<KeyValuePair<string, QueueMode>>();
        private AnimationClip _clip;
        private bool _playAutomatically = true;
        private WrapMode _wrapMode = WrapMode.Once;
        private bool _animatePhysics;
        private bool _animateOnlyIfVisible = true;

        public Animation()
        {
            AnimationRuntime.Register(this);
        }

        public AnimationClip clip
        {
            get { return _clip; }
            set
            {
                _clip = value;
                if (value != null) EnsureState(value, value.name);
            }
        }

        public bool playAutomatically
        {
            get { return _playAutomatically; }
            set { _playAutomatically = value; }
        }

        public WrapMode wrapMode
        {
            get { return _wrapMode; }
            set
            {
                _wrapMode = value;
                foreach (AnimationState s in _states) s.wrapMode = value;
            }
        }

        public bool animatePhysics
        {
            get { return _animatePhysics; }
            set { _animatePhysics = value; }
        }

        public bool animateOnlyIfVisible
        {
            get { return _animateOnlyIfVisible; }
            set { _animateOnlyIfVisible = value; }
        }

        public bool isPlaying
        {
            get
            {
                foreach (AnimationState s in _states)
                {
                    if (s.IsActive) return true;
                }
                return false;
            }
        }

        public AnimationState this[string name]
        {
            get { return FindState(name); }
        }

        public void AddClip(AnimationClip clip, string newName)
        {
            AddClip(clip, newName, int.MinValue, int.MaxValue);
        }

        public void AddClip(AnimationClip clip, string newName, int firstFrame, int lastFrame)
        {
            if (clip == null) return;
            EnsureState(clip, newName);
        }

        public void RemoveClip(AnimationClip clip)
        {
            for (int i = _states.Count - 1; i >= 0; i--)
            {
                if (_states[i].clip == clip) _states.RemoveAt(i);
            }
            if (_clip == clip) _clip = null;
        }

        public void RemoveClip(string clipName)
        {
            AnimationState s = FindState(clipName);
            if (s != null) _states.Remove(s);
        }

        public int GetClipCount()
        {
            return _states.Count;
        }

        public bool Play()
        {
            if (_clip == null) return false;
            return Play(_clip.name, PlayMode.StopSameLayer);
        }

        public bool Play(string animation)
        {
            return Play(animation, PlayMode.StopSameLayer);
        }

        public bool Play(string animation, AnimationPlayMode mode)
        {
            return Play(animation, mode == AnimationPlayMode.Queue ? PlayMode.StopSameLayer : PlayMode.StopAll);
        }

        public bool Play(string animation, PlayMode mode)
        {
            AnimationState s = FindState(animation);
            if (s == null) return false;
            StopOthers(s, mode);
            s.enabled = true;
            s.weight = 1f;
            s.FadeTarget = 1f;
            s.FadeRate = 0f;
            s.time = s.speed >= 0f ? 0f : s.length;
            return true;
        }

        public void CrossFade(string animation)
        {
            CrossFade(animation, 0.3f, PlayMode.StopSameLayer);
        }

        public void CrossFade(string animation, float fadeLength)
        {
            CrossFade(animation, fadeLength, PlayMode.StopSameLayer);
        }

        public void CrossFade(string animation, float fadeLength, PlayMode mode)
        {
            AnimationState s = FindState(animation);
            if (s == null) return;
            StopOthers(s, mode);
            s.enabled = true;
            s.time = 0f;
            s.FadeTarget = 1f;
            s.FadeRate = fadeLength > 0f ? 1f / fadeLength : float.PositiveInfinity;
            if (s.FadeRate == float.PositiveInfinity) s.weight = 1f;
            else s.weight = 0f;
            foreach (AnimationState o in _states)
            {
                if (o != s && o.enabled) { o.FadeTarget = 0f; o.FadeRate = s.FadeRate; }
            }
        }

        public void Blend(string animation)
        {
            Blend(animation, 1f, 0.3f);
        }

        public void Blend(string animation, float targetWeight, float fadeLength)
        {
            AnimationState s = FindState(animation);
            if (s == null) return;
            s.enabled = true;
            s.FadeTarget = targetWeight;
            s.FadeRate = fadeLength > 0f ? 1f / fadeLength : float.PositiveInfinity;
            if (s.FadeRate == float.PositiveInfinity) s.weight = targetWeight;
        }

        public bool PlayQueued(string animation)
        {
            return PlayQueued(animation, QueueMode.CompleteOthers, PlayMode.StopSameLayer);
        }

        public bool PlayQueued(string animation, QueueMode queueMode)
        {
            return PlayQueued(animation, queueMode, PlayMode.StopSameLayer);
        }

        public bool PlayQueued(string animation, QueueMode queueMode, PlayMode playMode)
        {
            if (FindState(animation) == null) return false;
            if (queueMode == QueueMode.PlayNow)
            {
                _queue.Clear();
                return Play(animation, playMode);
            }
            _queue.Add(new KeyValuePair<string, QueueMode>(animation, queueMode));
            if (!isPlaying) PopQueue();
            return true;
        }

        public void CrossFadeQueued(string animation, float fadeLength, QueueMode queueMode, PlayMode playMode)
        {
            if (queueMode == QueueMode.PlayNow)
            {
                _queue.Clear();
                CrossFade(animation, fadeLength, playMode);
                return;
            }
            _queue.Add(new KeyValuePair<string, QueueMode>(animation, queueMode));
            if (!isPlaying) PopQueue();
        }

        public void CrossFadeQueued(string animation, float fadeLength, QueueMode queueMode)
        {
            CrossFadeQueued(animation, fadeLength, queueMode, PlayMode.StopSameLayer);
        }

        public void CrossFadeQueued(string animation, float fadeLength)
        {
            CrossFadeQueued(animation, fadeLength, QueueMode.CompleteOthers, PlayMode.StopSameLayer);
        }

        public void CrossFadeQueued(string animation)
        {
            CrossFadeQueued(animation, 0.3f, QueueMode.CompleteOthers, PlayMode.StopSameLayer);
        }

        public void Stop()
        {
            foreach (AnimationState s in _states) s.enabled = false;
            _queue.Clear();
        }

        public void Stop(string name)
        {
            AnimationState s = FindState(name);
            if (s != null) s.enabled = false;
        }

        public void Rewind()
        {
            foreach (AnimationState s in _states) s.time = 0f;
        }

        public void Rewind(string name)
        {
            AnimationState s = FindState(name);
            if (s != null) s.time = 0f;
        }

        /// <summary>No pose evaluation in M2; present for API compatibility.</summary>
        public void Sample()
        {
        }

        public bool IsPlaying(string name)
        {
            AnimationState s = FindState(name);
            return s != null && s.IsActive;
        }

        public void SyncLayer(int layer)
        {
            // Layers are synchronized by time in the M5 evaluator; nothing to do in M2.
        }

        public IEnumerator GetEnumerator()
        {
            return _states.GetEnumerator();
        }

        // ---- internals -------------------------------------------------------

        internal void Tick(float dt)
        {
            foreach (AnimationState s in _states)
            {
                if (!s.enabled) continue;
                if (s.Finished) continue;

                // Crossfade / blend weight ramp.
                if (!float.IsPositiveInfinity(s.FadeRate) && s.FadeRate > 0f)
                {
                    float step = s.FadeRate * dt;
                    if (s.weight < s.FadeTarget) s.weight = Math.Min(s.FadeTarget, s.weight + step);
                    else if (s.weight > s.FadeTarget) s.weight = Math.Max(s.FadeTarget, s.weight - step);
                }
                if (s.FadeTarget <= 0f && s.weight <= 0f)
                {
                    s.enabled = false;
                    continue;
                }

                float len = s.length;
                if (len <= 0f) continue;
                s.time += dt * s.speed;
                WrapMode mode = s.wrapMode;
                if (mode == WrapMode.Default && s.clip != null) mode = s.clip.wrapMode;
                if (mode == WrapMode.Default) mode = _wrapMode;
                if (mode == WrapMode.Default) mode = WrapMode.Once;
                switch (mode)
                {
                    case WrapMode.Loop:
                        s.time = Wrap(s.time, len);
                        break;
                    case WrapMode.PingPong:
                        s.time = PingPong(s.time, len);
                        break;
                    case WrapMode.ClampForever:
                        if (s.time >= len) s.time = len;
                        if (s.time < 0f) s.time = 0f;
                        break;
                    default: // Once
                        if (s.time >= len || s.time < 0f)
                        {
                            s.time = Math.Max(0f, Math.Min(len, s.time));
                            s.Finished = true;
                        }
                        break;
                }
            }

            if (!isPlaying && _queue.Count > 0) PopQueue();
        }

        private void PopQueue()
        {
            if (_queue.Count == 0) return;
            KeyValuePair<string, QueueMode> next = _queue[0];
            _queue.RemoveAt(0);
            Play(next.Key, PlayMode.StopSameLayer);
        }

        private void StopOthers(AnimationState keep, PlayMode mode)
        {
            foreach (AnimationState o in _states)
            {
                if (o == keep) continue;
                if (mode == PlayMode.StopAll || o.layer == keep.layer) o.enabled = false;
            }
        }

        private void EnsureState(AnimationClip clip, string name)
        {
            AnimationState existing = FindState(name);
            if (existing != null)
            {
                existing.clip = clip;
                return;
            }
            AnimationState s = new AnimationState(clip, name);
            s.wrapMode = WrapMode.Default; // resolved per Tick: state -> clip -> animation
            _states.Add(s);
        }

        internal AnimationState FindState(string name)
        {
            if (name == null) return null;
            for (int i = 0; i < _states.Count; i++)
            {
                AnimationState s = _states[i];
                if (string.Equals(s.name, name, StringComparison.Ordinal)) return s;
            }
            return null;
        }

        internal static float Wrap(float t, float len)
        {
            float r = t % len;
            return r < 0f ? r + len : r;
        }

        internal static float PingPong(float t, float len)
        {
            float period = len * 2f;
            float r = Wrap(t, period);
            return r > len ? period - r : r;
        }
    }
}
