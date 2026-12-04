using System;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using R3;
using UnityKits.Logging;

namespace UnityKits.Logging.Tests
{
    public sealed class LogLevelFilterTests
    {
        [Test]
        public void Default_EnablesAllLevels()
        {
            using var filter = new LogLevelFilter();

            Assert.That(filter.MinimumLevel, Is.EqualTo(LogLevel.Trace));
            Assert.That(filter.IsEnabled("Any.Category", LogLevel.Trace), Is.True);
            Assert.That(filter.IsEnabled("Any.Category", LogLevel.Critical), Is.True);
        }

        [Test]
        public void IsEnabled_NoneLevel_IsAlwaysDisabled()
        {
            using var filter = new LogLevelFilter(LogLevel.Trace);

            Assert.That(filter.IsEnabled("Any.Category", LogLevel.None), Is.False);
        }

        [Test]
        public void IsEnabled_WhenEffectiveLevelIsNone_DisablesAllLevels()
        {
            using var filter = new LogLevelFilter(LogLevel.None);

            Assert.That(filter.IsEnabled("Any.Category", LogLevel.Critical), Is.False);
            Assert.That(filter.IsEnabled("Any.Category", LogLevel.Trace), Is.False);
        }

        [Test]
        public void IsEnabled_NullOrEmptyCategory_FallsBackToGlobalMinimumLevel()
        {
            using var filter = new LogLevelFilter(LogLevel.Warning);
            filter.SetCategoryLevel("Example", LogLevel.Trace);

            Assert.That(filter.GetEffectiveMinimumLevel(null), Is.EqualTo(LogLevel.Warning));
            Assert.That(filter.GetEffectiveMinimumLevel(string.Empty), Is.EqualTo(LogLevel.Warning));
            Assert.That(filter.IsEnabled(null, LogLevel.Information), Is.False);
            Assert.That(filter.IsEnabled(string.Empty, LogLevel.Warning), Is.True);
        }

        [Test]
        public void MinimumLevel_Setter_ChangesFilteringImmediately()
        {
            using var filter = new LogLevelFilter();

            filter.MinimumLevel = LogLevel.Warning;

            Assert.That(filter.MinimumLevel, Is.EqualTo(LogLevel.Warning));
            Assert.That(filter.IsEnabled("Any.Category", LogLevel.Information), Is.False);
            Assert.That(filter.IsEnabled("Any.Category", LogLevel.Warning), Is.True);
            Assert.That(filter.IsEnabled("Any.Category", LogLevel.Error), Is.True);
        }

        [Test]
        public void SetCategoryLevel_AppliesToPrefixMatchesOnly()
        {
            using var filter = new LogLevelFilter(LogLevel.Trace);
            filter.SetCategoryLevel("Example.Audio", LogLevel.Error);

            Assert.That(filter.IsEnabled("Example.Audio.AudioService", LogLevel.Warning), Is.False);
            Assert.That(filter.IsEnabled("Example.Audio.AudioService", LogLevel.Error), Is.True);
            Assert.That(filter.IsEnabled("Example.Input.InputService", LogLevel.Trace), Is.True);
        }

        [Test]
        public void SetCategoryLevel_LongestPrefixWins()
        {
            using var filter = new LogLevelFilter(LogLevel.Trace);
            filter.SetCategoryLevel("Example", LogLevel.Error);
            filter.SetCategoryLevel("Example.Audio", LogLevel.Debug);

            Assert.That(filter.GetEffectiveMinimumLevel("Example.Audio.AudioService"), Is.EqualTo(LogLevel.Debug));
            Assert.That(filter.GetEffectiveMinimumLevel("Example.Input.InputService"), Is.EqualTo(LogLevel.Error));
            Assert.That(filter.GetEffectiveMinimumLevel("Other.Category"), Is.EqualTo(LogLevel.Trace));
        }

        [Test]
        public void SetCategoryLevel_NullOrWhiteSpacePrefix_ThrowsArgumentException()
        {
            using var filter = new LogLevelFilter();

            Assert.That(() => filter.SetCategoryLevel(null, LogLevel.Error), Throws.InstanceOf<ArgumentException>());
            Assert.That(() => filter.SetCategoryLevel(string.Empty, LogLevel.Error), Throws.TypeOf<ArgumentException>());
            Assert.That(() => filter.SetCategoryLevel("   ", LogLevel.Error), Throws.TypeOf<ArgumentException>());
        }

        [Test]
        public void RemoveCategoryLevel_RemovesExistingOverrideAndReturnsResult()
        {
            using var filter = new LogLevelFilter(LogLevel.Trace);
            filter.SetCategoryLevel("Example.Audio", LogLevel.Error);

            Assert.That(filter.RemoveCategoryLevel("Example.Audio"), Is.True);
            Assert.That(filter.RemoveCategoryLevel("Example.Audio"), Is.False);
            Assert.That(filter.GetEffectiveMinimumLevel("Example.Audio.AudioService"), Is.EqualTo(LogLevel.Trace));
        }

        [Test]
        public void RemoveCategoryLevel_NullOrWhiteSpacePrefix_ThrowsArgumentException()
        {
            using var filter = new LogLevelFilter();

            Assert.That(() => filter.RemoveCategoryLevel(null), Throws.InstanceOf<ArgumentException>());
            Assert.That(() => filter.RemoveCategoryLevel(string.Empty), Throws.TypeOf<ArgumentException>());
            Assert.That(() => filter.RemoveCategoryLevel("   "), Throws.TypeOf<ArgumentException>());
        }

        [Test]
        public void ClearCategoryLevels_RemovesAllOverrides()
        {
            using var filter = new LogLevelFilter(LogLevel.Trace);
            filter.SetCategoryLevel("Example.Audio", LogLevel.Error);
            filter.SetCategoryLevel("Example.Input", LogLevel.Warning);

            filter.ClearCategoryLevels();

            Assert.That(filter.GetEffectiveMinimumLevel("Example.Audio.AudioService"), Is.EqualTo(LogLevel.Trace));
            Assert.That(filter.GetEffectiveMinimumLevel("Example.Input.InputService"), Is.EqualTo(LogLevel.Trace));
        }

        [Test]
        public void Changed_FiresOnGlobalAndCategoryMutations()
        {
            using var filter = new LogLevelFilter(LogLevel.Trace);
            var notifications = 0;
            using var subscription = filter.Changed.Subscribe(_ => notifications++);

            filter.MinimumLevel = LogLevel.Trace;
            filter.MinimumLevel = LogLevel.Warning;
            filter.SetCategoryLevel("Example.Audio", LogLevel.Error);
            filter.SetCategoryLevel("Example.Audio", LogLevel.Error);
            filter.RemoveCategoryLevel("Example.Missing");
            filter.RemoveCategoryLevel("Example.Audio");
            filter.SetCategoryLevel("Example.Input", LogLevel.Debug);
            filter.ClearCategoryLevels();
            filter.ClearCategoryLevels();

            Assert.That(notifications, Is.EqualTo(5));
        }

        [Test]
        public void Changed_AllowsReadingFilterInsideCallback()
        {
            using var filter = new LogLevelFilter(LogLevel.Trace);
            var observed = LogLevel.Trace;
            using var subscription = filter.Changed.Subscribe(_ => observed = filter.MinimumLevel);

            filter.MinimumLevel = LogLevel.Error;

            Assert.That(observed, Is.EqualTo(LogLevel.Error));
        }

        [Test]
        public void Dispose_SuppressesFurtherChangedNotifications()
        {
            var filter = new LogLevelFilter(LogLevel.Trace);
            var notifications = 0;
            using var subscription = filter.Changed.Subscribe(_ => notifications++);

            filter.MinimumLevel = LogLevel.Warning;
            filter.Dispose();
            filter.MinimumLevel = LogLevel.Error;
            filter.SetCategoryLevel("Example", LogLevel.Critical);

            Assert.That(notifications, Is.EqualTo(1));
        }
    }
}
