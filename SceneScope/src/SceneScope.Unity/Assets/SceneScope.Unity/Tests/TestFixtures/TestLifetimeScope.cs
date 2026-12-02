using SceneScope.TestFixtures;
using VContainer;
using VContainer.Unity;

namespace SceneScope
{
    public class TestLifetimeScope : SceneLifetimeScope<TestSceneEntrypoint>
    {
        protected override void ConfigureScene(IContainerBuilder builder)
        {
            builder.RegisterEntryPoint<TestEntryPoint>();
        }
    }
}
