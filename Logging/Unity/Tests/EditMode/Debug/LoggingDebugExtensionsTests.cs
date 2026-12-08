using System;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityKits.Debug;
using UnityKits.Logging.Debug;

namespace UnityKits.Logging.Tests
{
    public sealed class LoggingDebugExtensionsTests
    {
        private static readonly DateTimeOffset FixedTimestamp = new(2026, 4, 1, 9, 10, 11, TimeSpan.FromHours(9));

        [Test]
        public void BindDebug_ExposesSnapshotAndControls()
        {
            var hub = new DebugHub();
            var filter = new LogLevelFilter(LogLevel.Information);
            filter.SetCategoryLevel("Example.Audio", LogLevel.Error);
            var buffer = new LogBuffer();
            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Warning, "Example.Audio", "warn"));
            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Error, "Example.Input", "err"));

            using var binding = filter.BindDebug(hub, buffer);

            var snapshot = hub.CaptureSnapshot();
            var sectionSnapshot = snapshot.Sections.FirstOrDefault(s => s.Name == "logging");
            Assert.That(sectionSnapshot, Is.Not.Null);
            Assert.That(sectionSnapshot!.Data.HasValue, Is.True);

            var section = sectionSnapshot.Data!.Value;
            Assert.That(section.GetProperty("minimumLevel").GetString(), Is.EqualTo("Information"));
            Assert.That(
                section.GetProperty("categoryOverrides").GetProperty("Example.Audio").GetString(),
                Is.EqualTo("Error")
            );

            var bufferNode = section.GetProperty("buffer");
            Assert.That(bufferNode.GetProperty("count").GetInt32(), Is.EqualTo(2));
            Assert.That(bufferNode.GetProperty("warningCount").GetInt32(), Is.EqualTo(1));
            Assert.That(bufferNode.GetProperty("errorCount").GetInt32(), Is.EqualTo(1));

            Assert.That(
                hub.Controls.SetValue("logging.minimumLevel", JsonSerializer.SerializeToElement("Error")).IsSuccess,
                Is.True
            );
            Assert.That(filter.MinimumLevel, Is.EqualTo(LogLevel.Error));

            Assert.That(hub.Controls.Invoke("logging.clearCategoryOverrides").IsSuccess, Is.True);
            Assert.That(filter.GetCategoryLevels(), Is.Empty);

            Assert.That(hub.Controls.Invoke("logging.buffer.clear").IsSuccess, Is.True);
            Assert.That(buffer.Count, Is.EqualTo(0));
        }

        [Test]
        public void BindDebug_BufferOnlyExtension_Works()
        {
            var hub = new DebugHub();
            var buffer = new LogBuffer();
            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Information, "App", "hello"));

            using var binding = buffer.BindDebug(hub);

            var snapshot = hub.CaptureSnapshot();
            var sectionSnapshot = snapshot.Sections.FirstOrDefault(s => s.Name == "logging");
            Assert.That(sectionSnapshot, Is.Not.Null);
            Assert.That(
                sectionSnapshot!.Data!.Value.GetProperty("minimumLevel").ValueKind,
                Is.EqualTo(JsonValueKind.Null)
            );
            Assert.That(
                sectionSnapshot.Data.Value.GetProperty("categoryOverrides").ValueKind,
                Is.EqualTo(JsonValueKind.Null)
            );
            Assert.That(
                sectionSnapshot.Data.Value.GetProperty("buffer").GetProperty("count").GetInt32(),
                Is.EqualTo(1)
            );
        }

        [Test]
        public void BindDebug_FilterOnlyExtension_OmitsBufferSectionAndBufferControls()
        {
            var hub = new DebugHub();
            var filter = new LogLevelFilter(LogLevel.Warning);

            using var binding = filter.BindDebug(hub);

            var snapshot = hub.CaptureSnapshot();
            var sectionSnapshot = snapshot.Sections.FirstOrDefault(s => s.Name == "logging");
            Assert.That(sectionSnapshot, Is.Not.Null);
            Assert.That(sectionSnapshot!.Data!.Value.GetProperty("minimumLevel").GetString(), Is.EqualTo("Warning"));
            Assert.That(sectionSnapshot.Data.Value.GetProperty("buffer").ValueKind, Is.EqualTo(JsonValueKind.Null));

            Assert.That(hub.Controls.Contains("logging.minimumLevel"), Is.True);
            Assert.That(hub.Controls.Contains("logging.clearCategoryOverrides"), Is.True);
            Assert.That(hub.Controls.Contains("logging.buffer.clear"), Is.False);
        }

        [Test]
        public void BindDebug_Dispose_UnregistersSectionAndControls()
        {
            var hub = new DebugHub();
            var filter = new LogLevelFilter(LogLevel.Information);
            var buffer = new LogBuffer();

            var binding = filter.BindDebug(hub, buffer);
            Assert.That(hub.Controls.Contains("logging.minimumLevel"), Is.True);
            Assert.That(hub.Controls.Contains("logging.buffer.clear"), Is.True);

            binding.Dispose();

            var snapshot = hub.CaptureSnapshot();
            Assert.That(snapshot.Sections.Any(s => s.Name == "logging"), Is.False);
            Assert.That(hub.Controls.Contains("logging.minimumLevel"), Is.False);
            Assert.That(hub.Controls.Contains("logging.clearCategoryOverrides"), Is.False);
            Assert.That(hub.Controls.Contains("logging.buffer.clear"), Is.False);
            Assert.That(
                hub.Controls.SetValue("logging.minimumLevel", JsonSerializer.SerializeToElement("Error")).IsSuccess,
                Is.False
            );
            Assert.That(hub.Controls.Invoke("logging.buffer.clear").IsSuccess, Is.False);
        }

        [Test]
        public void BindDebug_MaxRecentEntries_TrimsAndSerializesAllFields()
        {
            var hub = new DebugHub();
            var buffer = new LogBuffer();
            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Trace, "Cat.1", "msg1"));
            buffer.Add(new LogEntry(FixedTimestamp.AddSeconds(1), LogLevel.Debug, "Cat.2", "msg2"));
            buffer.Add(
                new LogEntry(
                    FixedTimestamp.AddSeconds(2),
                    LogLevel.Information,
                    "Cat.3",
                    "msg3",
                    eventId: new EventId(42, "Evt3")
                )
            );
            buffer.Add(
                new LogEntry(
                    FixedTimestamp.AddSeconds(3),
                    LogLevel.Error,
                    "Cat.4",
                    "msg4",
                    new InvalidOperationException("boom"),
                    new EventId(99, "Evt4")
                )
            );

            using var binding = buffer.BindDebug(hub, maxRecentEntries: 2);

            var snapshot = hub.CaptureSnapshot();
            var bufferNode = snapshot.Sections.Single(s => s.Name == "logging").Data!.Value.GetProperty("buffer");
            var recent = bufferNode.GetProperty("recentEntries");

            Assert.That(bufferNode.GetProperty("count").GetInt32(), Is.EqualTo(4));
            Assert.That(recent.GetArrayLength(), Is.EqualTo(2));

            var first = recent[0];
            Assert.That(first.GetProperty("timestamp").GetDateTimeOffset(), Is.EqualTo(FixedTimestamp.AddSeconds(2)));
            Assert.That(first.GetProperty("level").GetString(), Is.EqualTo("Information"));
            Assert.That(first.GetProperty("category").GetString(), Is.EqualTo("Cat.3"));
            Assert.That(first.GetProperty("message").GetString(), Is.EqualTo("msg3"));
            Assert.That(first.GetProperty("eventId").GetInt32(), Is.EqualTo(42));
            Assert.That(first.GetProperty("exception").ValueKind, Is.EqualTo(JsonValueKind.Null));

            var second = recent[1];
            Assert.That(second.GetProperty("timestamp").GetDateTimeOffset(), Is.EqualTo(FixedTimestamp.AddSeconds(3)));
            Assert.That(second.GetProperty("level").GetString(), Is.EqualTo("Error"));
            Assert.That(second.GetProperty("category").GetString(), Is.EqualTo("Cat.4"));
            Assert.That(second.GetProperty("message").GetString(), Is.EqualTo("msg4"));
            Assert.That(second.GetProperty("eventId").GetInt32(), Is.EqualTo(99));
            Assert.That(second.GetProperty("exception").GetString(), Does.Contain("InvalidOperationException"));
            Assert.That(second.GetProperty("exception").GetString(), Does.Contain("boom"));
        }

        [Test]
        public void BindDebug_ErrorCount_IncludesCriticalAndExcludesNone()
        {
            var hub = new DebugHub();
            var buffer = new LogBuffer();
            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Warning, "App", "w"));
            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Error, "App", "e"));
            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Critical, "App", "c"));
            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.None, "App", "n"));

            using var binding = buffer.BindDebug(hub);

            var bufferNode = hub.CaptureSnapshot()
                .Sections.Single(s => s.Name == "logging")
                .Data!.Value.GetProperty("buffer");
            Assert.That(bufferNode.GetProperty("warningCount").GetInt32(), Is.EqualTo(1));
            Assert.That(bufferNode.GetProperty("errorCount").GetInt32(), Is.EqualTo(2));
        }

        [Test]
        public void BindDebug_BufferClearControl_UpdatesIsInteractableWithBufferCount()
        {
            var hub = new DebugHub();
            var buffer = new LogBuffer();

            using var binding = buffer.BindDebug(hub);

            var emptyControl = hub.CaptureSnapshot().Controls.Single(c => c.Id == "logging.buffer.clear");
            Assert.That(emptyControl.IsInteractable, Is.False);

            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Information, "App", "entry"));
            var populatedControl = hub.CaptureSnapshot().Controls.Single(c => c.Id == "logging.buffer.clear");
            Assert.That(populatedControl.IsInteractable, Is.True);

            buffer.Clear();
            var clearedControl = hub.CaptureSnapshot().Controls.Single(c => c.Id == "logging.buffer.clear");
            Assert.That(clearedControl.IsInteractable, Is.False);
        }

        [Test]
        public void BindDebug_MinimumLevelControl_RejectsInvalidAndUndefinedValues()
        {
            var hub = new DebugHub();
            var filter = new LogLevelFilter(LogLevel.Information);

            using var binding = filter.BindDebug(hub);

            var invalidResult = hub.Controls.SetValue(
                "logging.minimumLevel",
                JsonSerializer.SerializeToElement("NotALevel")
            );
            Assert.That(invalidResult.IsSuccess, Is.False);
            Assert.That(filter.MinimumLevel, Is.EqualTo(LogLevel.Information));

            var numericResult = hub.Controls.SetValue("logging.minimumLevel", JsonSerializer.SerializeToElement("99"));
            Assert.That(numericResult.IsSuccess, Is.False);
            Assert.That(filter.MinimumLevel, Is.EqualTo(LogLevel.Information));

            var lowercaseResult = hub.Controls.SetValue(
                "logging.minimumLevel",
                JsonSerializer.SerializeToElement("error")
            );
            Assert.That(lowercaseResult.IsSuccess, Is.False);
            Assert.That(filter.MinimumLevel, Is.EqualTo(LogLevel.Information));
        }

        [Test]
        public void BindDebug_InvalidArguments_ThrowExpectedExceptions()
        {
            var hub = new DebugHub();
            var filter = new LogLevelFilter();
            var buffer = new LogBuffer();

            Assert.Throws<ArgumentNullException>(() => LoggingDebugExtensions.BindDebug(null!, filter, buffer));
            Assert.Throws<ArgumentNullException>(() => filter.BindDebug(null!));
            Assert.Throws<ArgumentNullException>(() => buffer.BindDebug(null!));
            Assert.Throws<ArgumentNullException>(() => ((LogLevelFilter)null!).BindDebug(hub));
            Assert.Throws<ArgumentNullException>(() => ((LogBuffer)null!).BindDebug(hub));

            Assert.Throws<ArgumentException>(() => LoggingDebugExtensions.BindDebug(hub, null, null));
            Assert.Throws<ArgumentOutOfRangeException>(() => filter.BindDebug(hub, buffer, maxRecentEntries: -1));

            Assert.Throws<ArgumentNullException>(() => filter.BindDebug(hub, buffer, sectionName: null!));
            Assert.Throws<ArgumentException>(() => filter.BindDebug(hub, buffer, sectionName: ""));
            Assert.Throws<ArgumentException>(() => filter.BindDebug(hub, buffer, sectionName: "   "));

            Assert.Throws<ArgumentNullException>(() => filter.BindDebug(hub, buffer, controlPrefix: null!));
            Assert.Throws<ArgumentException>(() => filter.BindDebug(hub, buffer, controlPrefix: ""));
            Assert.Throws<ArgumentException>(() => filter.BindDebug(hub, buffer, controlPrefix: "   "));
        }

        [Test]
        public void BindDebug_MaxRecentEntriesZero_ReturnsEmptyRecentEntriesArray()
        {
            var hub = new DebugHub();
            var buffer = new LogBuffer();
            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Information, "App", "msg1"));
            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Warning, "App", "msg2"));

            using var binding = buffer.BindDebug(hub, maxRecentEntries: 0);

            var bufferNode = hub.CaptureSnapshot()
                .Sections.Single(s => s.Name == "logging")
                .Data!.Value.GetProperty("buffer");
            Assert.That(bufferNode.GetProperty("count").GetInt32(), Is.EqualTo(2));
            Assert.That(bufferNode.GetProperty("recentEntries").GetArrayLength(), Is.EqualTo(0));
        }

        [Test]
        public void BindDebug_CustomSectionNameAndControlPrefix_RegistersUnderSpecifiedNames()
        {
            var hub = new DebugHub();
            var filter = new LogLevelFilter(LogLevel.Debug);
            var buffer = new LogBuffer();
            buffer.Add(new LogEntry(FixedTimestamp, LogLevel.Information, "App", "hello"));

            using var binding = filter.BindDebug(hub, buffer, sectionName: "customLogs", controlPrefix: "app.logs");

            var snapshot = hub.CaptureSnapshot();
            Assert.That(snapshot.Sections.Any(s => s.Name == "customLogs"), Is.True);
            Assert.That(snapshot.Sections.Any(s => s.Name == "logging"), Is.False);

            Assert.That(hub.Controls.Contains("app.logs.minimumLevel"), Is.True);
            Assert.That(hub.Controls.Contains("app.logs.clearCategoryOverrides"), Is.True);
            Assert.That(hub.Controls.Contains("app.logs.buffer.clear"), Is.True);
            Assert.That(hub.Controls.Contains("logging.minimumLevel"), Is.False);

            Assert.That(
                hub.Controls.SetValue("app.logs.minimumLevel", JsonSerializer.SerializeToElement("Warning")).IsSuccess,
                Is.True
            );
            Assert.That(filter.MinimumLevel, Is.EqualTo(LogLevel.Warning));
        }

        [Test]
        public void BindDebug_DisposeCalledTwice_IsIdempotent()
        {
            var hub = new DebugHub();
            var filter = new LogLevelFilter();
            var buffer = new LogBuffer();

            var binding = filter.BindDebug(hub, buffer);
            binding.Dispose();
            Assert.DoesNotThrow(() => binding.Dispose());

            Assert.That(hub.CaptureSnapshot().Sections.Any(s => s.Name == "logging"), Is.False);
            Assert.That(hub.Controls.Contains("logging.minimumLevel"), Is.False);
        }

        [Test]
        public void BindDebug_ThrowingExceptionToString_FallsBackToExceptionTypeName()
        {
            var hub = new DebugHub();
            var buffer = new LogBuffer();
            buffer.Add(
                new LogEntry(FixedTimestamp, LogLevel.Error, "App", "broken exception", new ThrowingToStringException())
            );

            using var binding = buffer.BindDebug(hub);

            var recent = hub.CaptureSnapshot()
                .Sections.Single(s => s.Name == "logging")
                .Data!.Value.GetProperty("buffer")
                .GetProperty("recentEntries");
            Assert.That(recent.GetArrayLength(), Is.EqualTo(1));

            var expectedTypeName = typeof(ThrowingToStringException).FullName ?? typeof(ThrowingToStringException).Name;
            Assert.That(recent[0].GetProperty("exception").GetString(), Is.EqualTo(expectedTypeName));
        }

        private sealed class ThrowingToStringException : Exception
        {
            public override string ToString() => throw new InvalidOperationException("ToString failed");
        }
    }
}
