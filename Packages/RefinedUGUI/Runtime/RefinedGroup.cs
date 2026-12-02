using UnityEngine;

namespace UnityKits.RefinedUGUI
{
    public class RefinedGroup : MonoBehaviour
    {
        [SerializeField]
        private float _alpha = 1f;

        [SerializeField]
        private bool _interactable = true;

        [SerializeField]
        private bool _blocksRaycasts = true;

        [SerializeField]
        private bool _ignoreParentGroups;

        public float Alpha
        {
            get => Mathf.Clamp01(_alpha);
            set
            {
                var clamped = Mathf.Clamp01(value);
                if (Mathf.Approximately(Alpha, clamped))
                    return;
                _alpha = clamped;
                Propagate();
            }
        }

        public bool Interactable
        {
            get => _interactable;
            set
            {
                if (_interactable == value)
                    return;
                _interactable = value;
                Propagate();
            }
        }

        public bool BlocksRaycasts
        {
            get => _blocksRaycasts;
            set
            {
                if (_blocksRaycasts == value)
                    return;
                _blocksRaycasts = value;
                Propagate();
            }
        }

        public bool IgnoreParentGroups
        {
            get => _ignoreParentGroups;
            set
            {
                if (_ignoreParentGroups == value)
                    return;
                _ignoreParentGroups = value;
                Propagate();
            }
        }

        public float AlphaInHierarchy => GroupComposition.Compose(transform).Alpha;

        protected virtual void OnEnable()
        {
            Propagate();
            RefinedStructure.NotifyNearest(transform, false);
        }

        protected virtual void OnDisable()
        {
            Propagate();
            RefinedStructure.NotifyNearest(transform, false);
        }

        protected virtual void OnTransformParentChanged()
        {
            Propagate();
            RefinedStructure.NotifyNearest(transform, false);
        }

        protected virtual void OnDestroy()
        {
            RefinedStructure.NotifyNearest(transform, true);
        }

        internal void RefreshMembership()
        {
            Propagate();
        }

        protected virtual void OnTransformChildrenChanged()
        {
            ApplyAlphaToSubtree();
            RefinedStructure.NotifyNearest(transform, false);
        }

        protected virtual void OnValidate()
        {
            Propagate();
        }

        private void Propagate()
        {
            ApplyAlphaToSubtree();
            NotifyInteractablesInSubtree();
        }

        private void ApplyAlphaToSubtree()
        {
            var prefix = GroupComposition.Compose(transform.parent).Alpha;
            ApplyAlpha(transform, prefix);
        }

        private static void ApplyAlpha(Transform node, float alpha)
        {
            var running = alpha;

            if (node.TryGetComponent(out RefinedGroup group) && group.enabled)
            {
                running = group.IgnoreParentGroups ? group.Alpha : alpha * group.Alpha;
            }

            foreach (var renderer in node.GetComponents<CanvasRenderer>())
            {
                renderer.SetAlpha(running);
            }

            for (var i = 0; i < node.childCount; i++)
            {
                ApplyAlpha(node.GetChild(i), running);
            }
        }

        private void NotifyInteractablesInSubtree()
        {
            foreach (var interactable in GetComponentsInChildren<Interactable>(true))
            {
                interactable.RefreshHierarchyState();
            }
        }
    }
}
