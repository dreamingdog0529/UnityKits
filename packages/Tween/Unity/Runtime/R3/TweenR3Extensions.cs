using System;
using System.Collections.Generic;
using R3;
using UnityKits.Tween.Internal;

namespace UnityKits.Tween
{
    public static class TweenR3Extensions
    {
        public static IDisposable ToDisposable(this TweenHandle handle)
        {
            return new TweenDisposable(handle);
        }

        public static TweenHandle AddTo(this TweenHandle handle, ref DisposableBag disposables)
        {
            disposables.Add(new TweenDisposable(handle));
            return handle;
        }

        public static TweenHandle AddTo(this TweenHandle handle, ICollection<IDisposable> disposables)
        {
            if (disposables is null)
            {
                throw new ArgumentNullException(nameof(disposables));
            }

            disposables.Add(new TweenDisposable(handle));
            return handle;
        }

        public static Observable<Unit> ObserveCompleted(this TweenHandle handle)
        {
            return Observable.Create<Unit, TweenHandle>(handle, static (observer, h) =>
            {
                if (!h.TryGetRunner(out var runner) || !runner.IsActive(h))
                {
                    observer.OnCompleted();
                    return Disposable.Empty;
                }

                var node = new ObserverWaiterNode(observer);
                if (!runner.AttachWaiter(h, node))
                {
                    observer.OnCompleted();
                    return Disposable.Empty;
                }

                return node;
            });
        }

        private sealed class TweenDisposable : IDisposable
        {
            private TweenHandle _handle;

            public TweenDisposable(TweenHandle handle)
            {
                _handle = handle;
            }

            public void Dispose()
            {
                var handle = _handle;
                _handle = default;
                handle.Cancel();
            }
        }

        private sealed class ObserverWaiterNode : ITweenWaiterNode, IDisposable
        {
            private Observer<Unit>? _observer;

            public ObserverWaiterNode(Observer<Unit> observer)
            {
                _observer = observer;
            }

            public ITweenWaiterNode? Next { get; set; }

            public void NotifyCompleted()
            {
                var observer = _observer;
                _observer = null;
                if (observer is not null)
                {
                    observer.OnNext(Unit.Default);
                    observer.OnCompleted();
                }
            }

            public void NotifyCanceled()
            {
                var observer = _observer;
                _observer = null;
                observer?.OnCompleted();
            }

            public void Dispose()
            {
                _observer = null;
            }
        }
    }
}
