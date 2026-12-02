using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityKits.RefinedUGUI.Tests
{
    public class PressableTests
    {
        private GameObject _gameObject;
        private Pressable _pressable;
        private List<string> _events;
        private readonly List<GameObject> _extraRoots = new();

        [SetUp]
        public void SetUp()
        {
            _gameObject = new GameObject("Pressable");
            _pressable = _gameObject.AddComponent<Pressable>();
            _events = new List<string>();
            _pressable.Pressed.Subscribe(_ => _events.Add("Pressed"));
            _pressable.Released.Subscribe(_ => _events.Add("Released"));
            _pressable.Clicked.Subscribe(_ => _events.Add("Clicked"));
            _pressable.Entered.Subscribe(_ => _events.Add("Entered"));
            _pressable.Exited.Subscribe(_ => _events.Add("Exited"));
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
        public void DownThenUpWhileEntering_FiresPressedReleasedClickedInOrder()
        {
            Enter();
            Down();
            Up();

            Assert.AreEqual(new[] { "Entered", "Pressed", "Released", "Clicked" }, _events);
            Assert.IsFalse(_pressable.IsPressing);
            Assert.IsTrue(_pressable.IsEntering);
        }

        [Test]
        public void UpOutside_FiresNoClick()
        {
            Down();
            Up();

            Assert.AreEqual(new[] { "Pressed", "Released" }, _events);
        }

        [Test]
        public void ExitWhilePressing_FiresReleasedAndNoClick()
        {
            Enter();
            Down();
            Exit();

            Assert.AreEqual(new[] { "Entered", "Pressed", "Released", "Exited" }, _events);
            Assert.IsFalse(_pressable.IsPressing);
            Assert.IsFalse(_pressable.IsEntering);

            Up();
            Assert.AreEqual(new[] { "Entered", "Pressed", "Released", "Exited" }, _events);
        }

        [Test]
        public void DoubleDown_FiresPressedOnce()
        {
            Enter();
            Down();
            Down();

            Assert.AreEqual(new[] { "Entered", "Pressed" }, _events);
            Assert.IsTrue(_pressable.IsPressing);
        }

        [Test]
        public void HandlersIgnoredWhileNotInteractable()
        {
            _pressable.IsInteractable = false;

            Enter();
            Down();
            Up();
            Exit();

            Assert.IsEmpty(_events);
            Assert.IsFalse(_pressable.IsPressing);
            Assert.IsFalse(_pressable.IsEntering);
        }

        [Test]
        public void BecomingNonInteractableMidPress_CancelsPressWithoutClick()
        {
            Enter();
            Down();

            _pressable.IsInteractable = false;

            Assert.AreEqual(new[] { "Entered", "Pressed", "Released" }, _events);
            Assert.IsFalse(_pressable.IsPressing);

            _pressable.IsInteractable = true;
            Up();

            Assert.AreEqual(new[] { "Entered", "Pressed", "Released" }, _events);
        }

        [Test]
        public void InteractableStateChanged_FiresOnToggle()
        {
            var states = new List<bool>();
            _pressable.IsInteractableInHierarchyState.Skip(1).Subscribe(states.Add);

            _pressable.IsInteractable = false;
            _pressable.IsInteractable = true;

            Assert.AreEqual(new[] { false, true }, states);
        }

        [Test]
        public void HandlersIgnoredWhenParentGroupNotInteractable()
        {
            var group = CreateParentGroup();
            var pressable = CreatePressableUnder(group);

            group.Interactable = false;

            SendEnter(pressable);
            SendDown(pressable);
            SendUp(pressable);
            SendExit(pressable);

            Assert.IsEmpty(_events);
            Assert.IsFalse(pressable.IsPressing);
            Assert.IsFalse(pressable.IsEntering);
        }

        [Test]
        public void HandlersIgnoredWhenParentGroupBlocksRaycasts()
        {
            var group = CreateParentGroup();
            var pressable = CreatePressableUnder(group);

            group.BlocksRaycasts = false;

            SendEnter(pressable);
            SendDown(pressable);
            SendUp(pressable);
            SendExit(pressable);

            Assert.IsEmpty(_events);
            Assert.IsFalse(pressable.IsPressing);
            Assert.IsFalse(pressable.IsEntering);
        }

        [Test]
        public void BecomingNonInteractableViaGroupMidPress_CancelsPressWithoutClick()
        {
            var group = CreateParentGroup();
            var pressable = CreatePressableUnder(group);

            SendEnter(pressable);
            SendDown(pressable);
            group.Interactable = false;

            Assert.AreEqual(new[] { "Entered", "Pressed", "Released" }, _events);
            Assert.IsFalse(pressable.IsPressing);
        }

        [Test]
        public void BecomingBlockedViaGroupMidPress_CancelsPressAndExits()
        {
            var group = CreateParentGroup();
            var pressable = CreatePressableUnder(group);

            SendEnter(pressable);
            SendDown(pressable);
            group.BlocksRaycasts = false;

            Assert.AreEqual(new[] { "Entered", "Pressed", "Released", "Exited" }, _events);
            Assert.IsFalse(pressable.IsPressing);
            Assert.IsFalse(pressable.IsEntering);

            group.BlocksRaycasts = true;
            SendUp(pressable);

            Assert.AreEqual(new[] { "Entered", "Pressed", "Released", "Exited" }, _events);
        }

        [Test]
        public void PerformClick_FiresPressedReleasedClickedInOrder()
        {
            _pressable.PerformClick();

            Assert.AreEqual(new[] { "Pressed", "Released", "Clicked" }, _events);
            Assert.IsFalse(_pressable.IsPressing);
            Assert.IsFalse(_pressable.IsEntering);
        }

        [Test]
        public void PerformClick_IgnoredWhileNotInteractable()
        {
            _pressable.IsInteractable = false;

            _pressable.PerformClick();

            Assert.IsEmpty(_events);
        }

        [Test]
        public void PerformClick_IgnoredWhenParentGroupBlocksRaycasts()
        {
            var group = CreateParentGroup();
            var pressable = CreatePressableUnder(group);

            group.BlocksRaycasts = false;
            pressable.PerformClick();

            Assert.IsEmpty(_events);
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
            var pressable = gameObject.AddComponent<Pressable>();
            pressable.Pressed.Subscribe(_ => _events.Add("Pressed"));
            pressable.Released.Subscribe(_ => _events.Add("Released"));
            pressable.Clicked.Subscribe(_ => _events.Add("Clicked"));
            pressable.Entered.Subscribe(_ => _events.Add("Entered"));
            pressable.Exited.Subscribe(_ => _events.Add("Exited"));
            return pressable;
        }

        private void SendDown(Pressable pressable)
        {
            ((IPointerDownHandler)pressable).OnPointerDown(CreateEventData());
        }

        private void SendUp(Pressable pressable)
        {
            ((IPointerUpHandler)pressable).OnPointerUp(CreateEventData());
        }

        private void SendEnter(Pressable pressable)
        {
            ((IPointerEnterHandler)pressable).OnPointerEnter(CreateEventData());
        }

        private void SendExit(Pressable pressable)
        {
            ((IPointerExitHandler)pressable).OnPointerExit(CreateEventData());
        }

        private void Down()
        {
            ((IPointerDownHandler)_pressable).OnPointerDown(CreateEventData());
        }

        private void Up()
        {
            ((IPointerUpHandler)_pressable).OnPointerUp(CreateEventData());
        }

        private void Enter()
        {
            ((IPointerEnterHandler)_pressable).OnPointerEnter(CreateEventData());
        }

        private void Exit()
        {
            ((IPointerExitHandler)_pressable).OnPointerExit(CreateEventData());
        }

        private static PointerEventData CreateEventData()
        {
            return new PointerEventData(null);
        }
    }
}
