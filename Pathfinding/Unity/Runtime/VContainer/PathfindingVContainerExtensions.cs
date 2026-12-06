using System;
using Microsoft.Extensions.Logging;
using VContainer;

namespace UnityKits.Pathfinding.VContainer
{
    public static class PathfindingVContainerExtensions
    {
        public static RegistrationBuilder RegisterPathfindingHost(this IContainerBuilder builder, PathfindingHost host)
        {
            if (builder == null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            if (host == null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            var registration = builder.RegisterInstance(host);
            builder.RegisterBuildCallback(resolver => resolver.InjectPathfindingHost(host));
            return registration;
        }

        public static void InjectPathfindingHost(this IObjectResolver resolver, PathfindingHost host)
        {
            if (resolver == null)
            {
                throw new ArgumentNullException(nameof(resolver));
            }

            if (host == null)
            {
                throw new ArgumentNullException(nameof(host));
            }

            host.Construct(ResolveLogger(resolver));
        }

        public static RegistrationBuilder RegisterPathfindingWorld(this IContainerBuilder builder, NavigationVolumeAsset asset, PathfindingSettings settings = null)
        {
            if (builder == null)
            {
                throw new ArgumentNullException(nameof(builder));
            }

            return builder.Register(
                resolver =>
                {
                    var world = new PathfindingWorld(asset, settings);
                    world.Construct(ResolveLogger(resolver));
                    return world;
                },
                Lifetime.Singleton
            );
        }

        private static ILogger<PathfindingWorld> ResolveLogger(IObjectResolver resolver)
        {
            if (resolver.TryResolve(typeof(ILogger<PathfindingWorld>), out var resolved) && resolved is ILogger<PathfindingWorld> typed)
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
}
