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
        [Test]
        public void BindDebug_ExposesSnapshotAndControls()
        {
            var hub = new DebugHub();
            var filter = new LogLevelFilter(LogLevel.Information);
            filter.SetCategoryLevel("Example.Audio", LogLevel.Error);
            var buffer = new LogBuffer();
            buffer.Add(new LogEntry(DateTimeOffset.UnixEpoch, LogLevel.Warning, "Example.Audio", "warn"));
            buffer.Add(new LogEntry(DateTimeOffset.UnixEpoch, LogLevel.Error, "Example.Input", "err"));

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
            buffer.Add(new LogEntry(DateTimeOffset.UnixEpoch, LogLevel.Information, "App", "hello"));

            using var binding = buffer.BindDebug(hub);

            var snapshot = hub.CaptureSnapshot();
            var sectionSnapshot = snapshot.Sections.FirstOrDefault(s => s.Name == "logging");
            Assert.That(sectionSnapshot, Is.Not.Null);
            Assert.That(
                sectionSnapshot!.Data!.Value.GetProperty("buffer").GetProperty("count").GetInt32(),
                Is.EqualTo(1)
            );
        }
    }
}
