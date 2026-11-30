using SceneScope.TestFixtures;
using VContainer;
using VContainer.Unity;

namespace SceneScope
{
    /// <summary>
    /// PlayMode のテストシーンがどれも持っているスコープです。ライブラリの
    /// <see cref="SceneLifetimeScope{TEntrypoint}"/> を継承しているので、テストでライブラリ
    /// 提供のシーン用スコープの土台そのものを使えます
    /// （<see cref="ISceneNavigator.TryEnterLoadedSceneAsync"/> での取り込みも含みます）。
    /// 土台が <see cref="TestSceneEntrypoint"/> をそのシーンの <see cref="SceneEntrypoint"/>
    /// として登録するので、ここに残るのはテスト専用の <see cref="TestEntryPoint"/> の
    /// 登録だけです。
    /// </summary>
    public class TestLifetimeScope : SceneLifetimeScope<TestSceneEntrypoint>
    {
        protected override void ConfigureScene(IContainerBuilder builder)
        {
            builder.RegisterEntryPoint<TestEntryPoint>();
        }
    }
}
