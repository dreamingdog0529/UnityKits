using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace SceneScope.Tests.EditMode
{
    public class SceneNavigatorPreservedTests
    {
        static readonly SceneReference SceneA = new BuiltinSceneReference("FakeA");
        static readonly SceneReference SceneB = new BuiltinSceneReference("FakeB");
        static readonly SceneReference SceneC = new BuiltinSceneReference("FakeC");

        FakeSceneLoader loader;
        FakeSceneEntrypoint entryA;
        FakeSceneEntrypoint entryB;
        FakeSceneEntrypoint entryC;
        SceneNavigator navigator;

        [SetUp]
        public void SetUp()
        {
            loader = new FakeSceneLoader();
            entryA = new FakeSceneEntrypoint();
            entryB = new FakeSceneEntrypoint();
            entryC = new FakeSceneEntrypoint();
            loader.Register(SceneA, entryA).Register(SceneB, entryB).Register(SceneC, entryC);
            navigator = new SceneNavigator(loader);
        }

        static void Run(UniTask task) => task.GetAwaiter().GetResult();

        [Test]
        public void PushSameSceneAfterPreservingPop_ReusesEntryWithNewParameter()
        {
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneA));
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneB, "first"));
            Run(navigator.PopAsync(SceneLayer.Overlay));

            Assert.NotNull(loader.FindLoaded(SceneB), "The popped scene is preserved loaded.");
            Assert.AreEqual(1, navigator.Layer(SceneLayer.Overlay).Depth);

            Run(navigator.PushAsync(SceneLayer.Overlay, SceneB, "second"));

            Assert.AreEqual(
                1,
                loader.LoadCounts[SceneB],
                "The preserved scene must not be loaded again."
            );
            Assert.AreEqual(2, navigator.Layer(SceneLayer.Overlay).Depth);
            var context = entryB.EnterContexts[^1];
            Assert.AreEqual(SceneTransitionMode.Push, context.Mode);
            Assert.AreEqual("second", context.Param, "The re-push enters with the new parameter.");
        }

        [Test]
        public void ResetTo_UnloadsPreservedEntries()
        {
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneA));
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneB));
            Run(navigator.PopAsync(SceneLayer.Overlay));
            Assert.NotNull(loader.FindLoaded(SceneB));

            Run(navigator.ResetToAsync(SceneLayer.Overlay, SceneC));

            Assert.IsNull(
                loader.FindLoaded(SceneB),
                "ResetTo unloads the layer's preserved scenes."
            );
            Assert.AreEqual(1, navigator.Layer(SceneLayer.Overlay).Depth);
        }

        [Test]
        public void ClearHistory_UnloadsPreservedEntries()
        {
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneA));
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneB));
            Run(navigator.PopAsync(SceneLayer.Overlay));
            Assert.NotNull(loader.FindLoaded(SceneB));

            Run(navigator.ClearHistoryAsync(SceneLayer.Overlay));

            Assert.IsNull(
                loader.FindLoaded(SceneB),
                "ClearHistory unloads the layer's preserved scenes."
            );
            Assert.NotNull(loader.FindLoaded(SceneA), "The top entry is untouched.");
            Assert.AreEqual(1, navigator.Layer(SceneLayer.Overlay).Depth);
        }

        [Test]
        public void CloseLayer_PreservesEntryForLaterReuse()
        {
            Run(navigator.PushAsync(SceneLayer.Overlay, SceneB, "first"));

            Assert.IsTrue(Run(navigator.TryBackAsync(SceneLayer.Overlay)));
            Assert.AreEqual(0, navigator.Layer(SceneLayer.Overlay).Depth);
            Assert.NotNull(loader.FindLoaded(SceneB), "Closing the layer preserves its scene.");

            Run(navigator.PushAsync(SceneLayer.Overlay, SceneB, "second"));

            Assert.AreEqual(
                1,
                loader.LoadCounts[SceneB],
                "The preserved scene is reused, not reloaded."
            );
            Assert.AreEqual("second", entryB.EnterContexts[^1].Param);
        }

        static T Run<T>(UniTask<T> task) => task.GetAwaiter().GetResult();
    }
}
