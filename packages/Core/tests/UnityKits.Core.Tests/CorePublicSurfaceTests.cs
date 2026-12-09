using System;
using NUnit.Framework;
using UnityKits.Foundation.Disposables;
using UnityKits.Foundation.Progress;
using UnityKits.Foundation.Threading;
using UnityKits.Lifecycle;
using UnityKits.Logging;
using UnityKits.Pooling;
using UnityKits.Time;

namespace UnityKits.Core.Tests
{
    [TestFixture]
    public sealed class CorePublicSurfaceTests
    {
        private static readonly Type[] _expectedTypes =
        [
            typeof(DisposableScope),
            typeof(DisposableScopeExtensions),
            typeof(CompositeProgress),
            typeof(ReusableCancellationTokenSource),
            typeof(IAppLifecycle),
            typeof(AppLifecycle),
            typeof(ITimeChannelSet),
            typeof(Time<>),
            typeof(TimeChannel),
            typeof(TimeChannelsAttribute),
            typeof(LogBuffer),
            typeof(LogEntry),
            typeof(LogLevelFilter),
            typeof(RollingFileLoggerOptions),
            typeof(UnityKitsLoggingBuilderExtensions),
            typeof(IPoolable),
            typeof(IPooledObjectPolicy<>),
            typeof(ObjectPool),
            typeof(ObjectPool<>),
            typeof(ObjectPoolBuilder<>),
            typeof(PooledHandle<>),
            typeof(PoolStats),
        ];

        [Test]
        public void CoreAssembly_ExposesExactExpectedPublicTypes()
        {
            var exportedTypes = typeof(AppLifecycle).Assembly.GetExportedTypes();

            Assert.That(exportedTypes, Is.EquivalentTo(_expectedTypes));
        }
    }
}
