using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine.UIElements;

namespace UnityKits.UI
{
    public sealed class ExplicitFocusNavigation
    {
        public VisualElement? Up { get; init; }

        public VisualElement? Down { get; init; }

        public VisualElement? Left { get; init; }

        public VisualElement? Right { get; init; }

        internal VisualElement? Resolve(NavigationMoveEvent.Direction direction)
        {
            return direction switch
            {
                NavigationMoveEvent.Direction.Up => Up,
                NavigationMoveEvent.Direction.Down => Down,
                NavigationMoveEvent.Direction.Left => Left,
                NavigationMoveEvent.Direction.Right => Right,
                _ => null,
            };
        }
    }

    public static class FocusScopeExtensions
    {
        private static readonly ConditionalWeakTable<VisualElement, ExplicitFocusNavigation> _explicitTargets = new();

        public static void SetExplicitNavigation(this VisualElement element, ExplicitFocusNavigation? navigation)
        {
            if (element is null)
                throw new ArgumentNullException(nameof(element));

            _explicitTargets.Remove(element);
            if (navigation is not null)
                _explicitTargets.Add(element, navigation);
        }

        public static bool TryGetExplicitNavigation(this VisualElement element, out ExplicitFocusNavigation? navigation)
        {
            if (element is null)
                throw new ArgumentNullException(nameof(element));

            return _explicitTargets.TryGetValue(element, out navigation);
        }
    }

    public sealed class FocusScopeManipulator : Manipulator
    {
        private readonly List<VisualElement> _focusables = new();

        public FocusScopeManipulator(bool wrapAround = false)
        {
            WrapAround = wrapAround;
        }

        public bool WrapAround { get; set; }

        protected override void RegisterCallbacksOnTarget()
        {
            target.RegisterCallback<NavigationMoveEvent>(OnNavigationMove, TrickleDown.TrickleDown);
        }

        protected override void UnregisterCallbacksFromTarget()
        {
            target.UnregisterCallback<NavigationMoveEvent>(OnNavigationMove, TrickleDown.TrickleDown);
        }

        private void OnNavigationMove(NavigationMoveEvent evt)
        {
            if (target is null)
                return;

            var current = evt.target as VisualElement ?? target.focusController?.focusedElement as VisualElement;
            if (current is null)
                return;

            if (TryHandleNavigationMove(current, evt.direction))
                evt.StopImmediatePropagation();
        }

        internal bool TryHandleNavigationMove(VisualElement current, NavigationMoveEvent.Direction direction)
        {
            if (target is null || !IsInsideScope(current))
                return false;

            if (current.TryGetExplicitNavigation(out var explicitNav) && explicitNav is not null)
            {
                var explicitTarget = explicitNav.Resolve(direction);
                if (explicitTarget is not null && IsEligibleTarget(explicitTarget))
                {
                    explicitTarget.Focus();
                    return true;
                }
            }

            _focusables.Clear();
            CollectFocusables(target, _focusables);
            if (_focusables.Count == 0)
                return true;

            var currentIndex = _focusables.IndexOf(current);
            if (currentIndex < 0)
                return false;

            var delta = direction switch
            {
                NavigationMoveEvent.Direction.Next
                or NavigationMoveEvent.Direction.Down
                or NavigationMoveEvent.Direction.Right => 1,
                NavigationMoveEvent.Direction.Previous
                or NavigationMoveEvent.Direction.Up
                or NavigationMoveEvent.Direction.Left => -1,
                _ => 0,
            };

            if (delta == 0)
                return false;

            var nextIndex = currentIndex + delta;
            if (nextIndex < 0 || nextIndex >= _focusables.Count)
            {
                if (WrapAround)
                    nextIndex = (nextIndex + _focusables.Count) % _focusables.Count;
                else
                    return true;
            }

            _focusables[nextIndex].Focus();
            return true;
        }

        private bool IsInsideScope(VisualElement element)
        {
            return element == target || target.Contains(element);
        }

        private bool IsEligibleTarget(VisualElement element)
        {
            return IsInsideScope(element) && element.focusable && element.AcceptsInput();
        }

        private static void CollectFocusables(VisualElement root, List<VisualElement> results)
        {
            if (root.style.display == DisplayStyle.None)
                return;

            if (root.focusable && root.AcceptsInput())
                results.Add(root);

            var count = root.hierarchy.childCount;
            for (var i = 0; i < count; i++)
            {
                CollectFocusables(root.hierarchy[i], results);
            }
        }
    }
}
