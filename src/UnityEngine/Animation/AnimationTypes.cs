// UnityEngine shim: legacy animation data types (documented Unity API surface).
using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public enum WrapMode
    {
        Once = 1,
        Loop = 2,
        PingPong = 4,
        Default = 0,
        ClampForever = 8
    }

    public enum PlayMode
    {
        StopSameLayer = 0,
        StopAll = 4
    }

    public enum AnimationPlayMode
    {
        Stop = 0,
        Queue = 1
    }

    public enum QueueMode
    {
        CompleteOthers = 0,
        PlayNow = 1
    }

    public enum AnimationBlendMode
    {
        Blend = 0,
        Additive = 1
    }

    public partial class AnimationEvent
    {
        public float time { get; set; }
        public string functionName { get; set; } = string.Empty;
        public string stringParameter { get; set; } = string.Empty;
        public float floatParameter { get; set; }
        public int intParameter { get; set; }
    }

    internal sealed class AnimationCurveBinding
    {
        public string RelativePath = string.Empty;
        public Type TargetType;
        public string PropertyName = string.Empty;
        public AnimationCurve Curve = new AnimationCurve();
    }

    public partial class AnimationClip
    {
        private float _length = 1f;
        private float _frameRate = 30f;
        private WrapMode _wrapMode = WrapMode.Once;
        private readonly List<AnimationEvent> _events = new List<AnimationEvent>();
        private readonly List<AnimationCurveBinding> _curves = new List<AnimationCurveBinding>();

        public AnimationClip() { }

        public float length
        {
            get { return _length; }
            internal set { _length = value < 0f ? 0f : value; }
        }

        public float frameRate
        {
            get { return _frameRate; }
            set { _frameRate = value; }
        }

        public WrapMode wrapMode
        {
            get { return _wrapMode; }
            set { _wrapMode = value; }
        }

        public void SetCurve(string relativePath, Type type, string propertyName, AnimationCurve curve)
        {
            string path = relativePath ?? string.Empty;
            string prop = propertyName ?? string.Empty;
            for (int i = _curves.Count - 1; i >= 0; i--)
            {
                // Same path and property on a different component type is a different binding.
                if (string.Equals(_curves[i].RelativePath, path, StringComparison.Ordinal) &&
                    _curves[i].TargetType == type &&
                    string.Equals(_curves[i].PropertyName, prop, StringComparison.Ordinal))
                {
                    _curves.RemoveAt(i);
                }
            }
            if (curve == null) return;
            _curves.Add(new AnimationCurveBinding
            {
                RelativePath = path,
                TargetType = type,
                PropertyName = prop,
                Curve = curve
            });
            if (curve.length > 0)
            {
                float maxT = curve[curve.length - 1].time;
                if (maxT > _length) _length = maxT;
            }
        }

        public void ClearCurves()
        {
            _curves.Clear();
        }

        internal IReadOnlyList<AnimationCurveBinding> Curves => _curves;

        public void AddEvent(AnimationEvent evt)
        {
            if (evt != null) _events.Add(evt);
        }

        internal IList<AnimationEvent> Events
        {
            get { return _events; }
        }
    }

    public partial class AnimationState
    {
        private AnimationClip _clip;
        private string _name = string.Empty;
        private bool _enabled;
        private float _weight;
        private float _time;
        private float _speed = 1f;
        private WrapMode _wrapMode = WrapMode.Default;
        private AnimationBlendMode _blendMode = AnimationBlendMode.Blend;
        private int _layer;
        private readonly List<Transform> _mixingTransforms = new List<Transform>();

        // Crossfade / blend bookkeeping (advanced by AnimationRuntime.Tick).
        internal float FadeTarget;
        internal float FadeRate;
        internal bool Finished;

        internal AnimationState(AnimationClip clip, string name)
        {
            _clip = clip;
            _name = name ?? string.Empty;
            // TrackedReference equality compares m_Ptr; a non-null token makes this state
            // compare unequal to null (and to other states) instead of "destroyed".
            m_Ptr = new object();
        }

        public bool enabled
        {
            get { return _enabled; }
            set { _enabled = value; if (value) Finished = false; }
        }

        public float weight
        {
            get { return _weight; }
            set { _weight = value < 0f ? 0f : (value > 1f ? 1f : value); }
        }

        public WrapMode wrapMode
        {
            get { return _wrapMode; }
            set { _wrapMode = value; }
        }

        public float time
        {
            get { return _time; }
            set { _time = value; }
        }

        public float normalizedTime
        {
            get { return length > 0f ? _time / length : 0f; }
            set { _time = value * length; }
        }

        public float speed
        {
            get { return _speed; }
            set { _speed = value; }
        }

        public float normalizedSpeed
        {
            get { return length > 0f ? _speed * length : _speed; }
            set { _speed = length > 0f ? value / length : value; }
        }

        public float length
        {
            get { return _clip != null ? _clip.length : 0f; }
        }

        public string name
        {
            get { return _name; }
            internal set { _name = value ?? string.Empty; }
        }

        public int layer
        {
            get { return _layer; }
            set { _layer = value; }
        }

        public AnimationBlendMode blendMode
        {
            get { return _blendMode; }
            set { _blendMode = value; }
        }

        public AnimationClip clip
        {
            get { return _clip; }
            internal set { _clip = value; }
        }

        public void AddMixingTransform(Transform mix, bool recursive)
        {
            if (mix == null) return;
            if (!_mixingTransforms.Contains(mix)) _mixingTransforms.Add(mix);
        }

        public void AddMixingTransform(Transform mix)
        {
            AddMixingTransform(mix, true);
        }

        internal bool IsActive
        {
            get { return _enabled && !Finished; }
        }
    }
}
