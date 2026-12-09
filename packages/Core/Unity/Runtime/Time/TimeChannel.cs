using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Time
{
    /// <summary>
    /// 階層化された時間軸の1ノードを表す基底クラス。
    /// 親チャネルの倍率とポーズ状態を継承し、自身の <see cref="DeltaTime"/> と <see cref="ElapsedTime"/> を進行させる。
    /// 状態変更・進行（<see cref="Time{TChannels}.Tick"/> / <see cref="Time{TChannels}.StepFrame"/>）は単一スレッドからの呼び出しを前提とする。
    /// </summary>
    public abstract class TimeChannel
    {
        internal const float DefaultScale = 1f;
        private const float PausedScale = 0f;
        private const float MinScale = 0f;

        private static readonly double _maxElapsedTimeSpanSeconds = TimeSpan.MaxValue.TotalSeconds;
        private static readonly ReadOnlyCollection<TimeChannel> _emptyChildren = Array.AsReadOnly(
            Array.Empty<TimeChannel>()
        );

        private readonly string _name;
        private readonly string _path;
        private readonly TimeChannel? _parent;
        private readonly object _waitersLock = new object();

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

        private bool _pendingScaleChanged;
        private bool _pendingIsPausedChanged;
        private bool _pendingEffectiveScaleChanged;
        private bool _pendingEffectivePauseChanged;

        private List<ScaleScopeHandle>? _scaleScopes;
        private List<DelayWaiter>? _waiters;
        private List<DelayWaiter>? _completedWaitersScratch;
        private int _activeWaiterCount;

        /// <summary>
        /// チャネル名・完全パス・親チャネルを指定して <see cref="TimeChannel"/> を初期化する。
        /// </summary>
        /// <param name="name">チャネルのローカル名。</param>
        /// <param name="path">ルートからのドット区切り完全パス。</param>
        /// <param name="parent">親チャネル。ルートチャネルの場合は <see langword="null"/>。</param>
        /// <exception cref="ArgumentNullException"><paramref name="name"/> または <paramref name="path"/> が <see langword="null"/> の場合。</exception>
        protected TimeChannel(string name, string path, TimeChannel? parent)
        {
            _name = name ?? throw new ArgumentNullException(nameof(name));
            _path = path ?? throw new ArgumentNullException(nameof(path));
            _parent = parent;
        }

        /// <summary>
        /// チャネルのローカル名を取得する。
        /// </summary>
        public string Name => _name;

        /// <summary>
        /// ルートからのドット区切り完全パスを取得する。
        /// </summary>
        public string Path => _path;

        /// <summary>
        /// 親チャネルを取得する。ルートチャネルの場合は <see langword="null"/>。
        /// </summary>
        public TimeChannel? Parent => _parent;

        /// <summary>
        /// 直接の子チャネル一覧を読み取り専用で取得する。
        /// </summary>
        public IReadOnlyList<TimeChannel> Children => _childrenView;

        /// <summary>
        /// このチャネル固有の明示的な時間倍率を取得または設定する。
        /// </summary>
        /// <exception cref="ArgumentOutOfRangeException">負数、<see cref="float.NaN"/>、または無限大を設定しようとした場合。</exception>
        public float Scale
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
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
                _pendingScaleChanged = true;
                UpdateScaleFromParent();

                Exception? firstException = null;
                List<Exception>? additionalExceptions = null;
                FlushPendingNotifications(ref firstException, ref additionalExceptions);
                ThrowIfExceptions(firstException, additionalExceptions);
            }
        }

        /// <summary>
        /// 親チャネルの倍率・アクティブな <see cref="ScaleScope"/>・実効ポーズ状態をすべて反映した最終的な実効倍率を取得する。
        /// 実効ポーズ中は常に <c>0f</c> となる。
        /// </summary>
        public float EffectiveScale
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _effectiveScale;
        }

        /// <summary>
        /// このチャネル自身がポーズ中かどうかを取得または設定する。
        /// 明示的なポーズ設定、またはアクティブな <see cref="PauseScope"/> が1つ以上存在する場合に <see langword="true"/> となる。
        /// </summary>
        public bool IsPaused
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _isPausedExplicit || _pauseScopeCount > 0;
            set
            {
                var wasPaused = IsPaused;
                _isPausedExplicit = value;
                NotifyPauseChangeIfNeeded(wasPaused);
            }
        }

        /// <summary>
        /// 自身・祖先チャネル・全体ポーズのいずれかが有効で、実効的にポーズ中かどうかを取得する。
        /// </summary>
        public bool IsEffectivelyPaused
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _isEffectivelyPaused;
        }

        /// <summary>
        /// 直近の <see cref="Time{TChannels}.Tick"/> または <see cref="Time{TChannels}.StepFrame"/> で進行した経過時間（秒）を取得する。
        /// </summary>
        public float DeltaTime
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _deltaTime;
        }

        /// <summary>
        /// このチャネルの累積経過時間（秒）を取得する。
        /// </summary>
        public double ElapsedTime
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => _elapsedTime;
        }

        /// <summary>
        /// このチャネルの累積経過時間を <see cref="TimeSpan"/> として取得する。
        /// <see cref="TimeSpan.MaxValue"/> を超える場合は <see cref="TimeSpan.MaxValue"/> へクランプされる。
        /// </summary>
        public TimeSpan Elapsed
        {
            get
            {
                var elapsed = _elapsedTime;
                if (elapsed >= _maxElapsedTimeSpanSeconds)
                {
                    return TimeSpan.MaxValue;
                }

                try
                {
                    return TimeSpan.FromSeconds(elapsed);
                }
                catch (OverflowException)
                {
                    return TimeSpan.MaxValue;
                }
            }
        }

        /// <summary>
        /// <see cref="Scale"/> の値が変化したときに発火するイベント。
        /// </summary>
        public event Action<float>? ScaleChanged;

        /// <summary>
        /// <see cref="EffectiveScale"/> の値が変化したときに発火するイベント。
        /// </summary>
        public event Action<float>? EffectiveScaleChanged;

        /// <summary>
        /// <see cref="IsPaused"/> の値が変化したときに発火するイベント。
        /// </summary>
        public event Action<bool>? IsPausedChanged;

        /// <summary>
        /// <see cref="IsEffectivelyPaused"/> の値が変化したときに発火するイベント。
        /// </summary>
        public event Action<bool>? IsEffectivelyPausedChanged;

        internal TimeChannel[] ChildArray => _children;

        /// <summary>
        /// このチャネルの明示的ポーズを有効にする。
        /// </summary>
        public void Pause()
        {
            IsPaused = true;
        }

        /// <summary>
        /// このチャネルの明示的ポーズを解除する。アクティブな <see cref="PauseScope"/> が残っている場合はポーズ状態が維持される。
        /// </summary>
        public void Resume()
        {
            IsPaused = false;
        }

        /// <summary>
        /// このチャネルの明示的な <see cref="Scale"/> を <c>1f</c> に、明示的なポーズ状態を <see langword="false"/> に初期化する。
        /// アクティブなスコープ（<see cref="PauseScope"/> / <see cref="ScaleScope"/>）および <see cref="ElapsedTime"/> は維持される。
        /// </summary>
        public void Reset()
        {
            var scaleChanged = _scale != DefaultScale;
            if (scaleChanged)
            {
                _scale = DefaultScale;
                _pendingScaleChanged = true;
            }

            var wasPaused = IsPaused;
            _isPausedExplicit = false;
            var pauseChanged = wasPaused != IsPaused;
            if (pauseChanged)
            {
                _pendingIsPausedChanged = true;
            }

            if (!scaleChanged && !pauseChanged)
            {
                return;
            }

            if (scaleChanged)
            {
                UpdateScaleFromParent();
            }

            if (pauseChanged)
            {
                var parentEffectivelyPaused = _parent is not null ? _parent._isEffectivelyPaused : _isGloballyPaused;
                UpdatePauseState(parentEffectivelyPaused);
            }

            Exception? firstException = null;
            List<Exception>? additionalExceptions = null;
            FlushPendingNotifications(ref firstException, ref additionalExceptions);
            ThrowIfExceptions(firstException, additionalExceptions);
        }

        /// <summary>
        /// <see cref="DeltaTime"/> および <see cref="ElapsedTime"/> を 0 にリセットする。
        /// 待機中の <see cref="DelayAsync(float, CancellationToken)"/> の残り時間は維持される。
        /// </summary>
        public void ResetElapsed()
        {
            lock (_waitersLock)
            {
                var previousElapsed = _elapsedTime;
                _deltaTime = 0f;
                _elapsedTime = 0d;

                var waiters = _waiters;
                if (waiters is not null && previousElapsed != 0d)
                {
                    for (var i = 0; i < waiters.Count; i++)
                    {
                        waiters[i].ShiftTarget(-previousElapsed);
                    }
                }
            }
        }

        /// <summary>
        /// 参照カウント付きのポーズスコープを開始する。戻り値を <see cref="IDisposable.Dispose"/> すると解除される。
        /// 通知中に例外が発生した場合はスコープをロールバックして再スローする。
        /// </summary>
        /// <returns>スコープを解除するための <see cref="IDisposable"/> ハンドル。</returns>
        public IDisposable PauseScope()
        {
            var wasPaused = IsPaused;
            _pauseScopeCount++;
            try
            {
                NotifyPauseChangeIfNeeded(wasPaused);
            }
            catch (Exception ex)
            {
                var rollbackWasPaused = IsPaused;
                _pauseScopeCount--;
                try
                {
                    NotifyPauseChangeIfNeeded(rollbackWasPaused);
                }
                catch (Exception rollbackEx)
                {
                    throw CombineExceptions(ex, rollbackEx);
                }

                ExceptionDispatchInfo.Capture(ex).Throw();
            }

            return new PauseScopeHandle(this);
        }

        /// <summary>
        /// 乗算スタック型の倍率スコープを開始する。戻り値を <see cref="IDisposable.Dispose"/> すると解除される。
        /// 通知中に例外が発生した場合はスコープをロールバックして再スローする。
        /// </summary>
        /// <param name="multiplier">このチャネルへ乗算する非負の有限倍率。</param>
        /// <returns>スコープを解除するための <see cref="IDisposable"/> ハンドル。</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="multiplier"/> が負数、<see cref="float.NaN"/>、または無限大の場合。</exception>
        public IDisposable ScaleScope(float multiplier)
        {
            if (!(multiplier >= MinScale && multiplier < float.PositiveInfinity))
            {
                throw CreateInvalidScaleException(nameof(multiplier), multiplier);
            }

            _scaleScopes ??= new List<ScaleScopeHandle>(2);
            var handle = new ScaleScopeHandle(this, multiplier);
            _scaleScopes.Add(handle);
            try
            {
                RecalculateScaleScopesProduct();
                PropagateScaleFromParentAndNotify();
            }
            catch (Exception ex)
            {
                _scaleScopes.Remove(handle);
                RecalculateScaleScopesProduct();
                try
                {
                    PropagateScaleFromParentAndNotify();
                }
                catch (Exception rollbackEx)
                {
                    throw CombineExceptions(ex, rollbackEx);
                }

                ExceptionDispatchInfo.Capture(ex).Throw();
            }

            return handle;
        }

        /// <summary>
        /// このチャネルの経過時間に従って指定秒数だけ非同期待機する。
        /// </summary>
        /// <param name="seconds">待機する非負の有限時間（秒）。</param>
        /// <param name="cancellationToken">待機をキャンセルするためのトークン。</param>
        /// <returns>指定時間の経過またはキャンセル時に完了するタスク。</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> が負数、<see cref="float.NaN"/>、または無限大の場合。</exception>
        public Task DelayAsync(float seconds, CancellationToken cancellationToken = default)
        {
            if (!(seconds >= 0f && seconds < float.PositiveInfinity))
            {
                throw CreateInvalidDelayException(nameof(seconds), seconds);
            }

            return DelayCore(seconds, cancellationToken);
        }

        /// <summary>
        /// このチャネルの経過時間に従って指定期間だけ非同期待機する。
        /// </summary>
        /// <param name="delay">待機する非負の期間。</param>
        /// <param name="cancellationToken">待機をキャンセルするためのトークン。</param>
        /// <returns>指定期間の経過またはキャンセル時に完了するタスク。</returns>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="delay"/> が負の期間の場合。</exception>
        public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
        {
            if (delay < TimeSpan.Zero)
            {
                throw CreateInvalidDelayException(nameof(delay), delay);
            }

            return DelayCore(delay.TotalSeconds, cancellationToken);
        }

        /// <summary>
        /// ソースジェネレータが生成する派生クラスから直接の子チャネル配列を一度だけ登録するための内部メソッド。
        /// </summary>
        /// <param name="children">直接の子チャネル配列。</param>
        /// <exception cref="ArgumentNullException"><paramref name="children"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="InvalidOperationException">すでに子チャネルが初期化済み、またはツリーへ接続済みの場合。</exception>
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

        internal void InitializeEffectiveState()
        {
            InitializeEffectiveStateCore(DefaultScale, parentEffectivelyPaused: false);
        }

        internal void ResetLocalState()
        {
            if (_scale != DefaultScale)
            {
                _scale = DefaultScale;
                _pendingScaleChanged = true;
            }

            var wasPaused = IsPaused;
            _isPausedExplicit = false;
            if (wasPaused != IsPaused)
            {
                _pendingIsPausedChanged = true;
            }
        }

        internal void UpdateGlobalPausedState(bool globallyPaused)
        {
            _isGloballyPaused = globallyPaused;
            UpdatePauseState(globallyPaused);
        }

        internal void UpdateSubtreeStateAfterReset(
            float parentUnpausedEffectiveScale,
            bool parentEffectivelyPaused,
            bool isRoot
        )
        {
            if (isRoot)
            {
                _isGloballyPaused = parentEffectivelyPaused;
            }

            var newUnpaused = MultiplyClamped(parentUnpausedEffectiveScale, _scale, _scaleScopesProduct);
            var newEffectivelyPaused = IsPaused || parentEffectivelyPaused;
            var newEffectiveScale = newEffectivelyPaused ? PausedScale : newUnpaused;

            _unpausedEffectiveScale = newUnpaused;

            if (_effectiveScale != newEffectiveScale)
            {
                _effectiveScale = newEffectiveScale;
                _pendingEffectiveScaleChanged = true;
            }

            if (_isEffectivelyPaused != newEffectivelyPaused)
            {
                _isEffectivelyPaused = newEffectivelyPaused;
                _pendingEffectivePauseChanged = true;
            }

            var children = _children;
            for (var i = 0; i < children.Length; i++)
            {
                children[i].UpdateSubtreeStateAfterReset(newUnpaused, newEffectivelyPaused, isRoot: false);
            }
        }

        internal void FlushPendingNotifications(
            ref Exception? firstException,
            ref List<Exception>? additionalExceptions
        )
        {
            if (_pendingScaleChanged)
            {
                _pendingScaleChanged = false;
                TryInvoke(ScaleChanged, _scale, ref firstException, ref additionalExceptions);
            }

            if (_pendingIsPausedChanged)
            {
                _pendingIsPausedChanged = false;
                TryInvoke(IsPausedChanged, IsPaused, ref firstException, ref additionalExceptions);
            }

            if (_pendingEffectiveScaleChanged)
            {
                _pendingEffectiveScaleChanged = false;
                TryInvoke(EffectiveScaleChanged, _effectiveScale, ref firstException, ref additionalExceptions);
            }

            if (_pendingEffectivePauseChanged)
            {
                _pendingEffectivePauseChanged = false;
                TryInvoke(
                    IsEffectivelyPausedChanged,
                    _isEffectivelyPaused,
                    ref firstException,
                    ref additionalExceptions
                );
            }

            var children = _children;
            for (var i = 0; i < children.Length; i++)
            {
                children[i].FlushPendingNotifications(ref firstException, ref additionalExceptions);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Advance(float unscaledDeltaTime)
        {
            // 実効ポーズ時は不変条件として _effectiveScale == 0f が保たれるため分岐を持たない。
            var delta = MultiplyClamped(unscaledDeltaTime, _effectiveScale);
            _deltaTime = delta;
            var nextElapsed = _elapsedTime + delta;
            _elapsedTime = double.IsInfinity(nextElapsed) ? double.MaxValue : nextElapsed;

            if (Volatile.Read(ref _activeWaiterCount) != 0)
            {
                CompleteDueWaiters();
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Step(float unscaledDeltaTime)
        {
            var delta = MultiplyClamped(unscaledDeltaTime, _unpausedEffectiveScale);
            _deltaTime = delta;
            var nextElapsed = _elapsedTime + delta;
            _elapsedTime = double.IsInfinity(nextElapsed) ? double.MaxValue : nextElapsed;

            if (Volatile.Read(ref _activeWaiterCount) != 0)
            {
                CompleteDueWaiters();
            }
        }

        internal static void TryInvoke<T>(
            Action<T>? handler,
            T value,
            ref Exception? firstException,
            ref List<Exception>? additionalExceptions
        )
        {
            if (handler is null)
            {
                return;
            }

            try
            {
                handler.Invoke(value);
            }
            catch (Exception ex)
            {
                RecordException(ex, ref firstException, ref additionalExceptions);
            }
        }

        internal static void ThrowIfExceptions(Exception? firstException, List<Exception>? additionalExceptions)
        {
            if (additionalExceptions is not null)
            {
                throw new AggregateException(additionalExceptions);
            }

            if (firstException is not null)
            {
                ExceptionDispatchInfo.Capture(firstException).Throw();
            }
        }

        internal static AggregateException CombineExceptions(Exception first, Exception second)
        {
            var exceptions = new List<Exception>(2);
            AppendException(exceptions, first);
            AppendException(exceptions, second);
            return new AggregateException(exceptions);
        }

        private static void AppendException(List<Exception> list, Exception exception)
        {
            if (exception is AggregateException aggregate)
            {
                var inner = aggregate.InnerExceptions;
                for (var i = 0; i < inner.Count; i++)
                {
                    list.Add(inner[i]);
                }
            }
            else
            {
                list.Add(exception);
            }
        }

        private static void RecordException(
            Exception exception,
            ref Exception? firstException,
            ref List<Exception>? additionalExceptions
        )
        {
            if (firstException is null)
            {
                firstException = exception;
                return;
            }

            if (additionalExceptions is null)
            {
                additionalExceptions = new List<Exception>(2) { firstException };
            }

            additionalExceptions.Add(exception);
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

            DelayWaiter waiter;
            lock (_waitersLock)
            {
                var waiters = _waiters ??= new List<DelayWaiter>(4);
                var target = _elapsedTime + seconds;
                if (double.IsInfinity(target))
                {
                    target = double.MaxValue;
                }

                waiter = new DelayWaiter(this, target, cancellationToken);
                waiters.Add(waiter);
                Volatile.Write(ref _activeWaiterCount, waiters.Count);
            }

            if (cancellationToken.CanBeCanceled)
            {
                waiter.RegisterCancellation();
            }

            return waiter.Task;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void CompleteDueWaiters()
        {
            DelayWaiter? singleCompleted = null;
            List<DelayWaiter>? multiCompleted = null;

            lock (_waitersLock)
            {
                var waiters = _waiters;
                if (waiters is null || waiters.Count == 0)
                {
                    return;
                }

                var elapsed = _elapsedTime;
                for (var i = waiters.Count - 1; i >= 0; i--)
                {
                    var waiter = waiters[i];
                    if (elapsed >= waiter.TargetElapsedTime)
                    {
                        waiters.RemoveAt(i);
                        if (singleCompleted is null && multiCompleted is null)
                        {
                            singleCompleted = waiter;
                        }
                        else
                        {
                            if (multiCompleted is null)
                            {
                                multiCompleted = _completedWaitersScratch ??= new List<DelayWaiter>(4);
                                multiCompleted.Add(singleCompleted!);
                                singleCompleted = null;
                            }

                            multiCompleted.Add(waiter);
                        }
                    }
                }

                Volatile.Write(ref _activeWaiterCount, waiters.Count);
            }

            if (singleCompleted is not null)
            {
                singleCompleted.Complete();
                return;
            }

            if (multiCompleted is not null)
            {
                try
                {
                    for (var i = multiCompleted.Count - 1; i >= 0; i--)
                    {
                        multiCompleted[i].Complete();
                    }
                }
                finally
                {
                    multiCompleted.Clear();
                }
            }
        }

        private void RemoveWaiter(DelayWaiter waiter)
        {
            lock (_waitersLock)
            {
                var waiters = _waiters;
                if (waiters is null)
                {
                    return;
                }

                if (waiters.Remove(waiter))
                {
                    Volatile.Write(ref _activeWaiterCount, waiters.Count);
                }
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
            PropagateScaleFromParentAndNotify();
        }

        private void RecalculateScaleScopesProduct()
        {
            double product = DefaultScale;
            var scopes = _scaleScopes;
            if (scopes is not null)
            {
                for (var i = 0; i < scopes.Count; i++)
                {
                    var multiplier = scopes[i].Multiplier;
                    if (multiplier == 0f)
                    {
                        _scaleScopesProduct = 0f;
                        return;
                    }

                    product *= multiplier;
                }
            }

            _scaleScopesProduct = ClampFiniteNonNegativeFloat(product);
        }

        private void NotifyPauseChangeIfNeeded(bool wasPaused)
        {
            var isNowPaused = IsPaused;
            if (wasPaused == isNowPaused)
            {
                return;
            }

            _pendingIsPausedChanged = true;

            var parentEffectivelyPaused = _parent is not null ? _parent._isEffectivelyPaused : _isGloballyPaused;
            UpdatePauseState(parentEffectivelyPaused);

            Exception? firstException = null;
            List<Exception>? additionalExceptions = null;
            FlushPendingNotifications(ref firstException, ref additionalExceptions);
            ThrowIfExceptions(firstException, additionalExceptions);
        }

        private void PropagateScaleFromParentAndNotify()
        {
            UpdateScaleFromParent();

            Exception? firstException = null;
            List<Exception>? additionalExceptions = null;
            FlushPendingNotifications(ref firstException, ref additionalExceptions);
            ThrowIfExceptions(firstException, additionalExceptions);
        }

        private void UpdateScaleFromParent()
        {
            var parentUnpausedScale = _parent is not null ? _parent._unpausedEffectiveScale : DefaultScale;
            UpdateScaleState(parentUnpausedScale);
        }

        // 遅延評価（ダーティフラグ）ではなく変更時の即時トップダウン伝播を採ることで、読み取りを単一ロードに保ちイベント発火も同期化する。
        private void UpdateScaleState(float parentUnpausedEffectiveScale)
        {
            var newUnpaused = MultiplyClamped(parentUnpausedEffectiveScale, _scale, _scaleScopesProduct);
            if (_unpausedEffectiveScale == newUnpaused)
            {
                return;
            }

            _unpausedEffectiveScale = newUnpaused;
            var newEffective = _isEffectivelyPaused ? PausedScale : newUnpaused;
            if (_effectiveScale != newEffective)
            {
                _effectiveScale = newEffective;
                _pendingEffectiveScaleChanged = true;
            }

            var children = _children;
            for (var i = 0; i < children.Length; i++)
            {
                children[i].UpdateScaleState(newUnpaused);
            }
        }

        private void UpdatePauseState(bool parentEffectivelyPaused)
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
                _pendingEffectiveScaleChanged = true;
            }

            _pendingEffectivePauseChanged = true;

            var children = _children;
            for (var i = 0; i < children.Length; i++)
            {
                children[i].UpdatePauseState(newEffectivelyPaused);
            }
        }

        private void InitializeEffectiveStateCore(float parentUnpausedEffectiveScale, bool parentEffectivelyPaused)
        {
            var newUnpaused = MultiplyClamped(parentUnpausedEffectiveScale, _scale, _scaleScopesProduct);
            var newEffectivelyPaused = IsPaused || parentEffectivelyPaused;
            var newEffectiveScale = newEffectivelyPaused ? PausedScale : newUnpaused;

            _unpausedEffectiveScale = newUnpaused;
            _isEffectivelyPaused = newEffectivelyPaused;
            _effectiveScale = newEffectiveScale;

            var children = _children;
            for (var i = 0; i < children.Length; i++)
            {
                children[i].InitializeEffectiveStateCore(newUnpaused, newEffectivelyPaused);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float ClampFiniteNonNegativeFloat(double value)
        {
            if (value <= 0d || double.IsNaN(value))
            {
                return 0f;
            }

            if (value >= float.MaxValue)
            {
                return float.MaxValue;
            }

            return (float)value;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float MultiplyClamped(float a, float b)
        {
            if (a == 0f || b == 0f)
            {
                return 0f;
            }

            return ClampFiniteNonNegativeFloat((double)a * b);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float MultiplyClamped(float a, float b, float c)
        {
            if (a == 0f || b == 0f || c == 0f)
            {
                return 0f;
            }

            return ClampFiniteNonNegativeFloat((double)a * b * c);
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
            private const int RegistrationUnregistered = 0;
            private const int RegistrationReady = 1;
            private const int RegistrationDisposeRequested = 2;

            private readonly TimeChannel _channel;
            private readonly CancellationToken _cancellationToken;
            private readonly TaskCompletionSource<bool> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            private CancellationTokenRegistration _registration;
            private int _registrationState = RegistrationUnregistered;
            private int _settled;

            public DelayWaiter(TimeChannel channel, double targetElapsedTime, CancellationToken cancellationToken)
            {
                _channel = channel;
                TargetElapsedTime = targetElapsedTime;
                _cancellationToken = cancellationToken;
            }

            public double TargetElapsedTime { get; private set; }

            public Task Task => _tcs.Task;

            public void ShiftTarget(double delta)
            {
                TargetElapsedTime += delta;
            }

            public void RegisterCancellation()
            {
                if (Volatile.Read(ref _settled) != 0)
                {
                    return;
                }

                var registration = _cancellationToken.Register(
                    static state => ((DelayWaiter)state!).Cancel(),
                    this,
                    useSynchronizationContext: false
                );

                _registration = registration;
                if (Interlocked.Exchange(ref _registrationState, RegistrationReady) == RegistrationDisposeRequested)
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

                DisposeRegistration();
                _tcs.TrySetResult(true);
            }

            private void Cancel()
            {
                if (Interlocked.Exchange(ref _settled, 1) != 0)
                {
                    return;
                }

                _channel.RemoveWaiter(this);
                DisposeRegistration();
                _tcs.TrySetCanceled(_cancellationToken);
            }

            private void DisposeRegistration()
            {
                if (Interlocked.Exchange(ref _registrationState, RegistrationDisposeRequested) == RegistrationReady)
                {
                    _registration.Dispose();
                }
            }
        }
    }
}
