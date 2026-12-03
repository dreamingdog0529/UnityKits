using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;

namespace UnityKits.RefinedUGUI.Tests
{
    public class PressableNavigationTests
    {
        private GameObject _eventSystemObject;
        private readonly System.Collections.Generic.List<GameObject> _roots = new();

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
            var left = CreatePressable("Left", new Vector3(0f, 0f, 0f));
            var right = CreatePressable("Right", new Vector3(2f, 0f, 0f));
            yield return null;

            Select(left);
            Move(left, MoveDirection.Right);

            AssertSelected(right);
            Assert.IsFalse(left.IsFocused);
            Assert.IsTrue(right.IsFocused);
        }

        [UnityTest]
        public IEnumerator AutomaticMoveUp_SelectsNeighbourAbove()
        {
            var bottom = CreatePressable("Bottom", new Vector3(0f, 0f, 0f));
            CreatePressable("Right", new Vector3(2f, 0f, 0f));
            var top = CreatePressable("Top", new Vector3(0f, 2f, 0f));
            yield return null;

            Select(bottom);
            Move(bottom, MoveDirection.Up);

            AssertSelected(top);
        }

        [UnityTest]
        public IEnumerator AutomaticMove_SkipsNonInteractableCandidate()
        {
            var left = CreatePressable("Left", new Vector3(0f, 0f, 0f));
            var middle = CreatePressable("Middle", new Vector3(1f, 0f, 0f));
            var right = CreatePressable("Right", new Vector3(2f, 0f, 0f));
            middle.IsInteractable = false;
            yield return null;

            Select(left);
            Move(left, MoveDirection.Right);

            AssertSelected(right);
        }

        [UnityTest]
        public IEnumerator AutomaticMove_SkipsInputBlockedCandidate()
        {
            var left = CreatePressable("Left", new Vector3(0f, 0f, 0f));
            var group = CreateParentGroup();
            var middle = CreatePressableUnder(group, "Middle", new Vector3(1f, 0f, 0f));
            var right = CreatePressable("Right", new Vector3(2f, 0f, 0f));
            group.BlocksRaycasts = false;
            Assert.IsTrue(middle.IsInputBlockedInHierarchy.CurrentValue);
            yield return null;

            Select(left);
            Move(left, MoveDirection.Right);

            AssertSelected(right);
        }

        [UnityTest]
        public IEnumerator AutomaticMove_WithoutCandidate_KeepsSelection()
        {
            var only = CreatePressable("Only", new Vector3(0f, 0f, 0f));
            CreatePressable("LeftNeighbour", new Vector3(-2f, 0f, 0f));
            yield return null;

            Select(only);
            Move(only, MoveDirection.Right);

            AssertSelected(only);
            Assert.IsTrue(only.IsFocused);
        }

        [UnityTest]
        public IEnumerator ExplicitMove_OverridesGeometry()
        {
            var origin = CreatePressable("Origin", new Vector3(0f, 0f, 0f));
            CreatePressable("GeometricRight", new Vector3(2f, 0f, 0f));
            var above = CreatePressable("Above", new Vector3(0f, 2f, 0f));
            origin.Navigation = new FocusNavigation(FocusNavigationMode.Explicit, right: above);
            yield return null;

            Select(origin);
            Move(origin, MoveDirection.Right);

            AssertSelected(above);
        }

        [UnityTest]
        public IEnumerator ExplicitMove_UnassignedSlot_DoesNotMove()
        {
            var origin = CreatePressable("Origin", new Vector3(0f, 0f, 0f));
            CreatePressable("GeometricRight", new Vector3(2f, 0f, 0f));
            origin.Navigation = new FocusNavigation(FocusNavigationMode.Explicit);
            yield return null;

            Select(origin);
            Move(origin, MoveDirection.Right);

            AssertSelected(origin);
        }

        [UnityTest]
        public IEnumerator ExplicitMove_TargetNotInteractable_DoesNotMove()
        {
            var origin = CreatePressable("Origin", new Vector3(0f, 0f, 0f));
            var target = CreatePressable("Target", new Vector3(2f, 0f, 0f));
            origin.Navigation = new FocusNavigation(FocusNavigationMode.Explicit, right: target);
            target.IsInteractable = false;
            yield return null;

            Select(origin);
            Move(origin, MoveDirection.Right);

            AssertSelected(origin);
        }

        [UnityTest]
        public IEnumerator NavigationNone_NeverMoves()
        {
            var origin = CreatePressable("Origin", new Vector3(0f, 0f, 0f));
            CreatePressable("Right", new Vector3(2f, 0f, 0f));
            origin.Navigation = new FocusNavigation(FocusNavigationMode.None);
            yield return null;

            Select(origin);
            Move(origin, MoveDirection.Right);

            AssertSelected(origin);
        }

        [UnityTest]
        public IEnumerator FocusedBecomingNonInteractable_ReleasesSelectionAndFocus()
        {
            var button = CreatePressable("Button", new Vector3(0f, 0f, 0f));
            yield return null;

            Select(button);
            Assert.IsTrue(button.IsFocused);

            button.IsInteractable = false;

            Assert.AreNotEqual(button.gameObject, EventSystem.current.currentSelectedGameObject);
            Assert.IsFalse(button.IsFocused);
        }

        [UnityTest]
        public IEnumerator FocusedBecomingInputBlocked_ReleasesSelectionAndFocus()
        {
            var group = CreateParentGroup();
            var button = CreatePressableUnder(group, "Button", new Vector3(0f, 0f, 0f));
            yield return null;

            Select(button);
            Assert.IsTrue(button.IsFocused);

            group.BlocksRaycasts = false;

            Assert.AreNotEqual(button.gameObject, EventSystem.current.currentSelectedGameObject);
            Assert.IsFalse(button.IsFocused);
        }

        [UnityTest]
        public IEnumerator FocusedDisabled_ReleasesSelectionAndFocus()
        {
            var button = CreatePressable("Button", new Vector3(0f, 0f, 0f));
            yield return null;

            Select(button);
            Assert.IsTrue(button.IsFocused);

            button.enabled = false;
            yield return null;

            Assert.AreNotEqual(button.gameObject, EventSystem.current.currentSelectedGameObject);
            Assert.IsFalse(button.IsFocused);
        }

        private Pressable CreatePressable(string name, Vector3 position)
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

        private Pressable CreatePressableUnder(RefinedGroup group, string name, Vector3 position)
        {
            var gameObject = new GameObject(name);
            gameObject.transform.position = position;
            gameObject.transform.SetParent(group.transform, true);
            return gameObject.AddComponent<RefinedButton>();
        }

        private static void Select(Pressable pressable)
        {
            EventSystem.current.SetSelectedGameObject(pressable.gameObject);
        }

        private static void Move(Pressable pressable, MoveDirection direction)
        {
            var eventData = new AxisEventData(EventSystem.current) { moveDir = direction };
            ((IMoveHandler)pressable).OnMove(eventData);
        }

        private static void AssertSelected(Pressable pressable)
        {
            Assert.AreEqual(pressable.gameObject, EventSystem.current.currentSelectedGameObject);
        }
    }
}
