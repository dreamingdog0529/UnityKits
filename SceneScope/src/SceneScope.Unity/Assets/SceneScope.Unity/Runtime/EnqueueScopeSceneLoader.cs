using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using VContainer;
using VContainer.Unity;

namespace SceneScope
{
    /// <summary>
    /// 本番の <see cref="ISceneLoader"/> です。ルートのスコープと、そのエントリのパラメータ
    /// インストーラーを VContainer の静的な Enqueue スタック
    /// （<see cref="LifetimeScope.EnqueueParent"/> / <see cref="LifetimeScope.Enqueue"/>）に
    /// 積んだ状態で <see cref="SceneReference.LoadAsync"/> 経由でロードするので、ロードされた
    /// シーンの LifetimeScope が、正しい親とパラメータで Awake できます。
    ///
    /// 静的スタックへの積み込みと取り除き（<c>using</c> の Dispose）は、このメソッドの実行が
    /// 完全に終わるまで（つまり実際のシーンのロードが終わるまで）続きます。呼び出し側が
    /// キャンセルされて早く制御が戻っても、Navigator がこのロードを裏で最後まで走らせるので、
    /// 静的スタックの積み込みと取り除きの対応は常に保たれます。
    /// </summary>
    internal sealed class EnqueueScopeSceneLoader : ISceneLoader
    {
        readonly LifetimeScope _root;

        public EnqueueScopeSceneLoader(LifetimeScope root)
        {
            _root = root ?? throw new ArgumentNullException(nameof(root));
        }

        public async UniTask<ILoadedScene> LoadAsync(
            SceneReference scene,
            IInstaller paramInstaller,
            IProgress<float> progress
        )
        {
            using (LifetimeScope.EnqueueParent(_root))
            using (LifetimeScope.Enqueue(paramInstaller))
            {
                return await scene.LoadAsync(CancellationToken.None, progress);
            }
        }
    }
}
