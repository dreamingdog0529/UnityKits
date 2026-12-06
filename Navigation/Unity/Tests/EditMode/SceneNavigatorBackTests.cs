using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Navigation.Tests.EditMode
{
    public class SceneNavigatorBackTests
    {
        private static readonly SceneSource _sceneA = SceneSource.FromPath("FakeA");
        private static readonly SceneSource _sceneB = SceneSource.FromPath("FakeB");

        private FakeSceneLoader _loader = null!;
        private FakeSceneHandler _entryA = null!;
        private FakeSceneHandler _entryB = null!;
        private SceneNavigator _navigator = null!;

        [SetUp]
        public void SetUp()
        {
            _loader = new FakeSceneLoader();
            _entryA = new FakeSceneHandler();
            _entryB = new FakeSceneHandler();
            _loader.Register(_sceneA, _entryA).Register(_sceneB, _entryB);
            _navigator = new SceneNavigator(_loader);
        }

        [TearDown]
        public void TearDown() => _navigator.Dispose();

        private static void Run(UniTask task) => task.GetAwaiter().GetResult();

        private static T Run<T>(UniTask<T> task) => task.GetAwaiter().GetResult();

        [Test]
        public void TryPopAsync_PopsWhenPreviousSceneExists()
        {
            Run(_navigator.ResetAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));

            Assert.IsTrue(Run(_navigator.TryPopAsync()));
            Assert.AreEqual(1, _navigator.Count);
            Assert.AreEqual(_sceneA, _navigator.Current);
        }

        [Test]
        public void TryPopAsync_SingleEntry_ReturnsFalse()
        {
            Run(_navigator.ResetAsync(_sceneA));

            Assert.IsFalse(Run(_navigator.TryPopAsync()));
            Assert.AreEqual(1, _navigator.Count);
            Assert.AreEqual(0, _entryA.ExitContexts.Count);
        }

        [Test]
        public void TryPopAsync_DoesNotConsultTheEntrypoint()
        {
            _entryB.BackInputToReturn = BackHandling.Handled;
            Run(_navigator.ResetAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));

            Assert.IsTrue(Run(_navigator.TryPopAsync()));
            Assert.AreEqual(1, _navigator.Count);
        }
    }
}
