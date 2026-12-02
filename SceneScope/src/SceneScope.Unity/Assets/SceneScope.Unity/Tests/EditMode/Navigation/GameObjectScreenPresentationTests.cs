using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityKits.SceneScope.Navigation.Unity;

namespace UnityKits.SceneScope.Navigation.Tests.EditMode
{
    public class GameObjectScreenPresentationTests
    {
        private static void Run(UniTask task) => task.GetAwaiter().GetResult();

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
        public void Boundary_TogglesBlockerActiveState()
        {
            var root = new GameObject("Screen");
            var blocker = new GameObject("Blocker");
            try
            {
                blocker.SetActive(false);
                var presentation = new GameObjectScreenPresentation(root, blocker);

                presentation.SetInputBoundary(true);
                Assert.IsTrue(blocker.activeSelf);

                presentation.SetInputBoundary(false);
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
