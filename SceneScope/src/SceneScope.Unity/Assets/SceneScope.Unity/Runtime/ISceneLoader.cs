using System;
using Cysharp.Threading.Tasks;
using VContainer.Unity;

namespace SceneScope
{
    /// <summary>
    /// <see cref="SceneNavigator"/> がシーンをロードするためのつなぎ目です。本番の実装は
    /// <see cref="EnqueueScopeSceneLoader"/> で、テストでは偽物に差し替えて、本物のシーンを
    /// ロードせずに Navigator のスタックやレイヤー、出入りの動きを確認します（EditMode など）。
    ///
    /// 実装はロードを最後まで走らせなければならず、<see cref="OperationCanceledException"/> を
    /// 投げてはいけません。呼び出し側のキャンセルとロード自体を競わせるのは Navigator の
    /// 役目で（Unity / Addressables のロードは止められません）、呼び出し側が諦めたロードの
    /// アンロードも Navigator が持ちます。だからこのメソッドはキャンセルトークンを受け取りません。
    /// </summary>
    internal interface ISceneLoader
    {
        UniTask<ILoadedScene> LoadAsync(
            SceneReference scene,
            IInstaller paramInstaller,
            IProgress<float> progress
        );
    }
}
