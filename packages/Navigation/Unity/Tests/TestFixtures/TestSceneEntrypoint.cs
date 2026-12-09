using System.Threading;
using System.Threading.Tasks;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Navigation.TestFixtures
{
    public sealed class TestSceneEntrypoint : SceneHandler<TestSceneState>
    {
        private readonly LifetimeScope _scope;

        public TestSceneEntrypoint(LifetimeScope scope)
        {
            _scope = scope;
        }

        private string SceneName => _scope.gameObject.scene.name;

        protected override ValueTask OnEnterAsync(
            SceneEnterContext context,
            TestSceneState? restoredState,
            CancellationToken cancellationToken
        )
        {
            var param = _scope.Container is not null ? _scope.Container.ResolveOrDefault<TestParam>() : null;
            TestSceneLifecycleRecorder.RecordEnter(SceneName, context, param?.Value, restoredState);
            return default;
        }

        protected override TestSceneState CaptureState()
        {
            var state = new TestSceneState { Value = TestSceneLifecycleRecorder.NextCaptureValue };
            TestSceneLifecycleRecorder.RecordCapture(SceneName, state);
            return state;
        }

        public override ValueTask OnExitAsync(SceneExitContext context, CancellationToken cancellationToken)
        {
            TestSceneLifecycleRecorder.RecordExit(SceneName, context);
            return default;
        }

        public override ValueTask<BackHandling> OnBackAsync(CancellationToken cancellationToken) =>
            new(TestSceneLifecycleRecorder.BackHandlingToReturn);
    }
}
