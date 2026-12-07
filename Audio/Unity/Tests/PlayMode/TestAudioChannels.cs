using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityKits.Audio.Unity;

namespace UnityKits.Audio.Tests
{
    [AudioChannels]
    public sealed partial class TestAudioChannels
    {
        public sealed partial class GeneralChannel
        {
            public sealed partial class BgmChannel
            {
                public sealed partial class LobbyChannel { }
            }

            public sealed partial class SeChannel { }
        }
    }

    internal static class AudioTestInspect
    {
        public static UnityAudioBackend GetBackend(Audio<TestAudioChannels> audio) => (UnityAudioBackend)audio.Backend;

        public static AudioSource? FindSourceWithClipName(GameObject host, string? clipName)
        {
            if (host == null || string.IsNullOrEmpty(clipName))
            {
                return null;
            }

            foreach (var source in host.GetComponents<AudioSource>())
            {
                if (source.clip != null && string.Equals(source.clip.name, clipName, StringComparison.Ordinal))
                {
                    return source;
                }
            }

            return null;
        }
    }

    internal sealed class RecordingLogger<T> : ILogger<T>
    {
        public readonly struct LogRecord
        {
            public LogRecord(LogLevel level, string message, Exception? exception)
            {
                Level = level;
                Message = message;
                Exception = exception;
            }

            public LogLevel Level { get; }

            public string Message { get; }

            public Exception? Exception { get; }
        }

        private sealed class NullScope : IDisposable
        {
            public static readonly NullScope Instance = new();

            public void Dispose() { }
        }

        public List<LogRecord> Records { get; } = new();

        public IDisposable BeginScope<TState>(TState state)
            where TState : notnull => NullScope.Instance;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            Records.Add(new LogRecord(logLevel, formatter(state, exception), exception));
        }

        public int CountAt(LogLevel level)
        {
            var count = 0;
            for (var i = 0; i < Records.Count; i++)
            {
                if (Records[i].Level == level)
                {
                    count++;
                }
            }

            return count;
        }
    }
}
