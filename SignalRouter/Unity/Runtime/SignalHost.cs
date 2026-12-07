using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace UnityKits.SignalRouter
{
    public sealed class SignalHostBuilder
    {
        public const int DefaultMaxQueueSize = 1024;
        public const int DefaultMaxRetainedResults = 1024;

        private TimeProvider _timeProvider = TimeProvider.System;
        private ILoggerFactory? _loggerFactory;
        private ISignalRecordingStore? _recordingStore;
        private bool _immediateExecution;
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
                throw new ArgumentOutOfRangeException(nameof(maxQueueSize), "MaxQueueSize must be at least 1.");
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
                    "MaxRetainedResults must be at least 1."
                );
            }

            _maxRetainedResults = maxRetainedResults;
            return this;
        }

        public SignalHost Build() =>
            new SignalHost(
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
        private static readonly Action<ILogger, string, string, string, Exception?> _logCommandFailed =
            LoggerMessage.Define<string, string, string>(
                LogLevel.Warning,
                new EventId(1, "CommandFailed"),
                "Command '{CommandId}' on node '{NodeId}' failed: {Reason}"
            );

        private sealed class PendingCommand
        {
            internal PendingCommand(string commandId, SignalCommand command, CancellationToken cancellationToken)
            {
                CommandId = commandId;
                Command = command;
                CancellationToken = cancellationToken;
            }

            internal string CommandId { get; }

            internal SignalCommand Command { get; }

            internal CancellationToken CancellationToken { get; }

            internal TaskCompletionSource<SignalCommandResult> Completion { get; } =
                new TaskCompletionSource<SignalCommandResult>(TaskCreationOptions.RunContinuationsAsynchronously);

            private volatile bool _isCancelled;

            internal bool IsCancelled
            {
                get => _isCancelled;
                set => _isCancelled = value;
            }
        }

        private sealed class ActiveRecording
        {
            internal ActiveRecording(string id, DateTimeOffset startedAtUtc, SignalStateSnapshot initialSnapshot)
            {
                Id = id;
                StartedAtUtc = startedAtUtc;
                InitialSnapshot = initialSnapshot;
            }

            internal string Id { get; }

            internal DateTimeOffset StartedAtUtc { get; }

            internal SignalStateSnapshot InitialSnapshot { get; }

            internal List<SignalRecordingStep> Steps { get; } = new List<SignalRecordingStep>();
        }

        private sealed class PendingWait
        {
            internal PendingWait(
                Func<SignalStateSnapshot, bool> predicate,
                DateTimeOffset deadlineUtc,
                CancellationToken cancellationToken
            )
            {
                Predicate = predicate;
                DeadlineUtc = deadlineUtc;
                CancellationToken = cancellationToken;
            }

            internal Func<SignalStateSnapshot, bool> Predicate { get; }

            internal DateTimeOffset DeadlineUtc { get; }

            internal CancellationToken CancellationToken { get; }

            internal TaskCompletionSource<bool> Completion { get; } =
                new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            internal CancellationTokenRegistration Registration { get; set; }
        }

        private sealed class DelegateDisposable : IDisposable
        {
            private Action? _onDispose;

            internal DelegateDisposable(Action onDispose) => _onDispose = onDispose;

            public void Dispose()
            {
                var action = Interlocked.Exchange(ref _onDispose, null);
                action?.Invoke();
            }
        }

        private readonly object _gate = new object();
        private readonly TimeProvider _timeProvider;
        private readonly ILogger<SignalHost> _logger;
        private readonly ISignalRecordingStore? _recordingStore;
        private readonly bool _immediateExecution;
        private readonly int _maxQueueSize;
        private readonly int _maxRetainedResults;

        private readonly Dictionary<string, ISignalNode> _nodes = new Dictionary<string, ISignalNode>(
            StringComparer.Ordinal
        );
        private readonly Dictionary<string, Func<IReadOnlyDictionary<string, SignalValue>>> _stateProviders =
            new Dictionary<string, Func<IReadOnlyDictionary<string, SignalValue>>>(StringComparer.Ordinal);
        private readonly Queue<PendingCommand> _queue = new Queue<PendingCommand>();
        private readonly Dictionary<string, PendingCommand> _pendingById = new Dictionary<string, PendingCommand>(
            StringComparer.Ordinal
        );
        private readonly Dictionary<string, SignalCommandResult> _resultsById = new Dictionary<
            string,
            SignalCommandResult
        >(StringComparer.Ordinal);
        private readonly Queue<string> _resultOrder = new Queue<string>();
        private readonly List<PendingWait> _waits = new List<PendingWait>();

        private ActiveRecording? _activeRecording;
        private long _commandSequence;
        private long _recordingSequence;
        private long _revision;
        private bool _disposed;

        public SignalHost()
            : this(
                TimeProvider.System,
                null,
                null,
                false,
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
            _timeProvider = timeProvider ?? TimeProvider.System;
            _logger = (loggerFactory ?? NullLoggerFactory.Instance).CreateLogger<SignalHost>();
            _recordingStore = recordingStore;
            _immediateExecution = immediateExecution;
            _maxQueueSize = maxQueueSize;
            _maxRetainedResults = maxRetainedResults;
        }

        public static SignalHostBuilder Create() => new SignalHostBuilder();

        public event Action<SignalCommandResult>? CommandCompleted;

        public event Action<SignalNodeSnapshot>? NodeRegistered;

        public event Action<string>? NodeUnregistered;

        public event Action<long>? RevisionChanged;

        public event Action<bool>? IsRecordingChanged;

        public ISignalRecordingStore? RecordingStore => _recordingStore;

        public long Revision
        {
            get
            {
                lock (_gate)
                {
                    return _revision;
                }
            }
        }

        public int PendingCommandCount
        {
            get
            {
                lock (_gate)
                {
                    return _queue.Count;
                }
            }
        }

        public int NodeCount
        {
            get
            {
                lock (_gate)
                {
                    return _nodes.Count;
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

        public string? LastRecordingId { get; private set; }

        public IDisposable RegisterNode(ISignalNode node)
        {
            if (node is null)
            {
                throw new ArgumentNullException(nameof(node));
            }

            if (string.IsNullOrWhiteSpace(node.Id))
            {
                throw new ArgumentException("Node id must not be empty.", nameof(node));
            }

            long revision;
            SignalNodeSnapshot snapshot;
            lock (_gate)
            {
                ThrowIfDisposed();
                if (_nodes.ContainsKey(node.Id))
                {
                    throw new InvalidOperationException("A node with id '" + node.Id + "' is already registered.");
                }

                _nodes.Add(node.Id, node);
                _revision++;
                revision = _revision;
                snapshot = node.CaptureSnapshot();
            }

            NodeRegistered?.Invoke(snapshot);
            RevisionChanged?.Invoke(revision);
            EvaluateWaits();

            return new DelegateDisposable(() =>
            {
                bool removed;
                long nextRevision = 0;
                lock (_gate)
                {
                    if (_nodes.TryGetValue(node.Id, out var current) && ReferenceEquals(current, node))
                    {
                        _nodes.Remove(node.Id);
                        _revision++;
                        nextRevision = _revision;
                        removed = true;
                    }
                    else
                    {
                        removed = false;
                    }
                }

                if (removed)
                {
                    NodeUnregistered?.Invoke(node.Id);
                    RevisionChanged?.Invoke(nextRevision);
                    EvaluateWaits();
                }
            });
        }

        public IDisposable RegisterStateProvider(string name, Func<IReadOnlyDictionary<string, SignalValue>> provider)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("State provider name must not be empty.", nameof(name));
            }

            if (provider is null)
            {
                throw new ArgumentNullException(nameof(provider));
            }

            long revision;
            lock (_gate)
            {
                ThrowIfDisposed();
                if (_stateProviders.ContainsKey(name))
                {
                    throw new InvalidOperationException("A state provider named '" + name + "' is already registered.");
                }

                _stateProviders.Add(name, provider);
                _revision++;
                revision = _revision;
            }

            RevisionChanged?.Invoke(revision);
            EvaluateWaits();

            return new DelegateDisposable(() =>
            {
                bool removed;
                long nextRevision = 0;
                lock (_gate)
                {
                    if (_stateProviders.TryGetValue(name, out var current) && ReferenceEquals(current, provider))
                    {
                        _stateProviders.Remove(name);
                        _revision++;
                        nextRevision = _revision;
                        removed = true;
                    }
                    else
                    {
                        removed = false;
                    }
                }

                if (removed)
                {
                    RevisionChanged?.Invoke(nextRevision);
                    EvaluateWaits();
                }
            });
        }

        public IReadOnlyList<SignalNodeSnapshot> GetNodes(
            SignalNodeKind? kind = null,
            string? idPrefix = null,
            bool enabledOnly = false
        )
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                var list = new List<SignalNodeSnapshot>(_nodes.Count);
                foreach (var node in _nodes.Values)
                {
                    if (!string.IsNullOrEmpty(idPrefix) && !node.Id.StartsWith(idPrefix, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var snapshot = node.CaptureSnapshot();
                    if (kind.HasValue && snapshot.Kind != kind.Value)
                    {
                        continue;
                    }

                    if (enabledOnly && !snapshot.IsEnabled)
                    {
                        continue;
                    }

                    list.Add(snapshot);
                }

                list.Sort((left, right) => string.CompareOrdinal(left.Id, right.Id));
                return list.AsReadOnly();
            }
        }

        public bool TryGetNode(string id, out SignalNodeSnapshot? node)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                node = null;
                return false;
            }

            lock (_gate)
            {
                ThrowIfDisposed();
                if (_nodes.TryGetValue(id, out var registered))
                {
                    node = registered.CaptureSnapshot();
                    return true;
                }

                node = null;
                return false;
            }
        }

        public SignalStateSnapshot CaptureSnapshot()
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                return CaptureSnapshotUnsafe();
            }
        }

        public SignalCommandRequest Send(string nodeId, string action) =>
            new SignalCommandRequest(this, SignalCommand.For(nodeId, action));

        public SignalCommandHandle Enqueue(SignalCommand command, CancellationToken cancellationToken = default)
        {
            if (command is null)
            {
                throw new ArgumentNullException(nameof(command));
            }

            PendingCommand pending;
            lock (_gate)
            {
                ThrowIfDisposed();
                var id = "cmd-" + (++_commandSequence).ToString(CultureInfo.InvariantCulture);

                if (cancellationToken.IsCancellationRequested)
                {
                    var cancelled = new SignalCommandResult(
                        id,
                        command,
                        SignalStatus.Cancelled,
                        "Cancelled",
                        "The command was cancelled before execution.",
                        _timeProvider.GetUtcNow()
                    );
                    RecordResultUnsafe(cancelled);
                    return new SignalCommandHandle(id, Task.FromResult(cancelled));
                }

                if (_queue.Count >= _maxQueueSize)
                {
                    var rejected = new SignalCommandResult(
                        id,
                        command,
                        SignalStatus.Rejected,
                        "QueueFull",
                        "The host command queue is full.",
                        _timeProvider.GetUtcNow()
                    );
                    RecordResultUnsafe(rejected);
                    return new SignalCommandHandle(id, Task.FromResult(rejected));
                }

                pending = new PendingCommand(id, command, cancellationToken);
                _queue.Enqueue(pending);
                _pendingById[id] = pending;
            }

            if (_immediateExecution)
            {
                ProcessPending(1);
            }

            return new SignalCommandHandle(pending.CommandId, pending.Completion.Task);
        }

        public Task<SignalCommandResult> SendAsync(SignalCommand command, CancellationToken cancellationToken = default)
        {
            var handle = Enqueue(command, cancellationToken);
            return handle.Completion;
        }

        public bool TryGetCommand(string commandId, out SignalCommandResult? result)
        {
            if (string.IsNullOrWhiteSpace(commandId))
            {
                result = null;
                return false;
            }

            lock (_gate)
            {
                ThrowIfDisposed();
                if (_resultsById.TryGetValue(commandId, out var completed))
                {
                    result = completed;
                    return true;
                }

                if (_pendingById.TryGetValue(commandId, out var pending))
                {
                    result = new SignalCommandResult(
                        pending.CommandId,
                        pending.Command,
                        SignalStatus.Pending,
                        null,
                        null,
                        default
                    );
                    return true;
                }

                result = null;
                return false;
            }
        }

        public bool CancelCommand(string commandId)
        {
            if (string.IsNullOrWhiteSpace(commandId))
            {
                return false;
            }

            lock (_gate)
            {
                ThrowIfDisposed();
                if (_pendingById.TryGetValue(commandId, out var pending))
                {
                    pending.IsCancelled = true;
                    return true;
                }

                return false;
            }
        }

        public int ProcessPending(int maxCommands = int.MaxValue)
        {
            if (maxCommands < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxCommands), "maxCommands must be at least 1.");
            }

            var processed = 0;
            while (processed < maxCommands)
            {
                PendingCommand? next;
                lock (_gate)
                {
                    if (_disposed || _queue.Count == 0)
                    {
                        break;
                    }

                    next = _queue.Dequeue();
                }

                var result = ExecuteSingle(next);
                SignalCommandResult completedResult;
                long revision;
                lock (_gate)
                {
                    _pendingById.Remove(next.CommandId);
                    completedResult = result;
                    RecordResultUnsafe(completedResult);
                    _revision++;
                    revision = _revision;

                    if (_activeRecording is not null)
                    {
                        var afterSnapshot = CaptureSnapshotUnsafe();
                        _activeRecording.Steps.Add(
                            new SignalRecordingStep(
                                _activeRecording.Steps.Count + 1,
                                next.Command,
                                completedResult,
                                afterSnapshot
                            )
                        );
                    }
                }

                next.Completion.TrySetResult(completedResult);
                CommandCompleted?.Invoke(completedResult);
                RevisionChanged?.Invoke(revision);
                processed++;
            }

            EvaluateWaits();
            return processed;
        }

        public Task<bool> WaitForAsync(
            Func<SignalStateSnapshot, bool> predicate,
            TimeSpan timeout,
            CancellationToken cancellationToken = default
        )
        {
            if (predicate is null)
            {
                throw new ArgumentNullException(nameof(predicate));
            }

            if (timeout < TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(timeout), "Timeout must be non-negative.");
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return Task.FromCanceled<bool>(cancellationToken);
            }

            lock (_gate)
            {
                ThrowIfDisposed();
                var current = CaptureSnapshotUnsafe();
                if (predicate(current))
                {
                    return Task.FromResult(true);
                }

                if (timeout == TimeSpan.Zero)
                {
                    return Task.FromResult(false);
                }

                var wait = new PendingWait(predicate, _timeProvider.GetUtcNow() + timeout, cancellationToken);
                if (cancellationToken.CanBeCanceled)
                {
                    wait.Registration = cancellationToken.Register(() =>
                        wait.Completion.TrySetCanceled(cancellationToken)
                    );
                }

                _waits.Add(wait);
                return wait.Completion.Task;
            }
        }

        public Task<bool> WaitForNodeAsync(
            string nodeId,
            TimeSpan timeout,
            SignalValue? expectedValue = null,
            bool? expectedEnabled = null,
            CancellationToken cancellationToken = default
        )
        {
            if (string.IsNullOrWhiteSpace(nodeId))
            {
                throw new ArgumentException("Node id must not be empty.", nameof(nodeId));
            }

            return WaitForAsync(
                snapshot =>
                {
                    if (!snapshot.TryGetNode(nodeId, out var node) || node is null)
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
                timeout,
                cancellationToken
            );
        }

        public string StartRecording(string? recordingId = null)
        {
            string id;
            lock (_gate)
            {
                ThrowIfDisposed();
                if (_activeRecording is not null)
                {
                    throw new InvalidOperationException("A recording is already active: " + _activeRecording.Id);
                }

                id = string.IsNullOrWhiteSpace(recordingId)
                    ? "rec-" + (++_recordingSequence).ToString(CultureInfo.InvariantCulture)
                    : recordingId!;
                var snapshot = CaptureSnapshotUnsafe();
                _activeRecording = new ActiveRecording(id, _timeProvider.GetUtcNow(), snapshot);
            }

            IsRecordingChanged?.Invoke(true);
            return id;
        }

        public SignalRecording StopRecording()
        {
            SignalRecording recording;
            lock (_gate)
            {
                ThrowIfDisposed();
                if (_activeRecording is null)
                {
                    throw new InvalidOperationException("No recording is currently active.");
                }

                var active = _activeRecording;
                _activeRecording = null;
                var finalSnapshot = CaptureSnapshotUnsafe();
                recording = new SignalRecording(
                    active.Id,
                    active.StartedAtUtc,
                    _timeProvider.GetUtcNow(),
                    active.InitialSnapshot,
                    active.Steps,
                    finalSnapshot
                );
                LastRecordingId = recording.Id;
            }

            _recordingStore?.Save(recording);
            IsRecordingChanged?.Invoke(false);
            return recording;
        }

        public void Dispose()
        {
            List<PendingCommand> cancelledCommands;
            List<PendingWait> cancelledWaits;
            bool wasRecording;

            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                cancelledCommands = new List<PendingCommand>(_queue);
                _queue.Clear();
                _pendingById.Clear();
                cancelledWaits = new List<PendingWait>(_waits);
                _waits.Clear();
                wasRecording = _activeRecording is not null;
                _activeRecording = null;
            }

            var now = _timeProvider.GetUtcNow();
            for (var i = 0; i < cancelledCommands.Count; i++)
            {
                var pending = cancelledCommands[i];
                pending.Completion.TrySetResult(
                    new SignalCommandResult(
                        pending.CommandId,
                        pending.Command,
                        SignalStatus.Cancelled,
                        "HostDisposed",
                        "The host was disposed before the command executed.",
                        now
                    )
                );
            }

            for (var i = 0; i < cancelledWaits.Count; i++)
            {
                cancelledWaits[i].Registration.Dispose();
                cancelledWaits[i].Completion.TrySetResult(false);
            }

            if (wasRecording)
            {
                IsRecordingChanged?.Invoke(false);
            }
        }

        private SignalCommandResult ExecuteSingle(PendingCommand pending)
        {
            var now = _timeProvider.GetUtcNow();
            if (pending.IsCancelled || pending.CancellationToken.IsCancellationRequested)
            {
                return new SignalCommandResult(
                    pending.CommandId,
                    pending.Command,
                    SignalStatus.Cancelled,
                    "Cancelled",
                    "The command was cancelled before execution.",
                    now
                );
            }

            ISignalNode? node;
            lock (_gate)
            {
                _nodes.TryGetValue(pending.Command.NodeId, out node);
            }

            if (node is null)
            {
                return new SignalCommandResult(
                    pending.CommandId,
                    pending.Command,
                    SignalStatus.Rejected,
                    "NodeNotFound",
                    "Node not found: " + pending.Command.NodeId,
                    now
                );
            }

            try
            {
                var task = node.ExecuteAsync(pending.Command, pending.CancellationToken);
                var result = task.IsCompleted ? task.Result : task.AsTask().GetAwaiter().GetResult();
                var completedAt = _timeProvider.GetUtcNow();
                if (!result.IsSuccess && result.Status == SignalStatus.Failed)
                {
                    _logCommandFailed(
                        _logger,
                        pending.CommandId,
                        pending.Command.NodeId,
                        result.ErrorMessage ?? result.ErrorCode ?? "Failed",
                        null
                    );
                }

                return new SignalCommandResult(
                    pending.CommandId,
                    pending.Command,
                    result.Status,
                    result.ErrorCode,
                    result.ErrorMessage,
                    completedAt
                );
            }
            catch (OperationCanceledException)
            {
                return new SignalCommandResult(
                    pending.CommandId,
                    pending.Command,
                    SignalStatus.Cancelled,
                    "Cancelled",
                    "The command was cancelled.",
                    _timeProvider.GetUtcNow()
                );
            }
            catch (Exception exception)
            {
                _logCommandFailed(_logger, pending.CommandId, pending.Command.NodeId, exception.Message, exception);
                return new SignalCommandResult(
                    pending.CommandId,
                    pending.Command,
                    SignalStatus.Failed,
                    "UnhandledException",
                    exception.Message,
                    _timeProvider.GetUtcNow()
                );
            }
        }

        private void EvaluateWaits()
        {
            List<PendingWait>? resolved = null;
            List<PendingWait>? timedOut = null;

            lock (_gate)
            {
                if (_disposed || _waits.Count == 0)
                {
                    return;
                }

                var now = _timeProvider.GetUtcNow();
                var snapshot = CaptureSnapshotUnsafe();

                for (var i = _waits.Count - 1; i >= 0; i--)
                {
                    var wait = _waits[i];
                    if (wait.Completion.Task.IsCompleted)
                    {
                        wait.Registration.Dispose();
                        _waits.RemoveAt(i);
                        continue;
                    }

                    if (wait.Predicate(snapshot))
                    {
                        _waits.RemoveAt(i);
                        resolved ??= new List<PendingWait>();
                        resolved.Add(wait);
                    }
                    else if (now >= wait.DeadlineUtc)
                    {
                        _waits.RemoveAt(i);
                        timedOut ??= new List<PendingWait>();
                        timedOut.Add(wait);
                    }
                }
            }

            if (resolved is not null)
            {
                for (var i = 0; i < resolved.Count; i++)
                {
                    resolved[i].Registration.Dispose();
                    resolved[i].Completion.TrySetResult(true);
                }
            }

            if (timedOut is not null)
            {
                for (var i = 0; i < timedOut.Count; i++)
                {
                    timedOut[i].Registration.Dispose();
                    timedOut[i].Completion.TrySetResult(false);
                }
            }
        }

        private SignalStateSnapshot CaptureSnapshotUnsafe()
        {
            var nodes = new List<SignalNodeSnapshot>(_nodes.Count);
            foreach (var node in _nodes.Values)
            {
                nodes.Add(node.CaptureSnapshot());
            }

            Dictionary<string, IReadOnlyDictionary<string, SignalValue>>? states = null;
            if (_stateProviders.Count > 0)
            {
                states = new Dictionary<string, IReadOnlyDictionary<string, SignalValue>>(
                    _stateProviders.Count,
                    StringComparer.Ordinal
                );
                foreach (var pair in _stateProviders)
                {
                    var values = pair.Value();
                    if (values is not null)
                    {
                        states[pair.Key] = values;
                    }
                }
            }

            return new SignalStateSnapshot(_revision, _timeProvider.GetUtcNow(), nodes, states);
        }

        private void RecordResultUnsafe(SignalCommandResult result)
        {
            _resultsById[result.CommandId] = result;
            _resultOrder.Enqueue(result.CommandId);
            while (_resultOrder.Count > _maxRetainedResults)
            {
                var oldest = _resultOrder.Dequeue();
                _resultsById.Remove(oldest);
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(SignalHost));
            }
        }
    }
}
