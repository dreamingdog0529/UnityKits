using Cysharp.Threading.Tasks;

namespace SceneScope
{
    /// <summary>
    /// ロードされたシーンへのハンドルです。作られ方（ビルトインか Addressables か）に
    /// よらない共通の触り方を用意します。エントリポイントの解決、アクティブ化、アンロードです。
    /// </summary>
    internal interface ILoadedScene
    {
        /// <summary>
        /// このシーンが登録した <see cref="SceneEntrypoint"/> です。登録していない場合は
        /// null で、そういうシーンには出入りの呼び出しは行われません。
        /// </summary>
        SceneEntrypoint Entrypoint { get; }

        /// <summary>
        /// このシーンが登録した画面ナビゲーター（Navigation）です。登録していない場合は
        /// null で、そういうシーンに戻る入力は画面側へ回りません。
        /// </summary>
        SceneScope.Navigation.IScreenNavigator ScreenNavigator { get; }

        void Activate();

        UniTask UnloadAsync();
    }
}
