using System;
using UnityEngine.UIElements;

namespace UnityKits.UI
{
    public static class UiPanelLifecycle
    {
#if UNITY_6000_5_OR_NEWER
        public static IDisposable BindReload(this PanelRenderer renderer, Action<VisualElement> onReload)
        {
            if (renderer == null)
                throw new ArgumentNullException(nameof(renderer));
            if (onReload is null)
                throw new ArgumentNullException(nameof(onReload));

            var lastVersion = -1;
            VisualElement? lastRoot = null;
            var disposed = false;

            void OnReload(PanelRenderer _, VisualElement root, int version)
            {
                if (disposed || root is null)
                    return;

                if (lastVersion == version && ReferenceEquals(lastRoot, root))
                    return;

                lastVersion = version;
                lastRoot = root;
                onReload(root);
            }

            renderer.RegisterUIReloadCallback(OnReload);

            return new ActionDisposable(() =>
            {
                if (disposed)
                    return;

                disposed = true;
                lastRoot = null;
                if (renderer != null)
                    renderer.UnregisterUIReloadCallback(OnReload);
            });
        }
#endif

        public static IDisposable BindAttach(this VisualElement element, Func<IDisposable> onAttach)
        {
            if (element is null)
                throw new ArgumentNullException(nameof(element));
            if (onAttach is null)
                throw new ArgumentNullException(nameof(onAttach));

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
                active = onAttach();
            }

            void OnAttached(AttachToPanelEvent _) => Attach();

            void OnDetached(DetachFromPanelEvent _) => ReleaseActive();

            element.RegisterCallback<AttachToPanelEvent>(OnAttached);
            element.RegisterCallback<DetachFromPanelEvent>(OnDetached);

            if (element.panel is not null)
                Attach();

            return new ActionDisposable(() =>
            {
                if (disposed)
                    return;

                disposed = true;
                element.UnregisterCallback<AttachToPanelEvent>(OnAttached);
                element.UnregisterCallback<DetachFromPanelEvent>(OnDetached);
                ReleaseActive();
            });
        }

        private sealed class ActionDisposable : IDisposable
        {
            private Action? _onDispose;

            public ActionDisposable(Action onDispose)
            {
                _onDispose = onDispose;
            }

            public void Dispose()
            {
                var action = _onDispose;
                if (action is null)
                    return;

                _onDispose = null;
                action();
            }
        }
    }
}
