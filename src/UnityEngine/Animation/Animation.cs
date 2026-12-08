// UnityEngine shim: legacy Animation component. Clip/state bookkeeping only;
// pose evaluation is M5. Time, weights and queues advance in AnimationRuntime.Tick(dt).
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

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
            if (fadeLength <= 0f)
            {
                StopOthers(s, mode);
            }
            // Re-triggering a clip that is already playing fades from its current
            // weight and keeps its time; only a clip starting from rest rewinds.
            bool wasActive = s.IsActive;
            s.enabled = true;
            if (!wasActive)
            {
                s.time = 0f;
                s.weight = 0f;
            }
            s.FadeTarget = 1f;
            s.FadeRate = fadeLength > 0f ? 1f / fadeLength : float.PositiveInfinity;
            if (s.FadeRate == float.PositiveInfinity) s.weight = 1f;
            foreach (AnimationState o in _states)
            {
                if (o != s && o.enabled && (mode == PlayMode.StopAll || o.layer == s.layer))
                {
                    o.FadeTarget = 0f;
                    o.FadeRate = s.FadeRate;
                }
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

        public void Sample()
        {
            Transform root = transform;
            if (root == null) return;

            var active = new List<AnimationState>();
            float totalBlendWeight = 0f;
            for (int i = 0; i < _states.Count; i++)
            {
                AnimationState s = _states[i];
                if (!s.enabled || s.weight <= 0f || s.clip == null || s.clip.Curves.Count == 0) continue;
                active.Add(s);
                if (s.blendMode == AnimationBlendMode.Blend) totalBlendWeight += s.weight;
            }
            if (active.Count == 0) return;

            // Accumulate every state first and write once at the end. All states read the
            // same rest pose, and blend results are combined before additive deltas are added.
            var targetCache = new Dictionary<string, Transform>(StringComparer.Ordinal);
            var transformAcc = new Dictionary<string, TransformBlendAccumulator>(StringComparer.Ordinal);
            var floatAcc = new Dictionary<FloatPropertyKey, FloatPropertyAccumulator>();

            for (int i = 0; i < active.Count; i++)
            {
                AnimationState s = active[i];
                AnimationClip clip = s.clip;
                float sampleTime = ResolveSampleTime(s, clip);
                // Blend weights are normalized over all blend states; per-channel division in the
                // accumulators makes a state that does not animate a channel drop out of its average.
                float w = s.blendMode == AnimationBlendMode.Blend && totalBlendWeight > 0f
                    ? s.weight / totalBlendWeight
                    : s.weight;
                bool isAdditive = s.blendMode == AnimationBlendMode.Additive;

                // Group curves by relativePath for this state so we can build a per-state TRS sample.
                var perPath = new Dictionary<string, TransformSample>(StringComparer.Ordinal);
                IReadOnlyList<AnimationCurveBinding> curves = clip.Curves;
                for (int c = 0; c < curves.Count; c++)
                {
                    AnimationCurveBinding b = curves[c];
                    if (!targetCache.TryGetValue(b.RelativePath, out Transform target))
                    {
                        target = string.IsNullOrEmpty(b.RelativePath) ? root : root.Find(b.RelativePath);
                        targetCache[b.RelativePath] = target;
                    }
                    if (target == null) continue;

                    float val = b.Curve.Evaluate(sampleTime);
                    if (b.TargetType == null || b.TargetType == typeof(Transform))
                    {
                        if (!perPath.TryGetValue(b.RelativePath, out TransformSample sample))
                        {
                            sample = new TransformSample(target);
                            perPath[b.RelativePath] = sample;
                        }
                        if (sample.TryApplyTransformProperty(b.PropertyName, val)) continue;
                    }

                    AccumulateFloatProperty(floatAcc, target, b.TargetType, b.PropertyName, val, w, isAdditive);
                }

                foreach (KeyValuePair<string, TransformSample> kv in perPath)
                {
                    if (!transformAcc.TryGetValue(kv.Key, out TransformBlendAccumulator acc))
                    {
                        acc = new TransformBlendAccumulator(kv.Value.Target);
                        transformAcc[kv.Key] = acc;
                    }
                    acc.Accumulate(kv.Value, w, isAdditive);
                }
            }

            foreach (TransformBlendAccumulator acc in transformAcc.Values) acc.Apply();
            foreach (FloatPropertyAccumulator acc in floatAcc.Values) acc.Apply();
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
            Sample();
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

        private float ResolveSampleTime(AnimationState s, AnimationClip clip)
        {
            float len = clip.length;
            if (len <= 0f) return 0f;
            WrapMode mode = s.wrapMode;
            if (mode == WrapMode.Default) mode = clip.wrapMode;
            if (mode == WrapMode.Default) mode = _wrapMode;
            if (mode == WrapMode.Default) mode = WrapMode.Once;
            switch (mode)
            {
                case WrapMode.Loop:
                    return Wrap(s.time, len);
                case WrapMode.PingPong:
                    return PingPong(s.time, len);
                default: // Once, ClampForever
                    return Math.Max(0f, Math.Min(len, s.time));
            }
        }

        private static void AccumulateFloatProperty(
            Dictionary<FloatPropertyKey, FloatPropertyAccumulator> acc,
            Transform target, Type targetType, string propertyName, float value, float weight, bool isAdditive)
        {
            if (string.IsNullOrEmpty(propertyName) || target.gameObject == null) return;
            Component comp = targetType != null ? target.gameObject.GetComponent(targetType) : target;
            if (comp == null) return;

            var key = new FloatPropertyKey(comp, propertyName);
            if (!acc.TryGetValue(key, out FloatPropertyAccumulator a))
            {
                a = FloatPropertyAccumulator.Create(comp, propertyName);
                if (a == null) return;
                acc[key] = a;
            }
            a.Accumulate(value, weight, isAdditive);
        }

        private readonly struct FloatPropertyKey : IEquatable<FloatPropertyKey>
        {
            private readonly Component _target;
            private readonly string _property;

            public FloatPropertyKey(Component target, string property)
            {
                _target = target;
                _property = property;
            }

            public bool Equals(FloatPropertyKey other)
            {
                return ReferenceEquals(_target, other._target) && string.Equals(_property, other._property, StringComparison.Ordinal);
            }

            public override bool Equals(object obj)
            {
                return obj is FloatPropertyKey k && Equals(k);
            }

            public override int GetHashCode()
            {
                return HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_target), _property);
            }
        }

        /// <summary>
        /// Blends one float property across all states that animate it. Blend states contribute a
        /// weighted average; additive states contribute (value - rest) * weight. The rest value is
        /// captured before anything is written, so the result does not depend on state order.
        /// </summary>
        private sealed class FloatPropertyAccumulator
        {
            private readonly Component _target;
            private readonly PropertyInfo _prop;
            private readonly FieldInfo _field;
            private readonly float _rest;
            private float _blendSum;
            private float _blendWeight;
            private float _additive;

            private FloatPropertyAccumulator(Component target, PropertyInfo prop, FieldInfo field, float rest)
            {
                _target = target;
                _prop = prop;
                _field = field;
                _rest = rest;
            }

            public static FloatPropertyAccumulator Create(Component target, string propertyName)
            {
                Type t = target.GetType();
                PropertyInfo prop = t.GetProperty(propertyName);
                if (prop != null && prop.CanWrite && prop.PropertyType == typeof(float))
                {
                    float rest = prop.CanRead ? (float)prop.GetValue(target) : 0f;
                    return new FloatPropertyAccumulator(target, prop, null, rest);
                }
                FieldInfo field = t.GetField(propertyName);
                if (field != null && field.FieldType == typeof(float))
                {
                    return new FloatPropertyAccumulator(target, null, field, (float)field.GetValue(target));
                }
                return null;
            }

            public void Accumulate(float value, float weight, bool isAdditive)
            {
                if (isAdditive)
                {
                    _additive += (value - _rest) * weight;
                }
                else
                {
                    _blendSum += value * weight;
                    _blendWeight += weight;
                }
            }

            public void Apply()
            {
                if (_blendWeight <= 0f && _additive == 0f) return;
                float baseValue = _blendWeight > 0f ? _blendSum / _blendWeight : _rest;
                float result = baseValue + _additive;
                if (_prop != null) _prop.SetValue(_target, result);
                else _field.SetValue(_target, result);
            }
        }

        private sealed class TransformSample
        {
            public readonly Transform Target;
            public Vector3 Position;
            public Quaternion Rotation;
            public Vector3 Euler;
            public Vector3 Scale;
            public bool HasPosition;
            public bool HasRotation;
            public bool HasEuler;
            public bool HasScale;

            public TransformSample(Transform target)
            {
                Target = target;
                Position = target.localPosition;
                Rotation = target.localRotation;
                Euler = target.localEulerAngles;
                Scale = target.localScale;
            }

            public bool TryApplyTransformProperty(string propertyName, float val)
            {
                switch (propertyName)
                {
                    case "m_LocalPosition.x":
                    case "localPosition.x":
                        Position.x = val; HasPosition = true; return true;
                    case "m_LocalPosition.y":
                    case "localPosition.y":
                        Position.y = val; HasPosition = true; return true;
                    case "m_LocalPosition.z":
                    case "localPosition.z":
                        Position.z = val; HasPosition = true; return true;
                    case "m_LocalRotation.x":
                    case "localRotation.x":
                        Rotation.x = val; HasRotation = true; return true;
                    case "m_LocalRotation.y":
                    case "localRotation.y":
                        Rotation.y = val; HasRotation = true; return true;
                    case "m_LocalRotation.z":
                    case "localRotation.z":
                        Rotation.z = val; HasRotation = true; return true;
                    case "m_LocalRotation.w":
                    case "localRotation.w":
                        Rotation.w = val; HasRotation = true; return true;
                    case "localEulerAnglesRaw.x":
                    case "localEulerAngles.x":
                        Euler.x = val; HasEuler = true; return true;
                    case "localEulerAnglesRaw.y":
                    case "localEulerAngles.y":
                        Euler.y = val; HasEuler = true; return true;
                    case "localEulerAnglesRaw.z":
                    case "localEulerAngles.z":
                        Euler.z = val; HasEuler = true; return true;
                    case "m_LocalScale.x":
                    case "localScale.x":
                        Scale.x = val; HasScale = true; return true;
                    case "m_LocalScale.y":
                    case "localScale.y":
                        Scale.y = val; HasScale = true; return true;
                    case "m_LocalScale.z":
                    case "localScale.z":
                        Scale.z = val; HasScale = true; return true;
                    default:
                        return false;
                }
            }
        }

        private sealed class TransformBlendAccumulator
        {
            private readonly Transform _target;
            private readonly Vector3 _restPos;
            private readonly Quaternion _restRot;
            private readonly Vector3 _restScale;

            private Vector3 _posSum;
            private float _posWeight;
            private Vector3 _addPos;
            private bool _posTouched;

            private Vector3 _scaleSum;
            private float _scaleWeight;
            private Vector3 _addScale;
            private bool _scaleTouched;

            private Quaternion _rotSum;
            private float _rotWeight;
            private Quaternion _addRot = new Quaternion(0f, 0f, 0f, 1f);
            private bool _hasAddRot;
            private bool _rotTouched;

            public TransformBlendAccumulator(Transform target)
            {
                _target = target;
                _restPos = target.localPosition;
                _restRot = target.localRotation;
                _restScale = target.localScale;
            }

            public void Accumulate(TransformSample sample, float weight, bool isAdditive)
            {
                if (sample.HasPosition)
                {
                    _posTouched = true;
                    if (isAdditive) _addPos += (sample.Position - _restPos) * weight;
                    else { _posSum += sample.Position * weight; _posWeight += weight; }
                }
                if (sample.HasScale)
                {
                    _scaleTouched = true;
                    if (isAdditive) _addScale += (sample.Scale - _restScale) * weight;
                    else { _scaleSum += sample.Scale * weight; _scaleWeight += weight; }
                }
                if (sample.HasRotation || sample.HasEuler)
                {
                    _rotTouched = true;
                    Quaternion q = sample.HasRotation ? Quaternion.Normalize(sample.Rotation) : Quaternion.Euler(sample.Euler);
                    if (isAdditive)
                    {
                        // Additive rotation is the delta from the rest pose, weighted toward identity
                        // and applied on top of the normalized blend result in Apply().
                        Quaternion delta = Quaternion.Normalize(Quaternion.Inverse(_restRot) * q);
                        Quaternion scaled = Quaternion.Slerp(new Quaternion(0f, 0f, 0f, 1f), delta, weight);
                        _addRot = Quaternion.Normalize(_addRot * scaled);
                        _hasAddRot = true;
                    }
                    else
                    {
                        if (_rotWeight <= 0f)
                        {
                            _rotSum = new Quaternion(q.x * weight, q.y * weight, q.z * weight, q.w * weight);
                        }
                        else
                        {
                            float dot = _rotSum.x * q.x + _rotSum.y * q.y + _rotSum.z * q.z + _rotSum.w * q.w;
                            float sign = dot < 0f ? -1f : 1f;
                            _rotSum.x += q.x * weight * sign;
                            _rotSum.y += q.y * weight * sign;
                            _rotSum.z += q.z * weight * sign;
                            _rotSum.w += q.w * weight * sign;
                        }
                        _rotWeight += weight;
                    }
                }
            }

            public void Apply()
            {
                if (_posTouched)
                {
                    Vector3 basePos = _posWeight > 0f ? _posSum / _posWeight : _restPos;
                    _target.localPosition = basePos + _addPos;
                }
                if (_scaleTouched)
                {
                    Vector3 baseScale = _scaleWeight > 0f ? _scaleSum / _scaleWeight : _restScale;
                    _target.localScale = baseScale + _addScale;
                }
                if (_rotTouched)
                {
                    Quaternion baseRot = _rotWeight > 0f ? Quaternion.Normalize(_rotSum) : _restRot;
                    _target.localRotation = _hasAddRot ? Quaternion.Normalize(baseRot * _addRot) : baseRot;
                }
            }
        }
    }
}
