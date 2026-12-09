using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace UnityKits.Debug.Signals
{
    public sealed partial class SignalHost : IDisposable
    {
        private static readonly Action<ILogger, string, string, Exception?> _logCommandException = LoggerMessage.Define<
            string,
            string
        >(
            LogLevel.Error,
            new EventId(1, nameof(SignalHost)),
            "Signal command '{CommandId}' on node '{NodeId}' threw an exception."
        );

        private static readonly Action<ILogger, string, Exception?> _logNodeException = LoggerMessage.Define<string>(
            LogLevel.Error,
            new EventId(2, nameof(SignalHost)),
            "Signal node '{NodeId}' threw during ExecuteAsync."
        );

        private static readonly Action<ILogger, Exception?> _logValueTaskException = LoggerMessage.Define(
            LogLevel.Error,
            new EventId(3, nameof(SignalHost)),
            "Signal node threw an exception."
        );

        private readonly object _gate = new();
        private readonly SignalRegistry _registry = new();
        private readonly SignalWaiter _waiter;
        private readonly TimeProvider _timeProvider;
        private readonly ILogger<SignalHost> _logger;
        private readonly ISignalRecordingStore? _recordingStore;
        private readonly bool _immediateExecution;
        private readonly int _maxQueueSize;
        private readonly int _maxRetainedResults;

        private readonly Queue<PendingCommand> _pendingQueue = new();
        private readonly Dictionary<string, PendingCommand> _pendingById = new(StringComparer.Ordinal);
        private readonly Dictionary<string, SignalCommand> _runningById = new(StringComparer.Ordinal);
        private readonly Queue<string> _completedOrder = new();
        private readonly Dictionary<string, SignalCommandResult> _completedById = new(StringComparer.Ordinal);

        private long _revision;
        private long _nextCommandSeq;
        private long _nextRecordingSeq;
        private ActiveRecording? _activeRecording;
        private string? _lastRecordingId;
        private int _disposed;

        public SignalHost()
            : this(
                TimeProvider.System,
                null,
                null,
                true,
                SignalHostBuilder.DefaultMaxQueueSize,
                SignalHostBuilder.DefaultMaxRetainedResults
            ) { }

        internal SignalHost(
            TimeProvider timeProvider,
            ILoggerFactory? loggerFactory,
            ISignalRecordingStore? recordingStore,
            bool immediateExecution,
            int maxQueueSize,
            int maxRetainedResults
        )
        {
            _timeProvider = timeProvider;
            _logger = loggerFactory?.CreateLogger<SignalHost>() ?? NullLogger<SignalHost>.Instance;
            _recordingStore = recordingStore;
            _immediateExecution = immediateExecution;
            _maxQueueSize = maxQueueSize;
            _maxRetainedResults = maxRetainedResults;
            _waiter = new SignalWaiter(timeProvider);
        }

        public static SignalHostBuilder Create() => new();

        public event Action<SignalCommandResult>? CommandCompleted;

        public event Action<SignalSectionSnapshot>? SectionRegistered;

        public event Action<string>? SectionUnregistered;

        public event Action<SignalNodeSnapshot>? NodeRegistered;

        public event Action<string>? NodeUnregistered;

        public event Action<long>? RevisionChanged;

        public event Action<bool>? IsRecordingChanged;

        public event Action? Changed;

        internal event Action? Disposed;

        internal bool IsDisposed => Volatile.Read(ref _disposed) != 0;

        internal TimeProvider TimeProvider => _timeProvider;

        public bool ImmediateExecution => _immediateExecution;

        public ISignalRecordingStore? RecordingStore => _recordingStore;

        public long Revision => Interlocked.Read(ref _revision);

        public int SectionCount => _registry.SectionCount;

        public int NodeCount => _registry.NodeCount;

        public int PendingCommandCount
        {
            get
            {
                lock (_gate)
                {
                    return _pendingById.Count;
                }
            }
        }

        public bool IsRecording
        {
            get
            {
                lock (_gate)
                {
                    return _activeRecording is not null;
                }
            }
        }

        public string? CurrentRecordingId
        {
            get
            {
                lock (_gate)
                {
                    return _activeRecording?.Id;
                }
            }
        }

        public string? LastRecordingId
        {
            get
            {
                lock (_gate)
                {
                    return _lastRecordingId;
                }
            }
        }

        public SignalScopeBuilder Scope()
        {
            ThrowIfDisposed();
            return new SignalScopeBuilder(this);
        }

        public IDisposable Register(ISignalSection section, params ISignalNode[] nodes)
        {
            if (section is null)
            {
                throw new ArgumentNullException(nameof(section));
            }

            if (nodes is null)
            {
                throw new ArgumentNullException(nameof(nodes));
            }

            return RegisterMany(new[] { section }, nodes);
        }

        public IDisposable Register(ISignalSection section, IEnumerable<ISignalNode> nodes)
        {
            if (section is null)
            {
                throw new ArgumentNullException(nameof(section));
            }

            if (nodes is null)
            {
                throw new ArgumentNullException(nameof(nodes));
            }

            return RegisterMany(new[] { section }, nodes);
        }

        public IDisposable RegisterSection(ISignalSection section)
        {
            ThrowIfDisposed();
            if (section is null)
            {
                throw new ArgumentNullException(nameof(section));
            }

            if (string.IsNullOrWhiteSpace(section.Name))
            {
                throw new ArgumentException("Section name must not be empty or whitespace.", nameof(section));
            }

            _registry.AddSection(section);
            if (IsDisposed)
            {
                _registry.RemoveSection(section.Name, section);
                throw new ObjectDisposedException(nameof(SignalHost));
            }

            var rev = BumpRevision();
            var snapshot = SignalSection.CaptureSafe(section);
            SectionRegistered?.Invoke(snapshot);
            RevisionChanged?.Invoke(rev);
            Changed?.Invoke();
            _waiter.NotifyStateChanged(CaptureSnapshot);

            return new DelegateDisposable(() =>
            {
                if (_registry.RemoveSection(section.Name, section))
                {
                    var nextRev = BumpRevision();
                    SectionUnregistered?.Invoke(section.Name);
                    RevisionChanged?.Invoke(nextRev);
                    Changed?.Invoke();
                    _waiter.NotifyStateChanged(CaptureSnapshot);
                }
            });
        }

        public IDisposable RegisterNode(ISignalNode node)
        {
            ThrowIfDisposed();
            if (node is null)
            {
                throw new ArgumentNullException(nameof(node));
            }

            if (string.IsNullOrWhiteSpace(node.Id))
            {
                throw new ArgumentException("Node id must not be empty or whitespace.", nameof(node));
            }

            _registry.AddNode(node);
            if (IsDisposed)
            {
                _registry.RemoveNode(node.Id, node);
                throw new ObjectDisposedException(nameof(SignalHost));
            }

            var rev = BumpRevision();
            var snapshot = SignalNode.CaptureSafe(node);
            NodeRegistered?.Invoke(snapshot);
            RevisionChanged?.Invoke(rev);
            Changed?.Invoke();
            _waiter.NotifyStateChanged(CaptureSnapshot);

            return new DelegateDisposable(() =>
            {
                if (_registry.RemoveNode(node.Id, node))
                {
                    var nextRev = BumpRevision();
                    NodeUnregistered?.Invoke(node.Id);
                    RevisionChanged?.Invoke(nextRev);
                    Changed?.Invoke();
                    _waiter.NotifyStateChanged(CaptureSnapshot);
                }
            });
        }

        public bool ContainsSection(string name)
        {
            if (name is null)
            {
                throw new ArgumentNullException(nameof(name));
            }

            return _registry.ContainsSection(name);
        }

        public bool ContainsNode(string id)
        {
            if (id is null)
            {
                throw new ArgumentNullException(nameof(id));
            }

            return _registry.ContainsNode(id);
        }

        public IReadOnlyList<SignalSectionSnapshot> GetSections() => _registry.CaptureSections();

        public bool TryGetSection(string name, [NotNullWhen(true)] out SignalSectionSnapshot? section)
        {
            if (name is null)
            {
                throw new ArgumentNullException(nameof(name));
            }

            if (_registry.TryGetSection(name, out var target))
            {
                section = SignalSection.CaptureSafe(target);
                return true;
            }

            section = null;
            return false;
        }

        public IReadOnlyList<SignalNodeSnapshot> GetNodes(
            SignalNodeKind? kind = null,
            string? prefix = null,
            bool enabledOnly = false
        ) => _registry.CaptureNodes(kind, prefix, enabledOnly);

        public bool TryGetNode(string id, [NotNullWhen(true)] out SignalNodeSnapshot? node)
        {
            if (id is null)
            {
                throw new ArgumentNullException(nameof(id));
            }

            if (_registry.TryGetNode(id, out var target))
            {
                node = SignalNode.CaptureSafe(target);
                return true;
            }

            node = null;
            return false;
        }

        public SignalStateSnapshot CaptureSnapshot()
        {
            var rev = Revision;
            var sections = _registry.CaptureSections();
            var nodes = _registry.CaptureNodes();
            return new SignalStateSnapshot(rev, _timeProvider.GetUtcNow(), sections, nodes);
        }

        public string CaptureJson(bool indented = false) => CaptureSnapshot().ToJson(indented);

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            List<PendingCommand> pendingList;
            lock (_gate)
            {
                pendingList = new List<PendingCommand>(_pendingById.Values);
                _pendingQueue.Clear();
                _pendingById.Clear();
                _activeRecording = null;
            }

            for (var i = 0; i < pendingList.Count; i++)
            {
                var p = pendingList[i];
                p.DisposeRegistration();
                p.Completion.TrySetResult(
                    new SignalCommandResult(
                        p.CommandId,
                        p.Command,
                        SignalResult.Cancelled("Host disposed."),
                        Revision,
                        _timeProvider.GetUtcNow()
                    )
                );
            }

            _waiter.Dispose();
            _registry.Clear();
            Disposed?.Invoke();
        }

        internal IDisposable RegisterMany(IEnumerable<ISignalSection> sections, IEnumerable<ISignalNode> nodes)
        {
            ThrowIfDisposed();
            var registrations = new List<IDisposable>();
            try
            {
                foreach (var section in sections)
                {
                    if (section is null)
                    {
                        throw new ArgumentException("Sections must not contain null.", nameof(sections));
                    }

                    registrations.Add(RegisterSection(section));
                }

                foreach (var node in nodes)
                {
                    if (node is null)
                    {
                        throw new ArgumentException("Nodes must not contain null.", nameof(nodes));
                    }

                    registrations.Add(RegisterNode(node));
                }

                return new CompositeRegistration(registrations);
            }
            catch (Exception primary)
            {
                DisposeReverse(registrations, primary);
                throw;
            }
        }

        private long BumpRevision() => Interlocked.Increment(ref _revision);

        private string NextCommandId() =>
            string.Concat("cmd-", Interlocked.Increment(ref _nextCommandSeq).ToString(CultureInfo.InvariantCulture));

        private void ThrowIfDisposed()
        {
            if (IsDisposed)
            {
                throw new ObjectDisposedException(nameof(SignalHost));
            }
        }

        private static void DisposeReverse(List<IDisposable> registrations, Exception? primary = null)
        {
            List<Exception>? exceptions = null;
            for (var i = registrations.Count - 1; i >= 0; i--)
            {
                try
                {
                    registrations[i].Dispose();
                }
                catch (Exception ex)
                {
                    if (exceptions is null)
                    {
                        exceptions = new List<Exception>();
                        if (primary is not null)
                        {
                            exceptions.Add(primary);
                        }
                    }

                    exceptions.Add(ex);
                }
            }

            if (exceptions is not null)
            {
                if (exceptions.Count == 1)
                {
                    ExceptionDispatchInfo.Capture(exceptions[0]).Throw();
                }

                throw new AggregateException(exceptions);
            }
        }

        private sealed class DelegateDisposable : IDisposable
        {
            private Action? _onDispose;

            public DelegateDisposable(Action onDispose) => _onDispose = onDispose;

            public void Dispose() => Interlocked.Exchange(ref _onDispose, null)?.Invoke();
        }

        private sealed class CompositeRegistration : IDisposable
        {
            private List<IDisposable>? _registrations;

            public CompositeRegistration(List<IDisposable> registrations) => _registrations = registrations;

            public void Dispose()
            {
                var list = Interlocked.Exchange(ref _registrations, null);
                if (list is not null)
                {
                    DisposeReverse(list);
                }
            }
        }
    }
}
