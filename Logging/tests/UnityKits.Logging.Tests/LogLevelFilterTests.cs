using System;
using System.Collections.Generic;
using System.Threading.Tasks;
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
        public void SetCategoryLevel_RespectsDotHierarchyBoundaryAndCaseSensitivity()
        {
            var filter = new LogLevelFilter(LogLevel.Warning);
            filter.SetCategoryLevel("Example.Audio", LogLevel.Trace);

            Assert.That(filter.GetEffectiveMinimumLevel("Example.Audio"), Is.EqualTo(LogLevel.Trace));
            Assert.That(filter.GetEffectiveMinimumLevel("Example.Audio.Service"), Is.EqualTo(LogLevel.Trace));
            Assert.That(filter.GetEffectiveMinimumLevel("Example.Audio2"), Is.EqualTo(LogLevel.Warning));
            Assert.That(filter.GetEffectiveMinimumLevel("Example.AudioManager"), Is.EqualTo(LogLevel.Warning));
            Assert.That(filter.GetEffectiveMinimumLevel("example.audio"), Is.EqualTo(LogLevel.Warning));
            Assert.That(filter.GetEffectiveMinimumLevel("example.audio.service"), Is.EqualTo(LogLevel.Warning));

            filter.SetCategoryLevel("Example.Net.", LogLevel.Debug);
            Assert.That(filter.GetEffectiveMinimumLevel("Example.Net.Client"), Is.EqualTo(LogLevel.Debug));
            Assert.That(filter.GetEffectiveMinimumLevel("Example.Net"), Is.EqualTo(LogLevel.Warning));
        }

        [Test]
        public void GetCategoryLevels_ReturnsIndependentSnapshot()
        {
            var filter = new LogLevelFilter(LogLevel.Information);
            filter.SetCategoryLevel("Example.Audio", LogLevel.Debug);

            var snapshot = filter.GetCategoryLevels();
            filter.SetCategoryLevel("Example.Input", LogLevel.Error);
            filter.RemoveCategoryLevel("Example.Audio");

            Assert.That(snapshot.Count, Is.EqualTo(1));
            Assert.That(snapshot["Example.Audio"], Is.EqualTo(LogLevel.Debug));
            Assert.That(snapshot.ContainsKey("Example.Input"), Is.False);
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
        public void Events_FireOutsideLock_AndAllowCrossThreadReadsAndReentrancy()
        {
            var filter = new LogLevelFilter(LogLevel.Trace);
            var changedCount = 0;
            var observedLevels = new List<LogLevel>();
            var reentered = false;

            filter.Changed += () => changedCount++;
            filter.MinimumLevelChanged += level =>
            {
                observedLevels.Add(level);

                var crossThreadResult = Task.Run(() =>
                    (filter.MinimumLevel, filter.IsEnabled("Example.Audio", LogLevel.Error))
                );
                Assert.That(crossThreadResult.Wait(TimeSpan.FromSeconds(2)), Is.True);
                Assert.That(crossThreadResult.Result.MinimumLevel, Is.EqualTo(level));

                if (!reentered && level == LogLevel.Warning)
                {
                    reentered = true;
                    filter.SetCategoryLevel("Example.Reentered", LogLevel.Error);
                    filter.MinimumLevel = LogLevel.Error;
                }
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

            Assert.That(observedLevels, Is.EqualTo(new[] { LogLevel.Warning, LogLevel.Error }));
            Assert.That(changedCount, Is.EqualTo(7));
            Assert.That(filter.MinimumLevel, Is.EqualTo(LogLevel.Error));
        }

        [Test]
        public void PushMinimumLevel_RestoresPreviousOnDispose_SupportsNestingAndIsIdempotent()
        {
            var filter = new LogLevelFilter(LogLevel.Information);
            var changedCount = 0;
            filter.Changed += () => changedCount++;

            using (var sameScope = filter.PushMinimumLevel(LogLevel.Information))
            {
                Assert.That(changedCount, Is.EqualTo(0));
            }

            Assert.That(changedCount, Is.EqualTo(0));

            var outer = filter.PushMinimumLevel(LogLevel.Debug);
            var inner = filter.PushMinimumLevel(LogLevel.Error);
            Assert.That(filter.MinimumLevel, Is.EqualTo(LogLevel.Error));

            inner.Dispose();
            Assert.That(filter.MinimumLevel, Is.EqualTo(LogLevel.Debug));

            outer.Dispose();
            Assert.That(filter.MinimumLevel, Is.EqualTo(LogLevel.Information));

            filter.MinimumLevel = LogLevel.Critical;
            outer.Dispose();
            inner.Dispose();
            Assert.That(filter.MinimumLevel, Is.EqualTo(LogLevel.Critical));
        }

        [Test]
        public void PushCategoryLevel_RestoresOrRemovesOverrideOnDispose_AndValidatesPrefix()
        {
            var filter = new LogLevelFilter(LogLevel.Information);

            Assert.Throws<ArgumentNullException>(() => filter.PushCategoryLevel(null!, LogLevel.Trace));
            Assert.Throws<ArgumentException>(() => filter.PushCategoryLevel(string.Empty, LogLevel.Trace));
            Assert.Throws<ArgumentException>(() => filter.PushCategoryLevel("   ", LogLevel.Trace));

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

        [Test]
        public void PushScopes_WhenEventHandlerThrows_RollBackStateAndAggregateExceptions()
        {
            var filter = new LogLevelFilter(LogLevel.Information);
            filter.SetCategoryLevel("Example.Audio", LogLevel.Warning);

            var secondMinSubscriberCalled = false;
            var secondChangedSubscriberCalled = false;
            filter.MinimumLevelChanged += _ => throw new InvalidOperationException("min-boom");
            filter.MinimumLevelChanged += _ => secondMinSubscriberCalled = true;
            filter.Changed += () => throw new InvalidOperationException("changed-boom");
            filter.Changed += () => secondChangedSubscriberCalled = true;

            var minEx = Assert.Throws<AggregateException>(() => filter.PushMinimumLevel(LogLevel.Trace));
            Assert.That(minEx!.InnerExceptions.Count, Is.EqualTo(2));
            Assert.That(secondMinSubscriberCalled, Is.True);
            Assert.That(secondChangedSubscriberCalled, Is.True);
            Assert.That(filter.MinimumLevel, Is.EqualTo(LogLevel.Information));

            var catEx = Assert.Throws<InvalidOperationException>(() =>
                filter.PushCategoryLevel("Example.Audio", LogLevel.Trace)
            );
            Assert.That(catEx!.Message, Is.EqualTo("changed-boom"));
            Assert.That(filter.GetEffectiveMinimumLevel("Example.Audio.Service"), Is.EqualTo(LogLevel.Warning));

            var newCatEx = Assert.Throws<InvalidOperationException>(() =>
                filter.PushCategoryLevel("Example.New", LogLevel.Trace)
            );
            Assert.That(newCatEx!.Message, Is.EqualTo("changed-boom"));
            Assert.That(filter.GetCategoryLevels().ContainsKey("Example.New"), Is.False);
        }

        [Test]
        public void ConcurrentReadsAndMutations_DoNotThrowOrCorruptState()
        {
            var filter = new LogLevelFilter(LogLevel.Information);
            var levels = new[]
            {
                LogLevel.Trace,
                LogLevel.Debug,
                LogLevel.Information,
                LogLevel.Warning,
                LogLevel.Error,
            };
            var tasks = new Task[6];

            for (var t = 0; t < tasks.Length; t++)
            {
                var workerId = t;
                tasks[t] = Task.Run(() =>
                {
                    for (var i = 0; i < 400; i++)
                    {
                        var level = levels[(workerId + i) % levels.Length];
                        var category = $"Example.Worker{workerId % 3}.Sub";
                        switch (i % 5)
                        {
                            case 0:
                                filter.MinimumLevel = level;
                                break;
                            case 1:
                                filter.SetCategoryLevel(category, level);
                                break;
                            case 2:
                                filter.RemoveCategoryLevel(category);
                                break;
                            case 3:
                                using (filter.PushMinimumLevel(level))
                                {
                                    _ = filter.IsEnabled(category, LogLevel.Warning);
                                }

                                break;
                            default:
                                using (filter.PushCategoryLevel(category, level))
                                {
                                    _ = filter.GetEffectiveMinimumLevel(category);
                                    _ = filter.GetCategoryLevels();
                                }

                                break;
                        }
                    }
                });
            }

            Assert.DoesNotThrow(() => Task.WaitAll(tasks));
        }
    }
}
