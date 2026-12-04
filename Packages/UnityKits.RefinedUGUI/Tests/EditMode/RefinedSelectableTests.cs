using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.EventSystems;

namespace UnityKits.RefinedUGUI.Tests
{
    public class RefinedSelectableTests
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
        public void InitialState_IsInteractableAndIdle()
        {
            var selectable = CreateSelectable();

            Assert.IsTrue(selectable.IsInteractable);
            Assert.IsTrue(selectable.IsInteractableInHierarchy.CurrentValue);
            Assert.IsFalse(selectable.IsInputBlocked.CurrentValue);
            Assert.IsTrue(selectable.AcceptsInput);
            Assert.IsFalse(selectable.IsHovered.CurrentValue);
            Assert.IsFalse(selectable.IsPressed.CurrentValue);
            Assert.IsFalse(selectable.IsFocused.CurrentValue);
            Assert.IsEmpty(selectable.Notifications);
        }

        [Test]
        public void ToggleInteractable_NotifiesOncePerActualChange()
        {
            var selectable = CreateSelectable();

            selectable.IsInteractable = false;
            Assert.AreEqual(new[] { false }, selectable.Notifications);
            Assert.IsFalse(selectable.AcceptsInput);

            selectable.IsInteractable = false;
            Assert.AreEqual(new[] { false }, selectable.Notifications);

            selectable.IsInteractable = true;
            Assert.AreEqual(new[] { false, true }, selectable.Notifications);
            Assert.IsTrue(selectable.AcceptsInput);
        }

        [Test]
        public void ParentGroupNotInteractable_PropagatesOnAwake()
        {
            var parent = CreateGroupParent(interactable: false);
            var selectable = CreateSelectable(parent.transform);

            selectable.InvokeAwake();

            Assert.IsFalse(selectable.IsInteractableInHierarchy.CurrentValue);
            Assert.IsFalse(selectable.AcceptsInput);
            Assert.AreEqual(new[] { false }, selectable.Notifications);
        }

        [Test]
        public void OwnGroupNotInteractable_PropagatesOnAwake()
        {
            var gameObject = CreateRoot("Self");
            var group = gameObject.AddComponent<RefinedGroup>();
            group.Interactable = false;
            var selectable = gameObject.AddComponent<TestSelectable>();
            selectable.Notifications.Clear();

            selectable.InvokeAwake();

            Assert.IsFalse(selectable.IsInteractableInHierarchy.CurrentValue);
            Assert.AreEqual(new[] { false }, selectable.Notifications);
        }

        [Test]
        public void GroupChangeAfterAwake_Propagates()
        {
            var parent = CreateGroupParent(interactable: false);
            var group = parent.GetComponent<RefinedGroup>();
            var selectable = CreateSelectable(parent.transform);
            selectable.InvokeAwake();
            Assert.IsFalse(selectable.IsInteractableInHierarchy.CurrentValue);

            group.Interactable = true;

            Assert.IsTrue(selectable.IsInteractableInHierarchy.CurrentValue);
            Assert.AreEqual(new[] { false, true }, selectable.Notifications);
        }

        [Test]
        public void IgnoreParentGroups_StopsWalk()
        {
            var grandParent = CreateGroupParent(interactable: false);
            var parent = CreateGroupParent(interactable: true, ignoreParentGroups: true);
            parent.transform.SetParent(grandParent.transform, false);
            var selectable = CreateSelectable(parent.transform);

            selectable.InvokeAwake();

            Assert.IsTrue(selectable.IsInteractableInHierarchy.CurrentValue);
            Assert.IsEmpty(selectable.Notifications);
        }

        [Test]
        public void DisabledGroup_DoesNotBlock()
        {
            var parent = CreateGroupParent(interactable: false);
            parent.GetComponent<RefinedGroup>().enabled = false;
            var selectable = CreateSelectable(parent.transform);

            selectable.InvokeAwake();

            Assert.IsTrue(selectable.IsInteractableInHierarchy.CurrentValue);
            Assert.IsEmpty(selectable.Notifications);
        }

        [Test]
        public void DisabledIgnoreParentGroupsGroup_DoesNotStopWalk()
        {
            var grandParent = CreateGroupParent(interactable: false);
            var parent = CreateGroupParent(interactable: true, ignoreParentGroups: true);
            parent.GetComponent<RefinedGroup>().enabled = false;
            parent.transform.SetParent(grandParent.transform, false);
            var selectable = CreateSelectable(parent.transform);

            selectable.InvokeAwake();

            Assert.IsFalse(selectable.IsInteractableInHierarchy.CurrentValue);
            Assert.AreEqual(new[] { false }, selectable.Notifications);
        }

        [Test]
        public void StandaloneCanvasGroup_PropagatesInteractableAndBlocksRaycasts()
        {
            var parent = CreateRoot("CanvasGroupParent");
            var canvasGroup = parent.AddComponent<CanvasGroup>();
            canvasGroup.interactable = false;
            canvasGroup.blocksRaycasts = false;
            var selectable = CreateSelectable(parent.transform);

            selectable.InvokeOnCanvasGroupChanged();

            Assert.IsFalse(selectable.IsInteractableInHierarchy.CurrentValue);
            Assert.IsTrue(selectable.IsInputBlocked.CurrentValue);
            Assert.IsFalse(selectable.AcceptsInput);

            canvasGroup.interactable = true;
            canvasGroup.blocksRaycasts = true;
            selectable.InvokeOnCanvasGroupChanged();

            Assert.IsTrue(selectable.IsInteractableInHierarchy.CurrentValue);
            Assert.IsFalse(selectable.IsInputBlocked.CurrentValue);
            Assert.IsTrue(selectable.AcceptsInput);
        }

        [Test]
        public void OnValidate_NotifiesCurrentState()
        {
            var selectable = CreateSelectable();

            selectable.InvokeOnValidate();

            Assert.AreEqual(new[] { true }, selectable.Notifications);
        }

        [Test]
        public void OnValidate_WhenHierarchyNotInteractable_NotifiesFalse()
        {
            var parent = CreateGroupParent(interactable: false);
            var selectable = CreateSelectable(parent.transform);
            selectable.InvokeAwake();
            selectable.Notifications.Clear();

            selectable.InvokeOnValidate();

            Assert.AreEqual(new[] { false }, selectable.Notifications);
        }

        [Test]
        public void ParentGroupBlocksRaycasts_SetsInputBlockedAndKeepsInteractable()
        {
            var parent = CreateGroupParent(blocksRaycasts: false);
            var selectable = CreateSelectable(parent.transform);

            selectable.InvokeAwake();

            Assert.IsTrue(selectable.IsInputBlocked.CurrentValue);
            Assert.IsTrue(selectable.IsInteractableInHierarchy.CurrentValue);
            Assert.IsFalse(selectable.AcceptsInput);
            Assert.IsEmpty(selectable.Notifications);
            Assert.AreEqual(new[] { true }, selectable.BlockedNotifications);
        }

        [Test]
        public void GroupBlockChangeAfterAwake_NotifiesBlockedChange()
        {
            var parent = CreateGroupParent();
            var group = parent.GetComponent<RefinedGroup>();
            var selectable = CreateSelectable(parent.transform);
            selectable.InvokeAwake();

            group.BlocksRaycasts = false;
            Assert.IsTrue(selectable.IsInputBlocked.CurrentValue);

            group.BlocksRaycasts = true;
            Assert.IsFalse(selectable.IsInputBlocked.CurrentValue);

            Assert.AreEqual(new[] { true, false }, selectable.BlockedNotifications);
            Assert.IsEmpty(selectable.Notifications);
        }

        [Test]
        public void InputBlockedState_EmitsCurrentValueThenEachFlipOnce()
        {
            var parent = CreateGroupParent();
            var group = parent.GetComponent<RefinedGroup>();
            var selectable = CreateSelectable(parent.transform);
            selectable.InvokeAwake();

            var seen = new List<bool>();
            using var subscription = selectable.IsInputBlocked.Subscribe(seen.Add);

            Assert.AreEqual(new[] { false }, seen);

            group.BlocksRaycasts = false;
            Assert.AreEqual(new[] { false, true }, seen);

            group.Interactable = false;
            Assert.AreEqual(new[] { false, true }, seen);

            group.BlocksRaycasts = true;
            Assert.AreEqual(new[] { false, true, false }, seen);
        }

        [Test]
        public void IgnoreParentGroups_StopsBlockWalk()
        {
            var grandParent = CreateGroupParent(blocksRaycasts: false);
            var parent = CreateGroupParent(ignoreParentGroups: true);
            parent.transform.SetParent(grandParent.transform, false);
            var selectable = CreateSelectable(parent.transform);

            selectable.InvokeAwake();

            Assert.IsFalse(selectable.IsInputBlocked.CurrentValue);
            Assert.IsEmpty(selectable.BlockedNotifications);
        }

        [Test]
        public void PointerEnterDownUpExit_UpdatesHoveredAndPressedStates()
        {
            var selectable = CreateSelectable();
            var events = RecordPointerStates(selectable);

            Enter(selectable);
            Down(selectable);
            Up(selectable);
            Exit(selectable);

            Assert.AreEqual(new[] { "Hover:True", "Press:True", "Press:False", "Hover:False" }, events);
            Assert.IsFalse(selectable.IsPressed.CurrentValue);
            Assert.IsFalse(selectable.IsHovered.CurrentValue);
        }

        [Test]
        public void ExitWhilePressing_CancelsPressThenHover()
        {
            var selectable = CreateSelectable();
            var events = RecordPointerStates(selectable);

            Enter(selectable);
            Down(selectable);
            Exit(selectable);
            Up(selectable);

            Assert.AreEqual(new[] { "Hover:True", "Press:True", "Press:False", "Hover:False" }, events);
            Assert.IsFalse(selectable.IsPressed.CurrentValue);
            Assert.IsFalse(selectable.IsHovered.CurrentValue);
        }

        [Test]
        public void DoubleDown_EmitsPressedOnce()
        {
            var selectable = CreateSelectable();
            var events = RecordPointerStates(selectable);

            Enter(selectable);
            Down(selectable);
            Down(selectable);

            Assert.AreEqual(new[] { "Hover:True", "Press:True" }, events);
            Assert.IsTrue(selectable.IsPressed.CurrentValue);
        }

        [Test]
        public void PointerHandlersIgnoredWhileNotInteractable()
        {
            var selectable = CreateSelectable();
            var events = RecordPointerStates(selectable);
            selectable.IsInteractable = false;

            Enter(selectable);
            Down(selectable);
            Up(selectable);
            Exit(selectable);

            Assert.IsEmpty(events);
            Assert.IsFalse(selectable.IsPressed.CurrentValue);
            Assert.IsFalse(selectable.IsHovered.CurrentValue);
        }

        [Test]
        public void BecomingNonInteractableMidPress_CancelsPress()
        {
            var selectable = CreateSelectable();
            var events = RecordPointerStates(selectable);

            Enter(selectable);
            Down(selectable);
            selectable.IsInteractable = false;

            Assert.AreEqual(new[] { "Hover:True", "Press:True", "Press:False" }, events);
            Assert.IsFalse(selectable.IsPressed.CurrentValue);

            selectable.IsInteractable = true;
            Up(selectable);
            Assert.AreEqual(new[] { "Hover:True", "Press:True", "Press:False" }, events);
        }

        [Test]
        public void BecomingBlockedViaGroupMidPress_CancelsPressAndClearsHover()
        {
            var parent = CreateGroupParent();
            var group = parent.GetComponent<RefinedGroup>();
            var selectable = CreateSelectable(parent.transform);
            var events = RecordPointerStates(selectable);

            Enter(selectable);
            Down(selectable);
            group.BlocksRaycasts = false;

            Assert.AreEqual(new[] { "Hover:True", "Press:True", "Press:False", "Hover:False" }, events);
            Assert.IsFalse(selectable.IsPressed.CurrentValue);
            Assert.IsFalse(selectable.IsHovered.CurrentValue);

            group.BlocksRaycasts = true;
            Up(selectable);
            Assert.AreEqual(new[] { "Hover:True", "Press:True", "Press:False", "Hover:False" }, events);
        }

        [Test]
        public void OnDestroy_CompletesCancelledObservable()
        {
            var selectable = CreateSelectable();
            var completed = false;
            selectable.Cancelled.Subscribe(_ => { }, _ => completed = true);

            selectable.InvokeOnDestroy();

            Assert.IsTrue(completed);
        }

        private GameObject CreateRoot(string name)
        {
            var gameObject = new GameObject(name);
            _roots.Add(gameObject);
            return gameObject;
        }

        private GameObject CreateGroupParent(bool interactable = true, bool blocksRaycasts = true, bool ignoreParentGroups = false)
        {
            var gameObject = CreateRoot("Parent");
            var group = gameObject.AddComponent<RefinedGroup>();
            group.Interactable = interactable;
            group.BlocksRaycasts = blocksRaycasts;
            group.IgnoreParentGroups = ignoreParentGroups;
            return gameObject;
        }

        private TestSelectable CreateSelectable(Transform? parent = null)
        {
            var gameObject = parent == null ? CreateRoot("Selectable") : new GameObject("Selectable");
            if (parent != null)
            {
                gameObject.transform.SetParent(parent, false);
            }

            var selectable = gameObject.AddComponent<TestSelectable>();
            selectable.Notifications.Clear();
            selectable.BlockedNotifications.Clear();
            return selectable;
        }

        private static List<string> RecordPointerStates(RefinedSelectable selectable)
        {
            var events = new List<string>();
            selectable.IsHovered.Skip(1).Subscribe(hovered => events.Add(hovered ? "Hover:True" : "Hover:False"));
            selectable.IsPressed.Skip(1).Subscribe(pressed => events.Add(pressed ? "Press:True" : "Press:False"));
            return events;
        }

        private static void Enter(RefinedSelectable selectable)
        {
            ((IPointerEnterHandler)selectable).OnPointerEnter(new PointerEventData(null));
        }

        private static void Exit(RefinedSelectable selectable)
        {
            ((IPointerExitHandler)selectable).OnPointerExit(new PointerEventData(null));
        }

        private static void Down(RefinedSelectable selectable)
        {
            ((IPointerDownHandler)selectable).OnPointerDown(new PointerEventData(null));
        }

        private static void Up(RefinedSelectable selectable)
        {
            ((IPointerUpHandler)selectable).OnPointerUp(new PointerEventData(null));
        }

        private sealed class TestSelectable : RefinedSelectable
        {
            public List<bool> Notifications { get; } = new();

            public List<bool> BlockedNotifications { get; } = new();

            public void InvokeAwake()
            {
                Awake();
            }

            public void InvokeOnValidate()
            {
                OnValidate();
            }

            public void InvokeOnCanvasGroupChanged()
            {
                OnCanvasGroupChanged();
            }

            public void InvokeOnDestroy()
            {
                OnDestroy();
            }

            protected override void OnInteractionStateChanged(bool isInteractable)
            {
                base.OnInteractionStateChanged(isInteractable);
                Notifications.Add(isInteractable);
            }

            protected override void OnInputBlockedChanged(bool isInputBlocked)
            {
                base.OnInputBlockedChanged(isInputBlocked);
                BlockedNotifications.Add(isInputBlocked);
            }
        }
    }
}
