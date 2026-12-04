#if REFINEDUGUI_SUPPORT_SCENESCOPE
using System;
using System.Collections.Generic;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityKits.RefinedUGUI.SceneScope;

namespace UnityKits.RefinedUGUI.Tests
{
    public class RefinedGroupScreenPresentationTests
    {
        private readonly List<GameObject> _roots = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var root in _roots)
            {
                UnityEngine.Object.DestroyImmediate(root);
            }

            _roots.Clear();
        }

        [Test]
        public void Constructor_NullGroup_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => new RefinedGroupScreenPresentation(null!));
        }

        [Test]
        public void ShowAsync_ActivatesAndRestoresGroupProperties()
        {
            var group = CreateGroup();
            group.Alpha = 0f;
            group.Interactable = false;
            group.BlocksRaycasts = false;
            group.gameObject.SetActive(false);
            var presentation = new RefinedGroupScreenPresentation(group);

            presentation.ShowAsync(CancellationToken.None).GetAwaiter().GetResult();

            Assert.IsTrue(group.gameObject.activeSelf);
            Assert.AreEqual(1f, group.Alpha);
            Assert.IsTrue(group.Interactable);
            Assert.IsTrue(group.BlocksRaycasts);
        }

        [Test]
        public void HideAsync_DeactivateOnHideTrue_DisablesInteractionAndDeactivates()
        {
            var group = CreateGroup();
            var presentation = new RefinedGroupScreenPresentation(group, deactivateOnHide: true);

            presentation.HideAsync(CancellationToken.None).GetAwaiter().GetResult();

            Assert.IsFalse(group.gameObject.activeSelf);
            Assert.AreEqual(0f, group.Alpha);
            Assert.IsFalse(group.Interactable);
            Assert.IsFalse(group.BlocksRaycasts);
        }

        [Test]
        public void HideAsync_DeactivateOnHideFalse_KeepsGameObjectActive()
        {
            var group = CreateGroup();
            var presentation = new RefinedGroupScreenPresentation(group, deactivateOnHide: false);

            presentation.HideAsync(CancellationToken.None).GetAwaiter().GetResult();

            Assert.IsTrue(group.gameObject.activeSelf);
            Assert.AreEqual(0f, group.Alpha);
            Assert.IsFalse(group.Interactable);
            Assert.IsFalse(group.BlocksRaycasts);
        }

        [Test]
        public void SetInputBlocked_PropagatesToDescendantControls()
        {
            var group = CreateGroup();
            var buttonObject = new GameObject("Button");
            buttonObject.transform.SetParent(group.transform, false);
            var button = buttonObject.AddComponent<RefinedButton>();
            var scrollObject = new GameObject("Scroll");
            scrollObject.transform.SetParent(group.transform, false);
            var scrollView = scrollObject.AddComponent<RefinedScrollView>();
            var presentation = new RefinedGroupScreenPresentation(group);

            presentation.SetInputBlocked(true);

            Assert.IsFalse(group.BlocksRaycasts);
            Assert.IsTrue(button.IsInputBlocked.CurrentValue);
            Assert.IsFalse(button.AcceptsInput);
            Assert.IsTrue(scrollView.IsInputBlocked.CurrentValue);
            Assert.IsFalse(scrollView.AcceptsInput);

            presentation.SetInputBlocked(false);

            Assert.IsTrue(group.BlocksRaycasts);
            Assert.IsFalse(button.IsInputBlocked.CurrentValue);
            Assert.IsTrue(button.AcceptsInput);
            Assert.IsFalse(scrollView.IsInputBlocked.CurrentValue);
            Assert.IsTrue(scrollView.AcceptsInput);
        }

        [Test]
        public void SetInputBlocked_BeforeShowAsync_PreservesBlockedStateAfterShow()
        {
            var group = CreateGroup();
            var presentation = new RefinedGroupScreenPresentation(group);

            presentation.SetInputBlocked(true);
            presentation.ShowAsync(CancellationToken.None).GetAwaiter().GetResult();

            Assert.IsTrue(group.Interactable);
            Assert.AreEqual(1f, group.Alpha);
            Assert.IsFalse(group.BlocksRaycasts);

            presentation.SetInputBlocked(false);

            Assert.IsTrue(group.BlocksRaycasts);
        }

        [Test]
        public void SetInputBlockedFalse_WhileHidden_DoesNotReenableBlocksRaycastsUntilShow()
        {
            var group = CreateGroup();
            var presentation = new RefinedGroupScreenPresentation(group, deactivateOnHide: false);

            presentation.ShowAsync(CancellationToken.None).GetAwaiter().GetResult();
            presentation.SetInputBlocked(true);
            presentation.HideAsync(CancellationToken.None).GetAwaiter().GetResult();
            presentation.SetInputBlocked(false);

            Assert.IsFalse(group.BlocksRaycasts);

            presentation.ShowAsync(CancellationToken.None).GetAwaiter().GetResult();

            Assert.IsTrue(group.BlocksRaycasts);
        }

        private RefinedGroup CreateGroup()
        {
            var gameObject = new GameObject("ScreenRoot");
            _roots.Add(gameObject);
            return gameObject.AddComponent<RefinedGroup>();
        }
    }
}
#endif
