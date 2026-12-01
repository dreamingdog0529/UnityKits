using System.Linq;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace SceneScope.Tests.EditMode
{
    public class SceneNavigatorBackAndViewTests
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
        public void RegisteredLayers_ContainsDefaultsInRegistrationOrder()
        {
            Assert.AreEqual(
                new[] { SceneLayer.Screen, SceneLayer.Overlay },
                _navigator.RegisteredLayers.ToArray()
            );

            var custom = new SceneLayer("Custom");
            _navigator.RegisterLayer(
                custom,
                new LayerPolicy(PushBehavior.Stack, preserveOnPopDefault: false)
            );

            Assert.AreEqual(
                new[] { SceneLayer.Screen, SceneLayer.Overlay, custom },
                _navigator.RegisteredLayers.ToArray()
            );
        }

        [Test]
        public void LayerViewStack_ListsScenesBottomToTop()
        {
            Assert.IsEmpty(_navigator.Layer(SceneLayer.Screen).Stack);

            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneB));

            Assert.AreEqual(
                new[] { _sceneA, _sceneB },
                _navigator.Layer(SceneLayer.Screen).Stack.ToArray()
            );
            Assert.AreEqual(
                new[] { _sceneB },
                _navigator.Layer(SceneLayer.Overlay).Stack.ToArray()
            );
        }

        [Test]
        public void TryBackAsync_PopsWhenPreviousSceneExists()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));

            Assert.IsTrue(Run(_navigator.TryBackAsync(SceneLayer.Screen)));
            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreEqual(_sceneA, _navigator.Current);
        }

        [Test]
        public void TryBackAsync_SingleScreenEntry_ReturnsFalse()
        {
            Run(_navigator.ResetToAsync(_sceneA));

            Assert.IsFalse(Run(_navigator.TryBackAsync(SceneLayer.Screen)));
            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreEqual(0, _entryA.ExitContexts.Count);
        }

        [Test]
        public void TryBackAsync_EmptyLayer_ReturnsFalse()
        {
            Assert.IsFalse(Run(_navigator.TryBackAsync(SceneLayer.Overlay)));
        }

        [Test]
        public void TryBackAsync_SingleOverlayEntry_ClosesTheLayer()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneB));

            Assert.IsTrue(Run(_navigator.TryBackAsync(SceneLayer.Overlay)));

            Assert.AreEqual(0, _navigator.Layer(SceneLayer.Overlay).Depth);
            Assert.AreEqual(1, _entryB.ExitContexts.Count, "Closing the layer exits its scene.");
            Assert.AreEqual(_sceneA, _navigator.Current, "The Screen layer is untouched.");
        }

        [Test]
        public void TryBackAsync_DoesNotConsultTheEntrypoint()
        {
            // エントリポイントは、回ってきた戻る入力を使うはずです。でも TryBackAsync は
            // その答えを無視して、とにかく戻らなければなりません。
            _entryB.BackInputToReturn = BackInputResult.Consumed;
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));

            Assert.IsTrue(Run(_navigator.TryBackAsync(SceneLayer.Screen)));
            Assert.AreEqual(1, _navigator.Depth);
        }
    }
}
