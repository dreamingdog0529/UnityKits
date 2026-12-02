using System.Threading;
using Cysharp.Threading.Tasks;
using VContainer.Unity;

namespace SceneScope.TestFixtures
{
    public sealed class TestSceneEntrypoint : SceneEntrypoint<TestParam, TestSceneState>
    {
        readonly LifetimeScope _scope;

        public TestSceneEntrypoint(LifetimeScope scope)
        {
            this._scope = scope;
        }

        string SceneName => _scope.gameObject.scene.name;

        public override UniTask EnterAsync(SceneEnterContext<TestParam, TestSceneState> context, CancellationToken cancellationToken)
        {
            TestSceneLifecycleRecorder.RecordEnter(SceneName, context);
            return UniTask.CompletedTask;
        }

        public override TestSceneState CaptureState()
        {
            var state = new TestSceneState { Value = TestSceneLifecycleRecorder.NextCaptureValue };
            TestSceneLifecycleRecorder.RecordCapture(SceneName, state);
            return state;
        }

        public override UniTask ExitAsync(SceneExitContext context, CancellationToken cancellationToken)
        {
            TestSceneLifecycleRecorder.RecordExit(SceneName, context);
            return UniTask.CompletedTask;
        }

        public override UniTask<BackInputResult> HandleBackInputAsync(CancellationToken cancellationToken) => UniTask.FromResult(TestSceneLifecycleRecorder.BackInputResultToReturn);
    }
}
