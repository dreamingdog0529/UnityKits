using System;
using Microsoft.Extensions.Logging;

namespace UnityKits.Debug.Signals
{
    public sealed class SignalHostBuilder
    {
        public const int DefaultMaxQueueSize = 1024;
        public const int DefaultMaxRetainedResults = 1024;

        private TimeProvider _timeProvider = TimeProvider.System;
        private ILoggerFactory? _loggerFactory;
        private ISignalRecordingStore? _recordingStore;
        private bool _immediateExecution = true;
        private int _maxQueueSize = DefaultMaxQueueSize;
        private int _maxRetainedResults = DefaultMaxRetainedResults;

        internal SignalHostBuilder() { }

        public SignalHostBuilder WithTimeProvider(TimeProvider timeProvider)
        {
            _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
            return this;
        }

        public SignalHostBuilder WithLoggerFactory(ILoggerFactory? loggerFactory)
        {
            _loggerFactory = loggerFactory;
            return this;
        }

        public SignalHostBuilder WithRecordingStore(ISignalRecordingStore? recordingStore)
        {
            _recordingStore = recordingStore;
            return this;
        }

        public SignalHostBuilder WithImmediateExecution(bool enabled = true)
        {
            _immediateExecution = enabled;
            return this;
        }

        public SignalHostBuilder WithMaxQueueSize(int maxQueueSize)
        {
            if (maxQueueSize < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxQueueSize), maxQueueSize, "Must be at least 1.");
            }

            _maxQueueSize = maxQueueSize;
            return this;
        }

        public SignalHostBuilder WithMaxRetainedResults(int maxRetainedResults)
        {
            if (maxRetainedResults < 1)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxRetainedResults),
                    maxRetainedResults,
                    "Must be at least 1."
                );
            }

            _maxRetainedResults = maxRetainedResults;
            return this;
        }

        public SignalHost Build() =>
            new(
                _timeProvider,
                _loggerFactory,
                _recordingStore,
                _immediateExecution,
                _maxQueueSize,
                _maxRetainedResults
            );
    }
}
