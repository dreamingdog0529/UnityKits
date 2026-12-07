using System;
using System.Collections;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityKits.AssetLoading;
using UnityKits.Pooling.AssetLoading;
using ILogger = Microsoft.Extensions.Logging.ILogger;

namespace UnityKits.Pooling.Tests
{
    public sealed class AssetPoolPlayModeTests
    {
        private FakeComponentAssetBackend _backend = null!;
        private AssetLoader _loader = null!;

        [SetUp]
        public void SetUp()
        {
            _backend = new FakeComponentAssetBackend { ComponentToAttach = typeof(PoolProbe) };
            _loader = new AssetLoader(_backend);
        }

        [TearDown]
        public void TearDown()
        {
            _loader.Dispose();
        }

        [UnityTest]
        public IEnumerator Dispose_WithOutstandingRental_LogsWarningAndDestroysInstanceOnReturn()
        {
            var created = new List<PoolProbe>();
            var logger = new RecordingLogger();
            var pool = AssetPool
                .Create<PoolProbe>(_loader, "probe")
                .WithPolicyFactory(prefab => new TrackingPolicy(prefab, created))
                .WithLogger(logger)
                .BuildAsync()
                .GetAwaiter()
                .GetResult();

            var handle = pool.Rent();
            var instance = handle.Value;

            Assert.That(created, Is.EqualTo(new[] { instance }));

            pool.Dispose();

            Assert.That(
                logger.Warnings,
                Is.EqualTo(
                    new[]
                    {
                        "AssetPool<PoolProbe> was disposed with 1 instance(s) still rented out. They are destroyed when returned.",
                    }
                )
            );
            Assert.That(_loader.LoadedCount, Is.EqualTo(0));
            Assert.That(instance == null, Is.False);

            handle.Dispose();
            yield return null;

            Assert.That(instance == null, Is.True);
        }

        private sealed class RecordingLogger : ILogger
        {
            public List<string> Warnings { get; } = new();

            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter
            )
            {
                if (logLevel == LogLevel.Warning)
                {
                    Warnings.Add(formatter(state, exception));
                }
            }
        }

        private sealed class TrackingPolicy : IPooledObjectPolicy<PoolProbe>
        {
            private readonly PoolProbe _prefab;
            private readonly List<PoolProbe> _created;

            public TrackingPolicy(PoolProbe prefab, List<PoolProbe> created)
            {
                _prefab = prefab;
                _created = created;
            }

            public PoolProbe Create()
            {
                var instance = UnityEngine.Object.Instantiate(_prefab);
                _created.Add(instance);
                return instance;
            }

            public void OnRent(PoolProbe item) { }

            public void OnReturn(PoolProbe item) { }

            public void OnDestroy(PoolProbe item)
            {
                if (item != null)
                {
                    UnityEngine.Object.Destroy(item.gameObject);
                }
            }
        }
    }
}
