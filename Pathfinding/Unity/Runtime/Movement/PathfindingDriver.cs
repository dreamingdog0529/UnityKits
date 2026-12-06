using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityKits.Movement;

namespace UnityKits.Pathfinding.Movement
{
    public sealed class PathfindingDriver : MonoBehaviour
    {
        [SerializeField]
        private PathfindingHost _host;

        [SerializeField]
        private CharacterMotor _motor;

        [SerializeField]
        private AgentProfileAsset _profileAsset;

        [SerializeField]
        private float _stoppingDistance = 0.35f;

        [SerializeField]
        private float _waypointReachDistance = 0.45f;

        private readonly List<PathWaypoint> _waypoints = new();
        private int _waypointIndex;
        private PathRequestHandle _activeHandle;
        private Vector3 _destination;
        private bool _isNavigating;
        private bool _hasDestination;
        private float3 _currentSurfaceNormal = new(0f, 1f, 0f);

        public PathfindingHost Host
        {
            get => _host;
            set => _host = value;
        }

        public CharacterMotor Motor
        {
            get => _motor;
            set => _motor = value;
        }

        public bool IsNavigating => _isNavigating;
        public float3 CurrentSurfaceNormal => _currentSurfaceNormal;
        public int RemainingWaypointCount => _isNavigating ? Mathf.Max(0, _waypoints.Count - _waypointIndex) : 0;

        public event Action<bool> NavigatingChanged;

        public void SetDestination(Vector3 worldDestination)
        {
            if (_host == null)
            {
                return;
            }

            _destination = worldDestination;
            _hasDestination = true;
            RequestPathToDestination();
        }

        public void Stop()
        {
            CancelActiveRequest();
            _hasDestination = false;
            _waypoints.Clear();
            _waypointIndex = 0;
            if (_motor != null)
            {
                _motor.MoveWorld(Vector3.zero);
            }

            SetNavigating(false);
        }

        private void OnEnable()
        {
            if (_host != null && _host.HasWorld)
            {
                Subscribe(_host.World);
            }
        }

        private void OnDisable()
        {
            if (_host != null && _host.HasWorld)
            {
                Unsubscribe(_host.World);
            }

            Stop();
        }

        private void Update()
        {
            if (!_isNavigating || _motor == null || _waypoints.Count == 0)
            {
                return;
            }

            var currentPos = _motor.Position;
            while (_waypointIndex < _waypoints.Count)
            {
                var wp = _waypoints[_waypointIndex];
                var target = (Vector3)wp.Position;
                var delta = target - currentPos;
                var planar = new Vector3(delta.x, 0f, delta.z);
                var reach = _waypointIndex == _waypoints.Count - 1 ? _stoppingDistance : _waypointReachDistance;

                if (planar.magnitude <= reach)
                {
                    _currentSurfaceNormal = wp.SurfaceNormal;
                    _waypointIndex++;
                    continue;
                }

                _currentSurfaceNormal = wp.SurfaceNormal;
                _motor.MoveWorld(planar.normalized);
                return;
            }

            _motor.MoveWorld(Vector3.zero);
            _hasDestination = false;
            SetNavigating(false);
        }

        private void RequestPathToDestination()
        {
            if (_host == null)
            {
                return;
            }

            var world = _host.World;
            Subscribe(world);
            CancelActiveRequest();

            var profile = _profileAsset != null ? _profileAsset.ToProfile() : AgentProfile.CreateGround();
            var start = _motor != null ? (float3)_motor.Position : (float3)transform.position;
            _activeHandle = world.RequestPath(start, _destination, in profile);
            SetNavigating(true);
        }

        private void OnPathCompleted(PathCompletedEventArgs args)
        {
            if (args.Handle != _activeHandle || _host == null || !_host.HasWorld)
            {
                return;
            }

            _waypoints.Clear();
            _waypointIndex = 0;

            if (args.Status == PathStatus.Complete && _host.World.TryGetResult(args.Handle, out var view) && view.Count > 0)
            {
                for (var i = 0; i < view.Count; i++)
                {
                    _waypoints.Add(view.Waypoints[i]);
                }
            }
            else
            {
                if (_motor != null)
                {
                    _motor.MoveWorld(Vector3.zero);
                }

                SetNavigating(false);
            }
        }

        private void OnPathInvalidated(PathInvalidatedEventArgs args)
        {
            if (args.Handle == _activeHandle && _hasDestination)
            {
                RequestPathToDestination();
            }
        }

        private void CancelActiveRequest()
        {
            if (_activeHandle.IsValid && _host != null && _host.HasWorld)
            {
                _host.World.CancelRequest(_activeHandle);
            }

            _activeHandle = PathRequestHandle.Invalid;
        }

        private void Subscribe(PathfindingWorld world)
        {
            world.PathCompleted -= OnPathCompleted;
            world.PathCompleted += OnPathCompleted;
            world.PathInvalidated -= OnPathInvalidated;
            world.PathInvalidated += OnPathInvalidated;
        }

        private void Unsubscribe(PathfindingWorld world)
        {
            world.PathCompleted -= OnPathCompleted;
            world.PathInvalidated -= OnPathInvalidated;
        }

        private void SetNavigating(bool value)
        {
            if (_isNavigating == value)
            {
                return;
            }

            _isNavigating = value;
            NavigatingChanged?.Invoke(_isNavigating);
        }
    }
}
