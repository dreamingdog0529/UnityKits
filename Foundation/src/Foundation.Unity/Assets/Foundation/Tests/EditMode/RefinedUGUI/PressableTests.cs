using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;

namespace RefinedUGUI.Tests
{
    public class PressableTests
    {
        private GameObject _gameObject;
        private Pressable _pressable;
        private List<string> _events;

        [SetUp]
        public void SetUp()
        {
            _gameObject = new GameObject("Pressable");
            _pressable = _gameObject.AddComponent<Pressable>();
            _events = new List<string>();
            _pressable.Pressed += _ => _events.Add("Pressed");
            _pressable.Released += _ => _events.Add("Released");
            _pressable.Clicked += _ => _events.Add("Clicked");
            _pressable.Entered += _ => _events.Add("Entered");
            _pressable.Exited += _ => _events.Add("Exited");
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_gameObject);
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
            _pressable.InteractableStateChanged += states.Add;

            _pressable.IsInteractable = false;
            _pressable.IsInteractable = true;

            Assert.AreEqual(new[] { false, true }, states);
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
