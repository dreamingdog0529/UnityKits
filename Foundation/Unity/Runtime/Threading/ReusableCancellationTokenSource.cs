using System;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace UnityKits.Foundation.Threading
{
    /// <summary>
    /// キャンセル後に世代を差し替えて再利用できるスレッドセーフな <see cref="CancellationTokenSource"/> ラッパー。
    /// </summary>
    public sealed class ReusableCancellationTokenSource : IDisposable
    {
        private readonly object _lock = new object();
        private CancellationTokenSource _source = new CancellationTokenSource();
        private Action<CancellationToken>? _generationChanged;
        private long _generation;
        private bool _disposed;
        private bool _isNotifying;
        private bool _hasPendingNotification;
        private CancellationToken _pendingToken;
        private long _pendingGeneration;
        private long _lastNotifiedGeneration;

        /// <summary>
        /// 現在世代の <see cref="CancellationToken"/> を取得する。
        /// </summary>
        /// <exception cref="ObjectDisposedException">インスタンスがすでに破棄されている場合。</exception>
        public CancellationToken Token
        {
            get
            {
                lock (_lock)
                {
                    ThrowIfDisposed();
                    return _source.Token;
                }
            }
        }

        /// <summary>
        /// 現在世代でキャンセルが要求されているかどうかを取得する。
        /// </summary>
        /// <exception cref="ObjectDisposedException">インスタンスがすでに破棄されている場合。</exception>
        public bool IsCancellationRequested
        {
            get
            {
                lock (_lock)
                {
                    ThrowIfDisposed();
                    return _source.IsCancellationRequested;
                }
            }
        }

        /// <summary>
        /// 現在の世代番号（0 始まり）を取得する。
        /// </summary>
        /// <exception cref="ObjectDisposedException">インスタンスがすでに破棄されている場合。</exception>
        public long Generation
        {
            get
            {
                lock (_lock)
                {
                    ThrowIfDisposed();
                    return _generation;
                }
            }
        }

        /// <summary>
        /// 世代が差し替えられたときに新しい <see cref="CancellationToken"/> を通知するイベント。
        /// </summary>
        /// <exception cref="ObjectDisposedException">破棄済みインスタンスへ購読を登録しようとした場合。</exception>
        public event Action<CancellationToken>? GenerationChanged
        {
            add
            {
                lock (_lock)
                {
                    ThrowIfDisposed();
                    _generationChanged += value;
                }
            }
            remove
            {
                lock (_lock)
                {
                    _generationChanged -= value;
                }
            }
        }

        /// <summary>
        /// 現在世代のトークンに対してキャンセルを要求する。
        /// </summary>
        /// <exception cref="ObjectDisposedException">インスタンスがすでに破棄されている場合。</exception>
        public void Cancel()
        {
            var source = CaptureCurrent();
            // コールバックはロック外で走らせる。コールバック内からこのインスタンスを操作してもデッドロックしない。
            try
            {
                source.Cancel();
            }
            catch (ObjectDisposedException)
            {
                lock (_lock)
                {
                    ThrowIfDisposed();
                }
            }
        }

        /// <summary>
        /// 指定した遅延時間の経過後に現在世代のトークンをキャンセルするようスケジュールする。
        /// </summary>
        /// <param name="delay">キャンセルまでの遅延時間。</param>
        /// <exception cref="ObjectDisposedException">インスタンスがすでに破棄されている場合。</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="delay"/> が許容範囲外の場合。</exception>
        public void CancelAfter(TimeSpan delay)
        {
            if (delay == TimeSpan.Zero)
            {
                Cancel();
                return;
            }

            lock (_lock)
            {
                ThrowIfDisposed();
                _source.CancelAfter(delay);
            }
        }

        /// <summary>
        /// 指定したミリ秒数の経過後に現在世代のトークンをキャンセルするようスケジュールする。
        /// </summary>
        /// <param name="millisecondsDelay">キャンセルまでの遅延時間（ミリ秒）。</param>
        /// <exception cref="ObjectDisposedException">インスタンスがすでに破棄されている場合。</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="millisecondsDelay"/> が -1 未満の場合。</exception>
        public void CancelAfter(int millisecondsDelay)
        {
            if (millisecondsDelay == 0)
            {
                Cancel();
                return;
            }

            lock (_lock)
            {
                ThrowIfDisposed();
                _source.CancelAfter(millisecondsDelay);
            }
        }

        /// <summary>
        /// 現在世代がキャンセル済みの場合に限り、新しい世代へ差し替える。
        /// </summary>
        /// <exception cref="ObjectDisposedException">インスタンスがすでに破棄されている場合。</exception>
        public void Reset()
        {
            CancellationTokenSource previous;
            CancellationToken nextToken;
            long nextGeneration;

            lock (_lock)
            {
                ThrowIfDisposed();

                if (!_source.IsCancellationRequested)
                {
                    return;
                }

                previous = _source;
                _source = new CancellationTokenSource();
                nextGeneration = ++_generation;
                nextToken = _source.Token;
            }

            previous.Dispose();
            NotifyGenerationChanged(nextGeneration, nextToken);
        }

        /// <summary>
        /// 新しい世代へ差し替えたうえで旧世代をキャンセルおよび破棄し、新世代の <see cref="CancellationToken"/> を返す。
        /// </summary>
        /// <returns>差し替え後の新しい <see cref="CancellationToken"/>。</returns>
        /// <exception cref="ObjectDisposedException">インスタンスがすでに破棄されている場合。</exception>
        public CancellationToken CancelAndReset()
        {
            CancellationTokenSource previous;
            CancellationToken nextToken;
            long nextGeneration;

            lock (_lock)
            {
                ThrowIfDisposed();
                previous = _source;
                _source = new CancellationTokenSource();
                nextGeneration = ++_generation;
                nextToken = _source.Token;
            }

            Exception? cancelException = null;
            try
            {
                previous.Cancel();
            }
            catch (Exception ex)
            {
                cancelException = ex;
            }
            finally
            {
                previous.Dispose();
            }

            Exception? notifyException = null;
            try
            {
                NotifyGenerationChanged(nextGeneration, nextToken);
            }
            catch (Exception ex)
            {
                notifyException = ex;
            }

            if (cancelException is not null && notifyException is not null)
            {
                throw new AggregateException(cancelException, notifyException);
            }

            if (cancelException is not null)
            {
                ExceptionDispatchInfo.Capture(cancelException).Throw();
            }

            if (notifyException is not null)
            {
                ExceptionDispatchInfo.Capture(notifyException).Throw();
            }

            return nextToken;
        }

        /// <summary>
        /// 現在世代のトークンと指定した外部トークンを連結した新しい <see cref="CancellationTokenSource"/> を作成する。
        /// </summary>
        /// <param name="other">連結する外部の <see cref="CancellationToken"/>。</param>
        /// <returns>連結された <see cref="CancellationTokenSource"/>。</returns>
        /// <exception cref="ObjectDisposedException">インスタンスがすでに破棄されている場合。</exception>
        public CancellationTokenSource CreateLinkedSource(CancellationToken other)
        {
            lock (_lock)
            {
                ThrowIfDisposed();
                return CancellationTokenSource.CreateLinkedTokenSource(_source.Token, other);
            }
        }

        /// <summary>
        /// 現在世代のトークンと指定した複数の外部トークンを連結した新しい <see cref="CancellationTokenSource"/> を作成する。
        /// </summary>
        /// <param name="others">連結する外部の <see cref="CancellationToken"/> 配列。</param>
        /// <returns>連結された <see cref="CancellationTokenSource"/>。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="others"/> が <see langword="null"/> の場合。</exception>
        /// <exception cref="ObjectDisposedException">インスタンスがすでに破棄されている場合。</exception>
        public CancellationTokenSource CreateLinkedSource(params CancellationToken[] others)
        {
            Throw.IfArgumentNull(others);

            lock (_lock)
            {
                ThrowIfDisposed();
                var current = _source.Token;
                if (others.Length == 0)
                {
                    return CancellationTokenSource.CreateLinkedTokenSource(current);
                }

                var tokens = new CancellationToken[others.Length + 1];
                tokens[0] = current;
                Array.Copy(others, 0, tokens, 1, others.Length);
                return CancellationTokenSource.CreateLinkedTokenSource(tokens);
            }
        }

        /// <summary>
        /// 内部の <see cref="CancellationTokenSource"/> を破棄し、登録されているイベント購読を解除する。
        /// </summary>
        public void Dispose()
        {
            // BCL の CancellationTokenSource と同じく、Dispose はキャンセルを発火しない。
            CancellationTokenSource source;
            lock (_lock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                source = _source;
                _source = null!;
                _generationChanged = null;
                _hasPendingNotification = false;
                _pendingToken = default;
            }

            source.Dispose();
        }

        private void NotifyGenerationChanged(long generation, CancellationToken token)
        {
            Action<CancellationToken>? handler;
            lock (_lock)
            {
                if (_disposed || generation <= _lastNotifiedGeneration)
                {
                    return;
                }

                if (_isNotifying)
                {
                    if (!_hasPendingNotification || generation > _pendingGeneration)
                    {
                        _hasPendingNotification = true;
                        _pendingToken = token;
                        _pendingGeneration = generation;
                    }

                    return;
                }

                handler = _generationChanged;
                if (handler is null)
                {
                    _lastNotifiedGeneration = generation;
                    return;
                }

                _isNotifying = true;
                _lastNotifiedGeneration = generation;
            }

            var tokenToNotify = token;
            while (true)
            {
                var completedNormally = false;
                try
                {
                    handler.Invoke(tokenToNotify);
                    completedNormally = true;
                }
                finally
                {
                    lock (_lock)
                    {
                        if (
                            !completedNormally
                            || _disposed
                            || !_hasPendingNotification
                            || _pendingGeneration <= _lastNotifiedGeneration
                        )
                        {
                            _isNotifying = false;
                            _hasPendingNotification = false;
                            _pendingToken = default;
                            handler = null;
                        }
                        else
                        {
                            var nextHandler = _generationChanged;
                            _lastNotifiedGeneration = _pendingGeneration;
                            tokenToNotify = _pendingToken;
                            _hasPendingNotification = false;
                            _pendingToken = default;

                            if (nextHandler is null)
                            {
                                _isNotifying = false;
                                handler = null;
                            }
                            else
                            {
                                handler = nextHandler;
                            }
                        }
                    }
                }

                if (handler is null)
                {
                    return;
                }
            }
        }

        private CancellationTokenSource CaptureCurrent()
        {
            lock (_lock)
            {
                ThrowIfDisposed();
                return _source;
            }
        }

        private void ThrowIfDisposed()
        {
            Throw.IfObjectDisposed(_disposed, nameof(ReusableCancellationTokenSource));
        }
    }
}
