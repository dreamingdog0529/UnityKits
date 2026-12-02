using VContainer;
using VContainer.Unity;

namespace SceneScope
{
    public abstract class SceneLifetimeScope : LifetimeScope
    {
        protected sealed override void Configure(IContainerBuilder builder)
        {
            RegisterEntrypoint(builder);
            ConfigureScene(builder);
        }

        protected virtual void RegisterEntrypoint(IContainerBuilder builder) { }

        protected virtual void ConfigureScene(IContainerBuilder builder) { }

        internal SceneEntrypoint Entrypoint => Container?.ResolveOrDefault<SceneEntrypoint>();

        internal SceneScope.Navigation.IScreenNavigator ScreenNavigator => Container?.ResolveOrDefault<SceneScope.Navigation.IScreenNavigator>();
    }

    public abstract class SceneLifetimeScope<TEntrypoint> : SceneLifetimeScope
        where TEntrypoint : SceneEntrypoint
    {
        protected sealed override void RegisterEntrypoint(IContainerBuilder builder)
        {
            builder.Register<TEntrypoint>(Lifetime.Singleton).As<SceneEntrypoint>().AsSelf();
        }
    }
}
