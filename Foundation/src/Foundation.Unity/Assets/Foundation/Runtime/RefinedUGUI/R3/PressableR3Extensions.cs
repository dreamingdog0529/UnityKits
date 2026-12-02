#if REFINEDUGUI_SUPPORT_R3
using System.Threading;
using R3;
using UnityEngine.EventSystems;

namespace RefinedUGUI
{
    public static class PressableR3Extensions
    {
        public static Observable<PointerEventData> OnPressAsObservable(this Pressable pressable, CancellationToken cancellationToken = default)
        {
            return EventObservable.FromEvent<PointerEventData>(pressable, h => pressable.Pressed += h, h => pressable.Pressed -= h, cancellationToken);
        }

        public static Observable<PointerEventData> OnReleaseAsObservable(this Pressable pressable, CancellationToken cancellationToken = default)
        {
            return EventObservable.FromEvent<PointerEventData>(pressable, h => pressable.Released += h, h => pressable.Released -= h, cancellationToken);
        }

        public static Observable<PointerEventData> OnClickAsObservable(this Pressable pressable, CancellationToken cancellationToken = default)
        {
            return EventObservable.FromEvent<PointerEventData>(pressable, h => pressable.Clicked += h, h => pressable.Clicked -= h, cancellationToken);
        }

        public static Observable<PointerEventData> OnEnterAsObservable(this Pressable pressable, CancellationToken cancellationToken = default)
        {
            return EventObservable.FromEvent<PointerEventData>(pressable, h => pressable.Entered += h, h => pressable.Entered -= h, cancellationToken);
        }

        public static Observable<PointerEventData> OnExitAsObservable(this Pressable pressable, CancellationToken cancellationToken = default)
        {
            return EventObservable.FromEvent<PointerEventData>(pressable, h => pressable.Exited += h, h => pressable.Exited -= h, cancellationToken);
        }

        public static Observable<bool> OnInteractableStateChangedAsObservable(this Pressable pressable, CancellationToken cancellationToken = default)
        {
            return EventObservable.FromEvent<bool>(pressable, h => pressable.InteractableStateChanged += h, h => pressable.InteractableStateChanged -= h, cancellationToken);
        }

        public static Observable<bool> OnFocusChangedAsObservable(this Pressable pressable, CancellationToken cancellationToken = default)
        {
            return EventObservable.FromEvent<bool>(pressable, h => pressable.FocusChanged += h, h => pressable.FocusChanged -= h, cancellationToken);
        }

        public static Observable<BaseEventData> OnCancelledAsObservable(this Pressable pressable, CancellationToken cancellationToken = default)
        {
            return EventObservable.FromEvent<BaseEventData>(pressable, h => pressable.Cancelled += h, h => pressable.Cancelled -= h, cancellationToken);
        }
    }
}
#endif
