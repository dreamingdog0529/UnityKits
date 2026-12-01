#nullable enable
using System;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using R3;
using UnityKits.Logging;
using UnityKits.Logging.UI;

namespace UnityKits.Logging.UI.Tests
{
    /// <summary>ログビューアのモデル（絞り込みと変更通知）のテスト</summary>
    public sealed class LogViewerModelTests
    {
        private static LogEntry Entry(LogLevel level, string category, string message) => new(DateTimeOffset.UnixEpoch, level, category, message, null);

        [Test]
        public void GetVisibleEntries_RespectsControllerMinimumLevel()
        {
            using var buffer = new LogBuffer();
            using var controller = new LogLevelController(LogLevel.Warning);
            using var model = new LogViewerModel(buffer, controller);

            buffer.Add(Entry(LogLevel.Information, "Example.Audio", "情報"));
            buffer.Add(Entry(LogLevel.Error, "Example.Audio", "異常"));

            var visible = model.GetVisibleEntries();

            Assert.That(visible.Count, Is.EqualTo(1));
            Assert.That(visible[0].Message, Is.EqualTo("異常"));
        }

        [Test]
        public void GetVisibleEntries_RespectsCategoryAndKeywordFilters()
        {
            using var buffer = new LogBuffer();
            using var controller = new LogLevelController();
            using var model = new LogViewerModel(buffer, controller);

            buffer.Add(Entry(LogLevel.Information, "Example.Audio.AudioService", "再生を開始"));
            buffer.Add(Entry(LogLevel.Information, "Example.Input.InputService", "再生を開始"));
            buffer.Add(Entry(LogLevel.Information, "Example.Audio.AudioService", "停止した"));

            model.CategoryFilter.Value = "Example.Audio";
            model.Keyword.Value = "再生";

            var visible = model.GetVisibleEntries();

            Assert.That(visible.Count, Is.EqualTo(1));
            Assert.That(visible[0].Category, Is.EqualTo("Example.Audio.AudioService"));
        }

        [Test]
        public void Changed_FiresOnAddAndFilterChange()
        {
            using var buffer = new LogBuffer();
            using var controller = new LogLevelController();
            using var model = new LogViewerModel(buffer, controller);

            var count = 0;
            using var subscription = model.Changed.Subscribe(_ =>
            {
                count++;
            });

            buffer.Add(Entry(LogLevel.Information, "Example.Audio", "a"));
            model.CategoryFilter.Value = "Example";
            model.SetMinimumLevel(LogLevel.Error);

            Assert.That(count, Is.EqualTo(3));
        }

        [Test]
        public void GetCategories_ReturnsDistinctInOrder()
        {
            using var buffer = new LogBuffer();
            using var controller = new LogLevelController();
            using var model = new LogViewerModel(buffer, controller);

            buffer.Add(Entry(LogLevel.Information, "Example.Audio", "a"));
            buffer.Add(Entry(LogLevel.Information, "Example.Input", "b"));
            buffer.Add(Entry(LogLevel.Information, "Example.Audio", "c"));

            var categories = model.GetCategories();

            Assert.That(categories, Is.EqualTo(new[] { "Example.Audio", "Example.Input" }));
        }
    }
}
