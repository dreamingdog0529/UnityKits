using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Navigation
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

        protected void RegisterScreens(IContainerBuilder builder, IEnumerable<ScreenLifetimeScope> templates)
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));
            if (templates is null)
                throw new ArgumentNullException(nameof(templates));

            var registrations = new List<ScreenRegistration>();
            foreach (var template in templates)
            {
                if (template == null)
                    throw new ArgumentException("The screen template collection cannot contain null elements.", nameof(templates));

                registrations.Add(ScreenRegistration.FromScope(template));
            }

            RegisterScreens(builder, registrations);
        }

        protected void RegisterScreens(IContainerBuilder builder, IEnumerable<ScreenRegistration> registrations)
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));
            if (registrations is null)
                throw new ArgumentNullException(nameof(registrations));

            var list = new List<ScreenRegistration>();
            foreach (var registration in registrations)
            {
                if (registration is null)
                    throw new ArgumentException("The screen registration collection cannot contain null elements.", nameof(registrations));

                list.Add(registration);
            }

            builder.Register(resolver => new ScreenNavigator(list, resolver.ResolveOrDefault<ILogger<ScreenNavigator>>()), Lifetime.Singleton).As<IScreenNavigator>().AsSelf();
            builder.Register(resolver => new AttachedScreenNavigator(resolver.Resolve<ScreenNavigator>()), Lifetime.Singleton);
        }

        protected void AttachScreenNavigator(IContainerBuilder builder, Func<IObjectResolver, IScreenNavigator> factory)
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));
            if (factory is null)
                throw new ArgumentNullException(nameof(factory));

            builder.Register(factory, Lifetime.Singleton);
            builder.Register(resolver => new AttachedScreenNavigator(resolver.Resolve<IScreenNavigator>()), Lifetime.Singleton);
        }

        internal SceneEntrypoint? Entrypoint => Container is not null ? Container.ResolveOrDefault<SceneEntrypoint>() : null;

        internal IScreenNavigator? AttachedScreenNavigator => Container is not null ? Container.ResolveOrDefault<AttachedScreenNavigator>()?.Navigator : null;
    }

    public abstract class SceneLifetimeScope<TEntrypoint> : SceneLifetimeScope
        where TEntrypoint : SceneEntrypoint
    {
        protected sealed override void RegisterEntrypoint(IContainerBuilder builder)
        {
            builder.Register<TEntrypoint>(Lifetime.Singleton).As<SceneEntrypoint>().AsSelf();
        }
    }

    internal sealed class AttachedScreenNavigator
    {
        public AttachedScreenNavigator(IScreenNavigator navigator)
        {
            Navigator = navigator ?? throw new ArgumentNullException(nameof(navigator));
        }

        public IScreenNavigator Navigator { get; }
    }
}
