using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace UnityKits.RefinedUGUI.Tests
{
    public class RefinedGroupTests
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
        public void Defaults_AreNeutralAndSyncedToCanvasGroup()
        {
            var group = CreateGroup();
            var canvasGroup = group.GetComponent<CanvasGroup>();

            Assert.IsNotNull(canvasGroup);
            Assert.AreEqual(1f, group.Alpha);
            Assert.IsTrue(group.Interactable);
            Assert.IsTrue(group.BlocksRaycasts);
            Assert.IsFalse(group.IgnoreParentGroups);
            Assert.AreEqual(1f, canvasGroup.alpha);
            Assert.IsTrue(canvasGroup.interactable);
            Assert.IsTrue(canvasGroup.blocksRaycasts);
            Assert.IsFalse(canvasGroup.ignoreParentGroups);
        }

        [Test]
        public void Alpha_ClampsToUnitRangeAndSyncsCanvasGroup()
        {
            var group = CreateGroup();
            var canvasGroup = group.GetComponent<CanvasGroup>();

            group.Alpha = 1.5f;
            Assert.AreEqual(1f, group.Alpha);
            Assert.AreEqual(1f, canvasGroup.alpha);

            group.Alpha = -0.5f;
            Assert.AreEqual(0f, group.Alpha);
            Assert.AreEqual(0f, canvasGroup.alpha);

            group.Alpha = 0.4f;
            Assert.AreEqual(0.4f, group.Alpha, 0.0001f);
            Assert.AreEqual(0.4f, canvasGroup.alpha, 0.0001f);
        }

        [Test]
        public void Properties_SyncDirectlyToCanvasGroup()
        {
            var group = CreateGroup();
            var canvasGroup = group.GetComponent<CanvasGroup>();

            group.Interactable = false;
            group.BlocksRaycasts = false;
            group.IgnoreParentGroups = true;

            Assert.IsFalse(canvasGroup.interactable);
            Assert.IsFalse(canvasGroup.blocksRaycasts);
            Assert.IsTrue(canvasGroup.ignoreParentGroups);
        }

        [Test]
        public void ComposedAlpha_NestedGroups_Multiply()
        {
            var outer = CreateGroup(alpha: 0.5f);
            var inner = CreateGroup(alpha: 0.5f, parent: outer.transform);

            var composed = GroupComposition.Compose(inner.transform);

            Assert.AreEqual(0.25f, composed.Alpha, 0.0001f);
        }

        [Test]
        public void ComposedAlpha_IgnoreParentGroups_StopsAboveThatGroup()
        {
            var grandParent = CreateGroup(alpha: 0.5f);
            var parent = CreateGroup(alpha: 0.5f, ignoreParentGroups: true, parent: grandParent.transform);
            var child = CreateGroup(alpha: 0.5f, parent: parent.transform);

            var composed = GroupComposition.Compose(child.transform);

            Assert.AreEqual(0.25f, composed.Alpha, 0.0001f);
        }

        [Test]
        public void DisabledGroup_NeutralizesCanvasGroupAndDoesNotAffectComposition()
        {
            var parent = CreateGroup(alpha: 0.5f);
            var child = CreateGroup(alpha: 0.5f, parent: parent.transform);
            var parentCanvasGroup = parent.GetComponent<CanvasGroup>();

            parent.enabled = false;
            parent.InvokeOnDisable();

            Assert.AreEqual(1f, parentCanvasGroup.alpha);
            Assert.IsTrue(parentCanvasGroup.interactable);
            Assert.IsTrue(parentCanvasGroup.blocksRaycasts);
            Assert.IsFalse(parentCanvasGroup.ignoreParentGroups);
            Assert.AreEqual(0.5f, GroupComposition.Compose(child.transform).Alpha, 0.0001f);

            parent.enabled = true;
            parent.InvokeOnEnable();

            Assert.AreEqual(0.5f, parentCanvasGroup.alpha, 0.0001f);
            Assert.AreEqual(0.25f, GroupComposition.Compose(child.transform).Alpha, 0.0001f);
        }

        [Test]
        public void DisabledIgnoreParentGroupsGroup_DoesNotStopAscent()
        {
            var grandParent = CreateGroup(alpha: 0.5f);
            var parent = CreateGroup(alpha: 0.2f, ignoreParentGroups: true, parent: grandParent.transform);
            var child = CreateGroup(parent: parent.transform);

            parent.enabled = false;
            parent.InvokeOnDisable();

            Assert.AreEqual(0.5f, GroupComposition.Compose(child.transform).Alpha, 0.0001f);
        }

        [Test]
        public void ReparentedGroup_NotifiesDescendantsOfNewAncestorState()
        {
            var disabledAncestor = CreateGroup();
            disabledAncestor.Interactable = false;
            var enabledAncestor = CreateGroup();
            var childGroup = CreateGroup();
            var buttonObject = new GameObject("Button");
            buttonObject.transform.SetParent(childGroup.transform, false);
            var button = buttonObject.AddComponent<RefinedButton>();

            childGroup.transform.SetParent(disabledAncestor.transform, false);
            childGroup.InvokeOnTransformParentChanged();
            Assert.IsFalse(button.IsInteractableInHierarchy.CurrentValue);

            childGroup.transform.SetParent(enabledAncestor.transform, false);
            childGroup.InvokeOnTransformParentChanged();
            Assert.IsTrue(button.IsInteractableInHierarchy.CurrentValue);
        }

        [Test]
        public void ChildAddedUnderGroup_OnTransformChildrenChanged_RefreshesDescendant()
        {
            var group = CreateGroup();
            group.Interactable = false;
            var buttonObject = new GameObject("Button");
            buttonObject.transform.SetParent(group.transform, false);
            var button = buttonObject.AddComponent<RefinedButton>();

            group.InvokeOnTransformChildrenChanged();

            Assert.IsFalse(button.IsInteractableInHierarchy.CurrentValue);
        }

        private TestRefinedGroup CreateGroup(float alpha = 1f, bool ignoreParentGroups = false, Transform? parent = null)
        {
            var gameObject = new GameObject("Group");
            if (parent == null)
            {
                _roots.Add(gameObject);
            }
            else
            {
                gameObject.transform.SetParent(parent, false);
            }

            var group = gameObject.AddComponent<TestRefinedGroup>();
            group.Alpha = alpha;
            group.IgnoreParentGroups = ignoreParentGroups;
            return group;
        }

        private sealed class TestRefinedGroup : RefinedGroup
        {
            public void InvokeOnEnable()
            {
                OnEnable();
            }

            public void InvokeOnDisable()
            {
                OnDisable();
            }

            public void InvokeOnTransformParentChanged()
            {
                OnTransformParentChanged();
            }

            public void InvokeOnTransformChildrenChanged()
            {
                OnTransformChildrenChanged();
            }
        }
    }
}
