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
        public void DefaultRegistration_InEditor_ResolvesDebugReporterWithConfiguredFlags()
        {
            var builder = new ContainerBuilder();
            var returned = builder.RegisterFirebaseCrashlytics(options =>
            {
                options.CollectionEnabled = false;
                options.ReportUncaughtExceptionsAsFatal = true;
            });
            using var container = builder.Build();

            var reporter = container.Resolve<ICrashReporter>();
            Assert.That(returned, Is.SameAs(builder));
            Assert.That(reporter, Is.TypeOf<DebugCrashReporter>());
            Assert.That(reporter.CollectionEnabled, Is.False);
            Assert.That(reporter.ReportUncaughtExceptionsAsFatal, Is.True);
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
                options.CollectionEnabled = false;
                options.ReportUncaughtExceptionsAsFatal = true;
            });
            using var container = builder.Build();

            var reporter = container.Resolve<ICrashReporter>();
            var buffered = container.Resolve<BufferedCrashReporter>();
            var coordinator = container.Resolve<CrashlyticsCoordinator>();

            Assert.That(reporter, Is.SameAs(buffered));
            Assert.That(coordinator.BufferedReporter, Is.SameAs(buffered));
            Assert.That(buffered.BufferCapacity, Is.EqualTo(256));
            Assert.That(buffered.CollectionEnabled, Is.False);
            Assert.That(buffered.ReportUncaughtExceptionsAsFatal, Is.True);
        }
#endif
    }
}
#endif
