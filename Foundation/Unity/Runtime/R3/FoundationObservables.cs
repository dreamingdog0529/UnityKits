using System;
using System.Threading;
using R3;
using UnityKits.Foundation.Progress;
using UnityKits.Foundation.Threading;

namespace UnityKits.Foundation
{
    // コア側に Subject や ReactiveProperty を常駐させない。購読中のみイベントへ接続して未購読コストとリークを防ぐため。
    internal sealed class ProgressObservable : Observable<float>
    {
        private readonly CompositeProgress _progress;
        private readonly bool _replayCurrent;

        public ProgressObservable(CompositeProgress progress, bool replayCurrent)
        {
            _progress = progress;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<float> observer)
        {
            if (!_replayCurrent)
            {
                return new ProgressSubscription(_progress, observer, initializing: false);
            }

            var subscription = new ProgressSubscription(_progress, observer, initializing: true);
            try
            {
                var initial = _progress.CurrentValue;
                observer.OnNext(initial);

                if (observer.IsDisposed || !subscription.FinishInitialization(initial))
                {
                    subscription.Dispose();
                    return Disposable.Empty;
                }

                return subscription;
            }
            catch
            {
                subscription.Dispose();
                throw;
            }
        }

        private sealed class ProgressSubscription : IDisposable
        {
            private readonly object _gate = new object();
            private readonly Observer<float> _observer;
            private CompositeProgress? _progress;
            private bool _disposed;
            private bool _initializing;
            private bool _isEmitting;
            private bool _hasPending;
            private float _pendingValue;

            public ProgressSubscription(CompositeProgress progress, Observer<float> observer, bool initializing)
            {
                _progress = progress;
                _observer = observer;
                _initializing = initializing;
                progress.ProgressChanged += OnProgressChanged;
            }

            public bool FinishInitialization(float initialValue)
            {
                float pendingValue;
                lock (_gate)
                {
                    _initializing = false;
                    if (_disposed || _observer.IsDisposed)
                    {
                        _hasPending = false;
                        return false;
                    }

                    if (!_hasPending || _pendingValue.Equals(initialValue))
                    {
                        _hasPending = false;
                        return true;
                    }

                    pendingValue = _pendingValue;
                    _hasPending = false;
                    _isEmitting = true;
                }

                DrainEmit(pendingValue);
                return !_observer.IsDisposed;
            }

            private void OnProgressChanged(float value)
            {
                lock (_gate)
                {
                    if (_disposed || _observer.IsDisposed)
                    {
                        return;
                    }

                    if (_initializing || _isEmitting)
                    {
                        _hasPending = true;
                        _pendingValue = value;
                        return;
                    }

                    _isEmitting = true;
                }

                DrainEmit(value);
            }

            private void DrainEmit(float initialValue)
            {
                var current = initialValue;
                while (true)
                {
                    var completedNormally = false;
                    bool hasNext;

                    try
                    {
                        _observer.OnNext(current);
                        completedNormally = true;
                    }
                    finally
                    {
                        lock (_gate)
                        {
                            if (!completedNormally || _disposed || _observer.IsDisposed || !_hasPending)
                            {
                                _isEmitting = false;
                                if (!completedNormally || _disposed || _observer.IsDisposed)
                                {
                                    _hasPending = false;
                                }

                                hasNext = false;
                            }
                            else
                            {
                                current = _pendingValue;
                                _hasPending = false;
                                hasNext = true;
                            }
                        }
                    }

                    if (!hasNext)
                    {
                        return;
                    }
                }
            }

            public void Dispose()
            {
                CompositeProgress? progress;
                lock (_gate)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    _disposed = true;
                    _hasPending = false;
                    progress = _progress;
                    _progress = null;
                }

                if (progress is not null)
                {
                    progress.ProgressChanged -= OnProgressChanged;
                }
            }
        }
    }

    internal sealed class GenerationObservable : Observable<CancellationToken>
    {
        private readonly ReusableCancellationTokenSource _source;
        private readonly bool _replayCurrent;

        public GenerationObservable(ReusableCancellationTokenSource source, bool replayCurrent)
        {
            _source = source;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<CancellationToken> observer)
        {
            if (!_replayCurrent)
            {
                return new GenerationSubscription(_source, observer, initializing: false);
            }

            var subscription = new GenerationSubscription(_source, observer, initializing: true);
            try
            {
                var initial = _source.Token;
                observer.OnNext(initial);

                if (observer.IsDisposed || !subscription.FinishInitialization(initial))
                {
                    subscription.Dispose();
                    return Disposable.Empty;
                }

                return subscription;
            }
            catch
            {
                subscription.Dispose();
                throw;
            }
        }

        private sealed class GenerationSubscription : IDisposable
        {
            private readonly object _gate = new object();
            private readonly Observer<CancellationToken> _observer;
            private ReusableCancellationTokenSource? _source;
            private bool _disposed;
            private bool _initializing;
            private bool _isEmitting;
            private bool _hasPending;
            private CancellationToken _pendingToken;

            public GenerationSubscription(
                ReusableCancellationTokenSource source,
                Observer<CancellationToken> observer,
                bool initializing
            )
            {
                _source = source;
                _observer = observer;
                _initializing = initializing;
                source.GenerationChanged += OnGenerationChanged;
            }

            public bool FinishInitialization(CancellationToken initialToken)
            {
                CancellationToken pendingToken;
                lock (_gate)
                {
                    _initializing = false;
                    if (_disposed || _observer.IsDisposed)
                    {
                        _hasPending = false;
                        _pendingToken = default;
                        return false;
                    }

                    if (!_hasPending || _pendingToken.Equals(initialToken))
                    {
                        _hasPending = false;
                        _pendingToken = default;
                        return true;
                    }

                    pendingToken = _pendingToken;
                    _hasPending = false;
                    _pendingToken = default;
                    _isEmitting = true;
                }

                DrainEmit(pendingToken);
                return !_observer.IsDisposed;
            }

            private void OnGenerationChanged(CancellationToken token)
            {
                lock (_gate)
                {
                    if (_disposed || _observer.IsDisposed)
                    {
                        return;
                    }

                    if (_initializing || _isEmitting)
                    {
                        _hasPending = true;
                        _pendingToken = token;
                        return;
                    }

                    _isEmitting = true;
                }

                DrainEmit(token);
            }

            private void DrainEmit(CancellationToken initialToken)
            {
                var current = initialToken;
                while (true)
                {
                    var completedNormally = false;
                    bool hasNext;

                    try
                    {
                        _observer.OnNext(current);
                        completedNormally = true;
                    }
                    finally
                    {
                        lock (_gate)
                        {
                            if (!completedNormally || _disposed || _observer.IsDisposed || !_hasPending)
                            {
                                _isEmitting = false;
                                if (!completedNormally || _disposed || _observer.IsDisposed)
                                {
                                    _hasPending = false;
                                    _pendingToken = default;
                                }

                                hasNext = false;
                            }
                            else
                            {
                                current = _pendingToken;
                                _hasPending = false;
                                _pendingToken = default;
                                hasNext = true;
                            }
                        }
                    }

                    if (!hasNext)
                    {
                        return;
                    }
                }
            }

            public void Dispose()
            {
                ReusableCancellationTokenSource? source;
                lock (_gate)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    _disposed = true;
                    _hasPending = false;
                    _pendingToken = default;
                    source = _source;
                    _source = null;
                }

                if (source is not null)
                {
                    source.GenerationChanged -= OnGenerationChanged;
                }
            }
        }
    }
}
