using System;
using R3;

namespace UnityKits.Lifecycle.R3
{
    public static class AppLifecycleR3Extensions
    {
        public static Observable<bool> ObserveIsPaused(this IAppLifecycle lifecycle, bool replayCurrent = true)
        {
            if (lifecycle is null)
            {
                throw new ArgumentNullException(nameof(lifecycle));
            }

            return new IsPausedObservable(lifecycle, replayCurrent);
        }

        public static Observable<bool> ObserveIsFocused(this IAppLifecycle lifecycle, bool replayCurrent = true)
        {
            if (lifecycle is null)
            {
                throw new ArgumentNullException(nameof(lifecycle));
            }

            return new IsFocusedObservable(lifecycle, replayCurrent);
        }

        public static Observable<Unit> ObserveLowMemory(this IAppLifecycle lifecycle)
        {
            if (lifecycle is null)
            {
                throw new ArgumentNullException(nameof(lifecycle));
            }

            return new LowMemoryObservable(lifecycle);
        }

        public static Observable<Unit> ObserveQuitting(this IAppLifecycle lifecycle, bool replayCurrent = true)
        {
            if (lifecycle is null)
            {
                throw new ArgumentNullException(nameof(lifecycle));
            }

            return new QuittingObservable(lifecycle, replayCurrent);
        }
    }
}
