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
            if (_replayCurrent)
            {
                observer.OnNext(_progress.CurrentValue);
            }

            return new ProgressSubscription(_progress, observer);
        }

        private sealed class ProgressSubscription : IDisposable
        {
            private CompositeProgress? _progress;
            private Action<float>? _handler;

            public ProgressSubscription(CompositeProgress progress, Observer<float> observer)
            {
                _progress = progress;
                _handler = observer.OnNext;
                progress.ProgressChanged += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var progress = Interlocked.Exchange(ref _progress, null);
                if (progress is not null)
                {
                    progress.ProgressChanged -= handler;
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
            if (_replayCurrent)
            {
                observer.OnNext(_source.Token);
            }

            return new GenerationSubscription(_source, observer);
        }

        private sealed class GenerationSubscription : IDisposable
        {
            private ReusableCancellationTokenSource? _source;
            private Action<CancellationToken>? _handler;

            public GenerationSubscription(ReusableCancellationTokenSource source, Observer<CancellationToken> observer)
            {
                _source = source;
                _handler = observer.OnNext;
                source.GenerationChanged += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                var source = Interlocked.Exchange(ref _source, null);
                if (source is not null)
                {
                    source.GenerationChanged -= handler;
                }
            }
        }
    }
}
