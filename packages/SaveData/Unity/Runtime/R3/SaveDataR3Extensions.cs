using System;
using R3;
using UnityKits.SaveData.R3;

namespace UnityKits.SaveData.Sessions
{
    public static class SaveSessionR3Extensions
    {
        public static Observable<bool> ObserveIsDirty(this ISaveSession session, bool replayCurrent = true)
        {
            if (session is null)
                throw new ArgumentNullException(nameof(session));
            return new SaveSessionIsDirtyObservable(session, replayCurrent);
        }

        public static Observable<Unit> ObserveLoaded(this ISaveSession session)
        {
            if (session is null)
                throw new ArgumentNullException(nameof(session));
            return new SaveSessionLoadedObservable(session);
        }

        public static Observable<Unit> ObserveCommitted(this ISaveSession session)
        {
            if (session is null)
                throw new ArgumentNullException(nameof(session));
            return new SaveSessionCommittedObservable(session);
        }
    }
}

namespace UnityKits.SaveData.Documents
{
    public static class SaveDocumentR3Extensions
    {
        public static Observable<T> ObserveValue<T>(this IDoc<T> doc, bool replayCurrent = true)
            where T : class
        {
            if (doc is null)
                throw new ArgumentNullException(nameof(doc));
            return new DocValueObservable<T>(doc, replayCurrent);
        }

        public static Observable<DocChange<T>> ObserveChanged<T>(this IDoc<T> doc, bool replayCurrent = false)
            where T : class
        {
            if (doc is null)
                throw new ArgumentNullException(nameof(doc));
            return new DocChangedObservable<T>(doc, replayCurrent);
        }

        public static Observable<BagChange<TKey, T>> ObserveChanged<TKey, T>(this IBag<TKey, T> bag)
            where TKey : notnull
            where T : class
        {
            if (bag is null)
                throw new ArgumentNullException(nameof(bag));
            return new BagChangedObservable<TKey, T>(bag);
        }

        public static Observable<int> ObserveCount<TKey, T>(this IBag<TKey, T> bag, bool replayCurrent = true)
            where TKey : notnull
            where T : class
        {
            if (bag is null)
                throw new ArgumentNullException(nameof(bag));
            return new BagCountObservable<TKey, T>(bag, replayCurrent);
        }
    }
}
