using System;
using System.Collections.Generic;

namespace UnityKits.Firebase.Crashlytics
{
    public sealed class BufferedCrashReporter : ICrashReporter
    {
        public const int DefaultBufferCapacity = 1024;
        private const int MaxActivationFlushPasses = 16;

        private readonly object _gate = new();
        private Queue<BufferedEntry>? _bufferedCalls = new();
        private volatile ICrashReporter? _current;
        private bool _isActivating;
        private int _generation;
        private bool _collectionEnabled = true;
        private bool _collectionEnabledAssigned;
        private bool _reportUncaughtExceptionsAsFatal;
        private bool _reportUncaughtExceptionsAsFatalAssigned;
        private int _droppedCount;

        public BufferedCrashReporter(int bufferCapacity = DefaultBufferCapacity)
        {
            if (bufferCapacity <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(bufferCapacity),
                    bufferCapacity,
                    "Buffer capacity must be positive."
                );

            BufferCapacity = bufferCapacity;
        }

        public int BufferCapacity { get; }

        public int BufferedCount
        {
            get
            {
                lock (_gate)
                    return _bufferedCalls?.Count ?? 0;
            }
        }

        public int DroppedCount
        {
            get
            {
                lock (_gate)
                    return _droppedCount;
            }
        }

        public bool IsBuffering
        {
            get
            {
                lock (_gate)
                    return _current is null && !_isActivating;
            }
        }

        public bool IsActive => _current is not null;

        public bool CollectionEnabled
        {
            get
            {
                var current = _current;
                if (current is not null)
                    return current.CollectionEnabled;

                lock (_gate)
                    return _collectionEnabled;
            }
            set
            {
                ICrashReporter? current;
                bool changed;
                lock (_gate)
                {
                    var previous = _collectionEnabled;
                    _collectionEnabled = value;
                    _collectionEnabledAssigned = true;
                    current = _isActivating ? null : _current;
                    changed = previous != value;
                }

                if (current is not null)
                    current.CollectionEnabled = value;

                if (changed)
                    RaiseBoolEvent(CollectionEnabledChanged, value);
            }
        }

        public bool ReportUncaughtExceptionsAsFatal
        {
            get
            {
                var current = _current;
                if (current is not null)
                    return current.ReportUncaughtExceptionsAsFatal;

                lock (_gate)
                    return _reportUncaughtExceptionsAsFatal;
            }
            set
            {
                ICrashReporter? current;
                bool changed;
                lock (_gate)
                {
                    var previous = _reportUncaughtExceptionsAsFatal;
                    _reportUncaughtExceptionsAsFatal = value;
                    _reportUncaughtExceptionsAsFatalAssigned = true;
                    current = _isActivating ? null : _current;
                    changed = previous != value;
                }

                if (current is not null)
                    current.ReportUncaughtExceptionsAsFatal = value;

                if (changed)
                    RaiseBoolEvent(ReportUncaughtExceptionsAsFatalChanged, value);
            }
        }

        public event Action<bool>? CollectionEnabledChanged;

        public event Action<bool>? ReportUncaughtExceptionsAsFatalChanged;

        public void Activate(ICrashReporter reporter)
        {
            if (reporter is null)
                throw new ArgumentNullException(nameof(reporter));
            if (ReferenceEquals(reporter, this))
                throw new ArgumentException("Cannot activate a buffered reporter with itself.", nameof(reporter));

            bool applyCollectionEnabled;
            bool collectionEnabled;
            bool applyReportUncaughtExceptionsAsFatal;
            bool reportUncaughtExceptionsAsFatal;
            BufferedEntry[] bufferedCalls;
            int activationGeneration;

            lock (_gate)
            {
                if (_isActivating)
                    throw new InvalidOperationException("Activation is already in progress.");

                _isActivating = true;
                _current = null;
                activationGeneration = ++_generation;
                applyCollectionEnabled = _collectionEnabledAssigned;
                collectionEnabled = _collectionEnabled;
                applyReportUncaughtExceptionsAsFatal = _reportUncaughtExceptionsAsFatalAssigned;
                reportUncaughtExceptionsAsFatal = _reportUncaughtExceptionsAsFatal;
                bufferedCalls = DrainQueueLocked();
            }

            var currentIndex = 0;
            try
            {
                if (applyCollectionEnabled)
                    reporter.CollectionEnabled = collectionEnabled;
                if (applyReportUncaughtExceptionsAsFatal)
                    reporter.ReportUncaughtExceptionsAsFatal = reportUncaughtExceptionsAsFatal;

                bool emitCollectionChanged = false;
                bool effectiveCollection = false;
                bool emitFatalChanged = false;
                bool effectiveFatal = false;

                for (var pass = 0; pass < MaxActivationFlushPasses; pass++)
                {
                    for (currentIndex = 0; currentIndex < bufferedCalls.Length; currentIndex++)
                        bufferedCalls[currentIndex].Replay(reporter);

                    bufferedCalls = Array.Empty<BufferedEntry>();
                    currentIndex = 0;

                    var targetCollection = applyCollectionEnabled ? collectionEnabled : reporter.CollectionEnabled;
                    var targetFatal = applyReportUncaughtExceptionsAsFatal
                        ? reportUncaughtExceptionsAsFatal
                        : reporter.ReportUncaughtExceptionsAsFatal;

                    bool settingsChanged;
                    lock (_gate)
                    {
                        if (_generation != activationGeneration)
                        {
                            _isActivating = false;
                            return;
                        }

                        settingsChanged =
                            _collectionEnabledAssigned != applyCollectionEnabled
                            || _collectionEnabled != collectionEnabled
                            || _reportUncaughtExceptionsAsFatalAssigned != applyReportUncaughtExceptionsAsFatal
                            || _reportUncaughtExceptionsAsFatal != reportUncaughtExceptionsAsFatal;

                        var remainingCount = _bufferedCalls?.Count ?? 0;
                        if (!settingsChanged && (remainingCount == 0 || pass == MaxActivationFlushPasses - 1))
                        {
                            if (remainingCount > 0)
                                _droppedCount += remainingCount;

                            var previousCollection = _collectionEnabled;
                            var previousFatal = _reportUncaughtExceptionsAsFatal;
                            effectiveCollection = targetCollection;
                            effectiveFatal = targetFatal;

                            _collectionEnabled = effectiveCollection;
                            _reportUncaughtExceptionsAsFatal = effectiveFatal;
                            emitCollectionChanged = effectiveCollection != previousCollection;
                            emitFatalChanged = effectiveFatal != previousFatal;

                            _bufferedCalls = null;
                            _current = reporter;
                            _isActivating = false;
                            break;
                        }

                        if (settingsChanged)
                        {
                            applyCollectionEnabled = _collectionEnabledAssigned;
                            collectionEnabled = _collectionEnabled;
                            applyReportUncaughtExceptionsAsFatal = _reportUncaughtExceptionsAsFatalAssigned;
                            reportUncaughtExceptionsAsFatal = _reportUncaughtExceptionsAsFatal;
                        }

                        bufferedCalls = DrainQueueLocked();
                    }

                    if (settingsChanged)
                    {
                        if (applyCollectionEnabled)
                            reporter.CollectionEnabled = collectionEnabled;
                        if (applyReportUncaughtExceptionsAsFatal)
                            reporter.ReportUncaughtExceptionsAsFatal = reportUncaughtExceptionsAsFatal;
                    }
                }

                if (emitCollectionChanged)
                    RaiseBoolEvent(CollectionEnabledChanged, effectiveCollection);
                if (emitFatalChanged)
                    RaiseBoolEvent(ReportUncaughtExceptionsAsFatalChanged, effectiveFatal);
            }
            catch
            {
                lock (_gate)
                {
                    if (_generation == activationGeneration)
                    {
                        RestoreUnprocessedEntriesLocked(bufferedCalls, currentIndex);
                        _isActivating = false;
                    }
                }

                throw;
            }
        }

        public void DiscardToNoOp()
        {
            bool emitCollectionChanged;
            bool emitFatalChanged;
            lock (_gate)
            {
                _generation++;
                _bufferedCalls = null;
                _current = NullCrashReporter.Instance;
                _isActivating = false;
                emitCollectionChanged = _collectionEnabled;
                emitFatalChanged = _reportUncaughtExceptionsAsFatal;
                _collectionEnabled = false;
                _reportUncaughtExceptionsAsFatal = false;
            }

            if (emitCollectionChanged)
                RaiseBoolEvent(CollectionEnabledChanged, false);
            if (emitFatalChanged)
                RaiseBoolEvent(ReportUncaughtExceptionsAsFatalChanged, false);
        }

        public void Log(string message)
        {
            if (message is null)
                throw new ArgumentNullException(nameof(message));

            var current = _current;
            if (current is not null)
            {
                current.Log(message);
                return;
            }

            EnqueueOrDispatch(BufferedEntry.ForLog(message));
        }

        public void RecordException(Exception exception)
        {
            if (exception is null)
                throw new ArgumentNullException(nameof(exception));

            var current = _current;
            if (current is not null)
            {
                current.RecordException(exception);
                return;
            }

            EnqueueOrDispatch(BufferedEntry.ForException(exception));
        }

        public void SetCustomKey(string key, string value)
        {
            if (key is null)
                throw new ArgumentNullException(nameof(key));
            if (value is null)
                throw new ArgumentNullException(nameof(value));

            var current = _current;
            if (current is not null)
            {
                current.SetCustomKey(key, value);
                return;
            }

            EnqueueOrDispatch(BufferedEntry.ForCustomKey(key, value));
        }

        public void SetUserId(string? userId)
        {
            var current = _current;
            if (current is not null)
            {
                current.SetUserId(userId);
                return;
            }

            EnqueueOrDispatch(BufferedEntry.ForUserId(userId));
        }

        private void EnqueueOrDispatch(in BufferedEntry entry)
        {
            ICrashReporter? current;
            lock (_gate)
            {
                current = _isActivating ? null : _current;
                if (current is null)
                {
                    _bufferedCalls ??= new Queue<BufferedEntry>();
                    if (_bufferedCalls.Count == BufferCapacity)
                    {
                        _bufferedCalls.Dequeue();
                        _droppedCount++;
                    }

                    _bufferedCalls.Enqueue(entry);
                }
            }

            if (current is not null)
                entry.Replay(current);
        }

        private BufferedEntry[] DrainQueueLocked()
        {
            if (_bufferedCalls is null || _bufferedCalls.Count == 0)
                return Array.Empty<BufferedEntry>();

            var items = _bufferedCalls.ToArray();
            _bufferedCalls.Clear();
            return items;
        }

        private void RestoreUnprocessedEntriesLocked(BufferedEntry[] batch, int startIndex)
        {
            if (batch.Length == 0 || startIndex >= batch.Length)
                return;

            var remaining = batch.Length - startIndex;
            var existing = _bufferedCalls;
            var restored = new Queue<BufferedEntry>(Math.Min(BufferCapacity, remaining + (existing?.Count ?? 0)));

            for (var i = startIndex; i < batch.Length; i++)
                EnqueueWithCapacityLocked(restored, batch[i]);

            if (existing is not null)
            {
                while (existing.Count > 0)
                    EnqueueWithCapacityLocked(restored, existing.Dequeue());
            }

            _bufferedCalls = restored;
        }

        private void EnqueueWithCapacityLocked(Queue<BufferedEntry> queue, in BufferedEntry entry)
        {
            if (queue.Count == BufferCapacity)
            {
                queue.Dequeue();
                _droppedCount++;
            }

            queue.Enqueue(entry);
        }

        private static void RaiseBoolEvent(Action<bool>? handler, bool value)
        {
            if (handler is null)
                return;

            var delegates = handler.GetInvocationList();
            for (var i = 0; i < delegates.Length; i++)
            {
                try
                {
                    ((Action<bool>)delegates[i])(value);
                }
                catch (Exception) { }
            }
        }

        private enum BufferedCallKind : byte
        {
            Log,
            RecordException,
            SetCustomKey,
            SetUserId,
        }

        private readonly struct BufferedEntry
        {
            private readonly BufferedCallKind _kind;
            private readonly string? _arg1;
            private readonly string? _arg2;
            private readonly Exception? _exception;

            private BufferedEntry(BufferedCallKind kind, string? arg1, string? arg2, Exception? exception)
            {
                _kind = kind;
                _arg1 = arg1;
                _arg2 = arg2;
                _exception = exception;
            }

            public static BufferedEntry ForLog(string message) => new(BufferedCallKind.Log, message, null, null);

            public static BufferedEntry ForException(Exception exception) =>
                new(BufferedCallKind.RecordException, null, null, exception);

            public static BufferedEntry ForCustomKey(string key, string value) =>
                new(BufferedCallKind.SetCustomKey, key, value, null);

            public static BufferedEntry ForUserId(string? userId) =>
                new(BufferedCallKind.SetUserId, userId, null, null);

            public void Replay(ICrashReporter reporter)
            {
                switch (_kind)
                {
                    case BufferedCallKind.Log:
                        reporter.Log(_arg1!);
                        break;
                    case BufferedCallKind.RecordException:
                        reporter.RecordException(_exception!);
                        break;
                    case BufferedCallKind.SetCustomKey:
                        reporter.SetCustomKey(_arg1!, _arg2!);
                        break;
                    case BufferedCallKind.SetUserId:
                        reporter.SetUserId(_arg1);
                        break;
                }
            }
        }
    }
}
