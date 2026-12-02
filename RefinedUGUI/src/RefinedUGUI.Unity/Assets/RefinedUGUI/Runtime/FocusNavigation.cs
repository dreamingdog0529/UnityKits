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
        private Pressable _up;

        [SerializeField]
        private Pressable _down;

        [SerializeField]
        private Pressable _left;

        [SerializeField]
        private Pressable _right;

        public FocusNavigation(FocusNavigationMode mode, Pressable up = null, Pressable down = null, Pressable left = null, Pressable right = null)
        {
            _mode = mode;
            _up = up;
            _down = down;
            _left = left;
            _right = right;
        }

        public FocusNavigationMode Mode => _mode;

        public Pressable Up => _up;

        public Pressable Down => _down;

        public Pressable Left => _left;

        public Pressable Right => _right;

        internal Pressable GetExplicit(MoveDirection direction)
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

    internal static class FocusNavigationSearch
    {
        public static Pressable FindAutomatic(IReadOnlyList<Pressable> candidates, Pressable current, MoveDirection direction)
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

            var origin = GetCenter(current);
            Pressable best = null;
            var bestScore = float.MaxValue;

            foreach (var candidate in candidates)
            {
                if (candidate == null || candidate == current)
                    continue;

                if (!candidate.isActiveAndEnabled)
                    continue;

                if (!candidate.AcceptsInput)
                    continue;

                var offset = GetCenter(candidate) - origin;
                if (offset.sqrMagnitude <= 0f)
                    continue;

                var dot = Vector2.Dot(offset.normalized, directionVector);
                if (dot <= 0f)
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

        private static Vector2 GetCenter(Pressable pressable)
        {
            if (pressable.transform is RectTransform rectTransform)
            {
                return rectTransform.TransformPoint(rectTransform.rect.center);
            }

            return pressable.transform.position;
        }
    }
}
