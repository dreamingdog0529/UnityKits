using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace RefinedUGUI.Tests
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
            Assert.IsTrue(interactable.IsInteractableInHierarchy);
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
        public void ParentCanvasGroupNotInteractable_PropagatesOnAwake()
        {
            var parent = CreateCanvasGroupParent(interactable: false);
            var interactable = CreateInteractable(parent.transform);

            interactable.InvokeAwake();

            Assert.IsFalse(interactable.IsInteractableInHierarchy);
            Assert.AreEqual(new[] { false }, interactable.Notifications);
        }

        [Test]
        public void OwnCanvasGroupNotInteractable_PropagatesOnAwake()
        {
            var gameObject = CreateRoot("Self");
            var canvasGroup = gameObject.AddComponent<CanvasGroup>();
            canvasGroup.interactable = false;
            var interactable = gameObject.AddComponent<TestInteractable>();
            interactable.Notifications.Clear();

            interactable.InvokeAwake();

            Assert.IsFalse(interactable.IsInteractableInHierarchy);
            Assert.AreEqual(new[] { false }, interactable.Notifications);
        }

        [Test]
        public void CanvasGroupChangeAfterAwake_Propagates()
        {
            var parent = CreateCanvasGroupParent(interactable: false);
            var canvasGroup = parent.GetComponent<CanvasGroup>();
            var interactable = CreateInteractable(parent.transform);
            interactable.InvokeAwake();
            Assert.IsFalse(interactable.IsInteractableInHierarchy);

            canvasGroup.interactable = true;
            interactable.InvokeOnCanvasGroupChanged();

            Assert.IsTrue(interactable.IsInteractableInHierarchy);
            Assert.AreEqual(new[] { false, true }, interactable.Notifications);
        }

        [Test]
        public void IgnoreParentGroups_StopsWalk()
        {
            var grandParent = CreateCanvasGroupParent(interactable: false);
            var parent = CreateCanvasGroupParent(interactable: true, ignoreParentGroups: true);
            parent.transform.SetParent(grandParent.transform, false);
            var interactable = CreateInteractable(parent.transform);

            interactable.InvokeAwake();

            Assert.IsTrue(interactable.IsInteractableInHierarchy);
            Assert.IsEmpty(interactable.Notifications);
        }

        [Test]
        public void DisabledCanvasGroup_DoesNotBlock()
        {
            var parent = CreateCanvasGroupParent(interactable: false);
            parent.GetComponent<CanvasGroup>().enabled = false;
            var interactable = CreateInteractable(parent.transform);

            interactable.InvokeAwake();

            Assert.IsTrue(interactable.IsInteractableInHierarchy);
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
            var parent = CreateCanvasGroupParent(interactable: false);
            var interactable = CreateInteractable(parent.transform);
            interactable.InvokeAwake();
            interactable.Notifications.Clear();

            interactable.InvokeOnValidate();

            Assert.AreEqual(new[] { false }, interactable.Notifications);
        }

        [Test]
        public void DisabledIgnoreParentGroupsGroup_DoesNotStopWalk()
        {
            var grandParent = CreateCanvasGroupParent(interactable: false);
            var parent = CreateCanvasGroupParent(interactable: true, ignoreParentGroups: true);
            parent.GetComponent<CanvasGroup>().enabled = false;
            parent.transform.SetParent(grandParent.transform, false);
            var interactable = CreateInteractable(parent.transform);

            interactable.InvokeAwake();

            Assert.IsFalse(interactable.IsInteractableInHierarchy);
            Assert.AreEqual(new[] { false }, interactable.Notifications);
        }

        private GameObject CreateRoot(string name)
        {
            var gameObject = new GameObject(name);
            _roots.Add(gameObject);
            return gameObject;
        }

        private GameObject CreateCanvasGroupParent(
            bool interactable,
            bool ignoreParentGroups = false
        )
        {
            var gameObject = CreateRoot("Parent");
            var canvasGroup = gameObject.AddComponent<CanvasGroup>();
            canvasGroup.interactable = interactable;
            canvasGroup.ignoreParentGroups = ignoreParentGroups;
            return gameObject;
        }

        private TestInteractable CreateInteractable(Transform parent = null)
        {
            var gameObject =
                parent == null ? CreateRoot("Interactable") : new GameObject("Interactable");
            if (parent != null)
                gameObject.transform.SetParent(parent, false);
            var interactable = gameObject.AddComponent<TestInteractable>();
            // AddComponent の時点で OnValidate が一度走るので、その分の通知は数えない
            interactable.Notifications.Clear();
            return interactable;
        }

        private sealed class TestInteractable : Interactable
        {
            public List<bool> Notifications { get; } = new();

            public void InvokeAwake()
            {
                Awake();
            }

            public void InvokeOnCanvasGroupChanged()
            {
                OnCanvasGroupChanged();
            }

            public void InvokeOnValidate()
            {
                OnValidate();
            }

            protected override void OnInteractionStateChanged(bool isInteractable)
            {
                Notifications.Add(isInteractable);
            }
        }
    }
}
