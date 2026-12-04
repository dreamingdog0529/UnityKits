using System;
using System.Threading;

namespace UnityKits.Foundation.Threading
{
    public sealed class ReusableCancellationTokenSource : IDisposable
    {
        private readonly object _lock = new object();
        private CancellationTokenSource _source = new CancellationTokenSource();
        private bool _disposed;

        public ReusableCancellationTokenSource() { }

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

        public void CancelAfter(TimeSpan delay)
        {
            var source = CaptureCurrent();
            try
            {
                source.CancelAfter(delay);
            }
            catch (ObjectDisposedException)
            {
                lock (_lock)
                {
                    ThrowIfDisposed();
                }
            }
        }

        public void CancelAfter(int millisecondsDelay)
        {
            var source = CaptureCurrent();
            try
            {
                source.CancelAfter(millisecondsDelay);
            }
            catch (ObjectDisposedException)
            {
                lock (_lock)
                {
                    ThrowIfDisposed();
                }
            }
        }

        public void Reset()
        {
            CancellationTokenSource? previous;
            lock (_lock)
            {
                ThrowIfDisposed();

                if (!_source.IsCancellationRequested)
                {
                    return;
                }

                previous = _source;
                _source = new CancellationTokenSource();
            }

            previous.Dispose();
        }

        public CancellationToken CancelAndReset()
        {
            CancellationTokenSource previous;
            CancellationToken nextToken;
            lock (_lock)
            {
                ThrowIfDisposed();
                previous = _source;
                _source = new CancellationTokenSource();
                nextToken = _source.Token;
            }

            try
            {
                previous.Cancel();
            }
            finally
            {
                previous.Dispose();
            }

            return nextToken;
        }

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
            }

            source.Dispose();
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
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(ReusableCancellationTokenSource));
            }
        }
    }
}
