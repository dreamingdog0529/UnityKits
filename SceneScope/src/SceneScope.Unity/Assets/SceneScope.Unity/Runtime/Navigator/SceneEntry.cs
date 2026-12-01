using System;
using VContainer;
using VContainer.Unity;

namespace SceneScope
{
    /// <summary>
    /// スタック上のエントリ1つ分です。シーンの情報とパラメータインストーラーは常に持ちます。
    /// それに加えて、このエントリのシーンが今ロードされている間は <see cref="LoadedHandle"/> が
    /// null でなくなります（アクティブに表示されている場合や、<see cref="PushBehavior.Stack"/> の
    /// 方針や Pop 時の状態保持で、一番上の下に重なったり保持されたりしている場合）。
    /// <see cref="PushBehavior.Replace"/> のレイヤーでは、一番上以外のエントリの
    /// <see cref="LoadedHandle"/> は常に null です（作り直し方式で、情報だけを残します）。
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
        /// 「Push でアンロードするレイヤー」で、このエントリのシーンが Push に置いていかれた
        /// ときに、エントリポイントが覚えた状態（ボックス化済み）です。Pop でそのシーンに
        /// 戻って読み直されるときに、復元状態として渡し直されます。まだ覚えていない場合
        /// （または使い終わった場合）は null です。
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
