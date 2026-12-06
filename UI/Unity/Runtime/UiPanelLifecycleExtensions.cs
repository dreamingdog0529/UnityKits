using System;
using R3;
using UnityEngine.UIElements;

namespace UnityKits.UI
{
    public static class UiPanelLifecycleExtensions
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

        public static IDisposable BindWhileAttached(this VisualElement element, Func<IDisposable> subscribe)
        {
            if (element is null)
                throw new ArgumentNullException(nameof(element));
            if (subscribe is null)
                throw new ArgumentNullException(nameof(subscribe));

            IDisposable? active = null;
            var disposed = false;

            void ReleaseActive()
            {
                active?.Dispose();
                active = null;
            }

            void Attach()
            {
                if (disposed)
                    return;

                ReleaseActive();
                active = subscribe();
            }

            void OnAttached(AttachToPanelEvent _) => Attach();

            void OnDetached(DetachFromPanelEvent _) => ReleaseActive();

            element.RegisterCallback<AttachToPanelEvent>(OnAttached);
            element.RegisterCallback<DetachFromPanelEvent>(OnDetached);

            if (element.panel is not null)
                Attach();

            return Disposable.Create(() =>
            {
                if (disposed)
                    return;

                disposed = true;
                element.UnregisterCallback<AttachToPanelEvent>(OnAttached);
                element.UnregisterCallback<DetachFromPanelEvent>(OnDetached);
                ReleaseActive();
            });
        }

        public static IDisposable BindWhileAttached(this VisualElement element, Action<CompositeDisposable> subscribe)
        {
            if (element is null)
                throw new ArgumentNullException(nameof(element));
            if (subscribe is null)
                throw new ArgumentNullException(nameof(subscribe));

            return element.BindWhileAttached(() =>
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

        public static IDisposable BindWhileResolved<T>(
            this VisualElementReference<T> reference,
            Func<T, IDisposable> subscribe
        )
            where T : VisualElement
        {
            if (reference is null)
                throw new ArgumentNullException(nameof(reference));
            if (subscribe is null)
                throw new ArgumentNullException(nameof(subscribe));

            IDisposable? active = null;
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
                active = subscribe(resolvedElement);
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

            return reference.BindWhileResolved(element =>
            {
                var disposables = new CompositeDisposable();
                try
                {
                    subscribe(element, disposables);
                }
                catch
                {
                    disposables.Dispose();
                    throw;
                }

                return disposables;
            });
        }

        public static IDisposable BindWhileResolved(
            this VisualElementReference reference,
            Func<VisualElement, IDisposable> subscribe
        )
        {
            if (reference is null)
                throw new ArgumentNullException(nameof(reference));
            if (subscribe is null)
                throw new ArgumentNullException(nameof(subscribe));

            IDisposable? active = null;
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
                active = subscribe(resolvedElement);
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

        public static IDisposable BindWhileResolved(
            this VisualElementReference reference,
            Action<VisualElement, CompositeDisposable> subscribe
        )
        {
            if (reference is null)
                throw new ArgumentNullException(nameof(reference));
            if (subscribe is null)
                throw new ArgumentNullException(nameof(subscribe));

            return reference.BindWhileResolved(element =>
            {
                var disposables = new CompositeDisposable();
                try
                {
                    subscribe(element, disposables);
                }
                catch
                {
                    disposables.Dispose();
                    throw;
                }

                return disposables;
            });
        }
    }
}
