using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using UnityKits.Navigation.Unity;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Navigation.VContainer
{
    public abstract class SceneLifetimeScope : LifetimeScope, IUnitySceneContent
    {
        private readonly List<Func<IObjectResolver, IAsyncDisposable>> _asyncCleanupResolvers = new();
        private IReadOnlyList<IAsyncDisposable>? _cachedAsyncCleanups;

        protected sealed override void Configure(IContainerBuilder builder)
        {
            _asyncCleanupResolvers.Clear();
            _cachedAsyncCleanups = null;
            RegisterHandler(builder);
            ConfigureScene(builder);
        }

        protected virtual void RegisterHandler(IContainerBuilder builder) { }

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
                {
                    throw new ArgumentException(
                        "The screen template collection cannot contain null elements.",
                        nameof(templates)
                    );
                }

                registrations.Add(ScreenRegistrationVContainerExtensions.FromScope(template, this));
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
                {
                    throw new ArgumentException(
                        "The screen registration collection cannot contain null elements.",
                        nameof(registrations)
                    );
                }

                list.Add(registration);
            }

            builder
                .Register(
                    resolver => new ScreenNavigator(list, resolver.ResolveOrDefault<ILogger<ScreenNavigator>>()),
                    Lifetime.Singleton
                )
                .As<IScreenNavigator>()
                .AsSelf();
            builder.Register(
                resolver => new AttachedScreenNavigator(resolver.Resolve<ScreenNavigator>()),
                Lifetime.Singleton
            );
        }

        protected void RegisterScreenNavigator(
            IContainerBuilder builder,
            Func<IObjectResolver, IScreenNavigator> factory
        )
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));
            if (factory is null)
                throw new ArgumentNullException(nameof(factory));

            builder.Register(factory, Lifetime.Singleton);
            builder.Register(
                resolver => new AttachedScreenNavigator(resolver.Resolve<IScreenNavigator>()),
                Lifetime.Singleton
            );
        }

        protected void RegisterAsyncCleanup<T>(IContainerBuilder builder)
            where T : IAsyncDisposable
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));

            _asyncCleanupResolvers.Add(resolver => resolver.Resolve<T>());
        }

        protected void RegisterAsyncCleanup(IContainerBuilder builder, Func<IObjectResolver, IAsyncDisposable> factory)
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));
            if (factory is null)
                throw new ArgumentNullException(nameof(factory));

            _asyncCleanupResolvers.Add(factory);
        }

        public SceneHandler? Handler => Container is not null ? Container.ResolveOrDefault<SceneHandler>() : null;

        public IScreenNavigator? ScreenNavigator =>
            Container is not null ? Container.ResolveOrDefault<AttachedScreenNavigator>()?.Navigator : null;

        public IReadOnlyList<IAsyncDisposable> AsyncCleanups
        {
            get
            {
                if (Container is null)
                    return Array.Empty<IAsyncDisposable>();

                return _cachedAsyncCleanups ??= ResolveAsyncCleanups(Container);
            }
        }

        internal IReadOnlyList<IAsyncDisposable> ResolveAsyncCleanups(IObjectResolver resolver)
        {
            if (_asyncCleanupResolvers.Count == 0)
                return Array.Empty<IAsyncDisposable>();

            var cleanups = new List<IAsyncDisposable>(_asyncCleanupResolvers.Count);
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

    public abstract class SceneLifetimeScope<THandler> : SceneLifetimeScope
        where THandler : SceneHandler
    {
        protected sealed override void RegisterHandler(IContainerBuilder builder)
        {
            builder.Register<THandler>(Lifetime.Singleton).As<SceneHandler>().AsSelf();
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
