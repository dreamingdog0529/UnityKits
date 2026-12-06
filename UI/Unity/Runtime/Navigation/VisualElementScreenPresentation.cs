#if UNITYKITS_UI_NAVIGATION
using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.UIElements;
using UnityKits.Navigation;

namespace UnityKits.UI.Navigation
{
    public sealed class VisualElementScreenPresentation : IScreenPresentation, IDisposable
    {
        private const float ShownAlpha = 1f;
        private const float HiddenAlpha = 0f;

        private UiGroup? _group;
        private readonly bool _ownsGroup;
        private readonly bool _hideWithDisplayNone;
        private readonly PanelRenderer? _panelRenderer;
        private int _panelRendererUiVersion = -1;
        private bool _isInputBlocked;
        private bool _isHidden;
        private bool _disposed;

        public VisualElementScreenPresentation(VisualElement root, bool hideWithDisplayNone = true)
            : this(
                new UiGroup(root ?? throw new ArgumentNullException(nameof(root))),
                ownsGroup: true,
                hideWithDisplayNone
            ) { }

        public VisualElementScreenPresentation(UIDocument document, bool hideWithDisplayNone = true)
            : this(
                document != null
                    ? document.rootVisualElement
                        ?? throw new InvalidOperationException("UIDocument.rootVisualElement is null.")
                    : throw new ArgumentNullException(nameof(document)),
                hideWithDisplayNone
            ) { }

        public VisualElementScreenPresentation(PanelRenderer panelRenderer, bool hideWithDisplayNone = true)
        {
            _panelRenderer =
                panelRenderer != null ? panelRenderer : throw new ArgumentNullException(nameof(panelRenderer));
            _ownsGroup = true;
            _hideWithDisplayNone = hideWithDisplayNone;
            _panelRenderer.RegisterUIReloadCallback(HandlePanelRendererReload);
        }

        public VisualElementScreenPresentation(UiGroup group, bool hideWithDisplayNone = true)
            : this(group ?? throw new ArgumentNullException(nameof(group)), ownsGroup: false, hideWithDisplayNone) { }

        private VisualElementScreenPresentation(UiGroup group, bool ownsGroup, bool hideWithDisplayNone)
        {
            _group = group;
            _ownsGroup = ownsGroup;
            _hideWithDisplayNone = hideWithDisplayNone;
        }

        public VisualElement Root => Group.Root;

        public UiGroup Group =>
            _group ?? throw new InvalidOperationException("PanelRenderer visual tree has not loaded yet.");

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
            if (!_isHidden && _group is not null)
                _group.IsInputBlocked = isBlocked;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            if (_panelRenderer != null)
                _panelRenderer.UnregisterUIReloadCallback(HandlePanelRendererReload);
            if (_ownsGroup)
                _group?.Dispose();
            _group = null;
        }

        private void ApplyCurrentState()
        {
            if (_group is null)
                return;

            if (_isHidden)
            {
                _group.IsInputBlocked = true;
                _group.Interactable = false;
                _group.Alpha = HiddenAlpha;
                if (_hideWithDisplayNone)
                    _group.Root.style.display = DisplayStyle.None;
            }
            else
            {
                _group.Root.style.display = DisplayStyle.Flex;
                _group.Alpha = ShownAlpha;
                _group.Interactable = true;
                _group.IsInputBlocked = _isInputBlocked;
            }
        }

        private void HandlePanelRendererReload(PanelRenderer panelRenderer, VisualElement root, int version)
        {
            if (_disposed || root is null)
                return;

            if (_panelRendererUiVersion == version && _group is not null && ReferenceEquals(_group.Root, root))
                return;

            _panelRendererUiVersion = version;
            if (_ownsGroup)
                _group?.Dispose();

            _group = new UiGroup(root);
            ApplyCurrentState();
        }
    }
}
#endif
