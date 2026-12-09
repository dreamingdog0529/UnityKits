using System;
using System.Threading;
using R3;

namespace UnityKits.Movement.R3
{
    internal sealed class NavMeshIsNavigatingObservable : Observable<bool>
    {
        private readonly NavMeshDriver _driver;
        private readonly bool _replayCurrent;

        public NavMeshIsNavigatingObservable(NavMeshDriver driver, bool replayCurrent)
        {
            _driver = driver;
            _replayCurrent = replayCurrent;
        }

        protected override IDisposable SubscribeCore(Observer<bool> observer)
        {
            if (_replayCurrent)
            {
                observer.OnNext(_driver.IsNavigating);
            }

            return new Subscription(_driver, observer);
        }

        private sealed class Subscription : IDisposable
        {
            private NavMeshDriver _driver;
            private Action<bool> _handler;

            public Subscription(NavMeshDriver driver, Observer<bool> observer)
            {
                _driver = driver;
                _handler = observer.OnNext;
                driver.NavigatingChanged += _handler;
            }

            public void Dispose()
            {
                var handler = Interlocked.Exchange(ref _handler, null);
                if (handler == null)
                {
                    return;
                }

                var driver = Interlocked.Exchange(ref _driver, null);
                if (!ReferenceEquals(driver, null))
                {
                    driver.NavigatingChanged -= handler;
                }
            }
        }
    }
}
