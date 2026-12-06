using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Navigation.Tests.EditMode
{
    public class SceneHandlerTests
    {
        private sealed class TestState
        {
            public int Value { get; init; }
        }

        private sealed class TypedEntrypoint : SceneHandler<TestState>
        {
            public SceneEnterContext? Entered { get; private set; }

            public TestState? Restored { get; private set; }

            public TestState? StateToCapture { get; set; }

            protected override UniTask OnEnterAsync(SceneEnterContext context, TestState? restoredState, CancellationToken cancellationToken)
            {
                Entered = context;
                Restored = restoredState;
                return UniTask.CompletedTask;
            }

            protected override TestState? CaptureState() => StateToCapture;
        }

        private sealed class MinimalEntrypoint : SceneHandler { }

        private static readonly SceneSource _sceneA = SceneSource.FromPath("SceneA");
        private static readonly SceneSource _sceneB = SceneSource.FromPath("SceneB");

        [Test]
        public void EnterContext_CarriesSceneModeFromAndIsBackNavigation()
        {
            var context = new SceneEnterContext(_sceneA, NavigationMode.Back, _sceneB, new TestState { Value = 42 });

            Assert.AreEqual(_sceneA, context.Scene);
            Assert.AreEqual(NavigationMode.Back, context.Mode);
            Assert.AreEqual(_sceneB, context.From);
            Assert.IsTrue(context.IsBackNavigation);
        }

        [Test]
        public void EnterContext_PushMode_IsNotBackTransition()
        {
            var context = new SceneEnterContext(_sceneA, NavigationMode.Push, null, null);

            Assert.IsFalse(context.IsBackNavigation);
        }

        [Test]
        public void TypedEntrypoint_ReceivesContextAndTypedRestoredState()
        {
            var entrypoint = new TypedEntrypoint();
            var state = new TestState { Value = 42 };
            var context = new SceneEnterContext(_sceneA, NavigationMode.Back, _sceneB, state);

            entrypoint.OnEnterAsync(context, CancellationToken.None).GetAwaiter().GetResult();

            Assert.AreSame(context, entrypoint.Entered);
            Assert.AreSame(state, entrypoint.Restored);
        }

        [Test]
        public void TypedEntrypoint_CaptureState_ReturnsTypedState()
        {
            var state = new TestState { Value = 7 };
            SceneHandler entrypoint = new TypedEntrypoint { StateToCapture = state };

            var captured = entrypoint.CaptureStateInternal();

            Assert.AreSame(state, captured);
        }

        [Test]
        public void DefaultCaptureState_ReturnsNull()
        {
            SceneHandler entrypoint = new MinimalEntrypoint();

            Assert.IsNull(entrypoint.CaptureStateInternal());
        }

        [Test]
        public void DefaultBackInput_ReturnsGoBack()
        {
            SceneHandler entrypoint = new MinimalEntrypoint();

            var result = entrypoint.OnBackAsync(CancellationToken.None).GetAwaiter().GetResult();

            Assert.AreEqual(BackHandling.Propagate, result);
        }

        [Test]
        public void DefaultEnter_Completes()
        {
            SceneHandler entrypoint = new MinimalEntrypoint();
            var context = new SceneEnterContext(_sceneA, NavigationMode.Push, null, null);

            Assert.DoesNotThrow(() => entrypoint.OnEnterAsync(context, CancellationToken.None).GetAwaiter().GetResult());
        }

        [Test]
        public void DefaultExit_Completes()
        {
            SceneHandler entrypoint = new MinimalEntrypoint();
            var context = new SceneExitContext(_sceneA, NavigationMode.Push, _sceneB);

            Assert.DoesNotThrow(() => entrypoint.OnExitAsync(context, CancellationToken.None).GetAwaiter().GetResult());
        }
    }
}
