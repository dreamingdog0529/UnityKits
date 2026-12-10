using System;
using Godot;
using UnityKits.Tween.Internal;

namespace UnityKits.Tween
{
    /// <summary>
    /// Godot の <see cref="Node._Process(double)"/> および <see cref="Node._PhysicsProcess(double)"/> から
    /// <see cref="TweenRunner"/> を駆動する <see cref="Node"/>。
    /// アクティブなトゥイーンが 0 件の間は自動的にフレーム更新を停止し、開始時に復帰する。
    /// </summary>
    public sealed partial class GodotTweenDriverNode : Node
    {
        /// <summary>
        /// 1 フレームあたりに許容する経過時間の既定上限（秒）。
        /// </summary>
        public const float DefaultMaxDeltaTime = 0.25f;

        private static readonly Action<Exception> _defaultUnhandledExceptionHandler = static ex =>
            GD.PushError($"UnityKits.Tween.Godot: Unhandled exception in tween callback: {ex}");

        private TweenRunner? _runner;
        private float _maxDeltaTime = DefaultMaxDeltaTime;
        private bool _isPredeleting;

        /// <summary>
        /// このノードが <c>NotificationPredelete</c> により破棄される直前に発火する。
        /// </summary>
        internal event Action? Predeleting;

        /// <summary>
        /// 接続中の <see cref="TweenRunner"/> が破棄済みであることを検知したときに発火する。
        /// </summary>
        internal event Action? RunnerDisposed;

        /// <summary>
        /// 1 フレームあたりに許容する経過時間の上限（秒）。
        /// </summary>
        public float MaxDeltaTime
        {
            get => _maxDeltaTime;
            set
            {
                if (float.IsNaN(value) || float.IsInfinity(value) || value <= 0f)
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(value),
                        value,
                        "MaxDeltaTime must be a finite positive number."
                    );
                }

                _maxDeltaTime = value;
            }
        }

        /// <summary>
        /// <see cref="GodotTweenDriverNode"/> を初期化し、接続待機状態にする。
        /// </summary>
        public GodotTweenDriverNode()
        {
            SetProcess(false);
            SetPhysicsProcess(false);
        }

        /// <summary>
        /// ツリー参加時にアクティブ状態へ同期する（Godot が既定で処理を有効化する挙動を抑制）。
        /// </summary>
        public override void _EnterTree()
        {
            UpdateProcessState();
        }

        /// <summary>
        /// 初回準備完了時にアクティブ状態へ同期する。
        /// </summary>
        public override void _Ready()
        {
            UpdateProcessState();
        }

        /// <summary>
        /// 指定した <see cref="TweenRunner"/> をこのドライバノードへ接続する。
        /// </summary>
        /// <param name="runner">毎フレーム駆動するランナー。</param>
        public void Attach(TweenRunner runner)
        {
            ArgumentNullException.ThrowIfNull(runner);
            ObjectDisposedException.ThrowIf(
                _isPredeleting || !GodotObject.IsInstanceValid(this) || IsQueuedForDeletion(),
                this
            );
            ObjectDisposedException.ThrowIf(runner.IsDisposed, runner);

            if (_runner is not null && !ReferenceEquals(_runner, runner))
            {
                throw new InvalidOperationException("GodotTweenDriverNode is already attached to another TweenRunner.");
            }

            if (ReferenceEquals(_runner, runner))
            {
                UpdateProcessState();
                return;
            }

            TweenRunner.UnhandledException ??= _defaultUnhandledExceptionHandler;
            runner.TargetAlivePredicate ??= GodotTweenBindingHelper.IsTargetAliveObject;
            runner.OnTweenStarted += OnRunnerTweenStarted;

            _runner = runner;
            UpdateProcessState();
        }

        /// <summary>
        /// 接続中の <see cref="TweenRunner"/> を解除する。
        /// </summary>
        public void Detach()
        {
            var runner = _runner;
            _runner = null;
            if (runner is not null)
            {
                runner.OnTweenStarted -= OnRunnerTweenStarted;
            }

            UpdateProcessState();
        }

        /// <summary>
        /// Godot の通常フレーム更新から <see cref="TweenUpdateTiming.Update"/> を進める。
        /// </summary>
        /// <param name="delta">前フレームからの経過時間（秒）。</param>
        public override void _Process(double delta)
        {
            StepRunner(delta, TweenUpdateTiming.Update);
        }

        /// <summary>
        /// Godot の物理フレーム更新から <see cref="TweenUpdateTiming.FixedUpdate"/> を進める。
        /// </summary>
        /// <param name="delta">物理ステップの経過時間（秒）。</param>
        public override void _PhysicsProcess(double delta)
        {
            StepRunner(delta, TweenUpdateTiming.FixedUpdate);
        }

        /// <summary>
        /// オブジェクト破棄通知（<c>NotificationPredelete</c>）時のみ接続を解放する。
        /// ノードの再配置で発火する <c>_ExitTree</c> では接続を維持する。
        /// </summary>
        /// <param name="what">Godot の通知コード。</param>
        public override void _Notification(int what)
        {
            if (what != NotificationPredelete)
            {
                return;
            }

            _isPredeleting = true;
            var runner = _runner;
            _runner = null;
            if (runner is not null)
            {
                runner.OnTweenStarted -= OnRunnerTweenStarted;
            }

            var handler = Predeleting;
            Predeleting = null;
            RunnerDisposed = null;
            if (handler is not null)
            {
                try
                {
                    handler.Invoke();
                }
                catch (Exception ex)
                {
                    GD.PushError($"UnityKits.Tween.Godot: GodotTweenDriverNode Predeleting handler failed: {ex}");
                }
            }
        }

        private void StepRunner(double delta, TweenUpdateTiming timing)
        {
            var runner = _runner;
            if (runner is null)
            {
                UpdateProcessState();
                return;
            }

            if (runner.IsDisposed)
            {
                Detach();
                var disposedHandler = RunnerDisposed;
                RunnerDisposed = null;
                disposedHandler?.Invoke();
                return;
            }

            var scaledDt = SanitizeDelta(delta);
            var timeScale = Engine.TimeScale;
            var unscaledDt = timeScale > 0d ? SanitizeDelta(delta / timeScale) : 0f;

            try
            {
                runner.Tick(scaledDt, unscaledDt, timing);
            }
            catch (Exception ex)
            {
                GD.PushError($"UnityKits.Tween.Godot: TweenRunner.Tick failed: {ex}");
            }

            if (runner.IsDisposed)
            {
                Detach();
                var disposedHandler = RunnerDisposed;
                RunnerDisposed = null;
                disposedHandler?.Invoke();
                return;
            }

            if (runner.ActiveCount == 0)
            {
                UpdateProcessState();
            }
        }

        private void OnRunnerTweenStarted()
        {
            UpdateProcessState();
        }

        /// <summary>
        /// 負値・NaN・無限大を 0 に丸め、<see cref="MaxDeltaTime"/> 以下へクランプする（<see cref="TweenRunner"/> 準拠）。
        /// </summary>
        private float SanitizeDelta(double delta)
        {
            if (double.IsNaN(delta) || double.IsInfinity(delta) || delta <= 0d)
            {
                return 0f;
            }

            var maxDelta = (double)_maxDeltaTime;
            return delta > maxDelta ? _maxDeltaTime : (float)delta;
        }

        private void UpdateProcessState()
        {
            if (_isPredeleting || !GodotObject.IsInstanceValid(this) || IsQueuedForDeletion())
            {
                return;
            }

            var active = _runner is not null && !_runner.IsDisposed && _runner.ActiveCount > 0;
            SetProcess(active);
            SetPhysicsProcess(active);
        }
    }
}
