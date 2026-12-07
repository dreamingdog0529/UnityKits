using System;
using System.Threading;
using R3;

namespace UnityKits.LitMotionExtensions
{
    // レジストリ側に Subject を常駐させず、購読中のみ C# event へ接続することで未購読コストとリークを防ぐ。
    internal sealed class MotionRegisteredObservable<TTargetKey, THandle>
        : Observable<MotionSlotEvent<TTargetKey, THandle>>
        where TTargetKey : IEquatable<TTargetKey>
        where THandle : IEquatable<THandle>
    {
        private readonly IMotionSlotEventSource<TTargetKey, THandle> _source;

        public MotionRegisteredObservable(IMotionSlotEventSource<TTargetKey, THandle> source)
        {
            _source = source;
        }

        protected override IDisposable SubscribeCore(Observer<MotionSlotEvent<TTargetKey, THandle>> observer)
        {
            return new Subscription(_source, observer);
        }

        private sealed class Subscription : IDisposable
        {
            private IMotionSlotEventSource<TTargetKey, THandle>? _source;
            private Action<MotionSlotEvent<TTargetKey, THandle>>? _handler;

            public Subscription(
                IMotionSlotEventSource<TTargetKey, THandle> source,
                Observer<MotionSlotEvent<TTargetKey, THandle>> observer
            )
            {
                _source = source;
                _handler = observer.OnNext;
                source.MotionRegistered += _handler;
            }

            public void Dispose()
            {
                Action<MotionSlotEvent<TTargetKey, THandle>>? handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                IMotionSlotEventSource<TTargetKey, THandle>? source = Interlocked.Exchange(ref _source, null);
                if (source is not null)
                {
                    source.MotionRegistered -= handler;
                }
            }
        }
    }

    internal sealed class MotionReplacedObservable<TTargetKey, THandle>
        : Observable<MotionSlotEvent<TTargetKey, THandle>>
        where TTargetKey : IEquatable<TTargetKey>
        where THandle : IEquatable<THandle>
    {
        private readonly IMotionSlotEventSource<TTargetKey, THandle> _source;

        public MotionReplacedObservable(IMotionSlotEventSource<TTargetKey, THandle> source)
        {
            _source = source;
        }

        protected override IDisposable SubscribeCore(Observer<MotionSlotEvent<TTargetKey, THandle>> observer)
        {
            return new Subscription(_source, observer);
        }

        private sealed class Subscription : IDisposable
        {
            private IMotionSlotEventSource<TTargetKey, THandle>? _source;
            private Action<MotionSlotEvent<TTargetKey, THandle>>? _handler;

            public Subscription(
                IMotionSlotEventSource<TTargetKey, THandle> source,
                Observer<MotionSlotEvent<TTargetKey, THandle>> observer
            )
            {
                _source = source;
                _handler = observer.OnNext;
                source.MotionReplaced += _handler;
            }

            public void Dispose()
            {
                Action<MotionSlotEvent<TTargetKey, THandle>>? handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                IMotionSlotEventSource<TTargetKey, THandle>? source = Interlocked.Exchange(ref _source, null);
                if (source is not null)
                {
                    source.MotionReplaced -= handler;
                }
            }
        }
    }

    internal sealed class MotionStoppedObservable<TTargetKey, THandle>
        : Observable<MotionSlotEvent<TTargetKey, THandle>>
        where TTargetKey : IEquatable<TTargetKey>
        where THandle : IEquatable<THandle>
    {
        private readonly IMotionSlotEventSource<TTargetKey, THandle> _source;

        public MotionStoppedObservable(IMotionSlotEventSource<TTargetKey, THandle> source)
        {
            _source = source;
        }

        protected override IDisposable SubscribeCore(Observer<MotionSlotEvent<TTargetKey, THandle>> observer)
        {
            return new Subscription(_source, observer);
        }

        private sealed class Subscription : IDisposable
        {
            private IMotionSlotEventSource<TTargetKey, THandle>? _source;
            private Action<MotionSlotEvent<TTargetKey, THandle>>? _handler;

            public Subscription(
                IMotionSlotEventSource<TTargetKey, THandle> source,
                Observer<MotionSlotEvent<TTargetKey, THandle>> observer
            )
            {
                _source = source;
                _handler = observer.OnNext;
                source.MotionStopped += _handler;
            }

            public void Dispose()
            {
                Action<MotionSlotEvent<TTargetKey, THandle>>? handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                IMotionSlotEventSource<TTargetKey, THandle>? source = Interlocked.Exchange(ref _source, null);
                if (source is not null)
                {
                    source.MotionStopped -= handler;
                }
            }
        }
    }

    internal sealed class EntryCountObservable<TTargetKey, THandle> : Observable<int>
        where TTargetKey : IEquatable<TTargetKey>
        where THandle : IEquatable<THandle>
    {
        private readonly IMotionSlotEventSource<TTargetKey, THandle> _source;
        private readonly bool _replayCurrent;

        public EntryCountObservable(IMotionSlotEventSource<TTargetKey, THandle> source, bool replayCurrent)
        {
            _source = source;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<int> observer)
        {
            if (_replayCurrent)
            {
                observer.OnNext(_source.EntryCount);
            }

            return new Subscription(_source, observer);
        }

        private sealed class Subscription : IDisposable
        {
            private IMotionSlotEventSource<TTargetKey, THandle>? _source;
            private Action<int>? _handler;

            public Subscription(IMotionSlotEventSource<TTargetKey, THandle> source, Observer<int> observer)
            {
                _source = source;
                _handler = observer.OnNext;
                source.EntryCountChanged += _handler;
            }

            public void Dispose()
            {
                Action<int>? handler = Interlocked.Exchange(ref _handler, null);
                if (handler is null)
                {
                    return;
                }

                IMotionSlotEventSource<TTargetKey, THandle>? source = Interlocked.Exchange(ref _source, null);
                if (source is not null)
                {
                    source.EntryCountChanged -= handler;
                }
            }
        }
    }
}
