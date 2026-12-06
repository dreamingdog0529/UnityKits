using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Microsoft.Extensions.Logging;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Navigation
{
    public abstract class SceneLifetimeScope : LifetimeScope
    {
        private readonly List<Func<IObjectResolver, IUniTaskAsyncDisposable>> _asyncCleanupResolvers = new();

        protected sealed override void Configure(IContainerBuilder builder)
        {
            _asyncCleanupResolvers.Clear();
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

                registrations.Add(ScreenRegistration.FromScope(template, this));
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

        protected void RegisterAsyncCleanup<T>(IContainerBuilder builder)
            where T : IUniTaskAsyncDisposable
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));

            _asyncCleanupResolvers.Add(resolver => resolver.Resolve<T>());
        }

        protected void RegisterAsyncCleanup(IContainerBuilder builder, Func<IObjectResolver, IUniTaskAsyncDisposable> factory)
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));
            if (factory is null)
                throw new ArgumentNullException(nameof(factory));

            _asyncCleanupResolvers.Add(factory);
        }

        internal SceneEntrypoint? Entrypoint => Container is not null ? Container.ResolveOrDefault<SceneEntrypoint>() : null;

        internal IScreenNavigator? AttachedScreenNavigator => Container is not null ? Container.ResolveOrDefault<AttachedScreenNavigator>()?.Navigator : null;

        internal IReadOnlyList<IUniTaskAsyncDisposable> AsyncCleanups => Container is not null ? ResolveAsyncCleanups(Container) : Array.Empty<IUniTaskAsyncDisposable>();

        internal IReadOnlyList<IUniTaskAsyncDisposable> ResolveAsyncCleanups(IObjectResolver resolver)
        {
            if (_asyncCleanupResolvers.Count == 0)
                return Array.Empty<IUniTaskAsyncDisposable>();

            var cleanups = new List<IUniTaskAsyncDisposable>(_asyncCleanupResolvers.Count);
            for (var i = 0; i < _asyncCleanupResolvers.Count; i++)
            {
                var cleanup = _asyncCleanupResolvers[i](resolver);
                if (cleanup is not null)
                {
                    cleanups.Add(cleanup);
                }
            }

            return cleanups;
        }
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
