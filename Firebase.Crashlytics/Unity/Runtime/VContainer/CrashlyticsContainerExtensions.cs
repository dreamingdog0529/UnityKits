using System;
using VContainer;
using VContainer.Unity;

namespace UnityKits.Firebase.Crashlytics.VContainer
{
    public static class CrashlyticsContainerExtensions
    {
        public static void RegisterFirebaseCrashlytics(this IContainerBuilder builder, Action<CrashlyticsOptions>? configure = null)
        {
            if (builder == null)
                throw new ArgumentNullException(nameof(builder));

            var options = new CrashlyticsOptions();
            configure?.Invoke(options);

#if UNITYKITS_FIREBASECRASHLYTICS_FIREBASE
            if (options.Enabled)
            {
                builder.Register<SwitchableCrashReporter>(Lifetime.Singleton).AsSelf().As<ICrashReporter>();
                builder.RegisterEntryPoint<FirebaseCrashlyticsInitializer>();
                return;
            }
#endif

            if (options.LogToConsoleWhenDisabled)
                builder.Register<DebugCrashReporter>(Lifetime.Singleton).As<ICrashReporter>();
            else
                builder.RegisterInstance<ICrashReporter>(NullCrashReporter.Instance);
        }
    }
}
