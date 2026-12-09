using System;
using Microsoft.Extensions.Logging;
using UnityKits.Pathfinding.AStar;
using VContainer;

namespace UnityKits.Pathfinding.VContainer
{
    public static class PathfindingVContainerExtensions
    {
        public static PathfindingRegistrationBuilder RegisterPathfinding(
            this IContainerBuilder builder,
            NavigationVolumeAsset? asset = null,
            Lifetime lifetime = Lifetime.Singleton
        )
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            var options = new PathfindingRegistrationOptions(asset);
            builder.Register(resolver => options.CreateWorld(resolver), lifetime).AsSelf().As<IPathfindingWorld>();
            return new PathfindingRegistrationBuilder(options);
        }

        public static RegistrationBuilder RegisterPathfindingHost(this IContainerBuilder builder, PathfindingHost host)
        {
            if (builder is null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (host == null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            var registration = builder.RegisterInstance(host);
            builder.RegisterBuildCallback(resolver => resolver.InjectPathfindingHost(host));
            builder.Register(_ => host.World, Lifetime.Transient).AsSelf().As<IPathfindingWorld>();
            return registration;
        }

        public static void InjectPathfindingHost(this IObjectResolver resolver, PathfindingHost host)
        {
            if (resolver is null)
            {
                throw new ArgumentNullException(nameof(resolver));
            }

            if (host == null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            host.Construct(ResolveLogger(resolver));
        }

        internal static ILogger<PathfindingWorld>? ResolveLogger(IObjectResolver resolver)
        {
            if (resolver is null)
            {
                throw new ArgumentNullException(nameof(resolver));
            }

            if (
                resolver.TryResolve(typeof(ILogger<PathfindingWorld>), out var resolved)
                && resolved is ILogger<PathfindingWorld> typed
            )
            {
                return typed;
            }

            if (resolver.TryResolve(typeof(ILoggerFactory), out var factoryObj) && factoryObj is ILoggerFactory factory)
            {
                return factory.CreateLogger<PathfindingWorld>();
            }

            return null;
        }
    }

    public sealed class PathfindingRegistrationBuilder
    {
        private readonly PathfindingRegistrationOptions _options;

        internal PathfindingRegistrationBuilder(PathfindingRegistrationOptions options)
        {
            _options = options ?? throw new ArgumentNullException(nameof(options));
        }

        public PathfindingRegistrationBuilder WithSettings(PathfindingSettings settings)
        {
            _options.Settings = settings ?? throw new ArgumentNullException(nameof(settings));
            return this;
        }

        public PathfindingRegistrationBuilder ConfigureSettings(Action<PathfindingSettings> configure)
        {
            if (configure is null)
            {
                throw new ArgumentNullException(nameof(configure));
            }

            _options.Settings ??= new PathfindingSettings();
            configure(_options.Settings);
            return this;
        }
    }

    internal sealed class PathfindingRegistrationOptions
    {
        private readonly NavigationVolumeAsset? _asset;

        public PathfindingRegistrationOptions(NavigationVolumeAsset? asset)
        {
            _asset = asset;
        }

        public PathfindingSettings? Settings { get; set; }

        public PathfindingWorld CreateWorld(IObjectResolver resolver)
        {
            if (resolver is null)
            {
                throw new ArgumentNullException(nameof(resolver));
            }

            return PathfindingWorld
                .FromAsset(_asset)
                .WithSettings(Settings)
                .WithLogger(PathfindingVContainerExtensions.ResolveLogger(resolver))
                .Build();
        }
    }
}
