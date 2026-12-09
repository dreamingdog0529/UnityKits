using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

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

    public sealed class SignalHost : IDisposable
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

        public SignalSectionSnapshot? CaptureSection(string name)
        {
            if (name is null)
            {
                throw new ArgumentNullException(nameof(name));
            }

            return _registry.TryGetSection(name, out var section) ? SignalSection.CaptureSafe(section) : null;
        }

        public bool TryGetSection(string name, [NotNullWhen(true)] out SignalSectionSnapshot? section)
        {
            section = CaptureSection(name);
            return section is not null;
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

        public SignalCommandRequest Send(string nodeId, string action)
        {
            ThrowIfDisposed();
            return new SignalCommandRequest(this, nodeId, action);
        }

        public SignalCommandHandle Enqueue(SignalCommand command, CancellationToken cancellationToken = default)
        {
            ThrowIfDisposed();
            if (command is null)
            {
                throw new ArgumentNullException(nameof(command));
            }

            var commandId = NextCommandId();
            if (cancellationToken.IsCancellationRequested)
            {
                var cancelled = RecordCompletedCommand(commandId, command, SignalResult.Cancelled());
                return new SignalCommandHandle(commandId, Task.FromResult(cancelled));
            }

            if (_immediateExecution)
            {
                var task = ExecuteImmediateAsync(commandId, command, cancellationToken);
                return new SignalCommandHandle(commandId, task);
            }

            var pending = new PendingCommand(commandId, command, cancellationToken);
            lock (_gate)
            {
                ThrowIfDisposed();
                if (_pendingById.Count >= _maxQueueSize)
                {
                    var rejected = new SignalCommandResult(
                        commandId,
                        command,
                        SignalResult.Rejected("QueueFull", $"Command queue limit ({_maxQueueSize}) exceeded."),
                        Revision,
                        _timeProvider.GetUtcNow()
                    );
                    StoreCompletedResultUnsafe(rejected);
                    return new SignalCommandHandle(commandId, Task.FromResult(rejected));
                }

                _pendingQueue.Enqueue(pending);
                _pendingById.Add(commandId, pending);
            }

            if (cancellationToken.CanBeCanceled)
            {
                var reg = cancellationToken.Register(
                    static state =>
                    {
                        var (host, id) = ((SignalHost, string))state!;
                        host.CancelCommand(id);
                    },
                    (this, commandId)
                );
                pending.AttachCancellationRegistration(reg);
            }

            return new SignalCommandHandle(commandId, pending.Completion.Task);
        }

        public Task<SignalCommandResult> SendAsync(
            SignalCommand command,
            CancellationToken cancellationToken = default
        ) => Enqueue(command, cancellationToken).Completion;

        public SignalCommandResult Execute(SignalCommand command)
        {
            ThrowIfDisposed();
            if (command is null)
            {
                throw new ArgumentNullException(nameof(command));
            }

            var commandId = NextCommandId();
            var valueTask = ExecuteNodeCore(command, CancellationToken.None);
            if (valueTask.IsCompleted)
            {
                var result = CompleteValueTaskSafely(valueTask);
                return RecordCompletedCommand(commandId, command, result);
            }

            // Asynchronous node: await completion in background and return pending-to-completed result.
            var asyncTask = FinishAsyncCommand(commandId, command, valueTask);
            return asyncTask.GetAwaiter().GetResult();
        }

        public bool TryGetCommand(string commandId, [NotNullWhen(true)] out SignalCommandResult? result)
        {
            if (string.IsNullOrWhiteSpace(commandId))
            {
                result = null;
                return false;
            }

            lock (_gate)
            {
                if (_completedById.TryGetValue(commandId, out result))
                {
                    return true;
                }

                if (_pendingById.TryGetValue(commandId, out var pending))
                {
                    result = new SignalCommandResult(
                        commandId,
                        pending.Command,
                        default,
                        Revision,
                        _timeProvider.GetUtcNow()
                    );
                    return true;
                }
            }

            result = null;
            return false;
        }

        public bool CancelCommand(string commandId)
        {
            if (string.IsNullOrWhiteSpace(commandId))
            {
                return false;
            }

            PendingCommand? pending;
            lock (_gate)
            {
                if (!_pendingById.TryGetValue(commandId, out pending))
                {
                    return false;
                }

                _pendingById.Remove(commandId);
            }

            pending.DisposeRegistration();
            var completed = RecordCompletedCommand(commandId, pending.Command, SignalResult.Cancelled());
            pending.Completion.TrySetResult(completed);
            return true;
        }

        public int ProcessPending(int maxCommands = int.MaxValue)
        {
            if (maxCommands < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxCommands), maxCommands, "Must be at least 1.");
            }

            if (IsDisposed)
            {
                return 0;
            }

            var processed = 0;
            while (processed < maxCommands && !IsDisposed)
            {
                PendingCommand? next = null;
                lock (_gate)
                {
                    while (_pendingQueue.Count > 0)
                    {
                        var candidate = _pendingQueue.Dequeue();
                        if (_pendingById.Remove(candidate.CommandId))
                        {
                            next = candidate;
                            break;
                        }
                    }
                }

                if (next is null)
                {
                    break;
                }

                next.DisposeRegistration();
                processed++;

                if (next.CancellationToken.IsCancellationRequested)
                {
                    var cancelled = RecordCompletedCommand(next.CommandId, next.Command, SignalResult.Cancelled());
                    next.Completion.TrySetResult(cancelled);
                    continue;
                }

                var valueTask = ExecuteNodeCore(next.Command, next.CancellationToken);
                if (valueTask.IsCompleted)
                {
                    var signalResult = CompleteValueTaskSafely(valueTask);
                    var completed = RecordCompletedCommand(next.CommandId, next.Command, signalResult);
                    next.Completion.TrySetResult(completed);
                }
                else
                {
                    _ = CompletePendingAsync(next, valueTask);
                }
            }

            return processed;
        }

        public Task<bool> WaitForAsync(
            Func<SignalStateSnapshot, bool> predicate,
            TimeSpan timeout,
            CancellationToken cancellationToken = default
        )
        {
            ThrowIfDisposed();
            if (predicate is null)
            {
                throw new ArgumentNullException(nameof(predicate));
            }

            if (timeout < TimeSpan.Zero && timeout != Timeout.InfiniteTimeSpan)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(timeout),
                    timeout,
                    "Timeout must be non-negative or Infinite."
                );
            }

            return _waiter.WaitForAsync(CaptureSnapshot, predicate, timeout, cancellationToken);
        }

        public Task<bool> WaitForNodeAsync(
            string nodeId,
            SignalValue? expectedValue = null,
            bool? expectedEnabled = null,
            TimeSpan? timeout = null,
            CancellationToken cancellationToken = default
        )
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                throw new ArgumentException("Node id must not be empty or whitespace.", nameof(nodeId));
            }

            return WaitForAsync(
                snapshot =>
                {
                    if (!snapshot.TryGetNode(nodeId, out var node))
                    {
                        return false;
                    }

                    if (expectedEnabled.HasValue && node.IsEnabled != expectedEnabled.Value)
                    {
                        return false;
                    }

                    if (expectedValue.HasValue && !node.Value.Equals(expectedValue.Value))
                    {
                        return false;
                    }

                    return true;
                },
                timeout ?? TimeSpan.FromSeconds(5),
                cancellationToken
            );
        }

        public string StartRecording(string? recordingId = null)
        {
            ThrowIfDisposed();
            if (recordingId is not null && string.IsNullOrWhiteSpace(recordingId))
            {
                throw new ArgumentException("Recording id must not be empty or whitespace.", nameof(recordingId));
            }

            var initialSnapshot = CaptureSnapshot();
            string id;
            lock (_gate)
            {
                ThrowIfDisposed();
                if (_activeRecording is not null)
                {
                    throw new InvalidOperationException("A recording session is already active.");
                }

                id = recordingId
                    ?? string.Concat(
                        "rec-",
                        Interlocked.Increment(ref _nextRecordingSeq).ToString(CultureInfo.InvariantCulture)
                    );
                _activeRecording = new ActiveRecording(id, _timeProvider.GetUtcNow(), initialSnapshot);
            }

            IsRecordingChanged?.Invoke(true);
            Changed?.Invoke();
            return id;
        }

        public SignalRecording StopRecording()
        {
            ThrowIfDisposed();
            var finalSnapshot = CaptureSnapshot();
            ActiveRecording active;
            lock (_gate)
            {
                if (_activeRecording is null)
                {
                    throw new InvalidOperationException("No recording session is currently active.");
                }

                active = _activeRecording;
                _activeRecording = null;
                _lastRecordingId = active.Id;
            }

            var recording = new SignalRecording(
                active.Id,
                active.StartedAtUtc,
                _timeProvider.GetUtcNow(),
                active.InitialSnapshot,
                finalSnapshot,
                active.Steps
            );

            try
            {
                _recordingStore?.Save(recording);
            }
            finally
            {
                IsRecordingChanged?.Invoke(false);
                Changed?.Invoke();
            }

            return recording;
        }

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

        private async Task<SignalCommandResult> ExecuteImmediateAsync(
            string commandId,
            SignalCommand command,
            CancellationToken cancellationToken
        )
        {
            var valueTask = ExecuteNodeCore(command, cancellationToken);
            return await FinishAsyncCommand(commandId, command, valueTask).ConfigureAwait(false);
        }

        private async Task CompletePendingAsync(PendingCommand pending, ValueTask<SignalResult> valueTask)
        {
            var completed = await FinishAsyncCommand(pending.CommandId, pending.Command, valueTask)
                .ConfigureAwait(false);
            pending.Completion.TrySetResult(completed);
        }

        private async Task<SignalCommandResult> FinishAsyncCommand(
            string commandId,
            SignalCommand command,
            ValueTask<SignalResult> valueTask
        )
        {
            SignalResult result;
            try
            {
                result = await valueTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                result = SignalResult.Cancelled();
            }
            catch (Exception ex)
            {
                _logCommandException(_logger, commandId, command.NodeId, ex);
                result = SignalResult.Failed("UnhandledException", ex.Message);
            }

            return RecordCompletedCommand(commandId, command, result);
        }

        private ValueTask<SignalResult> ExecuteNodeCore(SignalCommand command, CancellationToken cancellationToken)
        {
            if (!_registry.TryGetNode(command.NodeId, out var node))
            {
                return new ValueTask<SignalResult>(
                    SignalResult.Rejected("NodeNotFound", $"Node '{command.NodeId}' is not registered.")
                );
            }

            try
            {
                return node.ExecuteAsync(command, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return new ValueTask<SignalResult>(SignalResult.Cancelled());
            }
            catch (Exception ex)
            {
                _logNodeException(_logger, command.NodeId, ex);
                return new ValueTask<SignalResult>(SignalResult.Failed("UnhandledException", ex.Message));
            }
        }

        private SignalResult CompleteValueTaskSafely(ValueTask<SignalResult> valueTask)
        {
            try
            {
                return valueTask.GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                return SignalResult.Cancelled();
            }
            catch (Exception ex)
            {
                _logValueTaskException(_logger, ex);
                return SignalResult.Failed("UnhandledException", ex.Message);
            }
        }

        private SignalCommandResult RecordCompletedCommand(string commandId, SignalCommand command, SignalResult result)
        {
            var rev = result.IsSuccess ? BumpRevision() : Revision;
            var now = _timeProvider.GetUtcNow();
            var completed = new SignalCommandResult(commandId, command, result, rev, now);

            lock (_gate)
            {
                StoreCompletedResultUnsafe(completed);
                if (_activeRecording is not null)
                {
                    var elapsed = now - _activeRecording.StartedAtUtc;
                    _activeRecording.Steps.Add(new SignalRecordingStep(elapsed, command, result));
                }
            }

            CommandCompleted?.Invoke(completed);
            if (result.IsSuccess)
            {
                RevisionChanged?.Invoke(rev);
                Changed?.Invoke();
            }

            _waiter.NotifyStateChanged(CaptureSnapshot);
            return completed;
        }

        private void StoreCompletedResultUnsafe(SignalCommandResult completed)
        {
            if (!_completedById.ContainsKey(completed.CommandId))
            {
                _completedOrder.Enqueue(completed.CommandId);
            }

            _completedById[completed.CommandId] = completed;
            while (_completedOrder.Count > _maxRetainedResults)
            {
                var evicted = _completedOrder.Dequeue();
                _completedById.Remove(evicted);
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

        private sealed class PendingCommand
        {
            private const int StateNone = 0;
            private const int StateAttached = 1;
            private const int StateDisposed = 2;

            private CancellationTokenRegistration _registration;
            private int _registrationState;

            public PendingCommand(string commandId, SignalCommand command, CancellationToken cancellationToken)
            {
                CommandId = commandId;
                Command = command;
                CancellationToken = cancellationToken;
            }

            public string CommandId { get; }

            public SignalCommand Command { get; }

            public CancellationToken CancellationToken { get; }

            public TaskCompletionSource<SignalCommandResult> Completion { get; } =
                new(TaskCreationOptions.RunContinuationsAsynchronously);

            public void AttachCancellationRegistration(CancellationTokenRegistration registration)
            {
                _registration = registration;
                if (Interlocked.CompareExchange(ref _registrationState, StateAttached, StateNone) != StateNone)
                {
                    registration.Dispose();
                }
            }

            public void DisposeRegistration()
            {
                if (Interlocked.Exchange(ref _registrationState, StateDisposed) == StateAttached)
                {
                    _registration.Dispose();
                }
            }
        }

        private sealed class ActiveRecording
        {
            public ActiveRecording(string id, DateTimeOffset startedAtUtc, SignalStateSnapshot initialSnapshot)
            {
                Id = id;
                StartedAtUtc = startedAtUtc;
                InitialSnapshot = initialSnapshot;
            }

            public string Id { get; }

            public DateTimeOffset StartedAtUtc { get; }

            public SignalStateSnapshot InitialSnapshot { get; }

            public List<SignalRecordingStep> Steps { get; } = new();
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
