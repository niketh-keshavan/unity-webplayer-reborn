using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public partial struct Keyframe
    {
        public float time { get; set; }
        public float value { get; set; }
        public float inTangent { get; set; }
        public float outTangent { get; set; }

        public Keyframe(float time, float value)
        {
            this.time = time;
            this.value = value;
            inTangent = 0f;
            outTangent = 0f;
        }

        public Keyframe(float time, float value, float inTangent, float outTangent)
        {
            this.time = time;
            this.value = value;
            this.inTangent = inTangent;
            this.outTangent = outTangent;
        }
    }

    public partial class AnimationCurve
    {
        private readonly List<Keyframe> _keys = new List<Keyframe>();

        public WrapMode preWrapMode { get; set; } = WrapMode.ClampForever;
        public WrapMode postWrapMode { get; set; } = WrapMode.ClampForever;

        public AnimationCurve() { }

        public AnimationCurve(params Keyframe[] keys)
        {
            if (keys != null)
            {
                foreach (Keyframe k in keys) AddKey(k);
            }
        }

        public Keyframe[] keys
        {
            get { return _keys.ToArray(); }
            set
            {
                _keys.Clear();
                if (value != null)
                {
                    foreach (Keyframe k in value) AddKey(k);
                }
            }
        }

        public int length => _keys.Count;

        public Keyframe this[int index] => _keys[index];

        public int AddKey(float time, float value)
        {
            return AddKey(new Keyframe(time, value));
        }

        public int AddKey(Keyframe key)
        {
            for (int i = 0; i < _keys.Count; i++)
            {
                if (Math.Abs(_keys[i].time - key.time) < 1e-6f)
                {
                    _keys[i] = key;
                    return i;
                }
                if (_keys[i].time > key.time)
                {
                    _keys.Insert(i, key);
                    return i;
                }
            }
            _keys.Add(key);
            return _keys.Count - 1;
        }

        public void RemoveKey(int index)
        {
            _keys.RemoveAt(index);
        }

        public int MoveKey(int index, Keyframe key)
        {
            _keys.RemoveAt(index);
            return AddKey(key);
        }

        public float Evaluate(float time)
        {
            int count = _keys.Count;
            if (count == 0) return 0f;
            if (count == 1) return _keys[0].value;

            float t0 = _keys[0].time;
            float t1 = _keys[count - 1].time;
            float span = t1 - t0;

            if (time < t0)
            {
                time = WrapTime(time, t0, t1, span, preWrapMode);
            }
            else if (time > t1)
            {
                time = WrapTime(time, t0, t1, span, postWrapMode);
            }

            if (time <= t0) return _keys[0].value;
            if (time >= t1) return _keys[count - 1].value;

            // Binary search for segment [i, i+1] containing time.
            int lo = 0;
            int hi = count - 1;
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (_keys[mid].time <= time) lo = mid;
                else hi = mid;
            }

            Keyframe k0 = _keys[lo];
            Keyframe k1 = _keys[lo + 1];
            float dt = k1.time - k0.time;
            if (dt <= 1e-6f) return k0.value;

            if (float.IsInfinity(k0.outTangent) || float.IsInfinity(k1.inTangent))
            {
                return k0.value;
            }

            float u = (time - k0.time) / dt;
            float u2 = u * u;
            float u3 = u2 * u;

            float h00 = 2f * u3 - 3f * u2 + 1f;
            float h10 = u3 - 2f * u2 + u;
            float h01 = -2f * u3 + 3f * u2;
            float h11 = u3 - u2;

            return h00 * k0.value
                 + h10 * (k0.outTangent * dt)
                 + h01 * k1.value
                 + h11 * (k1.inTangent * dt);
        }

        private static float WrapTime(float time, float t0, float t1, float span, WrapMode mode)
        {
            if (span <= 1e-6f) return t0;
            switch (mode)
            {
                case WrapMode.Loop:
                    return t0 + Animation.Wrap(time - t0, span);
                case WrapMode.PingPong:
                    return t0 + Animation.PingPong(time - t0, span);
                default: // Once, ClampForever, Default
                    return time < t0 ? t0 : t1;
            }
        }

        public static AnimationCurve Linear(float timeStart, float valueStart, float timeEnd, float valueEnd)
        {
            float dt = timeEnd - timeStart;
            float tangent = Math.Abs(dt) > 1e-6f ? (valueEnd - valueStart) / dt : 0f;
            return new AnimationCurve(
                new Keyframe(timeStart, valueStart, tangent, tangent),
                new Keyframe(timeEnd, valueEnd, tangent, tangent));
        }

        public static AnimationCurve Constant(float timeStart, float timeEnd, float value)
        {
            return new AnimationCurve(
                new Keyframe(timeStart, value, 0f, 0f),
                new Keyframe(timeEnd, value, 0f, 0f));
        }

        public static AnimationCurve EaseInOut(float timeStart, float valueStart, float timeEnd, float valueEnd)
        {
            return new AnimationCurve(
                new Keyframe(timeStart, valueStart, 0f, 0f),
                new Keyframe(timeEnd, valueEnd, 0f, 0f));
        }
    }
}
