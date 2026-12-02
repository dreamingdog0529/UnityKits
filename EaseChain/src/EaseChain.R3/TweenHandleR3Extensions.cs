using System;
using R3;

namespace UnityKits.EaseChain
{
    public static class TweenHandleR3Extensions
    {
        public static Observable<float> ObserveProgress(this TweenHandle handle)
        {
            return new ProgressObservable(handle);
        }

        private sealed class ProgressObservable : Observable<float>
        {
            private readonly TweenHandle _handle;

            public ProgressObservable(TweenHandle handle)
            {
                _handle = handle;
            }

            protected override IDisposable SubscribeCore(Observer<float> observer)
            {
                return new Subscription(_handle, observer);
            }
        }

        private sealed class Subscription : IDisposable
        {
            private readonly TweenHandle _handle;
            private readonly Observer<float> _observer;
            private bool _disposed;
            private bool _terminated;
            private bool _hasLast;
            private float _last;

            public Subscription(TweenHandle handle, Observer<float> observer)
            {
                _handle = handle;
                _observer = observer;
                if (!handle.IsAlive)
                {
                    _terminated = true;
                    observer.OnCompleted(Result.Success);
                    return;
                }
                TweenEngine.Updated += OnUpdated;
                TweenEngine.Finished += OnFinished;
            }

            public void Dispose()
            {
                _disposed = true;
                Unsubscribe();
            }

            private void OnUpdated()
            {
                if (_disposed || _terminated || !_handle.IsAlive)
                {
                    return;
                }
                Emit(_handle.Progress);
            }

            private void OnFinished(TweenFinishInfo info)
            {
                if (_disposed || _terminated || info.Handle != _handle)
                {
                    return;
                }
                Emit(info.Progress);
                _terminated = true;
                _observer.OnCompleted(Result.Success);
                Unsubscribe();
            }

            private void Emit(float value)
            {
                if (_hasLast && _last == value)
                {
                    return;
                }
                _hasLast = true;
                _last = value;
                _observer.OnNext(value);
            }

            private void Unsubscribe()
            {
                TweenEngine.Updated -= OnUpdated;
                TweenEngine.Finished -= OnFinished;
            }
        }
    }
}
