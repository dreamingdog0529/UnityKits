using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.SceneScope.Tests.EditMode
{
    public class SceneEntrypointTests
    {
        struct TestState
        {
            public int Value;
        }

        sealed class FakeEntrypoint : SceneEntrypoint
        {
            public SceneEnterContext Entered { get; private set; }
            public TestState StateToCapture { get; set; }

            public override UniTask EnterAsync(SceneEnterContext context, CancellationToken cancellationToken)
            {
                Entered = context;
                return UniTask.CompletedTask;
            }

            public override object CaptureState() => StateToCapture;
        }

        sealed class MinimalEntrypoint : SceneEntrypoint { }

        static readonly SceneReference _sceneA = new BuiltinSceneReference("SceneA");
        static readonly SceneReference _sceneB = new BuiltinSceneReference("SceneB");

        [Test]
        public void EnterContext_CarriesSceneModeFromAndRestoredState()
        {
            var context = new SceneEnterContext(_sceneA, SceneTransitionMode.Back, _sceneB, new TestState { Value = 42 });

            Assert.AreEqual(_sceneA, context.Scene);
            Assert.AreEqual(SceneTransitionMode.Back, context.Mode);
            Assert.AreEqual(_sceneB, context.From);
            Assert.AreEqual(42, ((TestState)context.RestoredState).Value);
            Assert.IsTrue(context.IsBackTransition);
        }

        [Test]
        public void EnterContext_WithoutState_HasNoRestoredState()
        {
            var context = new SceneEnterContext(_sceneA, SceneTransitionMode.Push, null, null);

            Assert.IsNull(context.RestoredState);
            Assert.IsFalse(context.IsBackTransition);
        }

        [Test]
        public void EnterAsync_ReceivesTheContext()
        {
            var entrypoint = new FakeEntrypoint();
            var context = new SceneEnterContext(_sceneA, SceneTransitionMode.Push, null, null);

            entrypoint.EnterAsync(context, CancellationToken.None).GetAwaiter().GetResult();

            Assert.AreSame(context, entrypoint.Entered);
        }

        [Test]
        public void CaptureState_ReturnsTheBoxedState()
        {
            var entrypoint = new FakeEntrypoint { StateToCapture = new TestState { Value = 7 } };

            var captured = (TestState)entrypoint.CaptureState();

            Assert.AreEqual(7, captured.Value);
        }

        [Test]
        public void DefaultCaptureState_ReturnsNull()
        {
            SceneEntrypoint entrypoint = new MinimalEntrypoint();

            Assert.IsNull(entrypoint.CaptureState());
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
