using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;

namespace SceneScope.Tests.EditMode
{
    public class SceneEntrypointTests
    {
        struct TestState
        {
            public int Value;
        }

        sealed class FakeEntrypoint : SceneEntrypoint<string, TestState>
        {
            public SceneEnterContext<string, TestState> Entered { get; private set; }
            public TestState StateToCapture { get; set; }

            public override UniTask EnterAsync(SceneEnterContext<string, TestState> context, CancellationToken cancellationToken)
            {
                Entered = context;
                return UniTask.CompletedTask;
            }

            public override TestState CaptureState() => StateToCapture;
        }

        sealed class IntParamEntrypoint : SceneEntrypoint<int, TestState>
        {
            public override UniTask EnterAsync(SceneEnterContext<int, TestState> context, CancellationToken cancellationToken) => UniTask.CompletedTask;

            public override TestState CaptureState() => default;
        }

        sealed class MinimalEntrypoint : SceneEntrypoint<EmptySceneParam, EmptySceneState>
        {
            public override UniTask EnterAsync(SceneEnterContext<EmptySceneParam, EmptySceneState> context, CancellationToken cancellationToken) => UniTask.CompletedTask;

            public override EmptySceneState CaptureState() => default;
        }

        static readonly SceneReference _sceneA = new BuiltinSceneReference("SceneA");
        static readonly SceneReference _sceneB = new BuiltinSceneReference("SceneB");

        [Test]
        public void CreateEnterContext_FromBoxedValues_RestoresTypedValues()
        {
            SceneEntrypoint entrypoint = new FakeEntrypoint();

            var context = (SceneEnterContext<string, TestState>)entrypoint.CreateEnterContext(_sceneA, SceneTransitionMode.Back, _sceneB, "param", new TestState { Value = 42 });

            Assert.AreEqual(_sceneA, context.Scene);
            Assert.AreEqual(SceneTransitionMode.Back, context.Mode);
            Assert.AreEqual(_sceneB, context.From);
            Assert.AreEqual("param", context.Param);
            Assert.AreEqual(42, context.RestoredState?.Value);
            Assert.IsTrue(context.IsRestored);
        }

        [Test]
        public void CreateEnterContext_WithoutState_HasNoRestoredState()
        {
            SceneEntrypoint entrypoint = new FakeEntrypoint();

            var context = (SceneEnterContext<string, TestState>)entrypoint.CreateEnterContext(_sceneA, SceneTransitionMode.Push, null, "param", null);

            Assert.IsNull(context.RestoredState);
            Assert.IsFalse(context.IsRestored);
        }

        [Test]
        public void CreateEnterContext_WithoutParam_HasDefaultParam()
        {
            SceneEntrypoint entrypoint = new IntParamEntrypoint();

            var context = (SceneEnterContext<int, TestState>)entrypoint.CreateEnterContext(_sceneA, SceneTransitionMode.Push, null, null, null);

            Assert.AreEqual(default(int), context.Param);
            Assert.AreEqual(0, context.Param);
            Assert.IsNull(context.RestoredState);
            Assert.IsFalse(context.IsRestored);
        }

        [Test]
        public void CreateEnterContext_WithWrongParamType_Throws()
        {
            SceneEntrypoint entrypoint = new FakeEntrypoint();

            Assert.Throws<InvalidOperationException>(() => entrypoint.CreateEnterContext(_sceneA, SceneTransitionMode.Push, null, 123, null));
        }

        [Test]
        public void CreateEnterContext_WithWrongStateType_Throws()
        {
            SceneEntrypoint entrypoint = new FakeEntrypoint();

            Assert.Throws<InvalidOperationException>(() => entrypoint.CreateEnterContext(_sceneA, SceneTransitionMode.Back, null, "param", "not-a-state"));
        }

        [Test]
        public void InvokeEnterAsync_DeliversTheContextToEnterAsync()
        {
            var entrypoint = new FakeEntrypoint();
            SceneEntrypoint untyped = entrypoint;
            var context = untyped.CreateEnterContext(_sceneA, SceneTransitionMode.Push, null, "param", null);

            untyped.InvokeEnterAsync(context, CancellationToken.None).GetAwaiter().GetResult();

            Assert.AreSame(context, entrypoint.Entered);
        }

        [Test]
        public void InvokeCaptureState_ReturnsTheBoxedState()
        {
            var entrypoint = new FakeEntrypoint { StateToCapture = new TestState { Value = 7 } };
            SceneEntrypoint untyped = entrypoint;

            var captured = (TestState)untyped.InvokeCaptureState();

            Assert.AreEqual(7, captured.Value);
        }

        [Test]
        public void DefaultBackInput_ReturnsGoBack()
        {
            SceneEntrypoint entrypoint = new MinimalEntrypoint();

            var result = entrypoint.HandleBackInputAsync(CancellationToken.None).GetAwaiter().GetResult();

            Assert.AreEqual(BackInputResult.GoBack, result);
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
