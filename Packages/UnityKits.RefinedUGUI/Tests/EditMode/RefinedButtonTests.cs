using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityKits.RefinedUGUI.Tests
{
    public class RefinedButtonTests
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
        public void PointerClick_LeftButton_FiresClickedOnce()
        {
            var button = CreateButton();
            var clicks = 0;
            button.Clicked.Subscribe(_ => clicks++);

            Click(button, PointerEventData.InputButton.Left);

            Assert.AreEqual(1, clicks);
        }

        [Test]
        public void PointerClick_RightButton_IsIgnored()
        {
            var button = CreateButton();
            var clicks = 0;
            button.Clicked.Subscribe(_ => clicks++);

            Click(button, PointerEventData.InputButton.Right);

            Assert.AreEqual(0, clicks);
        }

        [Test]
        public void Submit_FiresClickedOnce()
        {
            var button = CreateButton();
            var clicks = 0;
            button.Clicked.Subscribe(_ => clicks++);

            ((ISubmitHandler)button).OnSubmit(new BaseEventData(null));

            Assert.AreEqual(1, clicks);
            Assert.IsFalse(button.IsPressed.CurrentValue);
        }

        [Test]
        public void PerformClick_FiresClickedWithoutTogglingPressState()
        {
            var button = CreateButton();
            var clicks = 0;
            var pressTransitions = 0;
            button.Clicked.Subscribe(_ => clicks++);
            button.IsPressed.Skip(1).Subscribe(_ => pressTransitions++);

            button.PerformClick();

            Assert.AreEqual(1, clicks);
            Assert.AreEqual(0, pressTransitions);
            Assert.IsFalse(button.IsPressed.CurrentValue);
        }

        [Test]
        public void PerformClickAndSubmit_IgnoredWhileNotInteractable()
        {
            var button = CreateButton();
            var clicks = 0;
            button.Clicked.Subscribe(_ => clicks++);
            button.IsInteractable = false;

            button.PerformClick();
            Click(button, PointerEventData.InputButton.Left);
            ((ISubmitHandler)button).OnSubmit(new BaseEventData(null));

            Assert.AreEqual(0, clicks);
        }

        [Test]
        public void PerformClickAndSubmit_IgnoredWhenParentGroupBlocksRaycasts()
        {
            var group = CreateGroup();
            var button = CreateButton(group.transform);
            var clicks = 0;
            button.Clicked.Subscribe(_ => clicks++);
            group.BlocksRaycasts = false;

            button.PerformClick();
            Click(button, PointerEventData.InputButton.Left);
            ((ISubmitHandler)button).OnSubmit(new BaseEventData(null));

            Assert.AreEqual(0, clicks);
        }

        [Test]
        public void DerivedOnClicked_HookIsInvoked()
        {
            var gameObject = new GameObject("DerivedButton");
            _roots.Add(gameObject);
            var button = gameObject.AddComponent<HookedButton>();
            var observableClicks = 0;
            button.Clicked.Subscribe(_ => observableClicks++);

            button.PerformClick();

            Assert.AreEqual(1, button.HookCount);
            Assert.AreEqual(1, observableClicks);
        }

        [Test]
        public void OnDestroy_CompletesClickedObservable()
        {
            var gameObject = new GameObject("DerivedButton");
            _roots.Add(gameObject);
            var button = gameObject.AddComponent<HookedButton>();
            var completed = false;
            button.Clicked.Subscribe(_ => { }, _ => completed = true);

            button.InvokeOnDestroy();

            Assert.IsTrue(completed);
        }

        private RefinedGroup CreateGroup()
        {
            var gameObject = new GameObject("Group");
            _roots.Add(gameObject);
            return gameObject.AddComponent<RefinedGroup>();
        }

        private RefinedButton CreateButton(Transform? parent = null)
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

            return gameObject.AddComponent<RefinedButton>();
        }

        private static void Click(RefinedButton button, PointerEventData.InputButton inputButton)
        {
            ((IPointerClickHandler)button).OnPointerClick(new PointerEventData(null) { button = inputButton });
        }

        private sealed class HookedButton : RefinedButton
        {
            public int HookCount { get; private set; }

            public void InvokeOnDestroy()
            {
                OnDestroy();
            }

            protected override void OnClicked()
            {
                HookCount++;
                base.OnClicked();
            }
        }
    }
}
