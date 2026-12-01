#nullable enable
using System;
using Microsoft.Extensions.Logging;
using NUnit.Framework;
using UnityKits.Logging;

namespace UnityKits.Logging.Tests
{
    /// <summary>ビューア向けログ絞り込み判定のテスト</summary>
    public sealed class LogEntryFilterTests
    {
        private static LogEntry Entry(LogLevel level, string category, string message) => new(DateTimeOffset.UnixEpoch, level, category, message, null);

        [Test]
        public void Matches_LevelBelowMinimum_IsExcluded()
        {
            var entry = Entry(LogLevel.Debug, "Example.Audio", "再生開始");

            Assert.That(LogEntryFilter.Matches(entry, LogLevel.Information, null, null), Is.False);
            Assert.That(LogEntryFilter.Matches(entry, LogLevel.Debug, null, null), Is.True);
        }

        [Test]
        public void Matches_CategoryPrefix_FiltersByPrefix()
        {
            var entry = Entry(LogLevel.Information, "Example.Audio.AudioService", "再生開始");

            Assert.That(LogEntryFilter.Matches(entry, LogLevel.Trace, "Example.Audio", null), Is.True);
            Assert.That(LogEntryFilter.Matches(entry, LogLevel.Trace, "Example.Input", null), Is.False);
            Assert.That(LogEntryFilter.Matches(entry, LogLevel.Trace, "", null), Is.True);
        }

        [Test]
        public void Matches_Keyword_IsCaseInsensitiveSubstring()
        {
            var entry = Entry(LogLevel.Information, "Example.Audio", "BGM Playback started");

            Assert.That(LogEntryFilter.Matches(entry, LogLevel.Trace, null, "playback"), Is.True);
            Assert.That(LogEntryFilter.Matches(entry, LogLevel.Trace, null, "停止"), Is.False);
        }

        [Test]
        public void Apply_PreservesOrderAndCombinesConditions()
        {
            var entries = new[] { Entry(LogLevel.Information, "Example.Audio", "a"), Entry(LogLevel.Warning, "Example.Audio", "b"), Entry(LogLevel.Warning, "Example.Input", "c"), Entry(LogLevel.Error, "Example.Audio", "d") };

            var result = LogEntryFilter.Apply(entries, LogLevel.Warning, "Example.Audio", null);

            Assert.That(result.Count, Is.EqualTo(2));
            Assert.That(result[0].Message, Is.EqualTo("b"));
            Assert.That(result[1].Message, Is.EqualTo("d"));
        }
    }
}
