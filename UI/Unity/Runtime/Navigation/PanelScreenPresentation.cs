#if UNITYKITS_UI_NAVIGATION
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.UIElements;
using UnityKits.Navigation;

namespace UnityKits.UI.Navigation
{
    public sealed class PanelScreenPresentation : IScreenPresentation, IDisposable
    {
        public const string HiddenClassName = "uk-screen-hidden";

        private UiInputBlocker? _blocker;
        private readonly bool _hideWithDisplayNone;
        private readonly IDisposable? _reloadBinding;
        private bool _isInputBlocked;
        private bool _isHidden;
        private bool _disposed;

#if UNITY_6000_5_OR_NEWER
        public PanelScreenPresentation(PanelRenderer panelRenderer, bool hideWithDisplayNone = true)
        {
            if (panelRenderer == null)
                throw new ArgumentNullException(nameof(panelRenderer));

            _hideWithDisplayNone = hideWithDisplayNone;
            _reloadBinding = panelRenderer.BindReload(HandlePanelReload);
        }
#endif

        public PanelScreenPresentation(VisualElement root, bool hideWithDisplayNone = true)
        {
            if (root is null)
                throw new ArgumentNullException(nameof(root));

            _hideWithDisplayNone = hideWithDisplayNone;
            _blocker = new UiInputBlocker(root);
        }

        public PanelScreenPresentation(UIDocument document, bool hideWithDisplayNone = true)
            : this(
                document != null
                    ? document.rootVisualElement
                        ?? throw new InvalidOperationException("UIDocument.rootVisualElement is null.")
                    : throw new ArgumentNullException(nameof(document)),
                hideWithDisplayNone
            ) { }

        public VisualElement Root =>
            _blocker?.Root ?? throw new InvalidOperationException("Panel visual tree has not loaded yet.");

        public UniTask ShowAsync(CancellationToken cancellationToken)
        {
            _isHidden = false;
            ApplyCurrentState();
            return UniTask.CompletedTask;
        }

        public UniTask HideAsync(CancellationToken cancellationToken)
        {
            _isHidden = true;
            ApplyCurrentState();
            return UniTask.CompletedTask;
        }

        public void SetInputBlocked(bool isBlocked)
        {
            _isInputBlocked = isBlocked;
            if (!_isHidden && _blocker is not null)
                _blocker.IsBlocked = isBlocked;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _reloadBinding?.Dispose();
            _blocker?.Dispose();
            _blocker = null;
        }

        private void ApplyCurrentState()
        {
            if (_blocker is null)
                return;

            var root = _blocker.Root;
            if (_isHidden)
            {
                _blocker.IsBlocked = true;
                root.AddToClassList(HiddenClassName);
                if (_hideWithDisplayNone)
                    root.style.display = DisplayStyle.None;
            }
            else
            {
                root.RemoveFromClassList(HiddenClassName);
                if (_hideWithDisplayNone || root.style.display == DisplayStyle.None)
                    root.style.display = DisplayStyle.Flex;
                _blocker.IsBlocked = _isInputBlocked;
            }
        }

#if UNITY_6000_5_OR_NEWER
        private void HandlePanelReload(VisualElement root)
        {
            if (_disposed || root is null)
                return;

            _blocker?.Dispose();
            _blocker = new UiInputBlocker(root);
            ApplyCurrentState();
        }
#endif
    }
}
#endif
