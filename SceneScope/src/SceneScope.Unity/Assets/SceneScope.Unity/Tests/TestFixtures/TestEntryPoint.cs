using System;
using VContainer;
using VContainer.Unity;

namespace SceneScope.TestFixtures
{
    /// <summary>
    /// PlayMode テスト専用の EntryPoint で、開始と破棄を <see cref="TestLifecycleRecorder"/> へ
    /// 記録します。対象のシーンに <see cref="TestParam"/> が Push されていたら、それも一緒に
    /// 記録します（登録されていなければ、<c>ResolveOrDefault</c> が例外にならず null のままに
    /// します）。
    ///
    /// <see cref="IStartable"/> ではなく <see cref="IInitializable"/> を使っています。
    /// VContainer は IStartable.Start() を PlayerLoopTiming.Startup（次のフレームの
    /// EarlyUpdate）まで遅らせるので、シーンのロード直後に同期的に記録されている前提の
    /// テストの確認と合いません。IInitializable.Initialize() は Build() の中で同期的に
    /// 呼ばれるので、シーンのロードが終わったのと同じフレームに、決まった形で記録されます。
    /// </summary>
    public sealed class TestEntryPoint : IInitializable, IDisposable
    {
        readonly LifetimeScope _scope;
        readonly IObjectResolver _resolver;

        public TestEntryPoint(LifetimeScope scope, IObjectResolver resolver)
        {
            this._scope = scope;
            this._resolver = resolver;
        }

        public void Initialize()
        {
            TestLifecycleRecorder.RecordStart(
                _scope.gameObject.scene.name,
                _resolver.ResolveOrDefault<TestParam>()
            );
        }

        public void Dispose()
        {
            TestLifecycleRecorder.RecordDispose(_scope.gameObject.scene.name);
        }
    }
}
