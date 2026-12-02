using System;
using System.Collections.Generic;
using System.Threading;

namespace UnityKits.Foundation.Threading
{
    // キャンセルのコールバックはロックの外で実行する。コールバックからこのオブジェクトを触っても詰まらない
    // 差し替えられた世代は、進行中のキャンセルと競合しないよう Dispose のときまで破棄しない
    public sealed class ReusableCancellationTokenSource : IDisposable
    {
        private readonly object _lock = new object();
        private readonly List<CancellationTokenSource> _retiredSources = new List<CancellationTokenSource>();
        private CancellationTokenSource _source = new CancellationTokenSource();
        private bool _disposed;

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
            CancellationTokenSource source = CaptureCurrent();
            source.Cancel();
        }

        public void CancelAfter(TimeSpan delay)
        {
            CancellationTokenSource source = CaptureCurrent();
            source.CancelAfter(delay);
        }

        public void Reset()
        {
            lock (_lock)
            {
                ThrowIfDisposed();

                if (!_source.IsCancellationRequested)
                {
                    return;
                }

                _retiredSources.Add(_source);
                _source = new CancellationTokenSource();
            }
        }

        public void Dispose()
        {
            List<CancellationTokenSource> toDispose;
            lock (_lock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                toDispose = new List<CancellationTokenSource>(_retiredSources) { _source };
                _retiredSources.Clear();
            }

            foreach (CancellationTokenSource source in toDispose)
            {
                source.Dispose();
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
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(ReusableCancellationTokenSource));
            }
        }
    }
}
