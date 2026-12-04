using R3;
using UnityEngine;

namespace UnityKits.RefinedUGUI
{
    internal interface IGroupStateReceiver
    {
        void RefreshHierarchyState();
    }

    internal readonly struct ComposedGroupState
    {
        public ComposedGroupState(float alpha, bool interactable, bool blocksRaycasts)
        {
            Alpha = alpha;
            Interactable = interactable;
            BlocksRaycasts = blocksRaycasts;
        }

        public float Alpha { get; }

        public bool Interactable { get; }

        public bool BlocksRaycasts { get; }
    }

    internal struct GroupStateTracker
    {
        private bool _groupInteractable;

        private bool _isInputBlocked;

        private ReactiveProperty<bool> _isInteractableInHierarchyState;

        private ReactiveProperty<bool> _isInputBlockedState;

        public ReadOnlyReactiveProperty<bool> IsInteractableInHierarchy => _isInteractableInHierarchyState;

        public ReadOnlyReactiveProperty<bool> IsInputBlocked => _isInputBlockedState;

        public static GroupStateTracker Create(bool initialInteractable = true)
        {
            return new GroupStateTracker
            {
                _groupInteractable = true,
                _isInputBlocked = false,
                _isInteractableInHierarchyState = new ReactiveProperty<bool>(initialInteractable),
                _isInputBlockedState = new ReactiveProperty<bool>(false),
            };
        }

        public bool ApplyLocalInteractable(bool localInteractable)
        {
            var effective = localInteractable && _groupInteractable;
            if (_isInteractableInHierarchyState.Value == effective)
                return false;

            _isInteractableInHierarchyState.Value = effective;
            return true;
        }

        public void Refresh(Transform start, bool localInteractable, out bool interactableChanged, out bool inputBlockedChanged)
        {
            var composed = GroupComposition.Compose(start);
            _groupInteractable = composed.Interactable;

            var effectiveInteractable = localInteractable && _groupInteractable;
            interactableChanged = _isInteractableInHierarchyState.Value != effectiveInteractable;
            if (interactableChanged)
            {
                _isInteractableInHierarchyState.Value = effectiveInteractable;
            }

            var blocked = !composed.BlocksRaycasts;
            inputBlockedChanged = _isInputBlocked != blocked;
            if (inputBlockedChanged)
            {
                _isInputBlocked = blocked;
                _isInputBlockedState.Value = blocked;
            }
        }

        public void Dispose()
        {
            _isInteractableInHierarchyState?.Dispose();
            _isInputBlockedState?.Dispose();
        }
    }

    internal static class GroupComposition
    {
        private const float NeutralAlpha = 1f;

        public static ComposedGroupState Compose(Transform? start)
        {
            var alpha = NeutralAlpha;
            var interactable = true;
            var blocksRaycasts = true;

            var current = start;
            while (current != null)
            {
                if (current.TryGetComponent(out RefinedGroup group))
                {
                    if (group.enabled)
                    {
                        alpha *= group.Alpha;
                        interactable &= group.Interactable;
                        blocksRaycasts &= group.BlocksRaycasts;

                        if (group.IgnoreParentGroups)
                            break;
                    }
                }
                else if (current.TryGetComponent(out CanvasGroup canvasGroup) && canvasGroup.enabled)
                {
                    alpha *= canvasGroup.alpha;
                    interactable &= canvasGroup.interactable;
                    blocksRaycasts &= canvasGroup.blocksRaycasts;

                    if (canvasGroup.ignoreParentGroups)
                        break;
                }

                current = current.parent;
            }

            return new ComposedGroupState(alpha, interactable, blocksRaycasts);
        }
    }
}
