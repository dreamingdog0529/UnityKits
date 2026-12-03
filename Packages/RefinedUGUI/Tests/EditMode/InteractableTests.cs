using System.Collections.Generic;
using NUnit.Framework;
using R3;
using UnityEngine;

namespace UnityKits.RefinedUGUI.Tests
{
    public class InteractableTests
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
        public void InitialState_IsInteractableInHierarchy()
        {
            var interactable = CreateInteractable();

            Assert.IsTrue(interactable.IsInteractable);
            Assert.IsTrue(interactable.IsInteractableInHierarchy.CurrentValue);
            Assert.IsFalse(interactable.IsInputBlockedInHierarchy.CurrentValue);
            Assert.IsEmpty(interactable.Notifications);
        }

        [Test]
        public void Toggle_NotifiesOncePerActualChange()
        {
            var interactable = CreateInteractable();

            interactable.IsInteractable = false;
            Assert.AreEqual(new[] { false }, interactable.Notifications);

            interactable.IsInteractable = false;
            Assert.AreEqual(new[] { false }, interactable.Notifications);

            interactable.IsInteractable = true;
            Assert.AreEqual(new[] { false, true }, interactable.Notifications);
        }

        [Test]
        public void ParentGroupNotInteractable_PropagatesOnAwake()
        {
            var parent = CreateGroupParent(interactable: false);
            var interactable = CreateInteractable(parent.transform);

            interactable.InvokeAwake();

            Assert.IsFalse(interactable.IsInteractableInHierarchy.CurrentValue);
            Assert.AreEqual(new[] { false }, interactable.Notifications);
        }

        [Test]
        public void OwnGroupNotInteractable_PropagatesOnAwake()
        {
            var gameObject = CreateRoot("Self");
            var group = gameObject.AddComponent<RefinedGroup>();
            group.Interactable = false;
            var interactable = gameObject.AddComponent<TestInteractable>();
            interactable.Notifications.Clear();

            interactable.InvokeAwake();

            Assert.IsFalse(interactable.IsInteractableInHierarchy.CurrentValue);
            Assert.AreEqual(new[] { false }, interactable.Notifications);
        }

        [Test]
        public void GroupChangeAfterAwake_Propagates()
        {
            var parent = CreateGroupParent(interactable: false);
            var group = parent.GetComponent<RefinedGroup>();
            var interactable = CreateInteractable(parent.transform);
            interactable.InvokeAwake();
            Assert.IsFalse(interactable.IsInteractableInHierarchy.CurrentValue);

            group.Interactable = true;

            Assert.IsTrue(interactable.IsInteractableInHierarchy.CurrentValue);
            Assert.AreEqual(new[] { false, true }, interactable.Notifications);
        }

        [Test]
        public void IgnoreParentGroups_StopsWalk()
        {
            var grandParent = CreateGroupParent(interactable: false);
            var parent = CreateGroupParent(interactable: true, ignoreParentGroups: true);
            parent.transform.SetParent(grandParent.transform, false);
            var interactable = CreateInteractable(parent.transform);

            interactable.InvokeAwake();

            Assert.IsTrue(interactable.IsInteractableInHierarchy.CurrentValue);
            Assert.IsEmpty(interactable.Notifications);
        }

        [Test]
        public void DisabledGroup_DoesNotBlock()
        {
            var parent = CreateGroupParent(interactable: false);
            parent.GetComponent<RefinedGroup>().enabled = false;
            var interactable = CreateInteractable(parent.transform);

            interactable.InvokeAwake();

            Assert.IsTrue(interactable.IsInteractableInHierarchy.CurrentValue);
            Assert.IsEmpty(interactable.Notifications);
        }

        [Test]
        public void OnValidate_NotifiesCurrentState()
        {
            var interactable = CreateInteractable();

            interactable.InvokeOnValidate();

            Assert.AreEqual(new[] { true }, interactable.Notifications);
        }

        [Test]
        public void OnValidate_WhenHierarchyNotInteractable_NotifiesFalse()
        {
            var parent = CreateGroupParent(interactable: false);
            var interactable = CreateInteractable(parent.transform);
            interactable.InvokeAwake();
            interactable.Notifications.Clear();

            interactable.InvokeOnValidate();

            Assert.AreEqual(new[] { false }, interactable.Notifications);
        }

        [Test]
        public void DisabledIgnoreParentGroupsGroup_DoesNotStopWalk()
        {
            var grandParent = CreateGroupParent(interactable: false);
            var parent = CreateGroupParent(interactable: true, ignoreParentGroups: true);
            parent.GetComponent<RefinedGroup>().enabled = false;
            parent.transform.SetParent(grandParent.transform, false);
            var interactable = CreateInteractable(parent.transform);

            interactable.InvokeAwake();

            Assert.IsFalse(interactable.IsInteractableInHierarchy.CurrentValue);
            Assert.AreEqual(new[] { false }, interactable.Notifications);
        }

        [Test]
        public void ParentGroupBlocksRaycasts_SetsInputBlockedAndKeepsInteractable()
        {
            var parent = CreateGroupParent(blocksRaycasts: false);
            var interactable = CreateInteractable(parent.transform);

            interactable.InvokeAwake();

            Assert.IsTrue(interactable.IsInputBlockedInHierarchy.CurrentValue);
            Assert.IsTrue(interactable.IsInteractableInHierarchy.CurrentValue);
            Assert.IsEmpty(interactable.Notifications);
            Assert.AreEqual(new[] { true }, interactable.BlockedNotifications);
        }

        [Test]
        public void GroupBlockChangeAfterAwake_NotifiesBlockedChange()
        {
            var parent = CreateGroupParent();
            var group = parent.GetComponent<RefinedGroup>();
            var interactable = CreateInteractable(parent.transform);
            interactable.InvokeAwake();

            group.BlocksRaycasts = false;
            Assert.IsTrue(interactable.IsInputBlockedInHierarchy.CurrentValue);

            group.BlocksRaycasts = true;
            Assert.IsFalse(interactable.IsInputBlockedInHierarchy.CurrentValue);

            Assert.AreEqual(new[] { true, false }, interactable.BlockedNotifications);
            Assert.IsEmpty(interactable.Notifications);
        }

        [Test]
        public void InputBlockedState_EmitsCurrentValueThenEachFlipOnce()
        {
            var parent = CreateGroupParent();
            var group = parent.GetComponent<RefinedGroup>();
            var interactable = CreateInteractable(parent.transform);
            interactable.InvokeAwake();

            var seen = new List<bool>();
            using var subscription = interactable.IsInputBlockedInHierarchy.Subscribe(seen.Add);

            Assert.AreEqual(new[] { false }, seen);

            group.BlocksRaycasts = false;
            Assert.AreEqual(new[] { false, true }, seen);

            group.Interactable = false;
            Assert.AreEqual(new[] { false, true }, seen, "an unrelated hierarchy change does not re-emit the blocked state");

            group.BlocksRaycasts = true;
            Assert.AreEqual(new[] { false, true, false }, seen);
        }

        [Test]
        public void InputBlockedState_WhenBlockedAtAwake_EmitsTrueAsCurrentValue()
        {
            var parent = CreateGroupParent(blocksRaycasts: false);
            var interactable = CreateInteractable(parent.transform);
            interactable.InvokeAwake();

            var seen = new List<bool>();
            using var subscription = interactable.IsInputBlockedInHierarchy.Subscribe(seen.Add);

            Assert.AreEqual(new[] { true }, seen);
        }

        [Test]
        public void IgnoreParentGroups_StopsBlockWalk()
        {
            var grandParent = CreateGroupParent(blocksRaycasts: false);
            var parent = CreateGroupParent(ignoreParentGroups: true);
            parent.transform.SetParent(grandParent.transform, false);
            var interactable = CreateInteractable(parent.transform);

            interactable.InvokeAwake();

            Assert.IsFalse(interactable.IsInputBlockedInHierarchy.CurrentValue);
            Assert.IsEmpty(interactable.BlockedNotifications);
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

        private TestInteractable CreateInteractable(Transform parent = null)
        {
            var gameObject = parent == null ? CreateRoot("Interactable") : new GameObject("Interactable");
            if (parent != null)
                gameObject.transform.SetParent(parent, false);
            var interactable = gameObject.AddComponent<TestInteractable>();
            // AddComponent の時点で OnValidate が一度走るので、その分の通知は数えない
            interactable.Notifications.Clear();
            interactable.BlockedNotifications.Clear();
            return interactable;
        }

        private sealed class TestInteractable : Interactable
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

            protected override void OnInteractionStateChanged(bool isInteractable)
            {
                Notifications.Add(isInteractable);
            }

            protected override void OnInputBlockedChanged(bool isInputBlocked)
            {
                BlockedNotifications.Add(isInputBlocked);
            }
        }
    }
}
