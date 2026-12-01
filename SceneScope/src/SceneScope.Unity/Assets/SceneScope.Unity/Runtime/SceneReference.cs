using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace SceneScope
{
    /// <summary>
    /// シーンの読み込み方（ビルトインか Addressables か）の違いを隠してくれる情報です。
    /// いつも Additive で読み込んで、すぐにアクティブにします。
    /// <see cref="SceneNavigator"/> はシーンをこのクラス経由でしか読み込まないので、
    /// 呼び出し側がビルトインと Addressables を区別する必要はありません。
    /// </summary>
    public abstract class SceneReference
    {
        /// <summary>
        /// シーンを Additive で読み込みます。
        /// キャンセルされても、中のネイティブな読み込み自体は止められません
        /// （Unity の AsyncOperation や Addressables のハンドルはキャンセルできないためです）。
        /// キャンセルのときは、シーンが裏で読み込まれ続けるまま、例外が呼び出し側へ伝わります。
        /// その結果の <see cref="ILoadedScene"/> は、誰にも回収されないままになることがあります。
        /// </summary>
        internal abstract UniTask<ILoadedScene> LoadAsync(
            CancellationToken cancellationToken,
            IProgress<float> progress
        );
    }
}
