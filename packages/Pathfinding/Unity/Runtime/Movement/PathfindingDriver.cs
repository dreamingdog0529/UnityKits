using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityKits.Movement;
using UnityKits.Pathfinding.AStar;

namespace UnityKits.Pathfinding.Movement
{
    public sealed class PathfindingDriver : MonoBehaviour
    {
        private const float DefaultVoxelSize = 0.5f;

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

        [SerializeField]
        private float _offPathDistance = 1.5f;

        [SerializeField]
        private bool _useAvoidance = true;

        [SerializeField]
        private byte _avoidancePriority = AvoidanceAgentDescriptor.DefaultPriority;

        [SerializeField]
        private float _avoidanceTimeHorizon = 1.5f;

        [SerializeField]
        private float _avoidanceNeighborDistance = 4.0f;

        private readonly List<PathWaypoint> _waypoints = new();
        private int _waypointIndex;
        private PathRequestHandle _activeHandle;
        private AvoidanceAgentHandle _avoidanceHandle;
        private Vector3 _destination;
        private bool _isNavigating;
        private bool _hasDestination;
        private float3 _currentSurfaceNormal = new(0f, 1f, 0f);
        private float3 _desiredSafeVelocity;
        private AgentProfile _activeProfile;
        private bool _hasCustomProfile;
        private bool _subscribed;
        private PathfindingWorld _subscribedWorld;
        private bool _hasPendingRequest;

        public PathfindingHost Host
        {
            get => _host;
            set
            {
                if (ReferenceEquals(_host, value))
                {
                    return;
                }

                if (_host != null && _host.HasWorld)
                {
                    ReleaseActiveHandle();
                    Unsubscribe(_host.World);
                    UnregisterAvoidance();
                }
                else
                {
                    Unsubscribe(_subscribedWorld);
                    _activeHandle = PathRequestHandle.Invalid;
                    _avoidanceHandle = AvoidanceAgentHandle.Invalid;
                }

                _host = value;

                if (isActiveAndEnabled && _host != null && _host.HasWorld)
                {
                    Subscribe(_host.World);
                    EnsureAvoidanceRegistered();
                }
            }
        }

        public CharacterMotor Motor
        {
            get => _motor;
            set => _motor = value;
        }

        public bool UseAvoidance
        {
            get => _useAvoidance;
            set
            {
                if (_useAvoidance == value)
                {
                    return;
                }

                _useAvoidance = value;
                if (!_useAvoidance)
                {
                    UnregisterAvoidance();
                }
                else if (isActiveAndEnabled && _host != null && _host.HasWorld)
                {
                    EnsureAvoidanceRegistered();
                }
            }
        }

        public byte AvoidancePriority
        {
            get => _avoidancePriority;
            set => _avoidancePriority = (byte)Mathf.Clamp(value, 0, 99);
        }

        public float OffPathDistance
        {
            get => _offPathDistance;
            set => _offPathDistance = Mathf.Max(0f, value);
        }

        public bool IsNavigating => _isNavigating;
        public float3 CurrentSurfaceNormal => _currentSurfaceNormal;
        public float3 DesiredSafeVelocity => _desiredSafeVelocity;
        public int RemainingWaypointCount => _isNavigating ? Mathf.Max(0, _waypoints.Count - _waypointIndex) : 0;

        public float RemainingDistance
        {
            get
            {
                if (!_isNavigating || _motor == null || _waypointIndex >= _waypoints.Count)
                {
                    return 0f;
                }

                var pos = (float3)_motor.Position;
                var total = math.length(
                    new float2(
                        _waypoints[_waypointIndex].Position.X - pos.x,
                        _waypoints[_waypointIndex].Position.Z - pos.z
                    )
                );
                for (var i = _waypointIndex; i < _waypoints.Count - 1; i++)
                {
                    var a = _waypoints[i].Position;
                    var b = _waypoints[i + 1].Position;
                    total += math.length(new float2(b.X - a.X, b.Z - a.Z));
                }

                return total;
            }
        }

        public event Action<bool> NavigatingChanged;

        public void SetProfile(in AgentProfile profile)
        {
            _activeProfile = profile;
            _hasCustomProfile = true;
        }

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
            _desiredSafeVelocity = float3.zero;
            if (_motor != null)
            {
                _motor.MoveWorld(Vector3.zero);
            }

            SyncAvoidanceState(float3.zero);
            SetNavigating(false);
        }

        private void OnEnable()
        {
            if (_host != null && _host.HasWorld)
            {
                Subscribe(_host.World);
                EnsureAvoidanceRegistered();
            }
        }

        private void OnDisable()
        {
            ReleaseActiveHandle();
            if (_host != null && _host.HasWorld)
            {
                Unsubscribe(_host.World);
                UnregisterAvoidance();
            }
            else
            {
                Unsubscribe(_subscribedWorld);
                _avoidanceHandle = AvoidanceAgentHandle.Invalid;
            }

            Stop();
        }

        private void FixedUpdate()
        {
            if (_motor == null)
            {
                return;
            }

            if (!_isNavigating || _waypoints.Count == 0)
            {
                _desiredSafeVelocity = float3.zero;
                SyncAvoidanceState(float3.zero);
                return;
            }

            var currentPos = _motor.Position;
            var maxSpeed = Mathf.Max(0.01f, _motor.Settings.Locomotion.MaxSpeed);

            while (_waypointIndex < _waypoints.Count)
            {
                var wp = _waypoints[_waypointIndex];
                var target = wp.Position.ToVector3();
                var delta = target - currentPos;
                var planar = new Vector3(delta.x, 0f, delta.z);
                var dist = planar.magnitude;
                var isLast = _waypointIndex == _waypoints.Count - 1;
                var reach = isLast ? _stoppingDistance : _waypointReachDistance;

                if (dist <= reach)
                {
                    _currentSurfaceNormal = wp.SurfaceNormal.ToFloat3();
                    _waypointIndex++;
                    continue;
                }

                if (
                    !_hasPendingRequest
                    && _offPathDistance > 0f
                    && _waypointIndex > 0
                    && ComputeOffPathDistance(currentPos) > _offPathDistance
                )
                {
                    RequestPathToDestination();
                }

                _currentSurfaceNormal = wp.SurfaceNormal.ToFloat3();
                var speed = maxSpeed;
                if (isLast && dist < reach * 2f)
                {
                    speed = maxSpeed * Mathf.Clamp01(dist / Mathf.Max(0.05f, reach * 2f));
                }

                var prefVel = (float3)(planar / dist) * speed;
                float3 safeVel;
                if (_useAvoidance && _host != null && _host.HasWorld)
                {
                    EnsureAvoidanceRegistered();
                    SyncAvoidanceState(prefVel);
                    safeVel = _host.World.Avoidance.TryGetSafeVelocity(_avoidanceHandle, out var avoided)
                        ? avoided
                        : prefVel;
                }
                else
                {
                    safeVel = prefVel;
                }

                _desiredSafeVelocity = safeVel;
                var inputDir = new Vector3(safeVel.x / maxSpeed, 0f, safeVel.z / maxSpeed);
                _motor.MoveWorld(Vector3.ClampMagnitude(inputDir, 1f));
                return;
            }

            ReleaseActiveHandle();
            _motor.MoveWorld(Vector3.zero);
            _desiredSafeVelocity = float3.zero;
            SyncAvoidanceState(float3.zero);
            _hasDestination = false;
            SetNavigating(false);
        }

        private float ComputeOffPathDistance(Vector3 currentPos)
        {
            var from = _waypoints[_waypointIndex - 1].Position.ToVector3();
            var to = _waypoints[_waypointIndex].Position.ToVector3();
            var seg = new Vector3(to.x - from.x, 0f, to.z - from.z);
            var segLenSq = seg.sqrMagnitude;
            if (segLenSq <= 1e-4f)
            {
                return Vector2.Distance(new Vector2(currentPos.x, currentPos.z), new Vector2(to.x, to.z));
            }

            var toPos = new Vector3(currentPos.x - from.x, 0f, currentPos.z - from.z);
            var t = Mathf.Clamp01(Vector3.Dot(toPos, seg) / segLenSq);
            var closest = from + seg * t;
            return Vector2.Distance(new Vector2(currentPos.x, currentPos.z), new Vector2(closest.x, closest.z));
        }

        // Ground avoidance evaluates static boundaries at the voxel containing self.Position;
        // anchor near the walkable voxel center above the feet (half a voxel up) rather than the capsule center.
        private float ResolveFootAnchorElevation()
        {
            var world = _host != null && _host.HasWorld ? _host.World : _subscribedWorld;
            var voxelSize =
                world != null
                    ? world.VoxelSize
                    : (_host != null && _host.VolumeAsset != null ? _host.VolumeAsset.VoxelSize : DefaultVoxelSize);
            return math.isfinite(voxelSize) && voxelSize > 0f ? voxelSize * 0.5f : DefaultVoxelSize * 0.5f;
        }

        private float3 ResolveNavigationPosition()
        {
            if (_motor == null)
            {
                return (float3)transform.position;
            }

            var pos = (float3)_motor.Position;
            if (ResolveProfile().Mode != LocomotionMode.Ground)
            {
                return pos;
            }

            var currentHeight = _motor.CurrentHeight;
            if (!math.isfinite(currentHeight) || currentHeight <= 0f)
            {
                currentHeight = _motor.Settings.Height;
            }

            var halfHeight = currentHeight * 0.5f;
            if (!math.isfinite(halfHeight) || halfHeight <= 0f)
            {
                return pos;
            }

            var footOffset = math.max(0f, halfHeight - ResolveFootAnchorElevation());
            return new float3(pos.x, pos.y - footOffset, pos.z);
        }

        private void EnsureAvoidanceRegistered()
        {
            if (!_useAvoidance || _avoidanceHandle.IsValid || _host == null || !_host.HasWorld)
            {
                return;
            }

            var profile = ResolveProfile();
            var pos = ResolveNavigationPosition();
            var vel = _motor != null ? (float3)_motor.Velocity : float3.zero;
            var radius = _motor != null ? Mathf.Max(0.1f, _motor.Settings.Radius) : profile.Radius;
            var height = _motor != null ? Mathf.Max(0.2f, _motor.Settings.Height) : profile.Height;
            var maxSpeed = _motor != null ? Mathf.Max(0.1f, _motor.Settings.Locomotion.MaxSpeed) : 5f;

            var desc = new AvoidanceAgentDescriptor(
                pos.ToNavVec3(),
                vel.ToNavVec3(),
                NavVec3.Zero,
                radius,
                height,
                maxSpeed,
                _avoidanceTimeHorizon,
                _avoidanceNeighborDistance,
                12,
                _avoidancePriority,
                AvoidanceAgentDescriptor.AllLayersMask,
                profile.AreaMask,
                profile.Mode,
                _currentSurfaceNormal.ToNavVec3()
            );
            _avoidanceHandle = _host.World.Avoidance.AddAgent(in desc);
        }

        private void SyncAvoidanceState(float3 preferredVelocity)
        {
            if (!_avoidanceHandle.IsValid || _host == null || !_host.HasWorld)
            {
                return;
            }

            var pos = ResolveNavigationPosition();
            var vel = _motor != null ? (float3)_motor.Velocity : float3.zero;
            _host.World.Avoidance.UpdateAgentState(
                _avoidanceHandle,
                pos,
                vel,
                preferredVelocity,
                _currentSurfaceNormal
            );
        }

        private void UnregisterAvoidance()
        {
            if (_avoidanceHandle.IsValid && _host != null && _host.HasWorld)
            {
                _host.World.Avoidance.RemoveAgent(_avoidanceHandle);
            }

            _avoidanceHandle = AvoidanceAgentHandle.Invalid;
        }

        private AgentProfile ResolveProfile() =>
            _hasCustomProfile
                ? _activeProfile
                : (_profileAsset != null ? _profileAsset.ToProfile() : AgentProfile.Ground());

        private void RequestPathToDestination()
        {
            if (_host == null)
            {
                return;
            }

            var world = _host.World;
            Subscribe(world);
            EnsureAvoidanceRegistered();
            CancelActiveRequest();

            var profile = ResolveProfile();
            var start = ResolveNavigationPosition();
            _activeHandle = world.RequestPath(start, _destination, in profile);
            _hasPendingRequest = true;
            SetNavigating(true);
        }

        private void OnPathCompleted(PathCompletedEventArgs args)
        {
            if (args.Handle != _activeHandle || _host == null || !_host.HasWorld)
            {
                return;
            }

            _hasPendingRequest = false;
            _waypoints.Clear();
            _waypointIndex = 0;

            var isReachable = args.Status == PathStatus.Complete || args.Status == PathStatus.Partial;
            if (isReachable && _host.World.TryGetResult(args.Handle, out var view) && view.Count > 0)
            {
                for (var i = 0; i < view.Count; i++)
                {
                    _waypoints.Add(view.Waypoints[i]);
                }
            }
            else
            {
                ReleaseActiveHandle();
                if (_motor != null)
                {
                    _motor.MoveWorld(Vector3.zero);
                }

                _hasDestination = false;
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
                _host.World.ReleaseHandle(_activeHandle);
            }

            _activeHandle = PathRequestHandle.Invalid;
            _hasPendingRequest = false;
        }

        private void ReleaseActiveHandle()
        {
            if (_activeHandle.IsValid && _host != null && _host.HasWorld)
            {
                _host.World.ReleaseHandle(_activeHandle);
            }

            _activeHandle = PathRequestHandle.Invalid;
            _hasPendingRequest = false;
        }

        private void Subscribe(PathfindingWorld world)
        {
            if (world == null)
            {
                return;
            }

            if (_subscribed && ReferenceEquals(_subscribedWorld, world))
            {
                return;
            }

            if (_subscribed && _subscribedWorld != null)
            {
                Unsubscribe(_subscribedWorld);
            }

            world.PathCompleted += OnPathCompleted;
            world.PathInvalidated += OnPathInvalidated;
            _subscribedWorld = world;
            _subscribed = true;
        }

        private void Unsubscribe(PathfindingWorld world)
        {
            if (!_subscribed)
            {
                return;
            }

            var target = world ?? _subscribedWorld;
            if (target != null)
            {
                target.PathCompleted -= OnPathCompleted;
                target.PathInvalidated -= OnPathInvalidated;
            }

            _subscribedWorld = null;
            _subscribed = false;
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
