using System;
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
            builder.Register<FirebaseCoreInitializer>(Lifetime.Singleton).As<IFirebaseCoreInitializer>();
#else
            builder.Register<NullFirebaseCoreInitializer>(Lifetime.Singleton).As<IFirebaseCoreInitializer>();
#endif
        }

        public static void RegisterNullFirebaseCore(this IContainerBuilder builder)
        {
            if (builder == null)
                throw new ArgumentNullException(nameof(builder));

            builder.Register<NullFirebaseCoreInitializer>(Lifetime.Singleton).As<IFirebaseCoreInitializer>();
        }
    }
}
