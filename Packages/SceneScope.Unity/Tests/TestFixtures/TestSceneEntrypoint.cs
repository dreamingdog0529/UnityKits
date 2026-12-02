using System.Threading;
using Cysharp.Threading.Tasks;
using VContainer;
using VContainer.Unity;

namespace UnityKits.SceneScope.TestFixtures
{
    public sealed class TestSceneEntrypoint : SceneEntrypoint
    {
        readonly LifetimeScope _scope;

        public TestSceneEntrypoint(LifetimeScope scope)
        {
            this._scope = scope;
        }

        string SceneName => _scope.gameObject.scene.name;

        public override UniTask EnterAsync(SceneEnterContext context, CancellationToken cancellationToken)
        {
            var param = _scope.Container?.ResolveOrDefault<TestParam>();
            TestSceneLifecycleRecorder.RecordEnter(SceneName, context, param?.Value);
            return UniTask.CompletedTask;
        }

        public override object CaptureState()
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
