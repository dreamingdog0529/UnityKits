using System;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityKits.Logging.UI;

namespace UnityKits.Logging.Tests
{
    public sealed class LogViewerModelTests
    {
        private static LogEntry Entry(LogLevel level, string category, string message) =>
            new(DateTimeOffset.UnixEpoch, level, category, message);

        [Test]
        public void GetVisibleEntries_RespectsFilterMinimumLevel()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Warning);
            using var model = new LogViewerModel(buffer, filter);

            buffer.Add(Entry(LogLevel.Information, "Example.Audio", "情報"));
            buffer.Add(Entry(LogLevel.Warning, "Example.Audio", "警告"));
            buffer.Add(Entry(LogLevel.Error, "Example.Audio", "異常"));

            var visible = model.GetVisibleEntries();

            Assert.That(visible.Count, Is.EqualTo(2));
            Assert.That(visible[0].Message, Is.EqualTo("警告"));
            Assert.That(visible[1].Message, Is.EqualTo("異常"));
        }

        [Test]
        public void GetVisibleEntries_RespectsCategoryLevelOverride()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            filter.SetCategoryLevel("Example.Audio", LogLevel.Error);
            using var model = new LogViewerModel(buffer, filter);

            buffer.Add(Entry(LogLevel.Warning, "Example.Audio.AudioService", "オーディオ警告"));
            buffer.Add(Entry(LogLevel.Error, "Example.Audio.AudioService", "オーディオ異常"));
            buffer.Add(Entry(LogLevel.Debug, "Example.Input.InputService", "入力デバッグ"));

            var visible = model.GetVisibleEntries();

            Assert.That(visible.Count, Is.EqualTo(2));
            Assert.That(visible[0].Message, Is.EqualTo("オーディオ異常"));
            Assert.That(visible[1].Message, Is.EqualTo("入力デバッグ"));
        }

        [Test]
        public void GetVisibleEntries_CategoryFilterAndKeyword_Combined()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            buffer.Add(Entry(LogLevel.Information, "Example.Audio.AudioService", "再生を開始"));
            buffer.Add(Entry(LogLevel.Warning, "Example.Audio.AudioService", "再生を開始"));
            buffer.Add(Entry(LogLevel.Warning, "Example.Input.InputService", "再生を開始"));
            buffer.Add(Entry(LogLevel.Error, "Example.Audio.AudioService", "再生エラー"));
            buffer.Add(Entry(LogLevel.Error, "Example.Audio.AudioService", "停止した"));

            model.MinimumLevel = LogLevel.Warning;
            model.CategoryFilter = "Example.Audio";
            model.Keyword = "再生";

            var visible = model.GetVisibleEntries();

            Assert.That(visible.Count, Is.EqualTo(2));
            Assert.That(visible[0].Message, Is.EqualTo("再生を開始"));
            Assert.That(visible[1].Message, Is.EqualTo("再生エラー"));
        }

        [Test]
        public void CategoryFilterAndKeyword_NullNormalizedToEmptyString()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter();
            using var model = new LogViewerModel(buffer, filter);

            model.CategoryFilter = "Example";
            model.Keyword = "abc";
            model.CategoryFilter = null!;
            model.Keyword = null!;

            Assert.That(model.CategoryFilter, Is.EqualTo(string.Empty));
            Assert.That(model.Keyword, Is.EqualTo(string.Empty));
        }

        [Test]
        public void Changed_FiresOnAddClearAndFilterChanges()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter();
            using var model = new LogViewerModel(buffer, filter);

            var count = 0;
            model.Changed += () => count++;

            buffer.Add(Entry(LogLevel.Information, "Example.Audio", "a"));
            model.CategoryFilter = "Example";
            model.Keyword = "a";
            model.MinimumLevel = LogLevel.Error;
            filter.SetCategoryLevel("Example.Audio", LogLevel.Warning);
            buffer.Clear();
            model.Clear();

            Assert.That(count, Is.EqualTo(7));
        }

        [Test]
        public void Dispose_UnsubscribesFromBufferAndFilter()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter();
            var model = new LogViewerModel(buffer, filter);

            var count = 0;
            model.Changed += () => count++;

            model.Dispose();
            buffer.Add(Entry(LogLevel.Information, "Example.Audio", "a"));
            buffer.Clear();
            filter.MinimumLevel = LogLevel.Error;

            Assert.That(count, Is.EqualTo(0));
        }

        [Test]
        public void GetCategories_ReturnsDistinctInOrder()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter();
            using var model = new LogViewerModel(buffer, filter);

            buffer.Add(Entry(LogLevel.Information, "Example.Audio", "a"));
            buffer.Add(Entry(LogLevel.Information, "Example.Input", "b"));
            buffer.Add(Entry(LogLevel.Information, "Example.Audio", "c"));

            var categories = model.GetCategories();

            Assert.That(categories, Is.EqualTo(new[] { "Example.Audio", "Example.Input" }));
        }
    }
}
