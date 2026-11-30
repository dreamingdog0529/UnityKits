using System.Threading;
using Cysharp.Threading.Tasks;
using VContainer.Unity;

namespace SceneScope.TestFixtures
{
    /// <summary>
    /// PlayMode テスト専用の <see cref="SceneEntrypoint"/> で、出入りの呼び出し（入場／離脱／
    /// 状態の保存）を全部 <see cref="TestSceneLifecycleRecorder"/> へ記録します。テストで、
    /// Navigator のエントリポイントの出入りや、状態の保存と復元、戻る入力の行き先を確認
    /// するためです。どのテストシーンでも、<see cref="TestLifetimeScope"/> が
    /// <see cref="SceneEntrypoint"/> として登録します。
    /// </summary>
    public sealed class TestSceneEntrypoint : SceneEntrypoint<TestParam, TestSceneState>
    {
        readonly LifetimeScope _scope;

        public TestSceneEntrypoint(LifetimeScope scope)
        {
            this._scope = scope;
        }

        string SceneName => _scope.gameObject.scene.name;

        public override UniTask EnterAsync(
            SceneEnterContext<TestParam, TestSceneState> context,
            CancellationToken cancellationToken
        )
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

        public override UniTask ExitAsync(
            SceneExitContext context,
            CancellationToken cancellationToken
        )
        {
            TestSceneLifecycleRecorder.RecordExit(SceneName, context);
            return UniTask.CompletedTask;
        }

        public override UniTask<BackInputResult> HandleBackInputAsync(
            CancellationToken cancellationToken
        ) => UniTask.FromResult(TestSceneLifecycleRecorder.BackInputResultToReturn);
    }
}
