using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Time
{
    public abstract class TimeChannel
    {
        private const float DefaultScale = 1f;
        private const float PausedScale = 0f;
        private const float MinScale = 0f;

        private static readonly ReadOnlyCollection<TimeChannel> _emptyChildren = Array.AsReadOnly(
            Array.Empty<TimeChannel>()
        );

        private readonly string _name;
        private readonly string _path;
        private readonly TimeChannel? _parent;

        private TimeChannel[] _children = Array.Empty<TimeChannel>();
        private ReadOnlyCollection<TimeChannel> _childrenView = _emptyChildren;
        private bool _isAttached;
        private bool _isGloballyPaused;

        private float _scale = DefaultScale;
        private float _scaleScopesProduct = DefaultScale;
        private float _unpausedEffectiveScale = DefaultScale;
        private float _effectiveScale = DefaultScale;
        private bool _isPausedExplicit;
        private int _pauseScopeCount;
        private bool _isEffectivelyPaused;
        private float _deltaTime;
        private double _elapsedTime;

        private List<ScaleScopeHandle>? _scaleScopes;
        private List<DelayWaiter>? _waiters;

        protected TimeChannel(string name, string path, TimeChannel? parent)
        {
            _name = name ?? throw new ArgumentNullException(nameof(name));
            _path = path ?? throw new ArgumentNullException(nameof(path));
            _parent = parent;
        }

        public string Name => _name;

        public string Path => _path;

        public TimeChannel? Parent => _parent;

        public IReadOnlyList<TimeChannel> Children => _childrenView;

        public float Scale
        {
            get => _scale;
            set
            {
                if (!(value >= MinScale && value < float.PositiveInfinity))
                {
                    throw CreateInvalidScaleException(nameof(value), value);
                }

                if (_scale == value)
                {
                    return;
                }

                _scale = value;
                ScaleChanged?.Invoke(value);

                PropagateScaleFromParent();
            }
        }

        public float EffectiveScale => _effectiveScale;

        public bool IsPaused
        {
            get => _isPausedExplicit || _pauseScopeCount > 0;
            set
            {
                var wasPaused = IsPaused;
                _isPausedExplicit = value;
                NotifyPauseChangeIfNeeded(wasPaused);
            }
        }

        public bool IsEffectivelyPaused => _isEffectivelyPaused;

        public float DeltaTime => _deltaTime;

        public double ElapsedTime => _elapsedTime;

        public TimeSpan Elapsed => TimeSpan.FromSeconds(_elapsedTime);

        public event Action<float>? ScaleChanged;

        public event Action<float>? EffectiveScaleChanged;

        public event Action<bool>? IsPausedChanged;

        public event Action<bool>? IsEffectivelyPausedChanged;

        internal TimeChannel[] ChildArray => _children;

        public TimeChannel SetScale(float scale)
        {
            Scale = scale;
            return this;
        }

        public TimeChannel Pause()
        {
            IsPaused = true;
            return this;
        }

        public TimeChannel Resume()
        {
            IsPaused = false;
            return this;
        }

        public TimeChannel SetPaused(bool paused)
        {
            IsPaused = paused;
            return this;
        }

        public TimeChannel Reset()
        {
            Scale = DefaultScale;
            IsPaused = false;
            return this;
        }

        public TimeChannel ResetElapsed()
        {
            var previousElapsed = _elapsedTime;
            _deltaTime = 0f;
            _elapsedTime = 0d;

            var waiters = _waiters;
            if (waiters is not null && previousElapsed != 0d)
            {
                lock (waiters)
                {
                    for (var i = 0; i < waiters.Count; i++)
                    {
                        waiters[i].ShiftTarget(-previousElapsed);
                    }
                }
            }

            return this;
        }

        public IDisposable PauseScope()
        {
            var wasPaused = IsPaused;
            _pauseScopeCount++;
            NotifyPauseChangeIfNeeded(wasPaused);
            return new PauseScopeHandle(this);
        }

        public IDisposable ScaleScope(float multiplier)
        {
            if (!(multiplier >= MinScale && multiplier < float.PositiveInfinity))
            {
                throw CreateInvalidScaleException(nameof(multiplier), multiplier);
            }

            _scaleScopes ??= new List<ScaleScopeHandle>(2);
            var handle = new ScaleScopeHandle(this, multiplier);
            _scaleScopes.Add(handle);
            RecalculateScaleScopesProduct();
            PropagateScaleFromParent();
            return handle;
        }

        public Task DelayAsync(float seconds, CancellationToken cancellationToken = default)
        {
            if (!(seconds >= 0f && seconds < float.PositiveInfinity))
            {
                throw CreateInvalidDelayException(nameof(seconds), seconds);
            }

            return DelayCore(seconds, cancellationToken);
        }

        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
        {
            if (delay < TimeSpan.Zero)
            {
                throw CreateInvalidDelayException(nameof(delay), delay);
            }

            return DelayCore(delay.TotalSeconds, cancellationToken);
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        protected void InitializeChildren(TimeChannel[] children)
        {
            if (children is null)
            {
                throw new ArgumentNullException(nameof(children));
            }

            if (_isAttached || _children.Length > 0)
            {
                throw new InvalidOperationException($"Children for channel '{_path}' have already been initialized.");
            }

            if (children.Length == 0)
            {
                return;
            }

            _children = children;
            _childrenView = Array.AsReadOnly(children);
        }

        internal void MarkAttached()
        {
            if (_isAttached)
            {
                throw new InvalidOperationException($"Channel '{_path}' is already attached to a tree.");
            }

            _isAttached = true;
        }

        internal void SetGlobalPaused(bool globallyPaused)
        {
            _isGloballyPaused = globallyPaused;
            PropagatePause(globallyPaused);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Advance(float unscaledDeltaTime)
        {
            // 実効ポーズ時は不変条件として _effectiveScale == 0f が保たれるため分岐を持たない。
            var delta = unscaledDeltaTime * _effectiveScale;
            _deltaTime = delta;
            _elapsedTime += delta;

            if (_waiters is not null)
            {
                CompleteDueWaiters();
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Step(float unscaledDeltaTime)
        {
            var delta = unscaledDeltaTime * _unpausedEffectiveScale;
            _deltaTime = delta;
            _elapsedTime += delta;

            if (_waiters is not null)
            {
                CompleteDueWaiters();
            }
        }

        private Task DelayCore(double seconds, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromCanceled(cancellationToken);
            }

            if (seconds == 0d)
            {
                return Task.CompletedTask;
            }

            var waiters = _waiters ??= new List<DelayWaiter>(4);
            var waiter = new DelayWaiter(this, _elapsedTime + seconds);

            lock (waiters)
            {
                waiters.Add(waiter);
            }

            if (cancellationToken.CanBeCanceled)
            {
                waiter.RegisterCancellation(cancellationToken);
            }

            return waiter.Task;
        }

        private void CompleteDueWaiters()
        {
            var waiters = _waiters;
            if (waiters is null)
            {
                return;
            }

            List<DelayWaiter>? completed = null;
            var elapsed = _elapsedTime;

            lock (waiters)
            {
                for (var i = waiters.Count - 1; i >= 0; i--)
                {
                    var waiter = waiters[i];
                    if (elapsed >= waiter.TargetElapsedTime)
                    {
                        waiters.RemoveAt(i);
                        completed ??= new List<DelayWaiter>(2);
                        completed.Add(waiter);
                    }
                }
            }

            if (completed is null)
            {
                return;
            }

            for (var i = completed.Count - 1; i >= 0; i--)
            {
                completed[i].Complete();
            }
        }

        private void RemoveWaiter(DelayWaiter waiter)
        {
            var waiters = _waiters;
            if (waiters is null)
            {
                return;
            }

            lock (waiters)
            {
                waiters.Remove(waiter);
            }
        }

        private void ReleasePauseScope()
        {
            var wasPaused = IsPaused;
            _pauseScopeCount--;
            NotifyPauseChangeIfNeeded(wasPaused);
        }

        private void ReleaseScaleScope(ScaleScopeHandle handle)
        {
            if (_scaleScopes is null || !_scaleScopes.Remove(handle))
            {
                return;
            }

            RecalculateScaleScopesProduct();
            PropagateScaleFromParent();
        }

        private void RecalculateScaleScopesProduct()
        {
            var product = DefaultScale;
            var scopes = _scaleScopes;
            if (scopes is not null)
            {
                for (var i = 0; i < scopes.Count; i++)
                {
                    product *= scopes[i].Multiplier;
                }
            }

            _scaleScopesProduct = product;
        }

        private void NotifyPauseChangeIfNeeded(bool wasPaused)
        {
            var isNowPaused = IsPaused;
            if (wasPaused == isNowPaused)
            {
                return;
            }

            IsPausedChanged?.Invoke(isNowPaused);

            var parentEffectivelyPaused = _parent is not null ? _parent._isEffectivelyPaused : _isGloballyPaused;
            PropagatePause(parentEffectivelyPaused);
        }

        private void PropagateScaleFromParent()
        {
            var parentUnpausedScale = _parent is not null ? _parent._unpausedEffectiveScale : DefaultScale;
            PropagateScale(parentUnpausedScale);
        }

        // 遅延評価（ダーティフラグ）ではなく変更時の即時トップダウン伝播を採ることで、読み取りを単一ロードに保ちイベント発火も同期化する。
        private void PropagateScale(float parentUnpausedEffectiveScale)
        {
            var newUnpaused = parentUnpausedEffectiveScale * _scale * _scaleScopesProduct;
            if (_unpausedEffectiveScale == newUnpaused)
            {
                return;
            }

            _unpausedEffectiveScale = newUnpaused;
            var newEffective = _isEffectivelyPaused ? PausedScale : newUnpaused;
            if (_effectiveScale != newEffective)
            {
                _effectiveScale = newEffective;
                EffectiveScaleChanged?.Invoke(newEffective);
            }

            var children = _children;
            for (var i = 0; i < children.Length; i++)
            {
                children[i].PropagateScale(newUnpaused);
            }
        }

        private void PropagatePause(bool parentEffectivelyPaused)
        {
            var newEffectivelyPaused = IsPaused || parentEffectivelyPaused;
            if (_isEffectivelyPaused == newEffectivelyPaused)
            {
                return;
            }

            _isEffectivelyPaused = newEffectivelyPaused;
            var newEffectiveScale = newEffectivelyPaused ? PausedScale : _unpausedEffectiveScale;
            if (_effectiveScale != newEffectiveScale)
            {
                _effectiveScale = newEffectiveScale;
                EffectiveScaleChanged?.Invoke(newEffectiveScale);
            }

            IsEffectivelyPausedChanged?.Invoke(newEffectivelyPaused);

            var children = _children;
            for (var i = 0; i < children.Length; i++)
            {
                children[i].PropagatePause(newEffectivelyPaused);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ArgumentOutOfRangeException CreateInvalidScaleException(string paramName, float value)
        {
            return new ArgumentOutOfRangeException(
                paramName,
                value,
                "Time scale must be a non-negative finite number."
            );
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ArgumentOutOfRangeException CreateInvalidDelayException(string paramName, object value)
        {
            return new ArgumentOutOfRangeException(paramName, value, "Delay must be a non-negative finite duration.");
        }

        private sealed class PauseScopeHandle : IDisposable
        {
            private TimeChannel? _channel;

            public PauseScopeHandle(TimeChannel channel)
            {
                _channel = channel;
            }

            public void Dispose()
            {
                var channel = Interlocked.Exchange(ref _channel, null);
                channel?.ReleasePauseScope();
            }
        }

        private sealed class ScaleScopeHandle : IDisposable
        {
            private TimeChannel? _channel;

            public ScaleScopeHandle(TimeChannel channel, float multiplier)
            {
                _channel = channel;
                Multiplier = multiplier;
            }

            public float Multiplier { get; }

            public void Dispose()
            {
                var channel = Interlocked.Exchange(ref _channel, null);
                channel?.ReleaseScaleScope(this);
            }
        }

        private sealed class DelayWaiter
        {
            private readonly TimeChannel _channel;
            private readonly TaskCompletionSource<bool> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            private CancellationTokenRegistration _registration;
            private int _settled;

            public DelayWaiter(TimeChannel channel, double targetElapsedTime)
            {
                _channel = channel;
                TargetElapsedTime = targetElapsedTime;
            }

            public double TargetElapsedTime { get; private set; }

            public Task Task => _tcs.Task;

            public void ShiftTarget(double delta)
            {
                TargetElapsedTime += delta;
            }

            public void RegisterCancellation(CancellationToken cancellationToken)
            {
                _registration = cancellationToken.Register(
                    static state => ((DelayWaiter)state!).Cancel(),
                    this,
                    useSynchronizationContext: false
                );
                if (Volatile.Read(ref _settled) != 0)
                {
                    _registration.Dispose();
                }
            }

            public void Complete()
            {
                if (Interlocked.Exchange(ref _settled, 1) != 0)
                {
                    return;
                }

                _registration.Dispose();
                _tcs.TrySetResult(true);
            }

            private void Cancel()
            {
                if (Interlocked.Exchange(ref _settled, 1) != 0)
                {
                    return;
                }

                _channel.RemoveWaiter(this);
                _registration.Dispose();
                _tcs.TrySetCanceled();
            }
        }
    }
}
