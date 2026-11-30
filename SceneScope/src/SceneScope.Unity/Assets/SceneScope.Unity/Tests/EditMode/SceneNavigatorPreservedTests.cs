using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace SceneScope.Tests.EditMode
{
    public class SceneNavigatorPreservedTests
    {
        static readonly SceneReference _sceneA = new BuiltinSceneReference("FakeA");
        static readonly SceneReference _sceneB = new BuiltinSceneReference("FakeB");
        static readonly SceneReference _sceneC = new BuiltinSceneReference("FakeC");

        FakeSceneLoader _loader;
        FakeSceneEntrypoint _entryA;
        FakeSceneEntrypoint _entryB;
        FakeSceneEntrypoint _entryC;
        SceneNavigator _navigator;

        [SetUp]
        public void SetUp()
        {
            _loader = new FakeSceneLoader();
            _entryA = new FakeSceneEntrypoint();
            _entryB = new FakeSceneEntrypoint();
            _entryC = new FakeSceneEntrypoint();
            _loader
                .Register(_sceneA, _entryA)
                .Register(_sceneB, _entryB)
                .Register(_sceneC, _entryC);
            _navigator = new SceneNavigator(_loader);
        }

        static void Run(UniTask task) => task.GetAwaiter().GetResult();

        [Test]
        public void PushSameSceneAfterPreservingPop_ReusesEntryWithNewParameter()
        {
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneA));
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneB, "first"));
            Run(_navigator.PopAsync(SceneLayer.Overlay));

            Assert.NotNull(_loader.FindLoaded(_sceneB), "The popped scene is preserved loaded.");
            Assert.AreEqual(1, _navigator.Layer(SceneLayer.Overlay).Depth);

            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneB, "second"));

            Assert.AreEqual(
                1,
                _loader.LoadCounts[_sceneB],
                "The preserved scene must not be loaded again."
            );
            Assert.AreEqual(2, _navigator.Layer(SceneLayer.Overlay).Depth);
            var context = _entryB.EnterContexts[^1];
            Assert.AreEqual(SceneTransitionMode.Push, context.Mode);
            Assert.AreEqual("second", context.Param, "The re-push enters with the new parameter.");
        }

        [Test]
        public void ResetTo_UnloadsPreservedEntries()
        {
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneA));
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneB));
            Run(_navigator.PopAsync(SceneLayer.Overlay));
            Assert.NotNull(_loader.FindLoaded(_sceneB));

            Run(_navigator.ResetToAsync(SceneLayer.Overlay, _sceneC));

            Assert.IsNull(
                _loader.FindLoaded(_sceneB),
                "ResetTo unloads the layer's preserved scenes."
            );
            Assert.AreEqual(1, _navigator.Layer(SceneLayer.Overlay).Depth);
        }

        [Test]
        public void ClearHistory_UnloadsPreservedEntries()
        {
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneA));
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneB));
            Run(_navigator.PopAsync(SceneLayer.Overlay));
            Assert.NotNull(_loader.FindLoaded(_sceneB));

            Run(_navigator.ClearHistoryAsync(SceneLayer.Overlay));

            Assert.IsNull(
                _loader.FindLoaded(_sceneB),
                "ClearHistory unloads the layer's preserved scenes."
            );
            Assert.NotNull(_loader.FindLoaded(_sceneA), "The top entry is untouched.");
            Assert.AreEqual(1, _navigator.Layer(SceneLayer.Overlay).Depth);
        }

        [Test]
        public void CloseLayer_PreservesEntryForLaterReuse()
        {
            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneB, "first"));

            Assert.IsTrue(Run(_navigator.TryBackAsync(SceneLayer.Overlay)));
            Assert.AreEqual(0, _navigator.Layer(SceneLayer.Overlay).Depth);
            Assert.NotNull(_loader.FindLoaded(_sceneB), "Closing the layer preserves its scene.");

            Run(_navigator.PushAsync(SceneLayer.Overlay, _sceneB, "second"));

            Assert.AreEqual(
                1,
                _loader.LoadCounts[_sceneB],
                "The preserved scene is reused, not reloaded."
            );
            Assert.AreEqual("second", _entryB.EnterContexts[^1].Param);
        }

        static T Run<T>(UniTask<T> task) => task.GetAwaiter().GetResult();
    }
}
