#if REFINEDUGUI_SUPPORT_R3
using System;
using System.Threading;
using R3;
using UnityEngine.EventSystems;

namespace RefinedUGUI
{
    public static class PressableR3Extensions
    {
        public static Observable<PointerEventData> OnPressAsObservable(
            this Pressable pressable,
            CancellationToken cancellationToken = default
        )
        {
            return ObservableFromEvent<PointerEventData>(
                pressable,
                h => pressable.Pressed += h,
                h => pressable.Pressed -= h,
                cancellationToken
            );
        }

        public static Observable<PointerEventData> OnReleaseAsObservable(
            this Pressable pressable,
            CancellationToken cancellationToken = default
        )
        {
            return ObservableFromEvent<PointerEventData>(
                pressable,
                h => pressable.Released += h,
                h => pressable.Released -= h,
                cancellationToken
            );
        }

        public static Observable<PointerEventData> OnClickAsObservable(
            this Pressable pressable,
            CancellationToken cancellationToken = default
        )
        {
            return ObservableFromEvent<PointerEventData>(
                pressable,
                h => pressable.Clicked += h,
                h => pressable.Clicked -= h,
                cancellationToken
            );
        }

        public static Observable<PointerEventData> OnEnterAsObservable(
            this Pressable pressable,
            CancellationToken cancellationToken = default
        )
        {
            return ObservableFromEvent<PointerEventData>(
                pressable,
                h => pressable.Entered += h,
                h => pressable.Entered -= h,
                cancellationToken
            );
        }

        public static Observable<PointerEventData> OnExitAsObservable(
            this Pressable pressable,
            CancellationToken cancellationToken = default
        )
        {
            return ObservableFromEvent<PointerEventData>(
                pressable,
                h => pressable.Exited += h,
                h => pressable.Exited -= h,
                cancellationToken
            );
        }

        public static Observable<bool> OnInteractableStateChangedAsObservable(
            this Pressable pressable,
            CancellationToken cancellationToken = default
        )
        {
            return ObservableFromEvent<bool>(
                pressable,
                h => pressable.InteractableStateChanged += h,
                h => pressable.InteractableStateChanged -= h,
                cancellationToken
            );
        }

        private static Observable<T> ObservableFromEvent<T>(
            Pressable pressable,
            Action<Action<T>> addHandler,
            Action<Action<T>> removeHandler,
            CancellationToken cancellationToken
        )
        {
            // 購読ごとに linkedCts を作る。購読が複数あっても互いに影響しない
            return Observable.Defer(() =>
            {
                if (cancellationToken.IsCancellationRequested)
                    return Observable.Empty<T>();

                var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
                    pressable.destroyCancellationToken,
                    cancellationToken
                );

                return Observable
                    .FromEvent(addHandler, removeHandler, linkedCts.Token)
                    .Do(onDispose: linkedCts.Dispose);
            });
        }
    }
}
#endif
