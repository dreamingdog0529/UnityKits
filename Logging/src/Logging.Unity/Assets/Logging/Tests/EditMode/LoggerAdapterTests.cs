#nullable enable
using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityKits.Logging.Adapters;

namespace UnityKits.Logging.Tests
{
    public sealed class LoggerAdapterTests
    {
        [Test]
        public void PlayerDataAdapter_MapsLevelsAndException()
        {
            var capture = new CaptureLogger();
            var adapter = new PlayerDataLoggerAdapter(capture);

            adapter.Info("one");
            adapter.Warning("two");
            adapter.Error("three");
            adapter.LogException(new InvalidOperationException("boom"));

            Assert.That(capture.Entries.Count, Is.EqualTo(4));
            Assert.That(capture.Entries[0].Level, Is.EqualTo(LogLevel.Information));
            Assert.That(capture.Entries[0].Message, Is.EqualTo("one"));
            Assert.That(capture.Entries[1].Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(capture.Entries[2].Level, Is.EqualTo(LogLevel.Error));
            Assert.That(capture.Entries[3].Level, Is.EqualTo(LogLevel.Error));
            Assert.That(capture.Entries[3].Exception, Is.TypeOf<InvalidOperationException>());
        }

        [Test]
        public void SceneScopeAdapter_MapsLevels()
        {
            var capture = new CaptureLogger();
            var adapter = new SceneScopeLoggerAdapter(capture);

            adapter.Info("one");
            adapter.Error("two");

            Assert.That(capture.Entries.Count, Is.EqualTo(2));
            Assert.That(capture.Entries[0].Level, Is.EqualTo(LogLevel.Information));
            Assert.That(capture.Entries[1].Level, Is.EqualTo(LogLevel.Error));
        }

        [Test]
        public void MovementAdapter_MapsLevels()
        {
            var capture = new CaptureLogger();
            var adapter = new MovementLoggerAdapter(capture);

            adapter.Warning("one");
            adapter.LogException(new InvalidOperationException("boom"));

            Assert.That(capture.Entries.Count, Is.EqualTo(2));
            Assert.That(capture.Entries[0].Level, Is.EqualTo(LogLevel.Warning));
            Assert.That(capture.Entries[1].Level, Is.EqualTo(LogLevel.Error));
            Assert.That(capture.Entries[1].Exception, Is.TypeOf<InvalidOperationException>());
        }

        [Test]
        public void GraphicsAdapter_MapsLevels()
        {
            var capture = new CaptureLogger();
            var adapter = new GraphicsLoggerAdapter(capture);

            adapter.Info("one");
            adapter.Error("two");

            Assert.That(capture.Entries.Count, Is.EqualTo(2));
            Assert.That(capture.Entries[0].Level, Is.EqualTo(LogLevel.Information));
            Assert.That(capture.Entries[1].Level, Is.EqualTo(LogLevel.Error));
        }

        [Test]
        public void RefinedUguiAdapter_Create_UsesTheHolderTypeNameAsCategory()
        {
            var factory = new CaptureLoggerFactory();
            var adapter = RefinedUguiLoggerAdapter.Create(factory);

            Assert.That(factory.CategoryName, Is.EqualTo(typeof(RefinedUGUI.RefinedUguiLog).FullName));
            Assert.That(adapter, Is.Not.Null);
        }

        [Test]
        public void DebugContractsAdapter_MapsLevels()
        {
            var capture = new CaptureLogger();
            var adapter = new DebugContractsLoggerAdapter(capture);

            adapter.Error("one");

            Assert.That(capture.Entries.Count, Is.EqualTo(1));
            Assert.That(capture.Entries[0].Level, Is.EqualTo(LogLevel.Error));
            Assert.That(capture.Entries[0].Message, Is.EqualTo("one"));
        }

        [Test]
        public void TimeAdapter_Create_UsesTheHolderTypeNameAsCategory()
        {
            var factory = new CaptureLoggerFactory();
            var adapter = TimeLoggerAdapter.Create(factory);

            Assert.That(factory.CategoryName, Is.EqualTo(typeof(UnityKits.Time.TimeLog).FullName));
            Assert.That(adapter, Is.Not.Null);
        }

        private sealed class CaptureLoggerFactory : ILoggerFactory
        {
            public string? CategoryName { get; private set; }

            public ILogger CreateLogger(string categoryName)
            {
                CategoryName = categoryName;
                return new CaptureLogger();
            }

            public void AddProvider(ILoggerProvider provider) { }

            public void Dispose() { }
        }

        private sealed class CaptureLogger : ILogger
        {
            public readonly List<(LogLevel Level, string Message, Exception? Exception)> Entries = new();

            public IDisposable BeginScope<TState>(TState state)
                where TState : notnull => NullScope.Instance;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Entries.Add((logLevel, formatter(state, exception), exception));

            private sealed class NullScope : IDisposable
            {
                public static readonly NullScope Instance = new();

                public void Dispose() { }
            }
        }
    }
}
