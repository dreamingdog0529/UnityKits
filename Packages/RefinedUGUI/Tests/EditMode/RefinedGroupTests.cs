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
        public void Defaults_AreNeutral()
        {
            var group = CreateGroup();

            Assert.AreEqual(1f, group.Alpha);
            Assert.IsTrue(group.Interactable);
            Assert.IsTrue(group.BlocksRaycasts);
            Assert.IsFalse(group.IgnoreParentGroups);
        }

        [Test]
        public void Alpha_ClampsToUnitRange()
        {
            var group = CreateGroup();

            group.Alpha = 1.5f;
            Assert.AreEqual(1f, group.Alpha);

            group.Alpha = -0.5f;
            Assert.AreEqual(0f, group.Alpha);
        }

        [Test]
        public void RendererAlpha_IgnoreParentGroups_StopsAboveThatGroup()
        {
            var grandParent = CreateGroup();
            var parent = CreateGroup(ignoreParentGroups: true, parent: grandParent.transform);
            var child = CreateGroup(parent: parent.transform);
            var renderer = CreateRenderer(child.transform);

            grandParent.Alpha = 0.5f;
            parent.Alpha = 0.5f;
            child.Alpha = 0.5f;

            Assert.AreEqual(0.25f, renderer.GetAlpha());
        }

        [Test]
        public void RendererAlpha_DisabledGroup_DoesNotAffectSubtree()
        {
            var parent = CreateGroup();
            var child = CreateGroup(parent: parent.transform);
            var renderer = CreateRenderer(child.transform);

            child.Alpha = 0.5f;
            parent.enabled = false;
            parent.Alpha = 0.5f;

            Assert.AreEqual(0.5f, renderer.GetAlpha());
        }

        [Test]
        public void RendererAlpha_DisabledIgnoreParentGroupsGroup_DoesNotStopAscent()
        {
            var grandParent = CreateGroup();
            var parent = CreateGroup(ignoreParentGroups: true, parent: grandParent.transform);
            var child = CreateGroup(parent: parent.transform);
            var renderer = CreateRenderer(child.transform);

            parent.Alpha = 0.2f;
            parent.enabled = false;
            grandParent.Alpha = 0.5f;

            Assert.AreEqual(0.5f, renderer.GetAlpha());
        }

        [Test]
        public void RendererAlpha_AppliesGroupAlphaToSubtree()
        {
            var group = CreateGroup();
            var renderer = CreateRenderer(group.transform);

            group.Alpha = 0.5f;

            Assert.AreEqual(0.5f, renderer.GetAlpha());
        }

        [Test]
        public void RendererAlpha_NestedGroups_Multiply()
        {
            var outer = CreateGroup();
            var inner = CreateGroup(parent: outer.transform);
            var renderer = CreateRenderer(inner.transform);

            outer.Alpha = 0.5f;
            inner.Alpha = 0.5f;

            Assert.AreEqual(0.25f, renderer.GetAlpha());
        }

        [Test]
        public void RendererAlpha_IgnoreParentGroups_ResetsForSubtree()
        {
            var outer = CreateGroup();
            var inner = CreateGroup(ignoreParentGroups: true, parent: outer.transform);
            var renderer = CreateRenderer(inner.transform);

            inner.Alpha = 0.8f;
            outer.Alpha = 0.2f;

            Assert.AreEqual(0.8f, renderer.GetAlpha());
        }

        [Test]
        public void RendererAlpha_AppliesToRendererOnGroupItself()
        {
            var group = CreateGroup();
            var renderer = group.gameObject.AddComponent<CanvasRenderer>();

            group.Alpha = 0.3f;

            Assert.AreEqual(0.3f, renderer.GetAlpha());
        }

        [Test]
        public void RendererAlpha_DisabledGroup_LeavesSubtreeAtAncestorAlpha()
        {
            var outer = CreateGroup();
            var inner = CreateGroup(parent: outer.transform);
            var renderer = CreateRenderer(inner.transform);

            inner.Alpha = 0.5f;
            inner.enabled = false;
            outer.Alpha = 0.4f;

            Assert.AreEqual(0.4f, renderer.GetAlpha());
        }

        [Test]
        public void RendererAlpha_ChildAddedLater_AppliedOnChildrenChanged()
        {
            var gameObject = CreateRoot("Group");
            var group = gameObject.AddComponent<TestRefinedGroup>();
            group.Alpha = 0.5f;
            var renderer = CreateRenderer(group.transform);

            group.InvokeOnTransformChildrenChanged();

            Assert.AreEqual(0.5f, renderer.GetAlpha());
        }

        [Test]
        public void ReparentedGroup_RecomposesAgainstNewAncestors()
        {
            var first = CreateGroup(alpha: 0.5f);
            var second = CreateGroup(alpha: 0.2f);
            var gameObject = CreateRoot("Group");
            var group = gameObject.AddComponent<TestRefinedGroup>();
            var renderer = CreateRenderer(gameObject.transform);
            gameObject.transform.SetParent(first.transform, false);
            group.InvokeOnTransformParentChanged();
            Assert.AreEqual(0.5f, renderer.GetAlpha());

            gameObject.transform.SetParent(second.transform, false);
            group.InvokeOnTransformParentChanged();

            Assert.AreEqual(0.2f, renderer.GetAlpha());
        }

        private GameObject CreateRoot(string name)
        {
            var gameObject = new GameObject(name);
            _roots.Add(gameObject);
            return gameObject;
        }

        private RefinedGroup CreateGroup(float alpha = 1f, bool ignoreParentGroups = false, Transform parent = null)
        {
            var gameObject = parent == null ? CreateRoot("Group") : new GameObject("Group");
            if (parent != null)
                gameObject.transform.SetParent(parent, false);
            var group = gameObject.AddComponent<RefinedGroup>();
            group.Alpha = alpha;
            group.IgnoreParentGroups = ignoreParentGroups;
            return group;
        }

        private CanvasRenderer CreateRenderer(Transform parent)
        {
            var gameObject = new GameObject("Renderer");
            gameObject.transform.SetParent(parent, false);
            return gameObject.AddComponent<CanvasRenderer>();
        }

        private sealed class TestRefinedGroup : RefinedGroup
        {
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
