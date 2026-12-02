using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace SceneScope.Tests.EditMode
{
    public class SceneNavigatorBackTests
    {
        static readonly SceneReference _sceneA = new BuiltinSceneReference("FakeA");
        static readonly SceneReference _sceneB = new BuiltinSceneReference("FakeB");

        FakeSceneLoader _loader;
        FakeSceneEntrypoint _entryA;
        FakeSceneEntrypoint _entryB;
        SceneNavigator _navigator;

        [SetUp]
        public void SetUp()
        {
            _loader = new FakeSceneLoader();
            _entryA = new FakeSceneEntrypoint();
            _entryB = new FakeSceneEntrypoint();
            _loader.Register(_sceneA, _entryA).Register(_sceneB, _entryB);
            _navigator = new SceneNavigator(_loader);
        }

        static void Run(UniTask task) => task.GetAwaiter().GetResult();

        static T Run<T>(UniTask<T> task) => task.GetAwaiter().GetResult();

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
            // エントリポイントは、回ってきた戻る入力を使うはずです。でも TryPopAsync は
            // その答えを無視して、とにかく戻らなければなりません。
            _entryB.BackInputToReturn = BackInputResult.Consumed;
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));

            Assert.IsTrue(Run(_navigator.TryPopAsync()));
            Assert.AreEqual(1, _navigator.Depth);
        }
    }
}
