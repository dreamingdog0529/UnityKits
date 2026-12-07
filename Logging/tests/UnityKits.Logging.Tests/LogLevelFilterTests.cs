using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

namespace UnityKits.Logging.Tests
{
    public sealed class LogLevelFilterTests
    {
        [Test]
        public void Default_EnablesAllLevels()
        {
            var filter = new LogLevelFilter();

            Assert.That(filter.MinimumLevel, Is.EqualTo(LogLevel.Trace));
            Assert.That(filter.IsEnabled("Any.Category", LogLevel.Trace), Is.True);
            Assert.That(filter.IsEnabled("Any.Category", LogLevel.Critical), Is.True);
        }

        [Test]
        public void IsEnabled_NoneLevel_IsAlwaysDisabled()
        {
            var filter = new LogLevelFilter(LogLevel.Trace);

            Assert.That(filter.IsEnabled("Any.Category", LogLevel.None), Is.False);
        }

        [Test]
        public void IsEnabled_WhenEffectiveLevelIsNone_DisablesAllLevels()
        {
            var filter = new LogLevelFilter(LogLevel.None);

            Assert.That(filter.IsEnabled("Any.Category", LogLevel.Critical), Is.False);
            Assert.That(filter.IsEnabled("Any.Category", LogLevel.Trace), Is.False);
        }

        [Test]
        public void IsEnabled_NullOrEmptyCategory_FallsBackToGlobalMinimumLevel()
        {
            var filter = new LogLevelFilter(LogLevel.Warning);
            filter.SetCategoryLevel("Example", LogLevel.Trace);

            Assert.That(filter.GetEffectiveMinimumLevel(null), Is.EqualTo(LogLevel.Warning));
            Assert.That(filter.GetEffectiveMinimumLevel(string.Empty), Is.EqualTo(LogLevel.Warning));
            Assert.That(filter.IsEnabled(null, LogLevel.Information), Is.False);
            Assert.That(filter.IsEnabled(string.Empty, LogLevel.Warning), Is.True);
        }

        [Test]
        public void MinimumLevelAndCategoryOverrides_MutateState()
        {
            var filter = new LogLevelFilter { MinimumLevel = LogLevel.Warning };
            filter.SetCategoryLevel("Example.Audio", LogLevel.Debug);
            filter.SetCategoryLevel("Example.Input", LogLevel.Error);

            Assert.That(filter.MinimumLevel, Is.EqualTo(LogLevel.Warning));
            Assert.That(filter.GetEffectiveMinimumLevel("Example.Audio.Service"), Is.EqualTo(LogLevel.Debug));
            Assert.That(filter.GetEffectiveMinimumLevel("Example.Input.Service"), Is.EqualTo(LogLevel.Error));

            var overrides = filter.GetCategoryLevels();
            Assert.That(overrides.Count, Is.EqualTo(2));
            Assert.That(overrides["Example.Audio"], Is.EqualTo(LogLevel.Debug));
            Assert.That(overrides["Example.Input"], Is.EqualTo(LogLevel.Error));
        }

        [Test]
        public void SetCategoryLevel_LongestPrefixWins()
        {
            var filter = new LogLevelFilter(LogLevel.Trace);
            filter.SetCategoryLevel("Example", LogLevel.Error);
            filter.SetCategoryLevel("Example.Audio", LogLevel.Debug);

            Assert.That(filter.GetEffectiveMinimumLevel("Example.Audio.AudioService"), Is.EqualTo(LogLevel.Debug));
            Assert.That(filter.GetEffectiveMinimumLevel("Example.Input.InputService"), Is.EqualTo(LogLevel.Error));
            Assert.That(filter.GetEffectiveMinimumLevel("Other.Category"), Is.EqualTo(LogLevel.Trace));
        }

        [Test]
        public void SetAndRemoveCategoryLevel_NullOrWhiteSpacePrefix_Throws()
        {
            var filter = new LogLevelFilter();

            Assert.That(() => filter.SetCategoryLevel(null!, LogLevel.Error), Throws.TypeOf<ArgumentNullException>());
            Assert.That(
                () => filter.SetCategoryLevel(string.Empty, LogLevel.Error),
                Throws.TypeOf<ArgumentException>()
            );
            Assert.That(() => filter.SetCategoryLevel("   ", LogLevel.Error), Throws.TypeOf<ArgumentException>());

            Assert.That(() => filter.RemoveCategoryLevel(null!), Throws.TypeOf<ArgumentNullException>());
            Assert.That(() => filter.RemoveCategoryLevel(string.Empty), Throws.TypeOf<ArgumentException>());
            Assert.That(() => filter.RemoveCategoryLevel("   "), Throws.TypeOf<ArgumentException>());
        }

        [Test]
        public void RemoveAndClearCategoryLevels_RestoreGlobalLevel()
        {
            var filter = new LogLevelFilter(LogLevel.Trace);
            filter.SetCategoryLevel("Example.Audio", LogLevel.Error);
            filter.SetCategoryLevel("Example.Input", LogLevel.Warning);

            Assert.That(filter.RemoveCategoryLevel("Example.Audio"), Is.True);
            Assert.That(filter.RemoveCategoryLevel("Example.Audio"), Is.False);
            Assert.That(filter.GetEffectiveMinimumLevel("Example.Audio.Service"), Is.EqualTo(LogLevel.Trace));

            filter.ClearCategoryLevels();
            Assert.That(filter.GetCategoryLevels(), Is.Empty);
            Assert.That(filter.GetEffectiveMinimumLevel("Example.Input.Service"), Is.EqualTo(LogLevel.Trace));
        }

        [Test]
        public void Events_FireOnGlobalAndCategoryMutations_AndAllowReentrancy()
        {
            var filter = new LogLevelFilter(LogLevel.Trace);
            var changedCount = 0;
            var observedLevels = new List<LogLevel>();
            filter.Changed += () => changedCount++;
            filter.MinimumLevelChanged += level =>
            {
                Assert.That(filter.MinimumLevel, Is.EqualTo(level));
                observedLevels.Add(level);
            };

            filter.MinimumLevel = LogLevel.Trace;
            filter.MinimumLevel = LogLevel.Warning;
            filter.SetCategoryLevel("Example.Audio", LogLevel.Error);
            filter.SetCategoryLevel("Example.Audio", LogLevel.Error);
            filter.RemoveCategoryLevel("Example.Missing");
            filter.RemoveCategoryLevel("Example.Audio");
            filter.SetCategoryLevel("Example.Input", LogLevel.Debug);
            filter.ClearCategoryLevels();
            filter.ClearCategoryLevels();

            Assert.That(changedCount, Is.EqualTo(5));
            Assert.That(observedLevels, Is.EqualTo(new[] { LogLevel.Warning }));
        }

        [Test]
        public void PushMinimumLevel_RestoresPreviousOnDispose_AndIsIdempotent()
        {
            var filter = new LogLevelFilter(LogLevel.Information);

            var scope = filter.PushMinimumLevel(LogLevel.Debug);
            Assert.That(filter.MinimumLevel, Is.EqualTo(LogLevel.Debug));

            scope.Dispose();
            Assert.That(filter.MinimumLevel, Is.EqualTo(LogLevel.Information));

            filter.MinimumLevel = LogLevel.Error;
            scope.Dispose();
            Assert.That(filter.MinimumLevel, Is.EqualTo(LogLevel.Error));
        }

        [Test]
        public void PushCategoryLevel_RestoresOrRemovesOverrideOnDispose()
        {
            var filter = new LogLevelFilter(LogLevel.Information);

            using (filter.PushCategoryLevel("Example.Audio", LogLevel.Trace))
            {
                Assert.That(filter.GetEffectiveMinimumLevel("Example.Audio.Service"), Is.EqualTo(LogLevel.Trace));

                using (filter.PushCategoryLevel("Example.Audio", LogLevel.Error))
                {
                    Assert.That(filter.GetEffectiveMinimumLevel("Example.Audio.Service"), Is.EqualTo(LogLevel.Error));
                }

                Assert.That(filter.GetEffectiveMinimumLevel("Example.Audio.Service"), Is.EqualTo(LogLevel.Trace));
            }

            Assert.That(filter.GetCategoryLevels(), Is.Empty);
            Assert.That(filter.GetEffectiveMinimumLevel("Example.Audio.Service"), Is.EqualTo(LogLevel.Information));
        }
    }
}
