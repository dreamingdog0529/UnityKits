using R3;
using UnityEngine;

namespace UnityKits.RefinedUGUI
{
    public abstract class Interactable : MonoBehaviour
    {
        [SerializeField]
        private bool _isInteractable = true;

        private bool _isInteractableInHierarchy = true;

        private bool _isInputBlockedInHierarchy;

        private readonly ReactiveProperty<bool> _isInteractableInHierarchyState = new(true);

        private readonly ReactiveProperty<bool> _isInputBlockedInHierarchyState = new(false);

        public bool IsInteractable
        {
            get => _isInteractable;
            set => SetInteractable(value);
        }

        public bool IsInteractableInHierarchy => _isInteractable && _isInteractableInHierarchy;

        public bool IsInputBlockedInHierarchy => _isInputBlockedInHierarchy;

        public ReadOnlyReactiveProperty<bool> IsInteractableInHierarchyState => _isInteractableInHierarchyState;

        public ReadOnlyReactiveProperty<bool> IsInputBlockedInHierarchyState => _isInputBlockedInHierarchyState;

        protected abstract void OnInteractionStateChanged(bool isInteractable);

        protected virtual void OnInputBlockedChanged(bool isInputBlocked) { }

        private void SetInteractable(bool interactable)
        {
            if (_isInteractable == interactable)
                return;
            _isInteractable = interactable;

            if (_isInteractableInHierarchy)
            {
                NotifyInteractionStateChanged();
            }
        }

        internal void RefreshHierarchyState()
        {
            var composed = GroupComposition.Compose(transform);

            if (_isInteractableInHierarchy != composed.Interactable)
            {
                _isInteractableInHierarchy = composed.Interactable;

                if (_isInteractable)
                {
                    NotifyInteractionStateChanged();
                }
            }

            var isInputBlocked = !composed.BlocksRaycasts;
            if (_isInputBlockedInHierarchy != isInputBlocked)
            {
                _isInputBlockedInHierarchy = isInputBlocked;
                _isInputBlockedInHierarchyState.Value = isInputBlocked;
                OnInputBlockedChanged(_isInputBlockedInHierarchy);
            }
        }

        protected virtual void Awake()
        {
            RefreshHierarchyState();
            RefinedStructure.NotifyNearest(transform, false);
        }

        protected virtual void OnEnable()
        {
            RefinedStructure.NotifyNearest(transform, false);
        }

        protected virtual void OnDisable()
        {
            RefinedStructure.NotifyNearest(transform, false);
        }

        protected virtual void OnTransformParentChanged()
        {
            RefreshHierarchyState();
            RefinedStructure.NotifyNearest(transform, false);
        }

        protected virtual void OnValidate()
        {
            NotifyInteractionStateChanged();
        }

        protected virtual void OnDestroy()
        {
            RefinedStructure.NotifyNearest(transform, true);
            _isInteractableInHierarchyState.Dispose();
            _isInputBlockedInHierarchyState.Dispose();
        }

        private void NotifyInteractionStateChanged()
        {
            _isInteractableInHierarchyState.Value = IsInteractableInHierarchy;
            OnInteractionStateChanged(IsInteractableInHierarchy);
        }
    }
}
