using System;
using VContainer;
using VContainer.Unity;

namespace UnityKits.SceneScope.TestFixtures
{
    // VContainerはIStartableの開始を次のフレームまで遅らせるため、ロード直後に同期的に記録する前提にはIInitializableを使う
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
            TestLifecycleRecorder.RecordStart(_scope.gameObject.scene.name, _resolver.ResolveOrDefault<TestParam>());
        }

        public void Dispose()
        {
            TestLifecycleRecorder.RecordDispose(_scope.gameObject.scene.name);
        }
    }
}
