using UnityEngine;

namespace UnityKits.RefinedUGUI
{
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

    internal static class GroupComposition
    {
        public static ComposedGroupState Compose(Transform start)
        {
            var alpha = 1f;
            var interactable = true;
            var blocksRaycasts = true;

            var current = start;
            while (current != null)
            {
                if (current.TryGetComponent(out RefinedGroup group) && group.enabled)
                {
                    alpha *= group.Alpha;
                    interactable &= group.Interactable;
                    blocksRaycasts &= group.BlocksRaycasts;

                    if (group.IgnoreParentGroups)
                        break;
                }

                current = current.parent;
            }

            return new ComposedGroupState(alpha, interactable, blocksRaycasts);
        }
    }
}
