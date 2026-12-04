using System;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using VContainer;

namespace UnityKits.SceneScope.Tests.EditMode
{
    public class SceneNavigatorTests
    {
        private static readonly SceneReference _sceneA = SceneReference.FromPath("FakeA");
        private static readonly SceneReference _sceneB = SceneReference.FromPath("FakeB");
        private static readonly SceneReference _sceneC = SceneReference.FromPath("FakeC");
        private static readonly SceneReference _sceneD = SceneReference.FromPath("FakeD");

        private FakeSceneLoader _loader = null!;
        private FakeSceneEntrypoint _entryA = null!;
        private FakeSceneEntrypoint _entryB = null!;
        private FakeSceneEntrypoint _entryC = null!;
        private SceneNavigator _navigator = null!;

        [SetUp]
        public void SetUp()
        {
            _loader = new FakeSceneLoader();
            _entryA = new FakeSceneEntrypoint();
            _entryB = new FakeSceneEntrypoint();
            _entryC = new FakeSceneEntrypoint();
            _loader.Register(_sceneA, _entryA).Register(_sceneB, _entryB).Register(_sceneC, _entryC).Register(_sceneD);
            _navigator = new SceneNavigator(_loader);
        }

        [TearDown]
        public void TearDown() => _navigator.Dispose();

        private static void Run(UniTask task) => task.GetAwaiter().GetResult();

        [Test]
        public void ResetTo_LoadsSceneActivatesItAndSetsCurrent()
        {
            Run(_navigator.ResetToAsync(_sceneA));

            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreSame(_sceneA, _navigator.Current);
            Assert.AreEqual(new[] { _sceneA }, _navigator.History);
            Assert.AreEqual(1, _loader.LoadCounts[_sceneA]);

            var handle = _loader.FindLoaded(_sceneA);
            Assert.NotNull(handle);
            Assert.AreEqual(1, handle!.ActivationCount);

            Assert.AreEqual(1, _entryA.EnterContexts.Count);
            var context = _entryA.EnterContexts[0];
            Assert.AreEqual(SceneTransitionMode.Reset, context.Mode);
            Assert.IsNull(context.From);
            Assert.IsNull(_entryA.RestoredStates[0]);
        }

        [Test]
        public void Push_UnloadsPreviousAndCapturesItsState()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            _entryA.StateToCapture = new FakeSceneState { Value = 11 };

            Run(_navigator.PushAsync(_sceneB));

            Assert.AreEqual(2, _navigator.Depth);
            Assert.AreSame(_sceneB, _navigator.Current);
            Assert.AreEqual(new[] { _sceneA, _sceneB }, _navigator.History);

            Assert.AreEqual(1, _entryA.CaptureCount);
            Assert.AreEqual(1, _entryA.ExitContexts.Count);
            Assert.AreEqual(SceneTransitionMode.Push, _entryA.ExitContexts[0].Mode);
            Assert.AreSame(_sceneB, _entryA.ExitContexts[0].To);
            Assert.IsNull(_loader.FindLoaded(_sceneA));

            Assert.AreEqual(1, _entryB.EnterContexts.Count);
            Assert.AreEqual(SceneTransitionMode.Push, _entryB.EnterContexts[0].Mode);
            Assert.AreSame(_sceneA, _entryB.EnterContexts[0].From);
        }

        [Test]
        public void Push_WithParam_RegistersParamInTheLoadedScenesContainer()
        {
            Run(_navigator.ResetToAsync(_sceneA));

            Run(_navigator.PushAsync(_sceneB, "hello"));

            var handle = _loader.FindLoaded(_sceneB);
            Assert.NotNull(handle);
            Assert.AreEqual("hello", handle!.Container.Resolve<string>());
        }

        [Test]
        public void Push_WithNullParam_ThrowsArgumentNullException()
        {
            Run(_navigator.ResetToAsync(_sceneA));

            Assert.Throws<ArgumentNullException>(() => Run(_navigator.PushAsync<string>(_sceneB, null!)));
        }

        [Test]
        public void Pop_ReloadsPreviousAndRestoresCapturedState()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            _entryA.StateToCapture = new FakeSceneState { Value = 42 };
            Run(_navigator.PushAsync(_sceneB));

            Run(_navigator.PopAsync());

            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreSame(_sceneA, _navigator.Current);
            Assert.AreEqual(2, _loader.LoadCounts[_sceneA]);
            Assert.IsNull(_loader.FindLoaded(_sceneB));

            var context = _entryA.EnterContexts[^1];
            Assert.AreEqual(SceneTransitionMode.Back, context.Mode);
            Assert.IsTrue(context.IsBackTransition);
            Assert.NotNull(_entryA.RestoredStates[^1]);
            Assert.AreEqual(42, _entryA.RestoredStates[^1]!.Value);
        }

        [Test]
        public void Replace_KeepsDepthAndExitsOutgoingWithoutCapture()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));

            Run(_navigator.ReplaceAsync(_sceneC));

            Assert.AreEqual(2, _navigator.Depth);
            Assert.AreSame(_sceneC, _navigator.Current);
            Assert.AreEqual(new[] { _sceneA, _sceneC }, _navigator.History);
            Assert.AreEqual(0, _entryB.CaptureCount);
            Assert.AreEqual(1, _entryB.ExitContexts.Count);
            Assert.AreEqual(SceneTransitionMode.Replace, _entryB.ExitContexts[0].Mode);
            Assert.IsNull(_loader.FindLoaded(_sceneB));
            Assert.AreEqual(SceneTransitionMode.Replace, _entryC.EnterContexts[0].Mode);
        }

        [Test]
        public void ResetTo_AfterPush_UnloadsPreviousTopAndClearsHistory()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));

            Run(_navigator.ResetToAsync(_sceneC));

            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreSame(_sceneC, _navigator.Current);
            Assert.AreEqual(new[] { _sceneC }, _navigator.History);
            Assert.IsNull(_loader.FindLoaded(_sceneB));
            Assert.AreEqual(SceneTransitionMode.Reset, _entryC.EnterContexts[0].Mode);
        }

        [Test]
        public void Push_WhenLoadFails_StackUnchangedAndGateReleased()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            _loader.FailOnLoad(_sceneB);

            Assert.Throws<SceneLoadException>(() => Run(_navigator.PushAsync(_sceneB)));

            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreSame(_sceneA, _navigator.Current);
            Assert.NotNull(_loader.FindLoaded(_sceneA));
            Assert.AreEqual(0, _entryA.ExitContexts.Count);

            Run(_navigator.PushAsync(_sceneC));
            Assert.AreEqual(2, _navigator.Depth);
        }

        [Test]
        public void Push_WhenOutgoingExitFails_RollsBackNewSceneAndKeepsStack()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            _entryA.ExitException = new InvalidOperationException("exit failed (injected)");

            Assert.Throws<InvalidOperationException>(() => Run(_navigator.PushAsync(_sceneB)));

            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreSame(_sceneA, _navigator.Current);
            Assert.IsNull(_loader.FindLoaded(_sceneB));
            Assert.NotNull(_loader.FindLoaded(_sceneA));

            _entryA.ExitException = null;
            Run(_navigator.PushAsync(_sceneB));
            Assert.AreEqual(2, _navigator.Depth);
        }

        [Test]
        public void Pop_WithSingleEntry_Throws()
        {
            Run(_navigator.ResetToAsync(_sceneA));

            Assert.Throws<InvalidOperationException>(() => Run(_navigator.PopAsync()));
            Assert.AreEqual(1, _navigator.Depth);
        }

        [Test]
        public void Replace_WithEmptyStack_Throws()
        {
            Assert.Throws<InvalidOperationException>(() => Run(_navigator.ReplaceAsync(_sceneA)));
        }

        [Test]
        public void Pop_WhenOutgoingExitFails_KeepsBothEntries()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            Run(_navigator.PushAsync(_sceneB));
            _entryB.ExitException = new InvalidOperationException("exit failed (injected)");

            Assert.Throws<InvalidOperationException>(() => Run(_navigator.PopAsync()));

            Assert.AreEqual(2, _navigator.Depth);
            Assert.AreSame(_sceneB, _navigator.Current);
            Assert.NotNull(_loader.FindLoaded(_sceneB));
            Assert.IsNull(_loader.FindLoaded(_sceneA));
            Assert.AreEqual(1, _entryA.EnterContexts.Count);

            _entryB.ExitException = null;
            Run(_navigator.PopAsync());

            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreSame(_sceneA, _navigator.Current);
            Assert.AreEqual(2, _entryA.EnterContexts.Count);
        }

        [Test]
        public void Push_WhenRollbackUnloadFails_OriginalExceptionIsThrown()
        {
            Run(_navigator.ResetToAsync(_sceneA));
            _entryA.ExitException = new InvalidOperationException("exit failed (injected)");
            _loader.FailOnUnload(_sceneB);

            var exception = Assert.Throws<InvalidOperationException>(() => Run(_navigator.PushAsync(_sceneB)));

            Assert.AreEqual("exit failed (injected)", exception!.Message);
            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreSame(_sceneA, _navigator.Current);
            Assert.NotNull(_loader.FindLoaded(_sceneA));
            Assert.NotNull(_loader.FindLoaded(_sceneB));
            Assert.IsFalse(_loader.FindLoaded(_sceneB)!.Unloaded);
        }

        [Test]
        public void SceneWithoutEntrypoint_ReceivesNoLifecycleCalls()
        {
            Run(_navigator.ResetToAsync(_sceneD));

            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreSame(_sceneD, _navigator.Current);
            var firstHandle = _loader.FindLoaded(_sceneD);
            Assert.NotNull(firstHandle);
            Assert.AreEqual(1, firstHandle!.ActivationCount);
            Assert.IsNull(firstHandle.Entrypoint);

            Run(_navigator.PushAsync(_sceneA));

            Assert.AreEqual(2, _navigator.Depth);
            Assert.AreEqual(1, _entryA.EnterContexts.Count);
            Assert.IsNull(_loader.FindLoaded(_sceneD));

            Run(_navigator.PopAsync());

            Assert.AreEqual(1, _navigator.Depth);
            Assert.AreSame(_sceneD, _navigator.Current);
            var reloadedHandle = _loader.FindLoaded(_sceneD);
            Assert.NotNull(reloadedHandle);
            Assert.AreEqual(1, reloadedHandle!.ActivationCount);
            Assert.AreEqual(1, _entryA.ExitContexts.Count);
        }

        [Test]
        public void DisposedNavigator_RejectsOperations()
        {
            _navigator.Dispose();

            Assert.Throws<ObjectDisposedException>(() => Run(_navigator.PushAsync(_sceneA)));
            Assert.Throws<ObjectDisposedException>(() => Run(_navigator.TryPopAsync()));
        }
    }
}
