using System.Collections.Generic;

namespace UnityEngine
{
    public sealed partial class TrailRenderer : Renderer
    {
        internal readonly record struct Point(Vector3 Position, double Timestamp);

        private List<Point> _points = new List<Point>();
        private Vector3 _lastPosition;
        private bool _sampled;
        private bool _moved;
        private double _clock;

        public TrailRenderer() => ParticleRuntime.Register(this);

        public float time { get; set; } = 5f;
        public float startWidth { get; set; } = 1f;
        public float endWidth { get; set; } = 1f;
        public float minVertexDistance { get; set; } = 0.1f;
        public bool autodestruct { get; set; }
        internal Color[] Colors { get; set; } = new[] { Color.white, Color.white };
        internal IReadOnlyList<Point> Points => _points;
        internal float Age(Point point) => time > 0f ? Mathf.Clamp01((float)((_clock - point.Timestamp) / time)) : 1f;

        internal Color EvaluateColor(float age)
        {
            float key = Mathf.Clamp01(age) * (Colors.Length - 1);
            int lo = (int)key;
            return Color.Lerp(Colors[lo], Colors[System.Math.Min(lo + 1, Colors.Length - 1)], key - lo);
        }

        internal void ResetSimulationState()
        {
            _points = new List<Point>();
            _sampled = false;
            _moved = false;
            _clock = 0;
        }

        internal void Step(float dt)
        {
            _clock += dt;
            int expired = 0;
            while (expired < _points.Count && (!float.IsFinite(time) || _clock - _points[expired].Timestamp >= time))
                expired++;
            if (expired > 0) _points.RemoveRange(0, expired);

            if (!enabled || !(time > 0f) || !float.IsFinite(time)) return;
            Vector3 position = transform.position;
            float distanceSquared = (position - _lastPosition).sqrMagnitude;
            float min = Mathf.Max(0f, minVertexDistance);
            if (!_sampled || (distanceSquared > 0f && distanceSquared >= min * min))
            {
                _moved |= _points.Count > 0;
                _points.Add(new Point(position, _clock));
                _sampled = true;
                _lastPosition = position;
            }
            else if (autodestruct && _moved && _points.Count == 0)
            {
                Object.Destroy(gameObject);
            }
        }
    }
}
