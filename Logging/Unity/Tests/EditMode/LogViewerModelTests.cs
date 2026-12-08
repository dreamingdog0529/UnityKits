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
        public void Constructor_NullArguments_ThrowArgumentNullException()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter();

            Assert.Throws<ArgumentNullException>(() => new LogViewerModel(null!, filter));
            Assert.Throws<ArgumentNullException>(() => new LogViewerModel(buffer, null!));
        }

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
        public void GetVisibleEntries_CategoryFilter_RequiresDotHierarchyBoundary()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            buffer.Add(Entry(LogLevel.Information, "Example.Audio", "完全一致"));
            buffer.Add(Entry(LogLevel.Information, "Example.Audio.Player", "子カテゴリ"));
            buffer.Add(Entry(LogLevel.Information, "Example.AudioManager", "境界不一致"));

            model.CategoryFilter = "Example.Audio";
            var visible = model.GetVisibleEntries();

            Assert.That(visible.Count, Is.EqualTo(2));
            Assert.That(visible[0].Message, Is.EqualTo("完全一致"));
            Assert.That(visible[1].Message, Is.EqualTo("子カテゴリ"));
        }

        [Test]
        public void GetVisibleEntries_Keyword_MatchesCaseInsensitivelyForMixedAscii()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            buffer.Add(Entry(LogLevel.Information, "App", "error occurred"));
            buffer.Add(Entry(LogLevel.Information, "App", "FATAL ERROR"));
            buffer.Add(Entry(LogLevel.Information, "App", "Error"));
            buffer.Add(Entry(LogLevel.Information, "App", "warn"));

            model.Keyword = "ErrOr";
            var visible = model.GetVisibleEntries();

            Assert.That(visible.Count, Is.EqualTo(3));
            Assert.That(visible[0].Message, Is.EqualTo("error occurred"));
            Assert.That(visible[1].Message, Is.EqualTo("FATAL ERROR"));
            Assert.That(visible[2].Message, Is.EqualTo("Error"));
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
        public void Setters_WithSameValue_DoNotFireChanged()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Information);
            using var model = new LogViewerModel(buffer, filter);

            model.CategoryFilter = "App";
            model.Keyword = "abc";

            var count = 0;
            model.Changed += () => count++;

            model.MinimumLevel = LogLevel.Information;
            model.CategoryFilter = "App";
            model.Keyword = "abc";

            Assert.That(count, Is.EqualTo(0));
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
        public void Dispose_IsIdempotent_AndIgnoresSubsequentMutations()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Information);
            buffer.Add(Entry(LogLevel.Information, "Example.Audio", "keep"));

            var model = new LogViewerModel(buffer, filter);
            var count = 0;
            model.Changed += () => count++;

            model.Dispose();
            Assert.DoesNotThrow(() => model.Dispose());

            model.MinimumLevel = LogLevel.Error;
            model.CategoryFilter = "Example.Audio";
            model.Keyword = "keep";
            model.Clear();

            buffer.Add(Entry(LogLevel.Information, "Example.Audio", "after"));
            filter.MinimumLevel = LogLevel.Warning;

            Assert.That(filter.MinimumLevel, Is.EqualTo(LogLevel.Warning));
            Assert.That(buffer.Count, Is.EqualTo(2));
            Assert.That(model.CategoryFilter, Is.EqualTo(string.Empty));
            Assert.That(model.Keyword, Is.EqualTo(string.Empty));
            Assert.That(count, Is.EqualTo(0));
        }

        [Test]
        public void GetCategories_ReturnsDistinctInOrder_AndExcludesEmptyCategories()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter();
            using var model = new LogViewerModel(buffer, filter);

            buffer.Add(Entry(LogLevel.Information, "", "empty"));
            buffer.Add(Entry(LogLevel.Information, "Example.Audio", "a"));
            buffer.Add(Entry(LogLevel.Information, "Example.Input", "b"));
            buffer.Add(Entry(LogLevel.Information, "", "empty2"));
            buffer.Add(Entry(LogLevel.Information, "Example.Audio", "c"));

            var categories = model.GetCategories();

            Assert.That(categories, Is.EqualTo(new[] { "Example.Audio", "Example.Input" }));
        }

        [Test]
        public void Changed_IsolatesSubscriberException_AndNotifiesSubsequentSubscribers()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter();
            using var model = new LogViewerModel(buffer, filter);

            var secondCalled = 0;
            model.Changed += () => throw new InvalidOperationException("subscriber failed");
            model.Changed += () => secondCalled++;

            Assert.DoesNotThrow(() => buffer.Add(Entry(LogLevel.Information, "Example.Audio", "msg")));
            Assert.DoesNotThrow(() => model.CategoryFilter = "Example.Audio");
            Assert.DoesNotThrow(() => model.Keyword = "msg");
            Assert.DoesNotThrow(() => filter.MinimumLevel = LogLevel.Warning);

            Assert.That(secondCalled, Is.EqualTo(4));
        }

        [Test]
        public void DefaultLogEntry_DoesNotThrowOnKeywordSearchOrQueries()
        {
            var buffer = new LogBuffer();
            var filter = new LogLevelFilter(LogLevel.Trace);
            using var model = new LogViewerModel(buffer, filter);

            buffer.Add(default);

            Assert.DoesNotThrow(() =>
            {
                var visible = model.GetVisibleEntries();
                Assert.That(visible.Count, Is.EqualTo(1));
                Assert.That(visible[0].Category, Is.EqualTo(string.Empty));
                Assert.That(visible[0].Message, Is.EqualTo(string.Empty));
            });

            model.Keyword = "missing";
            Assert.DoesNotThrow(() => Assert.That(model.GetVisibleEntries(), Is.Empty));
            Assert.DoesNotThrow(() => Assert.That(model.GetCategories(), Is.Empty));
        }
    }
}
