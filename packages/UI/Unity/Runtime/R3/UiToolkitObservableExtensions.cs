#if UNITYKITS_UI_R3
using System;
using R3;
using UnityEngine.UIElements;

namespace UnityKits.UI.R3
{
    public static class UiToolkitObservableExtensions
    {
        public static Observable<Unit> ClickedAsObservable(this Button button, bool completeOnDetach = true)
        {
            if (button is null)
                throw new ArgumentNullException(nameof(button));

            return Observable.Create<Unit>(observer =>
            {
                void OnClicked()
                {
                    if (!button.AcceptsInput())
                        return;

                    observer.OnNext(Unit.Default);
                }

                void OnDetached(DetachFromPanelEvent _)
                {
                    observer.OnCompleted();
                }

                button.clicked += OnClicked;
                if (completeOnDetach)
                    button.RegisterCallback<DetachFromPanelEvent>(OnDetached);

                return Disposable.Create(() =>
                {
                    button.clicked -= OnClicked;
                    if (completeOnDetach)
                        button.UnregisterCallback<DetachFromPanelEvent>(OnDetached);
                });
            });
        }

        public static Observable<T> OnValueChangedAsObservable<T>(
            this INotifyValueChanged<T> control,
            bool completeOnDetach = true
        )
        {
            if (control is null)
                throw new ArgumentNullException(nameof(control));

            return Observable.Create<T>(observer =>
            {
                void OnChanged(ChangeEvent<T> evt) => observer.OnNext(evt.newValue);

                void OnDetached(DetachFromPanelEvent _) => observer.OnCompleted();

                control.RegisterValueChangedCallback(OnChanged);
                var element = control as VisualElement;
                if (completeOnDetach && element is not null)
                    element.RegisterCallback<DetachFromPanelEvent>(OnDetached);

                return Disposable.Create(() =>
                {
                    control.UnregisterValueChangedCallback(OnChanged);
                    if (completeOnDetach && element is not null)
                        element.UnregisterCallback<DetachFromPanelEvent>(OnDetached);
                });
            });
        }

        public static Observable<Unit> CancelledAsObservable(this VisualElement element, bool completeOnDetach = true)
        {
            if (element is null)
                throw new ArgumentNullException(nameof(element));

            return FromEvent<NavigationCancelEvent>(element, completeOnDetach);
        }

        public static Observable<Unit> SubmittedAsObservable(this VisualElement element, bool completeOnDetach = true)
        {
            if (element is null)
                throw new ArgumentNullException(nameof(element));

            return FromEvent<NavigationSubmitEvent>(element, completeOnDetach);
        }

        public static Observable<bool> HoverStateAsObservable(this VisualElement element, bool completeOnDetach = true)
        {
            if (element is null)
                throw new ArgumentNullException(nameof(element));

            return Observable.Create<bool>(observer =>
            {
                void OnEnter(PointerEnterEvent _) => observer.OnNext(true);
                void OnLeave(PointerLeaveEvent _) => observer.OnNext(false);
                void OnDetached(DetachFromPanelEvent _)
                {
                    observer.OnNext(false);
                    observer.OnCompleted();
                }

                element.RegisterCallback<PointerEnterEvent>(OnEnter);
                element.RegisterCallback<PointerLeaveEvent>(OnLeave);
                if (completeOnDetach)
                    element.RegisterCallback<DetachFromPanelEvent>(OnDetached);

                return Disposable.Create(() =>
                {
                    element.UnregisterCallback<PointerEnterEvent>(OnEnter);
                    element.UnregisterCallback<PointerLeaveEvent>(OnLeave);
                    if (completeOnDetach)
                        element.UnregisterCallback<DetachFromPanelEvent>(OnDetached);
                });
            });
        }

        public static Observable<bool> FocusStateAsObservable(this VisualElement element, bool completeOnDetach = true)
        {
            if (element is null)
                throw new ArgumentNullException(nameof(element));

            return Observable.Create<bool>(observer =>
            {
                void OnFocusIn(FocusInEvent _) => observer.OnNext(true);
                void OnFocusOut(FocusOutEvent _) => observer.OnNext(false);
                void OnDetached(DetachFromPanelEvent _)
                {
                    observer.OnNext(false);
                    observer.OnCompleted();
                }

                element.RegisterCallback<FocusInEvent>(OnFocusIn);
                element.RegisterCallback<FocusOutEvent>(OnFocusOut);
                if (completeOnDetach)
                    element.RegisterCallback<DetachFromPanelEvent>(OnDetached);

                return Disposable.Create(() =>
                {
                    element.UnregisterCallback<FocusInEvent>(OnFocusIn);
                    element.UnregisterCallback<FocusOutEvent>(OnFocusOut);
                    if (completeOnDetach)
                        element.UnregisterCallback<DetachFromPanelEvent>(OnDetached);
                });
            });
        }

        public static Observable<bool> PointerPressedAsObservable(
            this VisualElement element,
            bool completeOnDetach = true
        )
        {
            if (element is null)
                throw new ArgumentNullException(nameof(element));

            return Observable.Create<bool>(observer =>
            {
                void OnDown(PointerDownEvent _)
                {
                    if (!element.AcceptsInput())
                        return;

                    observer.OnNext(true);
                }

                void OnUp(PointerUpEvent _) => observer.OnNext(false);
                void OnCaptureOut(PointerCaptureOutEvent _) => observer.OnNext(false);
                void OnDetached(DetachFromPanelEvent _)
                {
                    observer.OnNext(false);
                    observer.OnCompleted();
                }

                element.RegisterCallback<PointerDownEvent>(OnDown);
                element.RegisterCallback<PointerUpEvent>(OnUp);
                element.RegisterCallback<PointerCaptureOutEvent>(OnCaptureOut);
                if (completeOnDetach)
                    element.RegisterCallback<DetachFromPanelEvent>(OnDetached);

                return Disposable.Create(() =>
                {
                    element.UnregisterCallback<PointerDownEvent>(OnDown);
                    element.UnregisterCallback<PointerUpEvent>(OnUp);
                    element.UnregisterCallback<PointerCaptureOutEvent>(OnCaptureOut);
                    if (completeOnDetach)
                        element.UnregisterCallback<DetachFromPanelEvent>(OnDetached);
                });
            });
        }

        public static IDisposable BindTo<T>(this INotifyValueChanged<T> control, ReadOnlyReactiveProperty<T> source)
        {
            if (control is null)
                throw new ArgumentNullException(nameof(control));
            if (source is null)
                throw new ArgumentNullException(nameof(source));

            control.SetValueWithoutNotify(source.CurrentValue);
            return source.Skip(1).Subscribe(control.SetValueWithoutNotify);
        }

        private static Observable<Unit> FromEvent<TEvent>(VisualElement element, bool completeOnDetach)
            where TEvent : EventBase<TEvent>, new()
        {
            return Observable.Create<Unit>(observer =>
            {
                void OnEvent(TEvent _)
                {
                    if (!element.AcceptsInput())
                        return;

                    observer.OnNext(Unit.Default);
                }

                void OnDetached(DetachFromPanelEvent _) => observer.OnCompleted();

                element.RegisterCallback<TEvent>(OnEvent);
                if (completeOnDetach)
                    element.RegisterCallback<DetachFromPanelEvent>(OnDetached);

                return Disposable.Create(() =>
                {
                    element.UnregisterCallback<TEvent>(OnEvent);
                    if (completeOnDetach)
                        element.UnregisterCallback<DetachFromPanelEvent>(OnDetached);
                });
            });
        }
    }
}
#endif
