using System;
using VContainer;
using VContainer.Unity;

namespace SceneScope
{
    /// <summary>
    /// スタック上のエントリ1つ分です。シーンの情報とパラメータインストーラーは常に持ちます。
    /// それに加えて、このエントリのシーンが今ロードされている間は <see cref="LoadedHandle"/> が
    /// null でなくなります。一番上以外のエントリの <see cref="LoadedHandle"/> は常に null です
    /// （作り直し方式で、情報だけを残します）。
    /// </summary>
    internal sealed class SceneEntry
    {
        public SceneReference Scene { get; }

        IInstaller _paramInstaller;

        /// <summary><see cref="Param"/> をそのシーンのコンテナへ渡すインストーラーです。null は「何もしないインストーラー」に直されます。</summary>
        public IInstaller ParamInstaller
        {
            get => _paramInstaller;
            set => _paramInstaller = value ?? NoopInstaller.Instance;
        }

        public object Param { get; set; }

        /// <summary>
        /// このエントリのシーンが Push に置いていかれたときに、エントリポイントが覚えた
        /// 状態（ボックス化済み）です。Pop でそのシーンに戻って読み直されるときに、
        /// 復元状態として渡し直されます。まだ覚えていない場合（または使い終わった場合）は
        /// null です。
        /// </summary>
        public object CapturedState { get; set; }

        /// <summary>このエントリのシーンが今ロードされている間のハンドルです。ロードされていなければ null です。</summary>
        public ILoadedScene LoadedHandle { get; set; }

        /// <summary>
        /// シーンがロードされている間に、そのシーンのコンテナから解決した
        /// <see cref="SceneEntrypoint"/> です。ロードされていない間は null で、ロードされて
        /// いてもエントリポイントを登録していないシーンでは null です。
        /// </summary>
        public SceneEntrypoint LoadedEntrypoint { get; set; }

        /// <summary>
        /// シーンがロードされている間に、そのシーンのコンテナから解決した、そのシーンの
        /// 画面スタック（Navigation）です。戻る入力のカスケードで使います。ロードされて
        /// いない間は null で、ロードされていても画面ナビゲーターを登録していないシーンでは
        /// null です（そういうシーンに戻る入力は画面側へ回りません）。
        /// </summary>
        public SceneScope.Navigation.IScreenNavigator LoadedScreenNavigator { get; set; }

        public SceneEntry(SceneReference scene, IInstaller paramInstaller, object param)
        {
            if (scene is null)
                throw new ArgumentNullException(nameof(scene));
            Scene = scene;
            ParamInstaller = paramInstaller;
            Param = param;
        }

        sealed class NoopInstaller : IInstaller
        {
            public static readonly NoopInstaller Instance = new();

            public void Install(IContainerBuilder builder) { }
        }
    }
}
