using System;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UnityKits.Navigation.Tests.EditMode
{
    public class GameObjectScreenPresentationTests
    {
        private static void Run(UniTask task) => task.GetAwaiter().GetResult();

        [Test]
        public void Constructor_NullRoot_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => new GameObjectScreenPresentation(null!));
        }

        [Test]
        public void ShowAndHide_ToggleRootActiveState()
        {
            var root = new GameObject("Screen");
            try
            {
                root.SetActive(false);
                var presentation = new GameObjectScreenPresentation(root);

                Run(presentation.ShowAsync(default));
                Assert.IsTrue(root.activeSelf);

                Run(presentation.HideAsync(default));
                Assert.IsFalse(root.activeSelf);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void SetInputBlocked_TogglesBlockerActiveState()
        {
            var root = new GameObject("Screen");
            var blocker = new GameObject("Blocker");
            try
            {
                blocker.SetActive(false);
                var presentation = new GameObjectScreenPresentation(root, blocker);

                presentation.SetInputBlocked(true);
                Assert.IsTrue(blocker.activeSelf);

                presentation.SetInputBlocked(false);
                Assert.IsFalse(blocker.activeSelf);
            }
            finally
            {
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(blocker);
            }
        }
    }
}
