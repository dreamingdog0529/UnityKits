using UnityKits.SceneScope.TestFixtures;
using VContainer;
using VContainer.Unity;

namespace UnityKits.SceneScope
{
    public class TestLifetimeScope : SceneLifetimeScope<TestSceneEntrypoint>
    {
        protected override void ConfigureScene(IContainerBuilder builder)
        {
            builder.RegisterEntryPoint<TestEntryPoint>();
        }
    }
}
