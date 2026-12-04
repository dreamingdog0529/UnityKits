using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityKits.RefinedUGUI
{
    public enum FocusNavigationMode
    {
        Automatic,
        Explicit,
        None,
    }

    [Serializable]
    public struct FocusNavigation
    {
        [SerializeField]
        private FocusNavigationMode _mode;

        [SerializeField]
        private RefinedSelectable? _up;

        [SerializeField]
        private RefinedSelectable? _down;

        [SerializeField]
        private RefinedSelectable? _left;

        [SerializeField]
        private RefinedSelectable? _right;

        public static FocusNavigation Automatic => new(FocusNavigationMode.Automatic);

        public static FocusNavigation None => new(FocusNavigationMode.None);

        public static FocusNavigation Explicit(RefinedSelectable? up = null, RefinedSelectable? down = null, RefinedSelectable? left = null, RefinedSelectable? right = null) => new(FocusNavigationMode.Explicit, up, down, left, right);

        public FocusNavigation(FocusNavigationMode mode, RefinedSelectable? up = null, RefinedSelectable? down = null, RefinedSelectable? left = null, RefinedSelectable? right = null)
        {
            _mode = mode;
            _up = up;
            _down = down;
            _left = left;
            _right = right;
        }

        public FocusNavigationMode Mode => _mode;

        public RefinedSelectable? Up => _up;

        public RefinedSelectable? Down => _down;

        public RefinedSelectable? Left => _left;

        public RefinedSelectable? Right => _right;

        internal RefinedSelectable? GetExplicit(MoveDirection direction)
        {
            return direction switch
            {
                MoveDirection.Up => _up,
                MoveDirection.Down => _down,
                MoveDirection.Left => _left,
                MoveDirection.Right => _right,
                _ => null,
            };
        }
    }

    internal static class FocusNavigationRegistry
    {
        private const int UnregisteredIndex = -1;

        private static readonly List<RefinedSelectable> _activeSelectables = new();

        public static IReadOnlyList<RefinedSelectable> ActiveSelectables => _activeSelectables;

        public static void Register(RefinedSelectable selectable)
        {
            if (selectable._registryIndex >= 0)
                return;

            selectable._registryIndex = _activeSelectables.Count;
            _activeSelectables.Add(selectable);
        }

        public static void Unregister(RefinedSelectable selectable)
        {
            var index = selectable._registryIndex;
            if (index < 0)
                return;

            var lastIndex = _activeSelectables.Count - 1;
            if (index != lastIndex)
            {
                var last = _activeSelectables[lastIndex];
                _activeSelectables[index] = last;
                last._registryIndex = index;
            }

            _activeSelectables.RemoveAt(lastIndex);
            selectable._registryIndex = UnregisteredIndex;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            for (var i = 0; i < _activeSelectables.Count; i++)
            {
                var selectable = _activeSelectables[i];
                if (selectable != null)
                {
                    selectable._registryIndex = UnregisteredIndex;
                }
            }

            _activeSelectables.Clear();
        }
    }

    internal static class FocusNavigationSearch
    {
        private const float ZeroThreshold = 0f;

        public static RefinedSelectable? FindAutomatic(IReadOnlyList<RefinedSelectable> candidates, RefinedSelectable current, MoveDirection direction)
        {
            var directionVector = direction switch
            {
                MoveDirection.Up => Vector2.up,
                MoveDirection.Down => Vector2.down,
                MoveDirection.Left => Vector2.left,
                MoveDirection.Right => Vector2.right,
                _ => Vector2.zero,
            };

            if (directionVector == Vector2.zero)
                return null;

            var originScope = RefinedScope.FindNearest(current.transform);
            var originCanvas = originScope == null ? FindRootCanvas(current.transform) : null;
            var origin = GetCenter(current);

            RefinedSelectable? best = null;
            var bestScore = float.MaxValue;

            for (var i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                if (candidate == null || candidate == current)
                    continue;

                if (!candidate.AcceptsInput)
                    continue;

                if (!MatchesBoundary(candidate, originScope, originCanvas))
                    continue;

                var offset = GetCenter(candidate) - origin;
                if (offset.sqrMagnitude <= ZeroThreshold)
                    continue;

                var dot = Vector2.Dot(offset.normalized, directionVector);
                if (dot <= ZeroThreshold)
                    continue;

                var score = offset.sqrMagnitude / (dot * dot);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = candidate;
                }
            }

            return best;
        }

        private static bool MatchesBoundary(RefinedSelectable candidate, RefinedScope? originScope, Canvas? originCanvas)
        {
            var candidateScope = RefinedScope.FindNearest(candidate.transform);
            if (originScope != null || candidateScope != null)
                return candidateScope == originScope;

            return FindRootCanvas(candidate.transform) == originCanvas;
        }

        private static Canvas? FindRootCanvas(Transform transform)
        {
            Canvas? rootCanvas = null;
            var current = transform;
            while (current != null)
            {
                if (current.TryGetComponent(out Canvas canvas))
                {
                    rootCanvas = canvas;
                }

                current = current.parent;
            }

            return rootCanvas;
        }

        private static Vector2 GetCenter(RefinedSelectable selectable)
        {
            if (selectable.transform is RectTransform rectTransform)
            {
                return rectTransform.TransformPoint(rectTransform.rect.center);
            }

            return selectable.transform.position;
        }
    }
}
