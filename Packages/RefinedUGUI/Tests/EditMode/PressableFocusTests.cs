using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityKits.RefinedUGUI.Tests
{
    public class PressableFocusTests
    {
        private GameObject _gameObject;
        private Pressable _pressable;
        private List<string> _clickEvents;
        private List<bool> _focusEvents;
        private int _cancelCount;
        private readonly List<GameObject> _extraRoots = new();

        [SetUp]
        public void SetUp()
        {
            _gameObject = new GameObject("Pressable");
            _pressable = _gameObject.AddComponent<Pressable>();
            _clickEvents = new List<string>();
            _focusEvents = new List<bool>();
            _cancelCount = 0;
            _pressable.Pressed.Subscribe(_ => _clickEvents.Add("Pressed"));
            _pressable.Released.Subscribe(_ => _clickEvents.Add("Released"));
            _pressable.Clicked.Subscribe(_ => _clickEvents.Add("Clicked"));
            _pressable.FocusChanged.Subscribe(focused => _focusEvents.Add(focused));
            _pressable.Cancelled.Subscribe(_ => _cancelCount++);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_gameObject);

            foreach (var root in _extraRoots)
            {
                Object.DestroyImmediate(root);
            }

            _extraRoots.Clear();
        }

        [Test]
        public void Select_SetsIsFocusedAndFiresFocusChangedOnce()
        {
            Select(_pressable);
            Select(_pressable);

            Assert.IsTrue(_pressable.IsFocused);
            Assert.AreEqual(new[] { true }, _focusEvents);
        }

        [Test]
        public void DeselectAfterSelect_FiresFocusChangedFalse()
        {
            Select(_pressable);
            Deselect(_pressable);

            Assert.IsFalse(_pressable.IsFocused);
            Assert.AreEqual(new[] { true, false }, _focusEvents);
        }

        [Test]
        public void DeselectWhileNotFocused_FiresNothing()
        {
            Deselect(_pressable);

            Assert.IsFalse(_pressable.IsFocused);
            Assert.IsEmpty(_focusEvents);
        }

        [Test]
        public void SelectWhileNotInteractable_DoesNotFocus()
        {
            _pressable.IsInteractable = false;

            Select(_pressable);

            Assert.IsFalse(_pressable.IsFocused);
            Assert.IsEmpty(_focusEvents);
        }

        [Test]
        public void SelectWhileParentGroupBlocksRaycasts_DoesNotFocus()
        {
            var group = CreateParentGroup();
            var pressable = CreatePressableUnder(group);
            group.BlocksRaycasts = false;

            Select(pressable);

            Assert.IsFalse(pressable.IsFocused);
        }

        [Test]
        public void BecomingNonInteractableWhileFocused_ReleasesFocus()
        {
            Select(_pressable);

            _pressable.IsInteractable = false;

            Assert.IsFalse(_pressable.IsFocused);
            Assert.AreEqual(new[] { true, false }, _focusEvents);
        }

        [Test]
        public void BecomingInputBlockedWhileFocused_ReleasesFocus()
        {
            var group = CreateParentGroup();
            var pressable = CreatePressableUnder(group);
            var focusEvents = new List<bool>();
            pressable.FocusChanged.Subscribe(focused => focusEvents.Add(focused));
            Select(pressable);
            Assert.IsTrue(pressable.IsFocused);

            group.BlocksRaycasts = false;

            Assert.IsFalse(pressable.IsFocused);
            Assert.AreEqual(new[] { true, false }, focusEvents);
        }

        [Test]
        public void Submit_FiresPressedReleasedClickedInOrder()
        {
            Submit(_pressable);

            Assert.AreEqual(new[] { "Pressed", "Released", "Clicked" }, _clickEvents);
            Assert.IsFalse(_pressable.IsPressing);
        }

        [Test]
        public void SubmitWhileNotInteractable_FiresNothing()
        {
            _pressable.IsInteractable = false;

            Submit(_pressable);

            Assert.IsEmpty(_clickEvents);
        }

        [Test]
        public void SubmitWhileParentGroupBlocksRaycasts_FiresNothing()
        {
            var group = CreateParentGroup();
            var pressable = CreatePressableUnder(group);
            group.BlocksRaycasts = false;

            Submit(pressable);

            Assert.IsEmpty(_clickEvents);
        }

        [Test]
        public void Cancel_FiresCancelledOnce()
        {
            Cancel(_pressable);

            Assert.AreEqual(1, _cancelCount);
        }

        [Test]
        public void CancelWhileNotInteractable_FiresNothing()
        {
            _pressable.IsInteractable = false;

            Cancel(_pressable);

            Assert.AreEqual(0, _cancelCount);
        }

        [Test]
        public void Navigation_DefaultModeIsAutomaticWithNoNeighbours()
        {
            Assert.AreEqual(FocusNavigationMode.Automatic, _pressable.Navigation.Mode);
            Assert.IsNull(_pressable.Navigation.Up);
            Assert.IsNull(_pressable.Navigation.Down);
            Assert.IsNull(_pressable.Navigation.Left);
            Assert.IsNull(_pressable.Navigation.Right);
        }

        [Test]
        public void Navigation_ExplicitNeighboursAreExposed()
        {
            var other = new GameObject("Other");
            _extraRoots.Add(other);
            var neighbour = other.AddComponent<Pressable>();

            _pressable.Navigation = new FocusNavigation(FocusNavigationMode.Explicit, up: neighbour, right: neighbour);

            Assert.AreEqual(FocusNavigationMode.Explicit, _pressable.Navigation.Mode);
            Assert.AreSame(neighbour, _pressable.Navigation.Up);
            Assert.AreSame(neighbour, _pressable.Navigation.Right);
            Assert.IsNull(_pressable.Navigation.Down);
            Assert.IsNull(_pressable.Navigation.Left);
        }

        [Test]
        public void SubmitOnUngroupedToggle_TogglesIsOn()
        {
            var toggleObject = new GameObject("Toggle");
            _extraRoots.Add(toggleObject);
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
            _extraRoots.Add(groupObject);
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

        private RefinedToggle CreateToggle(RefinedToggleGroup group)
        {
            var toggleObject = new GameObject("GroupedToggle");
            _extraRoots.Add(toggleObject);
            var toggle = toggleObject.AddComponent<RefinedToggle>();
            toggle.Group = group;
            return toggle;
        }

        private RefinedGroup CreateParentGroup()
        {
            var gameObject = new GameObject("Group");
            _extraRoots.Add(gameObject);
            return gameObject.AddComponent<RefinedGroup>();
        }

        private Pressable CreatePressableUnder(RefinedGroup group)
        {
            var gameObject = new GameObject("PressableUnderGroup");
            gameObject.transform.SetParent(group.transform, false);
            return gameObject.AddComponent<Pressable>();
        }

        private static void Select(Pressable pressable)
        {
            ((ISelectHandler)pressable).OnSelect(new BaseEventData(null));
        }

        private static void Deselect(Pressable pressable)
        {
            ((IDeselectHandler)pressable).OnDeselect(new BaseEventData(null));
        }

        private static void Submit(Pressable pressable)
        {
            ((ISubmitHandler)pressable).OnSubmit(new BaseEventData(null));
        }

        private static void Cancel(Pressable pressable)
        {
            ((ICancelHandler)pressable).OnCancel(new BaseEventData(null));
        }
    }
}
