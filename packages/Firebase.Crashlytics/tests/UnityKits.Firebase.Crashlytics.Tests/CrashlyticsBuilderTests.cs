using System;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace UnityKits.Firebase.Crashlytics.Tests
{
    public sealed class CrashlyticsBuilderTests
    {
        [Test]
        public void Create_NullBackend_Throws()
        {
            Assert.Throws<ArgumentNullException>(() => CrashlyticsBuilder.Create(null!));
        }

        [Test]
        public void WithBufferCapacity_NonPositive_Throws()
        {
            var builder = CrashlyticsBuilder.Create(new ImmediateBackend(new FakeCrashReporter()));

            Assert.Throws<ArgumentOutOfRangeException>(() => builder.WithBufferCapacity(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => builder.WithBufferCapacity(-10));
        }

        [Test]
        public async Task Build_WithExplicitFlags_AppliesFlagsToTargetOnActivate()
        {
            var fake = new FakeCrashReporter { CollectionEnabled = true, ReportUncaughtExceptionsAsFatal = false };
            using var coordinator = CrashlyticsBuilder
                .Create(new ImmediateBackend(fake))
                .WithBufferCapacity(32)
                .WithCollectionEnabled(false)
                .WithReportUncaughtExceptionsAsFatal(true)
                .Build();

            Assert.That(coordinator.BufferedReporter.BufferCapacity, Is.EqualTo(32));
            Assert.That(coordinator.Reporter.CollectionEnabled, Is.False);
            Assert.That(coordinator.Reporter.ReportUncaughtExceptionsAsFatal, Is.True);

            await coordinator.InitializeAsync();

            Assert.That(fake.CollectionEnabled, Is.False);
            Assert.That(fake.ReportUncaughtExceptionsAsFatal, Is.True);
        }

        [Test]
        public async Task Build_WithoutExplicitFlags_PreservesTargetDefaults()
        {
            var fake = new FakeCrashReporter { CollectionEnabled = false, ReportUncaughtExceptionsAsFatal = true };
            using var coordinator = CrashlyticsBuilder.Create(new ImmediateBackend(fake)).Build();

            await coordinator.InitializeAsync();

            Assert.That(fake.CollectionEnabled, Is.False);
            Assert.That(fake.ReportUncaughtExceptionsAsFatal, Is.True);
        }

        private sealed class ImmediateBackend : ICrashlyticsBackend
        {
            private readonly ICrashReporter? _reporter;

            public ImmediateBackend(ICrashReporter? reporter)
            {
                _reporter = reporter;
            }

            public ValueTask<ICrashReporter?> InitializeAsync(CancellationToken cancellationToken = default)
            {
                return new ValueTask<ICrashReporter?>(_reporter);
            }
        }
    }
}
