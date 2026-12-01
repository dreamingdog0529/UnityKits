using System;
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
    /// キャンセルのコールバックはロックの中で同期実行される。
    /// コールバックからこのオブジェクトを触る場合は、その前提で扱うこと。
    /// </remarks>
    public sealed class ReusableCancellationTokenSource : IDisposable
    {
        private readonly object _lock = new object();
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
            lock (_lock)
            {
                ThrowIfDisposed();
                _source.Cancel();
            }
        }

        /// <summary>現在の世代を、遅延のあとにキャンセルする。</summary>
        public void CancelAfter(TimeSpan delay)
        {
            lock (_lock)
            {
                ThrowIfDisposed();
                _source.CancelAfter(delay);
            }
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

                _source.Dispose();
                _source = new CancellationTokenSource();
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _source.Dispose();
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
