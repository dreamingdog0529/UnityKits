using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.SceneScope.Tests.EditMode
{
    public class SceneNavigatorBackTests
    {
        private static readonly SceneReference _sceneA = SceneReference.FromPath("FakeA");
        private static readonly SceneReference _sceneB = SceneReference.FromPath("FakeB");

        private FakeSceneLoader _loader = null!;
        private FakeSceneEntrypoint _entryA = null!;
        private FakeSceneEntrypoint _entryB = null!;
        private SceneNavigator _navigator = null!;

        [SetUp]
        public void SetUp()
        {
            _loader = new FakeSceneLoader();
            _entryA = new FakeSceneEntrypoint();
            _entryB = new FakeSceneEntrypoint();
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
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));

            Assert.IsTrue(Run(_navigator.TryPopAsync()));
            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreEqual(_sceneA, _navigator.Current);
        }

        [Test]
        public void TryPopAsync_SingleEntry_ReturnsFalse()
        {
            Run(_navigator.ResetToAsync(_sceneA));

            Assert.IsFalse(Run(_navigator.TryPopAsync()));
            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreEqual(0, _entryA.ExitContexts.Count);
        }

        [Test]
        public void TryPopAsync_DoesNotConsultTheEntrypoint()
        {
            _entryB.BackInputToReturn = BackInputResult.Consumed;
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));

            Assert.IsTrue(Run(_navigator.TryPopAsync()));
            Assert.AreEqual(1, _navigator.Depth);
        }
    }
}
