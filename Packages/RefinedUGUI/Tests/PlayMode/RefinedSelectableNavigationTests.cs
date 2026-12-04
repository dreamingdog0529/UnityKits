using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

namespace UnityKits.RefinedUGUI.Tests
{
    public class RefinedSelectableNavigationTests
    {
        private GameObject _eventSystemObject = null!;
        private readonly List<GameObject> _roots = new();

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _eventSystemObject = new GameObject("EventSystem");
            _eventSystemObject.AddComponent<EventSystem>();
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            foreach (var root in _roots)
            {
                Object.Destroy(root);
            }

            _roots.Clear();
            Object.Destroy(_eventSystemObject);
            yield return null;
        }

        [UnityTest]
        public IEnumerator AutomaticMoveRight_SelectsNeighbourOnTheRight()
        {
            var left = CreateSelectable("Left", new Vector3(0f, 0f, 0f));
            var right = CreateSelectable("Right", new Vector3(2f, 0f, 0f));
            yield return null;

            Select(left);
            Move(left, MoveDirection.Right);

            AssertSelected(right);
            Assert.IsFalse(left.IsFocused.CurrentValue);
            Assert.IsTrue(right.IsFocused.CurrentValue);
        }

        [UnityTest]
        public IEnumerator AutomaticMoveUp_SelectsNeighbourAbove()
        {
            var bottom = CreateSelectable("Bottom", new Vector3(0f, 0f, 0f));
            CreateSelectable("Right", new Vector3(2f, 0f, 0f));
            var top = CreateSelectable("Top", new Vector3(0f, 2f, 0f));
            yield return null;

            Select(bottom);
            Move(bottom, MoveDirection.Up);

            AssertSelected(top);
        }

        [UnityTest]
        public IEnumerator AutomaticMove_SkipsNonInteractableCandidate()
        {
            var left = CreateSelectable("Left", new Vector3(0f, 0f, 0f));
            var middle = CreateSelectable("Middle", new Vector3(1f, 0f, 0f));
            var right = CreateSelectable("Right", new Vector3(2f, 0f, 0f));
            middle.IsInteractable = false;
            yield return null;

            Select(left);
            Move(left, MoveDirection.Right);

            AssertSelected(right);
        }

        [UnityTest]
        public IEnumerator AutomaticMove_SkipsInputBlockedCandidate()
        {
            var left = CreateSelectable("Left", new Vector3(0f, 0f, 0f));
            var group = CreateParentGroup();
            var middle = CreateSelectableUnder(group.transform, "Middle", new Vector3(1f, 0f, 0f));
            var right = CreateSelectable("Right", new Vector3(2f, 0f, 0f));
            group.BlocksRaycasts = false;
            yield return null;
            Assert.IsTrue(middle.IsInputBlocked.CurrentValue);

            Select(left);
            Move(left, MoveDirection.Right);

            AssertSelected(right);
        }

        [UnityTest]
        public IEnumerator AutomaticMove_StaysWithinRootCanvas()
        {
            var canvasA = CreateRootCanvas("CanvasA");
            var canvasB = CreateRootCanvas("CanvasB");
            var left = CreateSelectableUnder(canvasA.transform, "Left", new Vector3(0f, 0f, 0f));
            var right = CreateSelectableUnder(canvasA.transform, "Right", new Vector3(2f, 0f, 0f));
            CreateSelectableUnder(canvasB.transform, "OtherCanvas", new Vector3(1f, 0f, 0f));
            yield return null;

            Select(left);
            Move(left, MoveDirection.Right);

            AssertSelected(right);
        }

        [UnityTest]
        public IEnumerator AutomaticMove_WithoutCandidate_KeepsSelection()
        {
            var only = CreateSelectable("Only", new Vector3(0f, 0f, 0f));
            CreateSelectable("LeftNeighbour", new Vector3(-2f, 0f, 0f));
            yield return null;

            Select(only);
            Move(only, MoveDirection.Right);

            AssertSelected(only);
            Assert.IsTrue(only.IsFocused.CurrentValue);
        }

        [UnityTest]
        public IEnumerator ExplicitMove_OverridesGeometry()
        {
            var origin = CreateSelectable("Origin", new Vector3(0f, 0f, 0f));
            CreateSelectable("GeometricRight", new Vector3(2f, 0f, 0f));
            var above = CreateSelectable("Above", new Vector3(0f, 2f, 0f));
            origin.Navigation = FocusNavigation.Explicit(right: above);
            yield return null;

            Select(origin);
            Move(origin, MoveDirection.Right);

            AssertSelected(above);
        }

        [UnityTest]
        public IEnumerator ExplicitMove_UnassignedSlot_DoesNotMove()
        {
            var origin = CreateSelectable("Origin", new Vector3(0f, 0f, 0f));
            CreateSelectable("GeometricRight", new Vector3(2f, 0f, 0f));
            origin.Navigation = FocusNavigation.Explicit();
            yield return null;

            Select(origin);
            Move(origin, MoveDirection.Right);

            AssertSelected(origin);
        }

        [UnityTest]
        public IEnumerator ExplicitMove_TargetNotInteractable_DoesNotMove()
        {
            var origin = CreateSelectable("Origin", new Vector3(0f, 0f, 0f));
            var target = CreateSelectable("Target", new Vector3(2f, 0f, 0f));
            origin.Navigation = FocusNavigation.Explicit(right: target);
            target.IsInteractable = false;
            yield return null;

            Select(origin);
            Move(origin, MoveDirection.Right);

            AssertSelected(origin);
        }

        [UnityTest]
        public IEnumerator NavigationNone_NeverMoves()
        {
            var origin = CreateSelectable("Origin", new Vector3(0f, 0f, 0f));
            CreateSelectable("Right", new Vector3(2f, 0f, 0f));
            origin.Navigation = FocusNavigation.None;
            yield return null;

            Select(origin);
            Move(origin, MoveDirection.Right);

            AssertSelected(origin);
        }

        [UnityTest]
        public IEnumerator FocusedBecomingNonInteractable_ReleasesSelectionAndFocus()
        {
            var button = CreateSelectable("Button", new Vector3(0f, 0f, 0f));
            yield return null;

            Select(button);
            Assert.IsTrue(button.IsFocused.CurrentValue);

            button.IsInteractable = false;

            Assert.AreNotEqual(button.gameObject, EventSystem.current.currentSelectedGameObject);
            Assert.IsFalse(button.IsFocused.CurrentValue);
        }

        [UnityTest]
        public IEnumerator FocusedBecomingInputBlocked_ReleasesSelectionAndFocus()
        {
            var group = CreateParentGroup();
            var button = CreateSelectableUnder(group.transform, "Button", new Vector3(0f, 0f, 0f));
            yield return null;

            Select(button);
            Assert.IsTrue(button.IsFocused.CurrentValue);

            group.BlocksRaycasts = false;

            Assert.AreNotEqual(button.gameObject, EventSystem.current.currentSelectedGameObject);
            Assert.IsFalse(button.IsFocused.CurrentValue);
        }

        [UnityTest]
        public IEnumerator FocusedDisabled_ReleasesSelectionAndFocus()
        {
            var button = CreateSelectable("Button", new Vector3(0f, 0f, 0f));
            yield return null;

            Select(button);
            Assert.IsTrue(button.IsFocused.CurrentValue);

            button.enabled = false;
            yield return null;

            Assert.AreNotEqual(button.gameObject, EventSystem.current.currentSelectedGameObject);
            Assert.IsFalse(button.IsFocused.CurrentValue);
        }

        private RefinedSelectable CreateSelectable(string name, Vector3 position)
        {
            var gameObject = new GameObject(name);
            gameObject.transform.position = position;
            _roots.Add(gameObject);
            return gameObject.AddComponent<RefinedButton>();
        }

        private RefinedGroup CreateParentGroup()
        {
            var gameObject = new GameObject("Group");
            _roots.Add(gameObject);
            return gameObject.AddComponent<RefinedGroup>();
        }

        private Canvas CreateRootCanvas(string name)
        {
            var gameObject = new GameObject(name);
            _roots.Add(gameObject);
            return gameObject.AddComponent<Canvas>();
        }

        private RefinedSelectable CreateSelectableUnder(Transform parent, string name, Vector3 position)
        {
            var gameObject = new GameObject(name);
            gameObject.transform.position = position;
            gameObject.transform.SetParent(parent, true);
            return gameObject.AddComponent<RefinedButton>();
        }

        private static void Select(RefinedSelectable selectable)
        {
            selectable.Select();
        }

        private static void Move(RefinedSelectable selectable, MoveDirection direction)
        {
            var eventData = new AxisEventData(EventSystem.current) { moveDir = direction };
            ((IMoveHandler)selectable).OnMove(eventData);
        }

        private static void AssertSelected(RefinedSelectable selectable)
        {
            Assert.AreEqual(selectable.gameObject, EventSystem.current.currentSelectedGameObject);
        }
    }
}
