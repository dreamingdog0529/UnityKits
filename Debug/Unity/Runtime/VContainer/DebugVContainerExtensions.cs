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
            builder.Register<DebugHub>(Lifetime.Singleton);
            return builder;
        }
    }
}
