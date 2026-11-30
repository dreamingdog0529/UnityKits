using VContainer;
using VContainer.Unity;

namespace SceneScope
{
    /// <summary>
    /// シーンのルートの <see cref="LifetimeScope"/> のために、ライブラリ側で用意した
    /// 基底クラスです。SceneScope のシーンが共通で持つ形をここで決めてしまうので、
    /// Navigator とのつなぎ目をシーンごとに手で用意しなくて済みます。
    ///
    /// - <see cref="Configure"/> は2つのフックに固定してあります。<see cref="RegisterEntrypoint"/>
    ///   （そのシーンの <see cref="SceneEntrypoint"/> で、Navigator が作り終わったコンテナから
    ///   解決して、出入りや状態の保存を動かします）と、<see cref="ConfigureScene"/>
    ///   （そのシーン自身の登録）です。
    /// - Navigator の外でロードされたシーン（エディタで直接再生したシーンなど）を
    ///   <see cref="ISceneNavigator.TryEnterLoadedSceneAsync"/> が取り込むとき、探すのは
    ///   （ふつうの <see cref="LifetimeScope"/> ではなく）このスコープを持ったシーンです。
    ///   このスコープがあることが、取り込みを希望する合図になっています。
    ///
    /// シーンごとに、ジェネリックでない具体的な派生クラスを作ってください（Unity は
    /// ジェネリックなコンポーネントを GameObject に付けられません）。エントリポイントが
    /// あるシーンは、代わりに <see cref="SceneLifetimeScope{TEntrypoint}"/> を継承すると
    /// エントリポイントを登録してくれます。ないシーンはこのクラスを直接継承して、
    /// <see cref="ConfigureScene"/> だけを上書きしてください。
    /// </summary>
    public abstract class SceneLifetimeScope : LifetimeScope
    {
        protected sealed override void Configure(IContainerBuilder builder)
        {
            RegisterEntrypoint(builder);
            ConfigureScene(builder);
        }

        /// <summary>
        /// このシーンの <see cref="SceneEntrypoint"/> を <see cref="SceneEntrypoint"/> として
        /// 登録して、Navigator が解決して動かせるようにします。既定では何も登録しません
        /// （そのシーンには出入りの呼び出しは行われません）。ジェネリック版の
        /// <see cref="SceneLifetimeScope{TEntrypoint}"/> はこれを上書きして、自分の
        /// エントリポイントの型を登録します。ここを直接上書きするのは、エントリポイントに
        /// ジェネリック版では表せない登録が要るときだけにしてください。
        /// </summary>
        protected virtual void RegisterEntrypoint(IContainerBuilder builder)
        {
        }

        /// <summary>そのシーン自身のサービスを登録します。<see cref="RegisterEntrypoint"/> のあとに呼ばれます。</summary>
        protected virtual void ConfigureScene(IContainerBuilder builder)
        {
        }
    }

    /// <summary>
    /// 型付きの <see cref="SceneLifetimeScope"/> です。<typeparamref name="TEntrypoint"/> を
    /// そのシーンの <see cref="SceneEntrypoint"/> として登録します（シングルトンで、
    /// 自分自身としても解決できます）。おかげで Navigator が出入りや状態の保存を動かせて、
    /// 覚えた状態は Pop でそのシーンに戻ってきたときに渡し直されます。シーン自身の登録は
    /// <see cref="SceneLifetimeScope.ConfigureScene"/> だけが残ります。
    /// </summary>
    public abstract class SceneLifetimeScope<TEntrypoint> : SceneLifetimeScope
        where TEntrypoint : SceneEntrypoint
    {
        protected sealed override void RegisterEntrypoint(IContainerBuilder builder)
        {
            builder.Register<TEntrypoint>(Lifetime.Singleton).As<SceneEntrypoint>().AsSelf();
        }
    }
}
