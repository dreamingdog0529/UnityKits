using System;
using VContainer;

namespace UnityKits.Debug.VContainer
{
    public static class DebugVContainerExtensions
    {
        public static IContainerBuilder RegisterDebug(this IContainerBuilder builder)
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));

            builder.Register<DebugSectionRegistry>(Lifetime.Singleton);
            builder.Register<DebugControlRegistry>(Lifetime.Singleton);
            builder.Register(
                r => new DebugHub(r.Resolve<DebugSectionRegistry>(), r.Resolve<DebugControlRegistry>()),
                Lifetime.Singleton
            );
            return builder;
        }
    }
}
