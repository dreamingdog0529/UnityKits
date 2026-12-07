using System;
using UnityKits.Firebase.Crashlytics.Unity;
using VContainer;
#if UNITYKITS_FIREBASECRASHLYTICS_FIREBASE
using UnityKits.Firebase.Core;
using UnityKits.Firebase.Crashlytics.Firebase;
using VContainer.Unity;
#endif

namespace UnityKits.Firebase.Crashlytics.VContainer
{
    public static class CrashlyticsContainerExtensions
    {
        public static IContainerBuilder RegisterFirebaseCrashlytics(
            this IContainerBuilder builder,
            Action<CrashlyticsOptions>? configure = null
        )
        {
            if (builder is null)
                throw new ArgumentNullException(nameof(builder));

            var options = new CrashlyticsOptions();
            configure?.Invoke(options);

#if UNITYKITS_FIREBASECRASHLYTICS_FIREBASE
            if (options.Enabled)
            {
                var bufferCapacity = options.BufferCapacity;
                var reportUncaught = options.ReportUncaughtExceptionsAsFatal;

                builder
                    .Register(_ => new BufferedCrashReporter(bufferCapacity), Lifetime.Singleton)
                    .AsSelf()
                    .As<ICrashReporter>();
                builder
                    .Register(
                        resolver => new FirebaseCrashlyticsBackend(
                            resolver.Resolve<IFirebaseCoreInitializer>(),
                            reportUncaught
                        ),
                        Lifetime.Singleton
                    )
                    .As<ICrashlyticsBackend>();
                builder.Register<CrashlyticsCoordinator>(Lifetime.Singleton).AsSelf();
                builder.RegisterEntryPoint<FirebaseCrashlyticsEntryPoint>();
                return builder;
            }
#endif

            if (options.LogToConsoleWhenDisabled)
                builder.Register<DebugCrashReporter>(Lifetime.Singleton).As<ICrashReporter>();
            else
                builder.RegisterInstance<ICrashReporter>(NullCrashReporter.Instance);

            return builder;
        }
    }
}
