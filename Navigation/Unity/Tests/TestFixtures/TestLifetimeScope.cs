using UnityKits.Navigation.TestFixtures;
using UnityKits.Navigation.VContainer;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Navigation
{
    public class TestLifetimeScope : SceneLifetimeScope<TestSceneEntrypoint>
    {
        protected override void ConfigureScene(IContainerBuilder builder)
        {
            builder.RegisterEntryPoint<TestEntryPoint>();
        }
    }
}
