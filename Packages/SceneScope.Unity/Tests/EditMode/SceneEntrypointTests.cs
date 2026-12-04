using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.SceneScope.Tests.EditMode
{
    public class SceneEntrypointTests
    {
        private sealed class TestState
        {
            public int Value { get; init; }
        }

        private sealed class TypedEntrypoint : SceneEntrypoint<TestState>
        {
            public SceneEnterContext? Entered { get; private set; }

            public TestState? Restored { get; private set; }

            public TestState? StateToCapture { get; set; }

            protected override UniTask EnterAsync(SceneEnterContext context, TestState? restoredState, CancellationToken cancellationToken)
            {
                Entered = context;
                Restored = restoredState;
                return UniTask.CompletedTask;
            }

            protected override TestState? CaptureState() => StateToCapture;
        }

        private sealed class MinimalEntrypoint : SceneEntrypoint { }

        private static readonly SceneReference _sceneA = SceneReference.FromPath("SceneA");
        private static readonly SceneReference _sceneB = SceneReference.FromPath("SceneB");

        [Test]
        public void EnterContext_CarriesSceneModeFromAndIsBackTransition()
        {
            var context = new SceneEnterContext(_sceneA, SceneTransitionMode.Back, _sceneB, new TestState { Value = 42 });

            Assert.AreEqual(_sceneA, context.Scene);
            Assert.AreEqual(SceneTransitionMode.Back, context.Mode);
            Assert.AreEqual(_sceneB, context.From);
            Assert.IsTrue(context.IsBackTransition);
        }

        [Test]
        public void EnterContext_PushMode_IsNotBackTransition()
        {
            var context = new SceneEnterContext(_sceneA, SceneTransitionMode.Push, null, null);

            Assert.IsFalse(context.IsBackTransition);
        }

        [Test]
        public void TypedEntrypoint_ReceivesContextAndTypedRestoredState()
        {
            var entrypoint = new TypedEntrypoint();
            var state = new TestState { Value = 42 };
            var context = new SceneEnterContext(_sceneA, SceneTransitionMode.Back, _sceneB, state);

            entrypoint.EnterAsync(context, CancellationToken.None).GetAwaiter().GetResult();

            Assert.AreSame(context, entrypoint.Entered);
            Assert.AreSame(state, entrypoint.Restored);
        }

        [Test]
        public void TypedEntrypoint_CaptureState_ReturnsTypedState()
        {
            var state = new TestState { Value = 7 };
            SceneEntrypoint entrypoint = new TypedEntrypoint { StateToCapture = state };

            var captured = entrypoint.CaptureStateInternal();

            Assert.AreSame(state, captured);
        }

        [Test]
        public void DefaultCaptureState_ReturnsNull()
        {
            SceneEntrypoint entrypoint = new MinimalEntrypoint();

            Assert.IsNull(entrypoint.CaptureStateInternal());
        }

        [Test]
        public void DefaultBackInput_ReturnsGoBack()
        {
            SceneEntrypoint entrypoint = new MinimalEntrypoint();

            var result = entrypoint.HandleBackInputAsync(CancellationToken.None).GetAwaiter().GetResult();

            Assert.AreEqual(BackInputResult.GoBack, result);
        }

        [Test]
        public void DefaultEnter_Completes()
        {
            SceneEntrypoint entrypoint = new MinimalEntrypoint();
            var context = new SceneEnterContext(_sceneA, SceneTransitionMode.Push, null, null);

            Assert.DoesNotThrow(() => entrypoint.EnterAsync(context, CancellationToken.None).GetAwaiter().GetResult());
        }

        [Test]
        public void DefaultExit_Completes()
        {
            SceneEntrypoint entrypoint = new MinimalEntrypoint();
            var context = new SceneExitContext(_sceneA, SceneTransitionMode.Push, _sceneB);

            Assert.DoesNotThrow(() => entrypoint.ExitAsync(context, CancellationToken.None).GetAwaiter().GetResult());
        }
    }
}
