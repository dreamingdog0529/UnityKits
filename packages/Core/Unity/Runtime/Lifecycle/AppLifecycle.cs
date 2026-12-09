using System;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Lifecycle
{
    /// <summary>
    /// アプリケーションのポーズ・フォーカス・低メモリ・終了状態を管理する標準実装
    /// </summary>
    public sealed class AppLifecycle : IAppLifecycle, IDisposable
    {
        private readonly object _gate = new();
        private bool _isPaused;
        private bool _isFocused;
        private bool _isQuitting;
        private bool _disposed;
        private bool _notifyingPaused;
        private bool _notifyingFocused;
        private CancellationTokenSource? _quittingCts;
        private TaskCompletionSource<object?>? _quitTcs;

        /// <summary>
        /// 初期のポーズ状態およびフォーカス状態を指定したインスタンスの生成
        /// </summary>
        /// <param name="initialPaused">初期の一時停止状態</param>
        /// <param name="initialFocused">初期のフォーカス状態</param>
        public AppLifecycle(bool initialPaused = false, bool initialFocused = true)
        {
            _isPaused = initialPaused;
            _isFocused = initialFocused;
        }

        /// <inheritdoc />
        public bool IsPaused
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => Volatile.Read(ref _isPaused);
        }

        /// <inheritdoc />
        public bool IsFocused
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => Volatile.Read(ref _isFocused);
        }

        /// <inheritdoc />
        public bool IsQuitting
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => Volatile.Read(ref _isQuitting);
        }

        /// <inheritdoc />
        public bool IsActive
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get => !Volatile.Read(ref _isPaused) && Volatile.Read(ref _isFocused) && !Volatile.Read(ref _isQuitting);
        }

        /// <inheritdoc />
        public CancellationToken QuittingToken
        {
            get
            {
                lock (_gate)
                {
                    if (_isQuitting)
                    {
                        return new CancellationToken(canceled: true);
                    }

                    if (_disposed)
                    {
                        throw new ObjectDisposedException(nameof(AppLifecycle));
                    }

                    _quittingCts ??= new CancellationTokenSource();
                    return _quittingCts.Token;
                }
            }
        }

        /// <inheritdoc />
        public event Action<bool>? IsPausedChanged;

        /// <inheritdoc />
        public event Action<bool>? IsFocusedChanged;

        /// <inheritdoc />
        public event Action? LowMemory;

        /// <inheritdoc />
        public event Action? Quitting;

        /// <summary>
        /// 一時停止状態の更新と変化時のイベント通知
        /// </summary>
        /// <param name="isPaused">設定する一時停止状態</param>
        public void SetPaused(bool isPaused)
        {
            bool valueToNotify;
            lock (_gate)
            {
                if (_disposed || _isPaused == isPaused)
                {
                    return;
                }

                Volatile.Write(ref _isPaused, isPaused);
                if (_notifyingPaused)
                {
                    return;
                }

                _notifyingPaused = true;
                valueToNotify = isPaused;
            }

            try
            {
                while (true)
                {
                    IsPausedChanged?.Invoke(valueToNotify);

                    lock (_gate)
                    {
                        if (_disposed || _isPaused == valueToNotify)
                        {
                            _notifyingPaused = false;
                            return;
                        }

                        valueToNotify = _isPaused;
                    }
                }
            }
            catch
            {
                lock (_gate)
                {
                    _notifyingPaused = false;
                }

                throw;
            }
        }

        /// <summary>
        /// フォーカス状態の更新と変化時のイベント通知
        /// </summary>
        /// <param name="isFocused">設定するフォーカス状態</param>
        public void SetFocused(bool isFocused)
        {
            bool valueToNotify;
            lock (_gate)
            {
                if (_disposed || _isFocused == isFocused)
                {
                    return;
                }

                Volatile.Write(ref _isFocused, isFocused);
                if (_notifyingFocused)
                {
                    return;
                }

                _notifyingFocused = true;
                valueToNotify = isFocused;
            }

            try
            {
                while (true)
                {
                    IsFocusedChanged?.Invoke(valueToNotify);

                    lock (_gate)
                    {
                        if (_disposed || _isFocused == valueToNotify)
                        {
                            _notifyingFocused = false;
                            return;
                        }

                        valueToNotify = _isFocused;
                    }
                }
            }
            catch
            {
                lock (_gate)
                {
                    _notifyingFocused = false;
                }

                throw;
            }
        }

        /// <summary>
        /// 低メモリ警告イベントの通知
        /// </summary>
        public void NotifyLowMemory()
        {
            Action? lowMemory;
            lock (_gate)
            {
                if (_disposed || _isQuitting)
                {
                    return;
                }

                lowMemory = LowMemory;
            }

            lowMemory?.Invoke();
        }

        /// <summary>
        /// アプリケーション終了状態の確定と終了関連通知の送出
        /// </summary>
        public void NotifyQuitting()
        {
            CancellationTokenSource? cts;
            TaskCompletionSource<object?>? tcs;
            Action? quitting;
            lock (_gate)
            {
                if (_isQuitting || _disposed)
                {
                    return;
                }

                Volatile.Write(ref _isQuitting, true);
                cts = _quittingCts;
                tcs = _quitTcs;
                quitting = Quitting;
                Quitting = null;
                LowMemory = null;
            }

            tcs?.TrySetResult(null);

            Exception? cancelException = null;
            if (cts is not null)
            {
                try
                {
                    cts.Cancel();
                }
                catch (Exception ex)
                {
                    cancelException = ex;
                }
            }

            Exception? eventException = null;
            if (quitting is not null)
            {
                try
                {
                    quitting.Invoke();
                }
                catch (Exception ex)
                {
                    eventException = ex;
                }
            }

            if (cancelException is not null && eventException is not null)
            {
                throw new AggregateException(cancelException, eventException);
            }

            if (cancelException is not null)
            {
                ExceptionDispatchInfo.Capture(cancelException).Throw();
            }

            if (eventException is not null)
            {
                ExceptionDispatchInfo.Capture(eventException).Throw();
            }
        }

        /// <inheritdoc />
        public Task WaitForQuitAsync(CancellationToken cancellationToken = default)
        {
            Task quitTask;
            lock (_gate)
            {
                if (_isQuitting)
                {
                    return Task.CompletedTask;
                }

                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(AppLifecycle));
                }

                if (cancellationToken.IsCancellationRequested)
                {
                    return Task.FromCanceled(cancellationToken);
                }

                _quitTcs ??= new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
                quitTask = _quitTcs.Task;
            }

            if (!cancellationToken.CanBeCanceled)
            {
                return quitTask;
            }

            return WaitForQuitWithCancellationAsync(quitTask, cancellationToken);
        }

        /// <summary>
        /// 内部リソースの解放および未終了待機タスクのキャンセル
        /// </summary>
        public void Dispose()
        {
            CancellationTokenSource? cts;
            TaskCompletionSource<object?>? tcs;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                Volatile.Write(ref _disposed, true);
                tcs = _isQuitting ? null : _quitTcs;
                cts = _quittingCts;
                _quittingCts = null;
                _quitTcs = null;
                IsPausedChanged = null;
                IsFocusedChanged = null;
                LowMemory = null;
                Quitting = null;
            }

            tcs?.TrySetCanceled();
            cts?.Dispose();
        }

        private static async Task WaitForQuitWithCancellationAsync(Task quitTask, CancellationToken cancellationToken)
        {
            var tcs = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (
                cancellationToken.Register(
                    static state =>
                    {
                        var (target, token) = ((TaskCompletionSource<object?>, CancellationToken))state!;
                        target.TrySetCanceled(token);
                    },
                    (tcs, cancellationToken)
                )
            )
            {
                _ = quitTask.ContinueWith(
                    static (completedQuit, state) =>
                    {
                        var target = (TaskCompletionSource<object?>)state!;
                        if (completedQuit.IsCanceled)
                        {
                            target.TrySetCanceled();
                        }
                        else if (completedQuit.IsFaulted && completedQuit.Exception is not null)
                        {
                            target.TrySetException(completedQuit.Exception.InnerExceptions);
                        }
                        else
                        {
                            target.TrySetResult(null);
                        }
                    },
                    tcs,
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously,
                    TaskScheduler.Default
                );

                await tcs.Task.ConfigureAwait(false);
            }
        }
    }
}
