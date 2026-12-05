using System;
using NUnit.Framework;
using UnityKits.Firebase.Core.VContainer;
using UnityKits.Firebase.Crashlytics.VContainer;
using VContainer;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class CrashlyticsContainerExtensionsTests
    {
        [Test]
        public void RegisterFirebaseCrashlytics_NullBuilder_Throws()
        {
            IContainerBuilder builder = null!;

            Assert.Throws<ArgumentNullException>(() => builder.RegisterFirebaseCrashlytics());
        }

        [Test]
        public void DefaultRegistration_InEditor_ResolvesDebugReporter()
        {
            var builder = new ContainerBuilder();
            builder.RegisterFirebaseCrashlytics();
            using var container = builder.Build();

            Assert.That(container.Resolve<ICrashReporter>(), Is.TypeOf<DebugCrashReporter>());
        }

        [Test]
        public void DisabledWithoutConsoleLogging_ResolvesSharedNullInstance()
        {
            var builder = new ContainerBuilder();
            builder.RegisterFirebaseCrashlytics(options =>
            {
                options.Enabled = false;
                options.LogToConsoleWhenDisabled = false;
            });
            using var container = builder.Build();

            Assert.That(container.Resolve<ICrashReporter>(), Is.SameAs(NullCrashReporter.Instance));
        }

#if !UNITYKITS_FIREBASECRASHLYTICS_FIREBASE
        [Test]
        public void EnabledWithoutSdk_FallsBackToDebugReporter()
        {
            var builder = new ContainerBuilder();
            builder.RegisterFirebaseCrashlytics(options => options.Enabled = true);
            using var container = builder.Build();

            Assert.That(container.Resolve<ICrashReporter>(), Is.TypeOf<DebugCrashReporter>());
        }
#endif

#if UNITYKITS_FIREBASECRASHLYTICS_FIREBASE
        [Test]
        public void EnabledWithSdk_ResolvesSwitchableReporter()
        {
            var builder = new ContainerBuilder();
            builder.RegisterFirebaseCore();
            builder.RegisterFirebaseCrashlytics(options => options.Enabled = true);
            using var container = builder.Build();

            Assert.That(container.Resolve<ICrashReporter>(), Is.TypeOf<SwitchableCrashReporter>());
        }
#endif
    }
}
