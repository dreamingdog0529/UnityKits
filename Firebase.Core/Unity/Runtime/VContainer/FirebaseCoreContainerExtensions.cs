using System;
using Microsoft.Extensions.Logging;
using VContainer;

namespace UnityKits.Firebase.Core.VContainer
{
    public static class FirebaseCoreContainerExtensions
    {
        public static void RegisterFirebaseCore(this IContainerBuilder builder)
        {
            if (builder == null)
                throw new ArgumentNullException(nameof(builder));

#if UNITYKITS_FIREBASECORE_APP
            builder.Register(resolver => new FirebaseCoreInitializer(resolver.ResolveOrDefault<ILogger<FirebaseCoreInitializer>>()), Lifetime.Singleton).As<IFirebaseCoreInitializer>();
#else
            builder.RegisterInstance<IFirebaseCoreInitializer>(NullFirebaseCoreInitializer.Instance);
#endif
        }

#if UNITYKITS_FIREBASECORE_APP
        public static void RegisterFirebaseCore(this IContainerBuilder builder, global::Firebase.AppOptions options)
        {
            if (builder == null)
                throw new ArgumentNullException(nameof(builder));
            if (options == null)
                throw new ArgumentNullException(nameof(options));

            builder.Register(resolver => new FirebaseCoreInitializer(resolver.ResolveOrDefault<ILogger<FirebaseCoreInitializer>>(), options), Lifetime.Singleton).As<IFirebaseCoreInitializer>();
        }
#endif

        public static void RegisterNullFirebaseCore(this IContainerBuilder builder)
        {
            if (builder == null)
                throw new ArgumentNullException(nameof(builder));

            builder.RegisterInstance<IFirebaseCoreInitializer>(NullFirebaseCoreInitializer.Instance);
        }
    }
}
