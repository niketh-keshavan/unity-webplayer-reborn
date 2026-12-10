// UnityEngine shim: navigation stubs (M2). No navmesh baking: paths are straight lines
// and every point is considered on the mesh. Real navmesh queries are M5 work.
using System;
using System.Collections.Generic;

namespace UnityEngine
{
    public enum NavMeshPathStatus
    {
        PathComplete = 0,
        PathPartial = 1,
        PathInvalid = 2
    }

    public struct NavMeshHit
    {
        public Vector3 position;
        public Vector3 normal;
        public float distance;
        public int mask;
    }

    public partial class NavMeshPath
    {
        private Vector3[] _corners = new Vector3[0];
        private NavMeshPathStatus _status = NavMeshPathStatus.PathInvalid;

        public NavMeshPath() { }

        public Vector3[] corners
        {
            get { return _corners; }
        }

        public NavMeshPathStatus status
        {
            get { return _status; }
        }

        public void ClearCorners()
        {
            _corners = new Vector3[0];
            _status = NavMeshPathStatus.PathInvalid;
        }

        internal void SetStraight(Vector3 from, Vector3 to)
        {
            _corners = new Vector3[] { from, to };
            _status = NavMeshPathStatus.PathComplete;
        }
    }

    public static partial class NavMesh
    {
        /// <summary>Straight-line path. Always succeeds in M2.</summary>
        public static bool CalculatePath(Vector3 sourcePosition, Vector3 targetPosition, int areaMask, NavMeshPath path)
        {
            if (path == null) return false;
            path.SetStraight(sourcePosition, targetPosition);
            return true;
        }

        /// <summary>Accepts any point within maxDistance: the nearest point is the source itself.</summary>
        public static bool SamplePosition(Vector3 sourcePosition, out NavMeshHit hit, float maxDistance, int areaMask)
        {
            hit = new NavMeshHit();
            hit.position = sourcePosition;
            hit.normal = Vector3.up;
            hit.distance = 0f;
            hit.mask = areaMask;
            return true;
        }

        /// <summary>No obstacles are modelled: the ray never hits.</summary>
        public static bool Raycast(Vector3 sourcePosition, Vector3 targetPosition, out NavMeshHit hit, int areaMask)
        {
            hit = new NavMeshHit();
            hit.position = targetPosition;
            hit.normal = Vector3.up;
            hit.distance = (targetPosition - sourcePosition).magnitude;
            hit.mask = areaMask;
            return false;
        }
    }

    public partial class NavMeshAgent
    {
        private Vector3 _destination;
        private bool _hasPath;
        private bool _isStopped;
        private float _speed = 3.5f;
        private float _acceleration = 8f;
        private float _angularSpeed = 120f;
        private float _radius = 0.5f;
        private float _stoppingDistance;
        private bool _updateRotation = true;
        private bool _autoBraking = true;
        private Vector3 _velocity;
        private NavMeshPath _path = new NavMeshPath();

        public NavMeshAgent()
        {
            NavigationRuntime.Register(this);
        }

        public Vector3 destination
        {
            get { return _destination; }
            set { SetDestination(value); }
        }

        public bool SetDestination(Vector3 target)
        {
            _destination = target;
            _path.SetStraight(transform.position, target);
            _hasPath = (target - transform.position).magnitude > 1e-5f;
            return true;
        }

        public float speed { get { return _speed; } set { _speed = value; } }
        public float acceleration { get { return _acceleration; } set { _acceleration = value; } }
        public float angularSpeed { get { return _angularSpeed; } set { _angularSpeed = value; } }
        public float radius { get { return _radius; } set { _radius = value; } }
        public float stoppingDistance { get { return _stoppingDistance; } set { _stoppingDistance = value; } }
        public bool updateRotation { get { return _updateRotation; } set { _updateRotation = value; } }
        public bool autoBraking { get { return _autoBraking; } set { _autoBraking = value; } }
        public bool isStopped { get { return _isStopped; } set { _isStopped = value; } }

        public Vector3 velocity { get { return _velocity; } }

        public Vector3 desiredVelocity
        {
            get
            {
                if (!_hasPath || _isStopped) return Vector3.zero;
                Vector3 d = _destination - transform.position;
                float m = d.magnitude;
                return m > 1e-6f ? d / m * _speed : Vector3.zero;
            }
        }

        public bool hasPath { get { return _hasPath; } }

        /// <summary>Path calculation is synchronous in the shim, so nothing is ever pending.</summary>
        public bool pathPending { get { return false; } }

        public NavMeshPathStatus pathStatus
        {
            get { return _hasPath ? NavMeshPathStatus.PathComplete : NavMeshPathStatus.PathInvalid; }
        }

        public float remainingDistance
        {
            get
            {
                if (!_hasPath) return float.PositiveInfinity;
                return (_destination - transform.position).magnitude;
            }
        }

        public NavMeshPath path
        {
            get { return _path; }
            set { _path = value ?? new NavMeshPath(); }
        }

        public void Stop()
        {
            _isStopped = true;
            _velocity = Vector3.zero;
        }

        public void Resume()
        {
            _isStopped = false;
        }

        public void ResetPath()
        {
            _hasPath = false;
            _velocity = Vector3.zero;
            _path.ClearCorners();
        }

        public bool Warp(Vector3 newPosition)
        {
            transform.position = newPosition;
            return true;
        }

        public bool CalculatePath(Vector3 targetPosition, NavMeshPath path)
        {
            return NavMesh.CalculatePath(transform.position, targetPosition, -1, path);
        }

        /// <summary>Moves the agent straight toward the destination at speed (called from NavigationRuntime.Tick).</summary>
        internal void Advance(float dt)
        {
            if (!_hasPath || _isStopped || dt <= 0f)
            {
                _velocity = Vector3.zero;
                return;
            }
            Vector3 pos = transform.position;
            float remaining = (_destination - pos).magnitude;
            if (remaining <= _stoppingDistance)
            {
                _hasPath = false;
                _velocity = Vector3.zero;
                return;
            }
            Vector3 next = Vector3.MoveTowards(pos, _destination, _speed * dt);
            _velocity = (next - pos) / dt;
            transform.position = next;
            if ((_destination - next).magnitude <= _stoppingDistance) _hasPath = false;
        }
    }

    internal static class NavigationRuntime
    {
        private static readonly List<NavMeshAgent> Agents = new List<NavMeshAgent>();

        internal static void Register(NavMeshAgent a)
        {
            Agents.Add(a);
        }

        /// <summary>Advances every agent by dt seconds along its straight-line path.</summary>
        internal static void Tick(float dt)
        {
            foreach (NavMeshAgent a in Agents) a.Advance(dt);
        }
    }
}
