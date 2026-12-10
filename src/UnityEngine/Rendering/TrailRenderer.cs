using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace UnityEngine
{
    public sealed partial class TrailRenderer : Renderer
    {
        internal readonly record struct Point(Vector3 Position, double Timestamp);

        // Expired points leave through _start, so a steady trail does not copy the list every frame. The dead slots
        // are compacted once enough of them have built up at the front.
        private const int CompactThreshold = 32;

        private List<Point> _points = new List<Point>();
        private int _start;
        private Vector3 _lastPosition;
        private bool _sampled;
        private double _clock;

        public TrailRenderer() => ParticleRuntime.Register(this);

        public float time { get; set; } = 5f;
        public float startWidth { get; set; } = 1f;
        public float endWidth { get; set; } = 1f;
        public float minVertexDistance { get; set; } = 0.1f;
        public bool autodestruct { get; set; }
        internal Color[] Colors { get; set; } = new[] { Color.white, Color.white };

        /// <summary>Live points, oldest first.</summary>
        internal ReadOnlySpan<Point> Points => CollectionsMarshal.AsSpan(_points).Slice(_start);

        internal int PointCount => _points.Count - _start;

        /// <summary>
        /// Colour at <paramref name="t"/> along the trail: 0 at the head (newest point) and 1 at the tail. The legacy
        /// five colours are spread evenly over the length, so the strip keeps its gradient while it shrinks.
        /// </summary>
        internal Color EvaluateColor(float t)
        {
            if (Colors.Length == 0) return Color.white;
            if (Colors.Length == 1) return Colors[0];
            float key = Mathf.Clamp01(t) * (Colors.Length - 1);
            int lo = (int)key;
            return Color.Lerp(Colors[lo], Colors[Math.Min(lo + 1, Colors.Length - 1)], key - lo);
        }

        internal void ResetSimulationState()
        {
            _points = new List<Point>();
            _start = 0;
            _sampled = false;
            _clock = 0;
        }

        internal void Step(float dt)
        {
            _clock += dt;
            // A positive infinite time keeps points forever. Zero, negative and NaN time expire them at once.
            float lifetime = float.IsPositiveInfinity(time) ? float.PositiveInfinity : (time > 0f ? time : 0f);
            int expired = 0;
            int live = PointCount;
            while (expired < live && _clock - _points[_start + expired].Timestamp >= lifetime) expired++;
            if (expired > 0) _start += expired;
            if (_start > CompactThreshold && _start * 2 >= _points.Count) Compact();
            if (_start == _points.Count)
            {
                _points.Clear();
                _start = 0;
            }

            if (enabled && time > 0f)
            {
                Vector3 position = transform.position;
                float distanceSquared = (position - _lastPosition).sqrMagnitude;
                float min = Mathf.Max(0f, minVertexDistance);
                if (!_sampled || (distanceSquared > 0f && distanceSquared >= min * min))
                {
                    _points.Add(new Point(position, _clock));
                    _sampled = true;
                    _lastPosition = position;
                }
            }

            // Unity destroys the object once the trail has no points and the object has been stationary for its
            // time, which covers objects that never moved or only ever sampled one point.
            if (autodestruct && enabled && PointCount == 0) Object.Destroy(gameObject);
        }

        private void Compact()
        {
            _points.RemoveRange(0, _start);
            _start = 0;
        }
    }
}
