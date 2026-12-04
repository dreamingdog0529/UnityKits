using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityKits.RefinedUGUI.Tests
{
    public class RefinedSelectableFocusTests
    {
        private readonly List<GameObject> _roots = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var root in _roots)
            {
                Object.DestroyImmediate(root);
            }

            _roots.Clear();
        }

        [Test]
        public void Select_SetsIsFocusedAndEmitsOnce()
        {
            var button = CreateButton();
            var focusEvents = RecordFocus(button);

            Select(button);
            Select(button);

            Assert.IsTrue(button.IsFocused.CurrentValue);
            Assert.AreEqual(new[] { true }, focusEvents);
        }

        [Test]
        public void DeselectAfterSelect_EmitsFalse()
        {
            var button = CreateButton();
            var focusEvents = RecordFocus(button);

            Select(button);
            Deselect(button);

            Assert.IsFalse(button.IsFocused.CurrentValue);
            Assert.AreEqual(new[] { true, false }, focusEvents);
        }

        [Test]
        public void DeselectWhileNotFocused_EmitsNothing()
        {
            var button = CreateButton();
            var focusEvents = RecordFocus(button);

            Deselect(button);

            Assert.IsFalse(button.IsFocused.CurrentValue);
            Assert.IsEmpty(focusEvents);
        }

        [Test]
        public void SelectWhileNotInteractable_DoesNotFocus()
        {
            var button = CreateButton();
            var focusEvents = RecordFocus(button);
            button.IsInteractable = false;

            Select(button);

            Assert.IsFalse(button.IsFocused.CurrentValue);
            Assert.IsEmpty(focusEvents);
        }

        [Test]
        public void SelectWhileParentGroupBlocksRaycasts_DoesNotFocus()
        {
            var group = CreateParentGroup();
            var button = CreateButton(group.transform);
            group.BlocksRaycasts = false;

            Select(button);

            Assert.IsFalse(button.IsFocused.CurrentValue);
        }

        [Test]
        public void BecomingNonInteractableWhileFocused_ReleasesFocus()
        {
            var button = CreateButton();
            var focusEvents = RecordFocus(button);

            Select(button);
            button.IsInteractable = false;

            Assert.IsFalse(button.IsFocused.CurrentValue);
            Assert.AreEqual(new[] { true, false }, focusEvents);
        }

        [Test]
        public void BecomingInputBlockedWhileFocused_ReleasesFocus()
        {
            var group = CreateParentGroup();
            var button = CreateButton(group.transform);
            var focusEvents = RecordFocus(button);
            Select(button);
            Assert.IsTrue(button.IsFocused.CurrentValue);

            group.BlocksRaycasts = false;

            Assert.IsFalse(button.IsFocused.CurrentValue);
            Assert.AreEqual(new[] { true, false }, focusEvents);
        }

        [Test]
        public void Cancel_EmitsCancelledOnce()
        {
            var button = CreateButton();
            var cancelCount = 0;
            button.Cancelled.Subscribe(_ => cancelCount++);

            Cancel(button);

            Assert.AreEqual(1, cancelCount);
        }

        [Test]
        public void CancelWhileNotInteractable_EmitsNothing()
        {
            var button = CreateButton();
            var cancelCount = 0;
            button.Cancelled.Subscribe(_ => cancelCount++);
            button.IsInteractable = false;

            Cancel(button);

            Assert.AreEqual(0, cancelCount);
        }

        [Test]
        public void Navigation_DefaultModeIsAutomaticAndFactoriesMatchModes()
        {
            var button = CreateButton();
            var neighbour = CreateButton();

            Assert.AreEqual(FocusNavigationMode.Automatic, button.Navigation.Mode);
            Assert.IsNull(button.Navigation.Up);
            Assert.IsNull(button.Navigation.Down);
            Assert.IsNull(button.Navigation.Left);
            Assert.IsNull(button.Navigation.Right);

            button.Navigation = FocusNavigation.None;
            Assert.AreEqual(FocusNavigationMode.None, button.Navigation.Mode);
            Assert.IsNull(button.FindNavigationTarget(MoveDirection.Right));

            button.Navigation = FocusNavigation.Explicit(up: neighbour, right: neighbour);
            Assert.AreEqual(FocusNavigationMode.Explicit, button.Navigation.Mode);
            Assert.AreSame(neighbour, button.Navigation.Up);
            Assert.AreSame(neighbour, button.Navigation.Right);
            Assert.AreSame(neighbour, button.FindNavigationTarget(MoveDirection.Right));
            Assert.IsNull(button.FindNavigationTarget(MoveDirection.Left));

            neighbour.IsInteractable = false;
            Assert.IsNull(button.FindNavigationTarget(MoveDirection.Right));

            button.Navigation = FocusNavigation.Automatic;
            Assert.AreEqual(FocusNavigationMode.Automatic, button.Navigation.Mode);
        }

        [Test]
        public void FindAutomatic_RespectsCanvasAndScopeBoundaries()
        {
            var canvasA = CreateCanvas("CanvasA");
            var canvasB = CreateCanvas("CanvasB");
            var left = CreateButton(canvasA.transform, new Vector3(0f, 0f, 0f));
            var right = CreateButton(canvasA.transform, new Vector3(2f, 0f, 0f));
            var otherCanvasButton = CreateButton(canvasB.transform, new Vector3(1f, 0f, 0f));

            var candidates = new RefinedSelectable[] { left, right, otherCanvasButton };
            var target = FocusNavigationSearch.FindAutomatic(candidates, left, MoveDirection.Right);

            Assert.AreSame(right, target);
        }

        [Test]
        public void SubmitOnUngroupedToggle_TogglesIsOn()
        {
            var toggleObject = new GameObject("Toggle");
            _roots.Add(toggleObject);
            var toggle = toggleObject.AddComponent<RefinedToggle>();

            Submit(toggle);
            Assert.IsTrue(toggle.IsOn.CurrentValue);

            Submit(toggle);
            Assert.IsFalse(toggle.IsOn.CurrentValue);
        }

        [Test]
        public void SubmitOnGroupedToggle_SelectsItInGroup()
        {
            var groupObject = new GameObject("ToggleGroup");
            _roots.Add(groupObject);
            var group = groupObject.AddComponent<RefinedToggleGroup>();
            var first = CreateToggle(group);
            var second = CreateToggle(group);
            first.SetIsOn(true);
            Assert.AreSame(first, group.SelectedToggle.CurrentValue);

            Submit(second);

            Assert.AreSame(second, group.SelectedToggle.CurrentValue);
            Assert.IsTrue(second.IsOn.CurrentValue);
            Assert.IsFalse(first.IsOn.CurrentValue);
        }

        private Canvas CreateCanvas(string name)
        {
            var gameObject = new GameObject(name);
            _roots.Add(gameObject);
            return gameObject.AddComponent<Canvas>();
        }

        private RefinedGroup CreateParentGroup()
        {
            var gameObject = new GameObject("Group");
            _roots.Add(gameObject);
            return gameObject.AddComponent<RefinedGroup>();
        }

        private RefinedButton CreateButton(Transform? parent = null, Vector3 position = default)
        {
            var gameObject = new GameObject("Button");
            if (parent == null)
            {
                _roots.Add(gameObject);
            }
            else
            {
                gameObject.transform.SetParent(parent, false);
            }

            gameObject.transform.position = position;
            return gameObject.AddComponent<RefinedButton>();
        }

        private RefinedToggle CreateToggle(RefinedToggleGroup group)
        {
            var toggleObject = new GameObject("GroupedToggle");
            _roots.Add(toggleObject);
            var toggle = toggleObject.AddComponent<RefinedToggle>();
            toggle.Group = group;
            return toggle;
        }

        private static List<bool> RecordFocus(RefinedSelectable selectable)
        {
            var focusEvents = new List<bool>();
            selectable.IsFocused.Skip(1).Subscribe(focusEvents.Add);
            return focusEvents;
        }

        private static void Select(RefinedSelectable selectable)
        {
            ((ISelectHandler)selectable).OnSelect(new BaseEventData(null));
        }

        private static void Deselect(RefinedSelectable selectable)
        {
            ((IDeselectHandler)selectable).OnDeselect(new BaseEventData(null));
        }

        private static void Submit(ISubmitHandler handler)
        {
            handler.OnSubmit(new BaseEventData(null));
        }

        private static void Cancel(RefinedSelectable selectable)
        {
            ((ICancelHandler)selectable).OnCancel(new BaseEventData(null));
        }
    }
}
