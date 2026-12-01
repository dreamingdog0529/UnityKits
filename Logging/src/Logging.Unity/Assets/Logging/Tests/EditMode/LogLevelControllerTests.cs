#nullable enable
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityKits.Logging;

namespace UnityKits.Logging.Tests
{
    /// <summary>ログレベル制御（全体・カテゴリ別・実行時変更）のテスト</summary>
    public sealed class LogLevelControllerTests
    {
        [Test]
        public void Default_EnablesAllLevels()
        {
            using var controller = new LogLevelController();

            Assert.That(controller.MinimumLevel.CurrentValue, Is.EqualTo(LogLevel.Trace));
            Assert.That(controller.IsEnabled("Any.Category", LogLevel.Trace), Is.True);
            Assert.That(controller.IsEnabled("Any.Category", LogLevel.Critical), Is.True);
        }

        [Test]
        public void IsEnabled_NoneLevel_IsAlwaysDisabled()
        {
            using var controller = new LogLevelController(LogLevel.Trace);

            Assert.That(controller.IsEnabled("Any.Category", LogLevel.None), Is.False);
        }

        [Test]
        public void SetMinimumLevel_ChangesFilteringImmediately()
        {
            using var controller = new LogLevelController();

            controller.SetMinimumLevel(LogLevel.Warning);

            Assert.That(controller.MinimumLevel.CurrentValue, Is.EqualTo(LogLevel.Warning));
            Assert.That(controller.IsEnabled("Any.Category", LogLevel.Information), Is.False);
            Assert.That(controller.IsEnabled("Any.Category", LogLevel.Warning), Is.True);
            Assert.That(controller.IsEnabled("Any.Category", LogLevel.Error), Is.True);
        }

        [Test]
        public void CategoryOverride_AppliesToPrefixMatchesOnly()
        {
            using var controller = new LogLevelController(LogLevel.Trace);
            controller.SetCategoryMinimumLevel("Example.Audio", LogLevel.Error);

            Assert.That(controller.IsEnabled("Example.Audio.AudioService", LogLevel.Warning), Is.False);
            Assert.That(controller.IsEnabled("Example.Audio.AudioService", LogLevel.Error), Is.True);
            Assert.That(controller.IsEnabled("Example.Input.InputService", LogLevel.Trace), Is.True);
        }

        [Test]
        public void CategoryOverride_LongestPrefixWins()
        {
            using var controller = new LogLevelController(LogLevel.Trace);
            controller.SetCategoryMinimumLevel("Example", LogLevel.Error);
            controller.SetCategoryMinimumLevel("Example.Audio", LogLevel.Debug);

            Assert.That(controller.GetEffectiveMinimumLevel("Example.Audio.AudioService"), Is.EqualTo(LogLevel.Debug));
            Assert.That(controller.GetEffectiveMinimumLevel("Example.Input.InputService"), Is.EqualTo(LogLevel.Error));
            Assert.That(controller.GetEffectiveMinimumLevel("Other.Category"), Is.EqualTo(LogLevel.Trace));
        }

        [Test]
        public void CategoryOverride_Null_RemovesOverride()
        {
            using var controller = new LogLevelController(LogLevel.Trace);
            controller.SetCategoryMinimumLevel("Example.Audio", LogLevel.Error);
            controller.SetCategoryMinimumLevel("Example.Audio", null);

            Assert.That(controller.GetEffectiveMinimumLevel("Example.Audio.AudioService"), Is.EqualTo(LogLevel.Trace));
        }
    }
}
