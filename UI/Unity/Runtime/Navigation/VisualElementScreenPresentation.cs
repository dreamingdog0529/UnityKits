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

        private readonly UiGroup _group;
        private readonly bool _ownsGroup;
        private readonly bool _hideWithDisplayNone;
        private bool _isInputBlocked;
        private bool _isHidden;
        private bool _disposed;

        public VisualElementScreenPresentation(VisualElement root, bool hideWithDisplayNone = true)
            : this(new UiGroup(root ?? throw new ArgumentNullException(nameof(root))), ownsGroup: true, hideWithDisplayNone) { }

        public VisualElementScreenPresentation(UIDocument document, bool hideWithDisplayNone = true)
            : this(document != null ? document.rootVisualElement ?? throw new InvalidOperationException("UIDocument.rootVisualElement is null.") : throw new ArgumentNullException(nameof(document)), hideWithDisplayNone) { }

        public VisualElementScreenPresentation(UiGroup group, bool hideWithDisplayNone = true)
            : this(group ?? throw new ArgumentNullException(nameof(group)), ownsGroup: false, hideWithDisplayNone) { }

        private VisualElementScreenPresentation(UiGroup group, bool ownsGroup, bool hideWithDisplayNone)
        {
            _group = group;
            _ownsGroup = ownsGroup;
            _hideWithDisplayNone = hideWithDisplayNone;
        }

        public VisualElement Root => _group.Root;

        public UiGroup Group => _group;

        public UniTask ShowAsync(CancellationToken cancellationToken)
        {
            _isHidden = false;
            _group.Root.style.display = DisplayStyle.Flex;
            _group.Alpha = ShownAlpha;
            _group.Interactable = true;
            _group.IsInputBlocked = _isInputBlocked;
            return UniTask.CompletedTask;
        }

        public UniTask HideAsync(CancellationToken cancellationToken)
        {
            _isHidden = true;
            _group.IsInputBlocked = true;
            _group.Interactable = false;
            _group.Alpha = HiddenAlpha;
            if (_hideWithDisplayNone)
                _group.Root.style.display = DisplayStyle.None;

            return UniTask.CompletedTask;
        }

        public void SetInputBlocked(bool isBlocked)
        {
            _isInputBlocked = isBlocked;
            if (!_isHidden)
                _group.IsInputBlocked = isBlocked;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            if (_ownsGroup)
                _group.Dispose();
        }
    }
}
#endif
