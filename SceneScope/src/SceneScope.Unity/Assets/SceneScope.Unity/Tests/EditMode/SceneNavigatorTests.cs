using System;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace SceneScope.Tests.EditMode
{
    /// <summary>
    /// 偽物の操作は全部同期的に終わるので、<see cref="UniTask.GetAwaiter"/> で待つと
    /// 各遷移がその場で最後まで走ります。
    /// </summary>
    public class SceneNavigatorTests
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

        static T Run<T>(UniTask<T> task) => task.GetAwaiter().GetResult();

        [Test]
        public void ResetTo_LoadsSceneActivatesItAndSetsCurrent()
        {
            Run(navigator.ResetToAsync(SceneA));

            Assert.AreEqual(1, navigator.Depth);
            Assert.AreSame(SceneA, navigator.Current);
            Assert.IsFalse(navigator.CanGoBack);
            Assert.AreEqual(1, loader.LoadCounts[SceneA]);

            var handle = loader.FindLoaded(SceneA);
            Assert.NotNull(handle);
            Assert.AreEqual(1, handle.ActivationCount);

            Assert.AreEqual(1, entryA.EnterContexts.Count);
            var context = entryA.EnterContexts[0];
            Assert.AreEqual(SceneTransitionMode.Reset, context.Mode);
            Assert.IsNull(context.From);
            Assert.IsNull(context.RestoredState);
        }

        [Test]
        public void Push_UnloadsPreviousAndCapturesItsState()
        {
            Run(navigator.ResetToAsync(SceneA));
            entryA.StateToCapture = new FakeSceneState { Value = 11 };

            Run(navigator.PushAsync(SceneB));

            Assert.AreEqual(2, navigator.Depth);
            Assert.AreSame(SceneB, navigator.Current);
            Assert.IsTrue(navigator.CanGoBack);

            Assert.AreEqual(1, entryA.CaptureCount);
            Assert.AreEqual(1, entryA.ExitContexts.Count);
            Assert.AreEqual(SceneTransitionMode.Push, entryA.ExitContexts[0].Mode);
            Assert.AreSame(SceneB, entryA.ExitContexts[0].To);
            Assert.IsNull(
                loader.FindLoaded(SceneA),
                "The outgoing scene should be unloaded after a Push on the Screen layer."
            );

            Assert.AreEqual(1, entryB.EnterContexts.Count);
            Assert.AreEqual(SceneTransitionMode.Push, entryB.EnterContexts[0].Mode);
            Assert.AreSame(SceneA, entryB.EnterContexts[0].From);
        }

        [Test]
        public void Push_WithParam_DeliversParamToEntrypoint()
        {
            Run(navigator.ResetToAsync(SceneA));

            Run(navigator.PushAsync(SceneB, "hello"));

            Assert.AreEqual("hello", entryB.EnterContexts[0].Param);
        }

        [Test]
        public void Pop_ReloadsPreviousAndRestoresCapturedState()
        {
            Run(navigator.ResetToAsync(SceneA));
            entryA.StateToCapture = new FakeSceneState { Value = 42 };
            Run(navigator.PushAsync(SceneB));

            Run(navigator.PopAsync());

            Assert.AreEqual(1, navigator.Depth);
            Assert.AreSame(SceneA, navigator.Current);
            Assert.AreEqual(
                2,
                loader.LoadCounts[SceneA],
                "The previous scene is rebuilt from its descriptor on Pop."
            );
            Assert.IsNull(
                loader.FindLoaded(SceneB),
                "The popped scene is unloaded (the Screen layer does not preserve on pop)."
            );

            var context = entryA.EnterContexts[^1];
            Assert.AreEqual(SceneTransitionMode.Back, context.Mode);
            Assert.IsTrue(context.IsRestored);
            Assert.AreEqual(42, context.RestoredState?.Value);
        }

        [Test]
        public void Replace_KeepsDepthAndExitsOutgoingWithoutCapture()
        {
            Run(navigator.ResetToAsync(SceneA));
            Run(navigator.PushAsync(SceneB));

            Run(navigator.ReplaceAsync(SceneC));

            Assert.AreEqual(2, navigator.Depth);
            Assert.AreSame(SceneC, navigator.Current);
            Assert.AreEqual(
                0,
                entryB.CaptureCount,
                "A replaced scene is discarded, so its state is not captured."
            );
            Assert.AreEqual(1, entryB.ExitContexts.Count);
            Assert.AreEqual(SceneTransitionMode.Replace, entryB.ExitContexts[0].Mode);
            Assert.IsNull(loader.FindLoaded(SceneB));
            Assert.AreEqual(SceneTransitionMode.Replace, entryC.EnterContexts[0].Mode);
        }

        [Test]
        public void ResetTo_AfterPush_UnloadsPreviousTopAndClearsHistory()
        {
            Run(navigator.ResetToAsync(SceneA));
            Run(navigator.PushAsync(SceneB));

            Run(navigator.ResetToAsync(SceneC));

            Assert.AreEqual(1, navigator.Depth);
            Assert.AreSame(SceneC, navigator.Current);
            Assert.IsFalse(navigator.CanGoBack);
            Assert.IsNull(loader.FindLoaded(SceneB));
            Assert.AreEqual(SceneTransitionMode.Reset, entryC.EnterContexts[0].Mode);
        }

        [Test]
        public void Push_WhenLoadFails_StackUnchangedAndGateReleased()
        {
            Run(navigator.ResetToAsync(SceneA));
            loader.FailOnLoad(SceneB);

            Assert.Throws<SceneLoadException>(() => Run(navigator.PushAsync(SceneB)));

            Assert.AreEqual(1, navigator.Depth);
            Assert.AreSame(SceneA, navigator.Current);
            Assert.NotNull(
                loader.FindLoaded(SceneA),
                "The current scene must stay loaded when the incoming load fails."
            );
            Assert.AreEqual(
                0,
                entryA.ExitContexts.Count,
                "The current scene is not exited when the incoming load fails."
            );

            Run(navigator.PushAsync(SceneC));
            Assert.AreEqual(2, navigator.Depth);
        }

        [Test]
        public void Push_WhenOutgoingExitFails_RollsBackNewSceneAndKeepsStack()
        {
            Run(navigator.ResetToAsync(SceneA));
            entryA.ExitException = new InvalidOperationException("exit failed (injected)");

            Assert.Throws<InvalidOperationException>(() => Run(navigator.PushAsync(SceneB)));

            Assert.AreEqual(1, navigator.Depth);
            Assert.AreSame(SceneA, navigator.Current);
            Assert.IsNull(
                loader.FindLoaded(SceneB),
                "The newly loaded scene is rolled back when the outgoing exit fails."
            );
            Assert.NotNull(
                loader.FindLoaded(SceneA),
                "The outgoing scene stays loaded when its exit fails."
            );

            entryA.ExitException = null;
            Run(navigator.PushAsync(SceneB));
            Assert.AreEqual(2, navigator.Depth);
        }

        [Test]
        public void Pop_WithSingleEntry_Throws()
        {
            Run(navigator.ResetToAsync(SceneA));

            Assert.Throws<InvalidOperationException>(() => Run(navigator.PopAsync()));
            Assert.AreEqual(1, navigator.Depth);
        }

        [Test]
        public void Replace_WithEmptyStack_Throws()
        {
            Assert.Throws<InvalidOperationException>(() => Run(navigator.ReplaceAsync(SceneA)));
        }

        [Test]
        public void Push_ToUnregisteredLayer_Throws()
        {
            Assert.Throws<InvalidOperationException>(() =>
                Run(navigator.PushAsync(new SceneLayer("Unregistered"), SceneA))
            );
        }

        [Test]
        public void TryEnterLoadedScene_AfterEntering_Throws()
        {
            Run(navigator.ResetToAsync(SceneA));

            // 取り込みができるのは最初の遷移より前だけです。レイヤーにエントリがすでにあると、
            // アクティブなシーンを見るまでもなく呼び出しが断られます（だから EditMode でも
            // 確認できます）。
            Assert.Throws<InvalidOperationException>(() =>
                Run(navigator.TryEnterLoadedSceneAsync())
            );
            Assert.AreEqual(1, navigator.Depth);
        }

        [Test]
        public void DisposedNavigator_RejectsOperations()
        {
            navigator.Dispose();

            Assert.Throws<ObjectDisposedException>(() => Run(navigator.PushAsync(SceneA)));
            Assert.Throws<ObjectDisposedException>(() => navigator.Layer(SceneLayer.Screen));
        }
    }
}
