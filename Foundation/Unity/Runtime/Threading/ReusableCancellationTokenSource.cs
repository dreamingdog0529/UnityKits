using System;
using System.Threading;

namespace UnityKits.Foundation.Threading
{
    public sealed class ReusableCancellationTokenSource : IDisposable
    {
        private readonly object _lock = new object();
        private CancellationTokenSource _source = new CancellationTokenSource();
        private long _generation;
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

        public event Action<CancellationToken>? GenerationChanged;

        public ReusableCancellationTokenSource Cancel()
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

            return this;
        }

        public ReusableCancellationTokenSource CancelAfter(TimeSpan delay)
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

            return this;
        }

        public ReusableCancellationTokenSource CancelAfter(int millisecondsDelay)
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

            return this;
        }

        public ReusableCancellationTokenSource Reset()
        {
            CancellationTokenSource? previous;
            CancellationToken nextToken;
            lock (_lock)
            {
                ThrowIfDisposed();

                if (!_source.IsCancellationRequested)
                {
                    return this;
                }

                previous = _source;
                _source = new CancellationTokenSource();
                _generation++;
                nextToken = _source.Token;
            }

            previous.Dispose();
            GenerationChanged?.Invoke(nextToken);
            return this;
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
                _generation++;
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

            GenerationChanged?.Invoke(nextToken);
            return nextToken;
        }

        public CancellationTokenSource CreateLinkedSource(CancellationToken other)
        {
            return CancellationTokenSource.CreateLinkedTokenSource(Token, other);
        }

        public CancellationTokenSource CreateLinkedSource(params CancellationToken[] others)
        {
            Throw.IfArgumentNull(others);

            var current = Token;
            if (others.Length == 0)
            {
                return CancellationTokenSource.CreateLinkedTokenSource(current);
            }

            var tokens = new CancellationToken[others.Length + 1];
            tokens[0] = current;
            Array.Copy(others, 0, tokens, 1, others.Length);
            return CancellationTokenSource.CreateLinkedTokenSource(tokens);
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
                GenerationChanged = null;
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
            Throw.IfObjectDisposed(_disposed, nameof(ReusableCancellationTokenSource));
        }
    }
}
