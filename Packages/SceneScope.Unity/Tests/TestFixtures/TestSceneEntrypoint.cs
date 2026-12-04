using System.Threading;
using Cysharp.Threading.Tasks;
using VContainer;
using VContainer.Unity;

namespace UnityKits.SceneScope.TestFixtures
{
    public sealed class TestSceneEntrypoint : SceneEntrypoint<TestSceneState>
    {
        private readonly LifetimeScope _scope;

        public TestSceneEntrypoint(LifetimeScope scope)
        {
            _scope = scope;
        }

        private string SceneName => _scope.gameObject.scene.name;

        protected override UniTask EnterAsync(SceneEnterContext context, TestSceneState? restoredState, CancellationToken cancellationToken)
        {
            var param = _scope.Container is not null ? _scope.Container.ResolveOrDefault<TestParam>() : null;
            TestSceneLifecycleRecorder.RecordEnter(SceneName, context, param?.Value, restoredState);
            return UniTask.CompletedTask;
        }

        protected override TestSceneState CaptureState()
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
