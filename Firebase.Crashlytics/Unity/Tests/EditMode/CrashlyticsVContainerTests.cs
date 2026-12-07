#if UNITYKITS_FIREBASECRASHLYTICS_VCONTAINER
using System;
using NUnit.Framework;
using UnityKits.Firebase.Crashlytics.VContainer;
using VContainer;
#if UNITYKITS_FIREBASECRASHLYTICS_FIREBASE
using UnityKits.Firebase.Core.VContainer;
#endif

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class CrashlyticsVContainerTests
    {
        [Test]
        public void RegisterFirebaseCrashlytics_NullBuilder_Throws()
        {
            IContainerBuilder builder = null!;

            Assert.Throws<ArgumentNullException>(() => builder.RegisterFirebaseCrashlytics());
        }

        [Test]
        public void DefaultRegistration_InEditor_ResolvesDebugReporterAndReturnsBuilder()
        {
            var builder = new ContainerBuilder();
            var returned = builder.RegisterFirebaseCrashlytics();
            using var container = builder.Build();

            Assert.That(returned, Is.SameAs(builder));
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

        [Test]
        public void Options_NonPositiveBufferCapacity_Throws()
        {
            var options = new CrashlyticsOptions();

            Assert.Throws<ArgumentOutOfRangeException>(() => options.BufferCapacity = 0);
            Assert.Throws<ArgumentOutOfRangeException>(() => options.BufferCapacity = -5);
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
        public void EnabledWithSdk_ResolvesBufferedReporterAndCoordinator()
        {
            var builder = new ContainerBuilder();
            builder.RegisterFirebaseCore();
            builder.RegisterFirebaseCrashlytics(options =>
            {
                options.Enabled = true;
                options.BufferCapacity = 256;
                options.ReportUncaughtExceptionsAsFatal = true;
            });
            using var container = builder.Build();

            Assert.That(container.Resolve<ICrashReporter>(), Is.TypeOf<BufferedCrashReporter>());
            Assert.That(container.Resolve<CrashlyticsCoordinator>(), Is.Not.Null);
        }
#endif
    }
}
#endif
