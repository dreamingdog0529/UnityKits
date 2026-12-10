using System;
using Godot;

namespace UnityKits.Pathfinding.Godot
{
    /// <summary>
    /// <see cref="Node._Process(double)"/> で <see cref="IPathfindingWorld.Tick"/>、
    /// <see cref="Node._PhysicsProcess(double)"/> で <see cref="IPathfindingWorld.StepAvoidance"/> を駆動する Godot ノード。
    /// </summary>
    public sealed partial class GodotPathfindingHostNode : Node
    {
        /// <summary>1 物理フレームあたりに許容する既定の最大経過時間（秒）。</summary>
        public const float DefaultMaxDeltaTime = 0.1f;

        private const float MinDeltaTime = 0f;

        private IPathfindingWorld? _world;
        private bool _disposeWorldOnPredelete;
        private bool _isPredeleting;
        private bool _autoTick = true;
        private float _maxDeltaTime = DefaultMaxDeltaTime;

        /// <summary>既定設定で <see cref="GodotPathfindingHostNode"/> を初期化する。</summary>
        public GodotPathfindingHostNode()
        {
            SetProcess(false);
            SetPhysicsProcess(false);
        }

        internal event Action? Predeleting;

        internal event Action? WorldDisposed;

        internal event Action? Detached;

        /// <summary>現在接続されている <see cref="IPathfindingWorld"/>。</summary>
        public IPathfindingWorld? World => _world;

        /// <summary><see cref="World"/> が接続済みかどうか。</summary>
        public bool HasWorld => _world is not null;

        /// <summary>自動駆動が有効かどうか。</summary>
        public bool AutoTick
        {
            get => _autoTick;
            set
            {
                _autoTick = value;
                UpdateProcessingState();
            }
        }

        /// <summary>1 物理フレームあたりに <see cref="IPathfindingWorld.StepAvoidance"/> へ渡す最大経過時間（秒）。</summary>
        public float MaxDeltaTime
        {
            get => _maxDeltaTime;
            set
            {
                ValidateMaxDeltaTime(value, nameof(value));
                _maxDeltaTime = value;
            }
        }

        /// <summary>指定した <see cref="IPathfindingWorld"/> をこのノードへ接続する。</summary>
        public void Attach(IPathfindingWorld world, bool disposeWorldOnPredelete = false)
        {
            ArgumentNullException.ThrowIfNull(world);
            ObjectDisposedException.ThrowIf(
                _isPredeleting || !GodotObject.IsInstanceValid(this) || IsQueuedForDeletion(),
                this
            );
            ObjectDisposedException.ThrowIf(world is GodotPathfindingWorld { IsDisposed: true }, world);

            if (_world is not null)
            {
                throw new InvalidOperationException(
                    "A pathfinding world is already attached to this GodotPathfindingHostNode."
                );
            }

            _world = world;
            _disposeWorldOnPredelete = disposeWorldOnPredelete;
            UpdateProcessingState();
        }

        /// <summary>接続中の <see cref="IPathfindingWorld"/> を切り離す。</summary>
        public void Detach()
        {
            var hadWorld = _world is not null;
            _world = null;
            _disposeWorldOnPredelete = false;
            UpdateProcessingState();

            if (hadWorld)
            {
                Detached?.Invoke();
            }
        }

        /// <inheritdoc />
        public override void _EnterTree() => UpdateProcessingState();

        /// <inheritdoc />
        public override void _Ready() => UpdateProcessingState();

        /// <inheritdoc />
        public override void _Process(double delta)
        {
            var world = _world;
            if (!_autoTick || world is null)
            {
                return;
            }

            if (world is GodotPathfindingWorld { IsDisposed: true })
            {
                HandleExternalWorldDisposed();
                return;
            }

            try
            {
                world.Tick();
            }
            catch (ObjectDisposedException) when (world is GodotPathfindingWorld { IsDisposed: true })
            {
                HandleExternalWorldDisposed();
            }
            catch (Exception ex)
            {
                GD.PushError($"[UnityKits.Pathfinding.Godot] IPathfindingWorld.Tick failed: {ex}");
            }
        }

        /// <inheritdoc />
        public override void _PhysicsProcess(double delta)
        {
            var world = _world;
            if (!_autoTick || world is null)
            {
                return;
            }

            if (world is GodotPathfindingWorld { IsDisposed: true })
            {
                HandleExternalWorldDisposed();
                return;
            }

            try
            {
                if (world.Avoidance.ActiveAgentCount > 0)
                {
                    var clampedDelta = SanitizeDelta((float)delta, _maxDeltaTime);
                    world.StepAvoidance(clampedDelta);
                }
            }
            catch (ObjectDisposedException) when (world is GodotPathfindingWorld { IsDisposed: true })
            {
                HandleExternalWorldDisposed();
            }
            catch (Exception ex)
            {
                GD.PushError($"[UnityKits.Pathfinding.Godot] IPathfindingWorld.StepAvoidance failed: {ex}");
            }
        }

        /// <inheritdoc />
        public override void _Notification(int what)
        {
            // _ExitTree ではなく破棄確定時のみ解除することで、一時的なシーンツリー再配置での接続消失を防ぐ。
            if (what == NotificationPredelete)
            {
                _isPredeleting = true;
                var worldToDispose = _disposeWorldOnPredelete ? _world : null;
                var predeleteHandler = Predeleting;
                Predeleting = null;
                WorldDisposed = null;
                Detached = null;
                _world = null;
                _disposeWorldOnPredelete = false;

                // ハンドル側の静的登録解除と破棄済みマークを先に完了させ、world.Dispose() 経由の再入を防ぐ。
                if (predeleteHandler is not null)
                {
                    try
                    {
                        predeleteHandler();
                    }
                    catch (Exception ex)
                    {
                        GD.PushError(
                            $"[UnityKits.Pathfinding.Godot] GodotPathfindingHostNode predelete handler failed: {ex}"
                        );
                    }
                }

                if (worldToDispose is not null)
                {
                    try
                    {
                        worldToDispose.Dispose();
                    }
                    catch (Exception ex)
                    {
                        GD.PushError($"[UnityKits.Pathfinding.Godot] World dispose on predelete failed: {ex}");
                    }
                }
            }
        }

        internal static float SanitizeDelta(float rawDelta, float maxDeltaTime)
        {
            if (!float.IsFinite(rawDelta) || rawDelta <= MinDeltaTime)
            {
                return MinDeltaTime;
            }

            return rawDelta > maxDeltaTime ? maxDeltaTime : rawDelta;
        }

        internal static void ValidateMaxDeltaTime(float maxDeltaTime, string paramName)
        {
            if (!float.IsFinite(maxDeltaTime) || maxDeltaTime <= MinDeltaTime)
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    maxDeltaTime,
                    "Max delta time must be a positive finite number."
                );
            }
        }

        private void HandleExternalWorldDisposed()
        {
            _world = null;
            _disposeWorldOnPredelete = false;
            UpdateProcessingState();
            WorldDisposed?.Invoke();
        }

        private void UpdateProcessingState()
        {
            if (GodotObject.IsInstanceValid(this) && !IsQueuedForDeletion())
            {
                var active = _autoTick && _world is not null;
                SetProcess(active);
                SetPhysicsProcess(active);
            }
        }
    }
}
