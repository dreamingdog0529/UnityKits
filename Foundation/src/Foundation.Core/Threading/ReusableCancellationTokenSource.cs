using System;
using System.Collections.Generic;
using System.Threading;

namespace Foundation.Threading
{
    /// <summary>
    /// キャンセルしても使い回せる <see cref="CancellationTokenSource"/>。
    /// キャンセル後に <see cref="Reset"/> すると新しい世代へ差し替わり、
    /// 新しい <see cref="Token"/> が取れる。差し替え前のトークンは
    /// キャンセルされたまま戻らない。
    /// キャンセルされていない間の <see cref="Reset"/> は何もせず、
    /// 既存のトークンはそのまま有効。
    /// </summary>
    /// <remarks>
    /// キャンセルのコールバックはロックの外で実行される。コールバックから
    /// このオブジェクトを触っても詰まらない。
    /// 差し替えられた世代は、進行中のキャンセルと競合しないよう
    /// <see cref="Dispose"/> のときまで破棄しない。
    /// </remarks>
    public sealed class ReusableCancellationTokenSource : IDisposable
    {
        private readonly object _lock = new object();
        private readonly List<CancellationTokenSource> _retiredSources =
            new List<CancellationTokenSource>();
        private CancellationTokenSource _source = new CancellationTokenSource();
        private bool _disposed;

        /// <summary>現在の世代のトークン。</summary>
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

        /// <summary>現在の世代がキャンセル済みか。</summary>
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

        /// <summary>現在の世代をキャンセルする。</summary>
        public void Cancel()
        {
            CancellationTokenSource source = CaptureCurrent();
            source.Cancel();
        }

        /// <summary>現在の世代を、遅延のあとにキャンセルする。</summary>
        public void CancelAfter(TimeSpan delay)
        {
            CancellationTokenSource source = CaptureCurrent();
            source.CancelAfter(delay);
        }

        /// <summary>
        /// キャンセル済みなら新しい世代へ差し替える。
        /// まだキャンセルされていなければ何もしない。
        /// </summary>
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
