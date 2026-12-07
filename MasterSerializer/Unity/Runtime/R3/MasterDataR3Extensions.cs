using System;
using R3;

namespace UnityKits.MasterSerializer
{
    public static class MasterDataR3Extensions
    {
        public static Observable<bool> ObserveIsLoaded(this IMasterDataProvider provider, bool replayCurrent = true)
        {
            if (provider == null)
            {
                throw new ArgumentNullException(nameof(provider));
            }

            return new IsLoadedObservable(provider, replayCurrent);
        }

        public static Observable<TDatabase> ObserveDatabase<TDatabase>(
            this IMasterDataProvider<TDatabase> provider,
            bool replayCurrent = true
        )
            where TDatabase : class
        {
            if (provider == null)
            {
                throw new ArgumentNullException(nameof(provider));
            }

            return new DatabaseObservable<TDatabase>(provider, replayCurrent);
        }

        public static Observable<MasterDataLoadedEventArgs<TDatabase>> ObserveLoaded<TDatabase>(
            this IMasterDataProvider<TDatabase> provider
        )
            where TDatabase : class
        {
            if (provider == null)
            {
                throw new ArgumentNullException(nameof(provider));
            }

            return new LoadedObservable<TDatabase>(provider);
        }

        public static Observable<MasterDataLoadFailedEventArgs> ObserveLoadFailed(this IMasterDataProvider provider)
        {
            if (provider == null)
            {
                throw new ArgumentNullException(nameof(provider));
            }

            return new LoadFailedObservable(provider);
        }

        public static Observable<Unit> ObserveUnloaded(this IMasterDataProvider provider)
        {
            if (provider == null)
            {
                throw new ArgumentNullException(nameof(provider));
            }

            return new UnloadedObservable(provider);
        }
    }
}
