#if REFINEDUGUI_SUPPORT_R3
using System;
using System.Threading;
using R3;
using UnityEngine;

namespace RefinedUGUI
{
    internal static class EventObservable
    {
        public static Observable<T> FromEvent<T>(MonoBehaviour owner, Action<Action<T>> addHandler, Action<Action<T>> removeHandler, CancellationToken cancellationToken)
        {
            return Observable.Defer(() =>
            {
                if (cancellationToken.IsCancellationRequested)
                    return Observable.Empty<T>();

                var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(owner.destroyCancellationToken, cancellationToken);

                return Observable.FromEvent(addHandler, removeHandler, linkedCts.Token).Do(onDispose: linkedCts.Dispose);
            });
        }
    }
}
#endif
