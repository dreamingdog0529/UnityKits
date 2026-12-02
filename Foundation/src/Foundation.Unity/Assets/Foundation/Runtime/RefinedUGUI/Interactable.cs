using UnityEngine;

namespace RefinedUGUI
{
    public abstract class Interactable : MonoBehaviour
    {
        [SerializeField]
        private bool _isInteractable = true;

        private bool _isInteractableInHierarchy = true;

        private bool _isInputBlockedInHierarchy;

        public bool IsInteractable
        {
            get => _isInteractable;
            set => SetInteractable(value);
        }

        public bool IsInteractableInHierarchy => _isInteractable && _isInteractableInHierarchy;

        public bool IsInputBlockedInHierarchy => _isInputBlockedInHierarchy;

        protected abstract void OnInteractionStateChanged(bool isInteractable);

        protected virtual void OnInputBlockedChanged(bool isInputBlocked) { }

        private void SetInteractable(bool interactable)
        {
            if (_isInteractable == interactable)
                return;
            _isInteractable = interactable;

            if (_isInteractableInHierarchy)
            {
                OnInteractionStateChanged(IsInteractableInHierarchy);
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
                    OnInteractionStateChanged(IsInteractableInHierarchy);
                }
            }

            var isInputBlocked = !composed.BlocksRaycasts;
            if (_isInputBlockedInHierarchy != isInputBlocked)
            {
                _isInputBlockedInHierarchy = isInputBlocked;
                OnInputBlockedChanged(_isInputBlockedInHierarchy);
            }
        }

        protected virtual void Awake()
        {
            RefreshHierarchyState();
        }

        protected virtual void OnTransformParentChanged()
        {
            RefreshHierarchyState();
        }

        protected virtual void OnValidate()
        {
            OnInteractionStateChanged(IsInteractableInHierarchy);
        }
    }
}
