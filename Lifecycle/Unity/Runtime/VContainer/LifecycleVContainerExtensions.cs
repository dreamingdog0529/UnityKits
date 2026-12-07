using System;
using System.Collections.Generic;
using UnityKits.Lifecycle.Unity;
using VContainer;

namespace UnityKits.Lifecycle.VContainer
{
    public static class LifecycleVContainerExtensions
    {
        public static LifecycleRegistrationBuilder RegisterLifecycle(this IContainerBuilder builder)
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            var options = new LifecycleRegistrationOptions();

            builder
                .Register(
                    _ =>
                    {
                        var lifecycle = new AppLifecycle();
                        options.ApplyConfiguration(lifecycle);
                        return lifecycle;
                    },
                    Lifetime.Singleton
                )
                .AsSelf()
                .As<IAppLifecycle>();
            builder.Register(
                resolver => new UnityAppLifecycleBridge(resolver.Resolve<AppLifecycle>()),
                Lifetime.Singleton
            );
            builder.RegisterBuildCallback(resolver => resolver.Resolve<UnityAppLifecycleBridge>());

            return new LifecycleRegistrationBuilder(options);
        }
    }

    public sealed class LifecycleRegistrationBuilder
    {
        private readonly LifecycleRegistrationOptions _options;

        internal LifecycleRegistrationBuilder(LifecycleRegistrationOptions options)
        {
            _options = options;
        }

        public LifecycleRegistrationBuilder Configure(Action<AppLifecycle> configure)
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            _options.AddConfigure(configure);
            return this;
        }
    }

    internal sealed class LifecycleRegistrationOptions
    {
        private List<Action<AppLifecycle>>? _configurers;

        public void AddConfigure(Action<AppLifecycle> configure)
        {
            _configurers ??= new List<Action<AppLifecycle>>(2);
            _configurers.Add(configure);
        }

        public void ApplyConfiguration(AppLifecycle lifecycle)
        {
            if (_configurers is null)
            {
                return;
            }

            for (var i = 0; i < _configurers.Count; i++)
            {
                _configurers[i](lifecycle);
            }
        }
    }
}
