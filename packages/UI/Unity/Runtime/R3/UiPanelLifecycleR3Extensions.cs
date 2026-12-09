#if UNITYKITS_UI_R3
using System;
using R3;
using UnityEngine.UIElements;

namespace UnityKits.UI.R3
{
    public static class UiPanelLifecycleR3Extensions
    {
        public static IDisposable BindToPanel(this IDisposable disposable, VisualElement element)
        {
            if (disposable is null)
                throw new ArgumentNullException(nameof(disposable));
            if (element is null)
                throw new ArgumentNullException(nameof(element));

            var disposed = false;

            void DisposeCore()
            {
                if (disposed)
                    return;

                disposed = true;
                element.UnregisterCallback<DetachFromPanelEvent>(OnDetached);
                disposable.Dispose();
            }

            void OnDetached(DetachFromPanelEvent _)
            {
                DisposeCore();
            }

            element.RegisterCallback<DetachFromPanelEvent>(OnDetached);
            return Disposable.Create(DisposeCore);
        }

        public static IDisposable BindWhileAttached(this VisualElement element, Action<CompositeDisposable> subscribe)
        {
            if (element is null)
                throw new ArgumentNullException(nameof(element));
            if (subscribe is null)
                throw new ArgumentNullException(nameof(subscribe));

            return element.BindAttach(() =>
            {
                var disposables = new CompositeDisposable();
                try
                {
                    subscribe(disposables);
                }
                catch
                {
                    disposables.Dispose();
                    throw;
                }

                return disposables;
            });
        }

#if UNITY_6000_5_OR_NEWER
        public static IDisposable BindWhileResolved<T>(
            this VisualElementReference<T> reference,
            Action<T, CompositeDisposable> subscribe
        )
            where T : VisualElement
        {
            if (reference is null)
                throw new ArgumentNullException(nameof(reference));
            if (subscribe is null)
                throw new ArgumentNullException(nameof(subscribe));

            CompositeDisposable? active = null;
            var disposed = false;

            void ReleaseActive()
            {
                active?.Dispose();
                active = null;
            }

            void OnResolved(T resolvedElement)
            {
                if (disposed || resolvedElement is null)
                    return;

                ReleaseActive();
                var disposables = new CompositeDisposable();
                try
                {
                    subscribe(resolvedElement, disposables);
                }
                catch
                {
                    disposables.Dispose();
                    throw;
                }

                active = disposables;
            }

            void OnUnloaded(T _)
            {
                ReleaseActive();
            }

            reference.RegisterReferenceResolvedCallback(OnResolved);
            reference.RegisterReferenceUnloadedCallback(OnUnloaded);

            return Disposable.Create(() =>
            {
                if (disposed)
                    return;

                disposed = true;
                reference.UnregisterReferenceResolvedCallback(OnResolved);
                reference.UnregisterReferenceUnloadedCallback(OnUnloaded);
                ReleaseActive();
            });
        }

        public static IDisposable BindWhileResolved(
            this VisualElementReference reference,
            Action<VisualElement, CompositeDisposable> subscribe
        )
        {
            if (reference is null)
                throw new ArgumentNullException(nameof(reference));
            if (subscribe is null)
                throw new ArgumentNullException(nameof(subscribe));

            CompositeDisposable? active = null;
            var disposed = false;

            void ReleaseActive()
            {
                active?.Dispose();
                active = null;
            }

            void OnResolved(VisualElement resolvedElement)
            {
                if (disposed || resolvedElement is null)
                    return;

                ReleaseActive();
                var disposables = new CompositeDisposable();
                try
                {
                    subscribe(resolvedElement, disposables);
                }
                catch
                {
                    disposables.Dispose();
                    throw;
                }

                active = disposables;
            }

            void OnUnloaded(VisualElement _)
            {
                ReleaseActive();
            }

            reference.RegisterReferenceResolvedCallback(OnResolved);
            reference.RegisterReferenceUnloadedCallback(OnUnloaded);

            return Disposable.Create(() =>
            {
                if (disposed)
                    return;

                disposed = true;
                reference.UnregisterReferenceResolvedCallback(OnResolved);
                reference.UnregisterReferenceUnloadedCallback(OnUnloaded);
                ReleaseActive();
            });
        }
#endif
    }
}
#endif
