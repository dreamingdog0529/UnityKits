using System;
using Godot;

namespace UnityKits.Pathfinding.Godot
{
    /// <summary>
    /// <see cref="Node3D"/> の位置・回転を <see cref="IPathfindingWorld"/> の動的障害物へ同期する Godot ノード。
    /// </summary>
    public sealed partial class GodotPathfindingObstacleNode : Node3D
    {
        private const float DefaultMoveThreshold = 0.01f;
        private const float RotationDotThreshold = 0.9999f;

        private IPathfindingWorld? _world;
        private ObstacleHandle _handle = ObstacleHandle.Invalid;
        private ObstacleShape _shape = ObstacleShape.Box;
        private Vector3 _halfExtents = new(0.5f, 0.5f, 0.5f);
        private float _radius = 0.5f;
        private float _height = 1.0f;
        private byte _areaId;
        private bool _isBlocking = true;
        private float _moveThreshold = DefaultMoveThreshold;
        private Vector3 _lastPosition;
        private Quaternion _lastRotation = Quaternion.Identity;
        private bool _descriptorDirty;

        /// <summary>既定設定で <see cref="GodotPathfindingObstacleNode"/> を初期化する。</summary>
        public GodotPathfindingObstacleNode()
        {
            SetProcess(false);
        }

        /// <summary>現在登録中の障害物ハンドル。</summary>
        public ObstacleHandle Handle => _handle;

        /// <summary><see cref="IPathfindingWorld"/> へ登録済みかどうか。</summary>
        public bool IsBound => _world is not null && _handle.IsValid;

        /// <summary>障害物形状。</summary>
        public ObstacleShape Shape
        {
            get => _shape;
            set
            {
                _shape = value;
                _descriptorDirty = true;
            }
        }

        /// <summary><see cref="ObstacleShape.Box"/> 時の半径サイズ。</summary>
        public Vector3 HalfExtents
        {
            get => _halfExtents;
            set
            {
                _halfExtents = value;
                _descriptorDirty = true;
            }
        }

        /// <summary><see cref="ObstacleShape.Sphere"/> / <see cref="ObstacleShape.Capsule"/> 時の半径。</summary>
        public float Radius
        {
            get => _radius;
            set
            {
                _radius = value;
                _descriptorDirty = true;
            }
        }

        /// <summary><see cref="ObstacleShape.Capsule"/> 時の高さ。</summary>
        public float Height
        {
            get => _height;
            set
            {
                _height = value;
                _descriptorDirty = true;
            }
        }

        /// <summary>障害物に割り当てるエリア ID。</summary>
        public byte AreaId
        {
            get => _areaId;
            set
            {
                _areaId = value;
                _descriptorDirty = true;
            }
        }

        /// <summary>通行阻害として有効かどうか。</summary>
        public bool IsBlocking
        {
            get => _isBlocking;
            set
            {
                _isBlocking = value;
                _descriptorDirty = true;
            }
        }

        /// <summary>再同期を発火する位置変化の最小距離。</summary>
        public float MoveThreshold
        {
            get => _moveThreshold;
            set => _moveThreshold = float.IsFinite(value) && value >= 0f ? value : DefaultMoveThreshold;
        }

        /// <summary>指定した <see cref="IPathfindingWorld"/> へこの障害物を登録する。</summary>
        public void Bind(IPathfindingWorld world)
        {
            ArgumentNullException.ThrowIfNull(world);
            ObjectDisposedException.ThrowIf(!GodotObject.IsInstanceValid(this) || IsQueuedForDeletion(), this);

            if (ReferenceEquals(_world, world) && _handle.IsValid)
            {
                return;
            }

            Unbind();

            var position = ResolveWorldPosition();
            var rotation = ResolveWorldRotation();
            var descriptor = BuildDescriptor(position, rotation);
            _handle = world.AddObstacle(in descriptor);
            _world = world;
            _lastPosition = position;
            _lastRotation = rotation;
            _descriptorDirty = false;
            UpdateProcessState();
        }

        /// <summary><see cref="IPathfindingWorld"/> からこの障害物を解除する。</summary>
        public void Unbind()
        {
            var world = _world;
            var handle = _handle;
            _world = null;
            _handle = ObstacleHandle.Invalid;
            _descriptorDirty = false;
            UpdateProcessState();

            if (world is not null && handle.IsValid)
            {
                try
                {
                    world.RemoveObstacle(handle);
                }
                catch (ObjectDisposedException)
                {
                    // ワールド側が先に解放済みの場合は無害なクリーンアップとして扱う。
                }
            }
        }

        /// <summary>現在の姿勢と設定を即時 <see cref="IPathfindingWorld"/> へ同期する。</summary>
        public void SyncNow()
        {
            if (_world is null || !_handle.IsValid)
            {
                return;
            }

            SyncCore(ResolveWorldPosition(), ResolveWorldRotation());
        }

        /// <inheritdoc />
        public override void _EnterTree()
        {
            if (IsBound)
            {
                _descriptorDirty = true;
            }

            UpdateProcessState();
        }

        /// <inheritdoc />
        public override void _Ready() => UpdateProcessState();

        /// <inheritdoc />
        public override void _Process(double delta)
        {
            if (_world is null || !_handle.IsValid)
            {
                return;
            }

            var position = ResolveWorldPosition();
            if (!float.IsFinite(position.X) || !float.IsFinite(position.Y) || !float.IsFinite(position.Z))
            {
                return;
            }

            var rotation = ResolveWorldRotation();
            var moved = position.DistanceSquaredTo(_lastPosition) > _moveThreshold * _moveThreshold;
            var rotated = MathF.Abs(rotation.Dot(_lastRotation)) < RotationDotThreshold;

            if (_descriptorDirty || moved || rotated)
            {
                SyncCore(position, rotation);
            }
        }

        /// <inheritdoc />
        public override void _Notification(int what)
        {
            if (what == NotificationPredelete)
            {
                Unbind();
            }
        }

        private void SyncCore(Vector3 position, Quaternion rotation)
        {
            var descriptor = BuildDescriptor(position, rotation);
            try
            {
                _world!.UpdateObstacle(_handle, in descriptor);
                _lastPosition = position;
                _lastRotation = rotation;
                _descriptorDirty = false;
            }
            catch (ObjectDisposedException)
            {
                Unbind();
            }
        }

        private void UpdateProcessState()
        {
            if (GodotObject.IsInstanceValid(this) && !IsQueuedForDeletion())
            {
                SetProcess(IsBound);
            }
        }

        private Vector3 ResolveWorldPosition() => IsInsideTree() ? GlobalPosition : Position;

        private Quaternion ResolveWorldRotation()
        {
            var basis = IsInsideTree() ? GlobalBasis : Basis;
            var det = basis.Determinant();
            if (!float.IsFinite(det) || MathF.Abs(det) <= 1e-6f)
            {
                return _lastRotation;
            }

            var q = basis.GetRotationQuaternion();
            return float.IsFinite(q.X) && float.IsFinite(q.Y) && float.IsFinite(q.Z) && float.IsFinite(q.W)
                ? q
                : _lastRotation;
        }

        private ObstacleDescriptor BuildDescriptor(Vector3 position, Quaternion rotation) =>
            new(
                _shape,
                position.ToNavVec3(),
                rotation.ToNavQuat(),
                _halfExtents.ToNavVec3(),
                _radius,
                _height,
                _areaId,
                _isBlocking
            );
    }
}
