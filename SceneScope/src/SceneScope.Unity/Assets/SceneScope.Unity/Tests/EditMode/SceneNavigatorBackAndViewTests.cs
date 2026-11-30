using System.Linq;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace SceneScope.Tests.EditMode
{
    public class SceneNavigatorBackAndViewTests
    {
        static readonly SceneReference SceneA = new BuiltinSceneReference("FakeA");
        static readonly SceneReference SceneB = new BuiltinSceneReference("FakeB");

        FakeSceneLoader loader;
        FakeSceneEntrypoint entryA;
        FakeSceneEntrypoint entryB;
        SceneNavigator navigator;

        [SetUp]
        public void SetUp()
        {
            loader = new FakeSceneLoader();
            entryA = new FakeSceneEntrypoint();
            entryB = new FakeSceneEntrypoint();
            loader.Register(SceneA, entryA).Register(SceneB, entryB);
            navigator = new SceneNavigator(loader);
        }

        static void Run(UniTask task) => task.GetAwaiter().GetResult();

        static T Run<T>(UniTask<T> task) => task.GetAwaiter().GetResult();

        [Test]
        public void RegisteredLayers_ContainsDefaultsInRegistrationOrder()
        {
            Assert.AreEqual(
                new[] { SceneLayer.Screen, SceneLayer.Overlay },
                navigator.RegisteredLayers.ToArray()
            );

            var custom = new SceneLayer("Custom");
            navigator.RegisterLayer(
                custom,
                new LayerPolicy(PushBehavior.Stack, preserveOnPopDefault: false)
            );

            Assert.AreEqual(
                new[] { SceneLayer.Screen, SceneLayer.Overlay, custom },
                navigator.RegisteredLayers.ToArray()
            );
        }

        [Test]
        public void LayerViewStack_ListsScenesBottomToTop()
        {
            Assert.IsEmpty(navigator.Layer(SceneLayer.Screen).Stack);

            Run(navigator.ResetToAsync(SceneA));
            Run(navigator.PushAsync(SceneB));
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneB));

            Assert.AreEqual(
                new[] { SceneA, SceneB },
                navigator.Layer(SceneLayer.Screen).Stack.ToArray()
            );
            Assert.AreEqual(new[] { SceneB }, navigator.Layer(SceneLayer.Overlay).Stack.ToArray());
        }

        [Test]
        public void TryBackAsync_PopsWhenPreviousSceneExists()
        {
            Run(navigator.ResetToAsync(SceneA));
            Run(navigator.PushAsync(SceneB));

            Assert.IsTrue(Run(navigator.TryBackAsync(SceneLayer.Screen)));
            Assert.AreEqual(1, navigator.Depth);
            Assert.AreEqual(SceneA, navigator.Current);
        }

        [Test]
        public void TryBackAsync_SingleScreenEntry_ReturnsFalse()
        {
            Run(navigator.ResetToAsync(SceneA));

            Assert.IsFalse(Run(navigator.TryBackAsync(SceneLayer.Screen)));
            Assert.AreEqual(1, navigator.Depth);
            Assert.AreEqual(0, entryA.ExitContexts.Count);
        }

        [Test]
        public void TryBackAsync_EmptyLayer_ReturnsFalse()
        {
            Assert.IsFalse(Run(navigator.TryBackAsync(SceneLayer.Overlay)));
        }

        [Test]
        public void TryBackAsync_SingleOverlayEntry_ClosesTheLayer()
        {
            Run(navigator.ResetToAsync(SceneA));
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneB));

            Assert.IsTrue(Run(navigator.TryBackAsync(SceneLayer.Overlay)));

            Assert.AreEqual(0, navigator.Layer(SceneLayer.Overlay).Depth);
            Assert.AreEqual(1, entryB.ExitContexts.Count, "Closing the layer exits its scene.");
            Assert.AreEqual(SceneA, navigator.Current, "The Screen layer is untouched.");
        }

        [Test]
        public void TryBackAsync_DoesNotConsultTheEntrypoint()
        {
            // エントリポイントは、回ってきた戻る入力を使うはずです。でも TryBackAsync は
            // その答えを無視して、とにかく戻らなければなりません。
            entryB.BackInputToReturn = BackInputResult.Consumed;
            Run(navigator.ResetToAsync(SceneA));
            Run(navigator.PushAsync(SceneB));

            Assert.IsTrue(Run(navigator.TryBackAsync(SceneLayer.Screen)));
            Assert.AreEqual(1, navigator.Depth);
        }
    }
}
