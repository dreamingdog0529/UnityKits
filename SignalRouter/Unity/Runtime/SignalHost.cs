using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace UnityKits.SignalRouter
{
    /// <summary>
    /// <see cref="SignalHost"/> の構成と構築を行う Fluent ビルダー。
    /// </summary>
    public sealed class SignalHostBuilder
    {
        /// <summary>キューに入れられるコマンド数の既定の最大値。</summary>
        public const int DefaultMaxQueueSize = 1024;

        /// <summary>保持される完了済みコマンド結果数の既定の最大値。</summary>
        public const int DefaultMaxRetainedResults = 1024;

        private TimeProvider _timeProvider = TimeProvider.System;
        private ILoggerFactory? _loggerFactory;
        private ISignalRecordingStore? _recordingStore;
        private bool _immediateExecution;
        private int _maxQueueSize = DefaultMaxQueueSize;
        private int _maxRetainedResults = DefaultMaxRetainedResults;

        internal SignalHostBuilder() { }

        /// <summary>タイムスタンプと待機タイマーに使う <see cref="TimeProvider"/> を構成する。</summary>
        public SignalHostBuilder WithTimeProvider(TimeProvider timeProvider)
        {
            _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
            return this;
        }

        /// <summary>ホストの診断に使う <see cref="ILoggerFactory"/> を構成する。</summary>
        public SignalHostBuilder WithLoggerFactory(ILoggerFactory? loggerFactory)
        {
            _loggerFactory = loggerFactory;
            return this;
        }

        /// <summary>停止した記録の永続化に使う <see cref="ISignalRecordingStore"/> を構成する。</summary>
        public SignalHostBuilder WithRecordingStore(ISignalRecordingStore? recordingStore)
        {
            _recordingStore = recordingStore;
            return this;
        }

        /// <summary>キューに入れられたコマンドを呼び出し元スレッドですぐに実行するかどうかを構成する。</summary>
        public SignalHostBuilder WithImmediateExecution(bool enabled = true)
        {
            _immediateExecution = enabled;
            return this;
        }

        /// <summary>キューに許可される保留中コマンドの最大数を構成する。</summary>
        public SignalHostBuilder WithMaxQueueSize(int maxQueueSize)
        {
            if (maxQueueSize < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxQueueSize), "MaxQueueSize must be at least 1.");
            }

            _maxQueueSize = maxQueueSize;
            return this;
        }

        /// <summary>検索用に保持される完了済みコマンド結果の最大数を構成する。</summary>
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

        /// <summary>構成されたオプションで <see cref="SignalHost"/> の新しいインスタンスを構築する。</summary>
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

    /// <summary>
    /// 中央のコマンドルーター、ノードレジストリ、スナップショットプロバイダー、およびセッションレコーダー。
    /// </summary>
    public sealed class SignalHost : IDisposable
    {
        private static readonly Action<ILogger, string, string, string, Exception?> _logCommandFailed =
            LoggerMessage.Define<string, string, string>(
                LogLevel.Warning,
                new EventId(1, "CommandFailed"),
                "Command '{CommandId}' on node '{NodeId}' failed: {Reason}"
            );

        private static readonly Action<ILogger, string, Exception?> _logEventHandlerFailed =
            LoggerMessage.Define<string>(
                LogLevel.Error,
                new EventId(2, "EventHandlerFailed"),
                "Event handler for '{EventName}' threw an unhandled exception."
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
                SignalHost host,
                Func<SignalStateSnapshot, bool>? predicate,
                string? nodeId,
                SignalValue? expectedValue,
                bool? expectedEnabled,
                DateTimeOffset deadlineUtc,
                CancellationToken cancellationToken
            )
            {
                Host = host;
                Predicate = predicate;
                NodeId = nodeId;
                ExpectedValue = expectedValue;
                ExpectedEnabled = expectedEnabled;
                DeadlineUtc = deadlineUtc;
                CancellationToken = cancellationToken;
            }

            internal SignalHost Host { get; }

            internal Func<SignalStateSnapshot, bool>? Predicate { get; }

            internal string? NodeId { get; }

            internal SignalValue? ExpectedValue { get; }

            internal bool? ExpectedEnabled { get; }

            internal DateTimeOffset DeadlineUtc { get; }

            internal CancellationToken CancellationToken { get; }

            internal TaskCompletionSource<bool> Completion { get; } =
                new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            internal CancellationTokenRegistration Registration { get; set; }

            internal ITimer? Timer { get; set; }

            private int _cleanedUp;

            internal void Cleanup()
            {
                if (Interlocked.Exchange(ref _cleanedUp, 1) != 0)
                {
                    return;
                }

                Registration.Dispose();
                Timer?.Dispose();
            }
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
        private string? _lastRecordingId;
        private long _commandSequence;
        private long _recordingSequence;
        private long _revision;
        private int _pendingCount;
        private int _waitCount;
        private bool _disposed;

        /// <summary>既定のオプションで <see cref="SignalHost"/> の新しいインスタンスを初期化する。</summary>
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

        /// <summary>新しいホストを構成するための <see cref="SignalHostBuilder"/> を作成する。</summary>
        public static SignalHostBuilder Create() => new SignalHostBuilder();

        /// <summary>キューに入れられたコマンドの実行が完了したときに発生する。</summary>
        public event Action<SignalCommandResult>? CommandCompleted;

        /// <summary>ノードがホストに登録されたときに発生する。</summary>
        public event Action<SignalNodeSnapshot>? NodeRegistered;

        /// <summary>ノードがホストから登録解除されたときに発生する。</summary>
        public event Action<string>? NodeUnregistered;

        /// <summary>ホスト状態のリビジョンが進んだときに発生する。</summary>
        public event Action<long>? RevisionChanged;

        /// <summary>記録が開始または停止したときに発生する。</summary>
        public event Action<bool>? IsRecordingChanged;

        internal event Action? Disposed;

        internal bool IsDisposed => Volatile.Read(ref _disposed);

        /// <summary>構成された記録ストアがあれば取得する。</summary>
        public ISignalRecordingStore? RecordingStore => _recordingStore;

        /// <summary>現在の単調増加するホストリビジョンを取得する。</summary>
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

        /// <summary>現在実行のためにキューに入れられているコマンド数を取得する。</summary>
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

        /// <summary>現在登録されているノード数を取得する。</summary>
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

        /// <summary>記録セッションが現在アクティブかどうかを示す値を取得する。</summary>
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

        /// <summary>アクティブな記録セッションの識別子を取得する。記録中でない場合は <c>null</c>。</summary>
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

        /// <summary>最も最近完了し保存された記録セッションの識別子があれば取得する。</summary>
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

        /// <summary>シグナルノードを登録し、登録を解除する破棄可能なハンドルを返す。</summary>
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

                snapshot = node.CaptureSnapshot();
                _nodes.Add(node.Id, node);
                _revision++;
                revision = _revision;
            }

            InvokeEventSafely(NodeRegistered, snapshot, nameof(NodeRegistered));
            InvokeEventSafely(RevisionChanged, revision, nameof(RevisionChanged));
            EvaluateWaits();

            return new DelegateDisposable(() =>
            {
                bool removed;
                long nextRevision = 0;
                lock (_gate)
                {
                    if (!_disposed && _nodes.TryGetValue(node.Id, out var current) && ReferenceEquals(current, node))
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
                    InvokeEventSafely(NodeUnregistered, node.Id, nameof(NodeUnregistered));
                    InvokeEventSafely(RevisionChanged, nextRevision, nameof(RevisionChanged));
                    EvaluateWaits();
                }
            });
        }

        /// <summary>名前付きの状態プロバイダーを登録し、登録を解除する破棄可能なハンドルを返す。</summary>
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

            InvokeEventSafely(RevisionChanged, revision, nameof(RevisionChanged));
            EvaluateWaits();

            return new DelegateDisposable(() =>
            {
                bool removed;
                long nextRevision = 0;
                lock (_gate)
                {
                    if (
                        !_disposed
                        && _stateProviders.TryGetValue(name, out var current)
                        && ReferenceEquals(current, provider)
                    )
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
                    InvokeEventSafely(RevisionChanged, nextRevision, nameof(RevisionChanged));
                    EvaluateWaits();
                }
            });
        }

        /// <summary>任意のフィルターに一致する登録済みノードのスナップショットを取得する。</summary>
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

        /// <summary>識別子による単一の登録済みノードのスナップショットの取得を試みる。</summary>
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

        /// <summary>すべてのノードと状態プロバイダーの完全な <see cref="SignalStateSnapshot"/> を取得する。</summary>
        public SignalStateSnapshot CaptureSnapshot()
        {
            lock (_gate)
            {
                ThrowIfDisposed();
                return CaptureSnapshotUnsafe();
            }
        }

        /// <summary>指定したノードとアクションを対象とする Fluent コマンドリクエストを作成する。</summary>
        public SignalCommandRequest Send(string nodeId, string action) =>
            new SignalCommandRequest(this, SignalCommand.For(nodeId, action));

        /// <summary>コマンドを実行のためにキューに入れ、そのハンドルを返す。</summary>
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
                Volatile.Write(ref _pendingCount, _queue.Count);
            }

            if (_immediateExecution)
            {
                ProcessPending(1);
            }

            return new SignalCommandHandle(pending.CommandId, pending.Completion.Task);
        }

        /// <summary>コマンドをキューに入れ、その結果で完了するタスクを返す。</summary>
        public Task<SignalCommandResult> SendAsync(SignalCommand command, CancellationToken cancellationToken = default)
        {
            var handle = Enqueue(command, cancellationToken);
            return handle.Completion;
        }

        /// <summary>コマンド識別子の現在または完了した結果の取得を試みる。</summary>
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

        /// <summary>保留中のキュー内コマンドを実行前にキャンセル済みとしてマークする。</summary>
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

        /// <summary>最大 <paramref name="maxCommands"/> 件のキュー内コマンドを処理し、保留中の待機を評価する。</summary>
        public int ProcessPending(int maxCommands = int.MaxValue)
        {
            if (maxCommands < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxCommands), "maxCommands must be at least 1.");
            }

            if (Volatile.Read(ref _pendingCount) == 0 && Volatile.Read(ref _waitCount) == 0)
            {
                return 0;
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
                    Volatile.Write(ref _pendingCount, _queue.Count);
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
                        try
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
                        catch (Exception exception)
                        {
                            _logCommandFailed(
                                _logger,
                                next.CommandId,
                                next.Command.NodeId,
                                "Failed to capture recording snapshot: " + exception.Message,
                                exception
                            );
                        }
                    }
                }

                next.Completion.TrySetResult(completedResult);
                InvokeEventSafely(CommandCompleted, completedResult, nameof(CommandCompleted));
                InvokeEventSafely(RevisionChanged, revision, nameof(RevisionChanged));
                processed++;
            }

            EvaluateWaits();
            return processed;
        }

        /// <summary><paramref name="predicate"/> がホスト状態に対して <c>true</c> を返すか、<paramref name="timeout"/> が経過するまで待機する。</summary>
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

                var wait = new PendingWait(
                    this,
                    predicate,
                    nodeId: null,
                    expectedValue: null,
                    expectedEnabled: null,
                    _timeProvider.GetUtcNow() + timeout,
                    cancellationToken
                );
                RegisterWaitUnsafe(wait, timeout, cancellationToken);
                return wait.Completion.Task;
            }
        }

        /// <summary>指定したノードが期待される値や有効状態に一致するか、<paramref name="timeout"/> が経過するまで待機する。</summary>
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
                if (MatchesNodeUnsafe(nodeId, expectedValue, expectedEnabled))
                {
                    return Task.FromResult(true);
                }

                if (timeout == TimeSpan.Zero)
                {
                    return Task.FromResult(false);
                }

                var wait = new PendingWait(
                    this,
                    predicate: null,
                    nodeId,
                    expectedValue,
                    expectedEnabled,
                    _timeProvider.GetUtcNow() + timeout,
                    cancellationToken
                );
                RegisterWaitUnsafe(wait, timeout, cancellationToken);
                return wait.Completion.Task;
            }
        }

        /// <summary>新しい記録セッションを開始し、その識別子を返す。</summary>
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

            InvokeEventSafely(IsRecordingChanged, true, nameof(IsRecordingChanged));
            return id;
        }

        /// <summary>アクティブな記録セッションを停止し、構成されていれば <see cref="RecordingStore"/> に保存して返す。</summary>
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
                var finalSnapshot = CaptureSnapshotUnsafe();
                recording = new SignalRecording(
                    active.Id,
                    active.StartedAtUtc,
                    _timeProvider.GetUtcNow(),
                    active.InitialSnapshot,
                    active.Steps,
                    finalSnapshot
                );
                _activeRecording = null;
            }

            try
            {
                _recordingStore?.Save(recording);
                lock (_gate)
                {
                    _lastRecordingId = recording.Id;
                }
            }
            finally
            {
                InvokeEventSafely(IsRecordingChanged, false, nameof(IsRecordingChanged));
            }

            return recording;
        }

        /// <summary>ホストを破棄し、保留中のコマンドと待機をキャンセルし、登録されたハンドラーをクリアする。</summary>
        public void Dispose()
        {
            List<PendingCommand> cancelledCommands;
            List<PendingWait> cancelledWaits;
            bool wasRecording;
            Action<bool>? isRecordingChanged;
            Action? disposedHandler;

            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                Volatile.Write(ref _disposed, true);
                cancelledCommands = new List<PendingCommand>(_queue);
                _queue.Clear();
                _pendingById.Clear();
                Volatile.Write(ref _pendingCount, 0);

                cancelledWaits = new List<PendingWait>(_waits);
                _waits.Clear();
                Volatile.Write(ref _waitCount, 0);

                _nodes.Clear();
                _stateProviders.Clear();
                _resultsById.Clear();
                _resultOrder.Clear();

                wasRecording = _activeRecording is not null;
                _activeRecording = null;

                isRecordingChanged = IsRecordingChanged;
                disposedHandler = Disposed;

                CommandCompleted = null;
                NodeRegistered = null;
                NodeUnregistered = null;
                RevisionChanged = null;
                IsRecordingChanged = null;
                Disposed = null;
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
                cancelledWaits[i].Cleanup();
                cancelledWaits[i].Completion.TrySetResult(false);
            }

            if (wasRecording)
            {
                InvokeEventSafely(isRecordingChanged, false, nameof(IsRecordingChanged));
            }

            InvokeEventSafely(disposedHandler, nameof(Disposed));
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
                if (result.Status == SignalStatus.Pending)
                {
                    result = SignalResult.Failed(
                        "InvalidResult",
                        "Node '" + pending.Command.NodeId + "' returned Pending status from ExecuteAsync."
                    );
                }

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

        private void RegisterWaitUnsafe(PendingWait wait, TimeSpan timeout, CancellationToken cancellationToken)
        {
            _waits.Add(wait);
            Volatile.Write(ref _waitCount, _waits.Count);
            wait.Timer = _timeProvider.CreateTimer(
                static state => OnWaitTimedOut(state),
                wait,
                timeout,
                Timeout.InfiniteTimeSpan
            );

            if (cancellationToken.CanBeCanceled)
            {
                wait.Registration = cancellationToken.Register(static state => OnWaitCancelled(state), wait);
            }

            if (wait.Completion.Task.IsCompleted)
            {
                _waits.Remove(wait);
                Volatile.Write(ref _waitCount, _waits.Count);
                wait.Cleanup();
            }
        }

        private static void OnWaitTimedOut(object? state)
        {
            var wait = (PendingWait)state!;
            bool removed;
            lock (wait.Host._gate)
            {
                removed = wait.Host._waits.Remove(wait);
                if (removed)
                {
                    Volatile.Write(ref wait.Host._waitCount, wait.Host._waits.Count);
                }
            }

            wait.Cleanup();
            if (removed)
            {
                wait.Completion.TrySetResult(false);
            }
        }

        private static void OnWaitCancelled(object? state)
        {
            var wait = (PendingWait)state!;
            bool removed;
            lock (wait.Host._gate)
            {
                removed = wait.Host._waits.Remove(wait);
                if (removed)
                {
                    Volatile.Write(ref wait.Host._waitCount, wait.Host._waits.Count);
                }
            }

            wait.Cleanup();
            if (removed)
            {
                wait.Completion.TrySetCanceled(wait.CancellationToken);
            }
        }

        private bool MatchesNodeUnsafe(string nodeId, SignalValue? expectedValue, bool? expectedEnabled)
        {
            if (!_nodes.TryGetValue(nodeId, out var node))
            {
                return false;
            }

            var snapshot = node.CaptureSnapshot();
            if (expectedEnabled.HasValue && snapshot.IsEnabled != expectedEnabled.Value)
            {
                return false;
            }

            if (expectedValue.HasValue && !SignalValue.NumericEquals(snapshot.Value, expectedValue.Value))
            {
                return false;
            }

            return true;
        }

        private void EvaluateWaits()
        {
            if (Volatile.Read(ref _waitCount) == 0)
            {
                return;
            }

            List<PendingWait>? resolved = null;
            List<PendingWait>? timedOut = null;
            List<PendingWait>? completed = null;
            List<(PendingWait Wait, Exception Exception)>? faulted = null;

            lock (_gate)
            {
                if (_disposed || _waits.Count == 0)
                {
                    return;
                }

                var now = _timeProvider.GetUtcNow();
                SignalStateSnapshot? snapshot = null;

                for (var i = _waits.Count - 1; i >= 0; i--)
                {
                    var wait = _waits[i];
                    if (wait.Completion.Task.IsCompleted)
                    {
                        _waits.RemoveAt(i);
                        completed ??= new List<PendingWait>();
                        completed.Add(wait);
                        continue;
                    }

                    bool matched;
                    try
                    {
                        if (wait.NodeId is not null)
                        {
                            matched = MatchesNodeUnsafe(wait.NodeId, wait.ExpectedValue, wait.ExpectedEnabled);
                        }
                        else
                        {
                            snapshot ??= CaptureSnapshotUnsafe();
                            matched = wait.Predicate!(snapshot);
                        }
                    }
                    catch (Exception exception)
                    {
                        _waits.RemoveAt(i);
                        faulted ??= new List<(PendingWait Wait, Exception Exception)>();
                        faulted.Add((wait, exception));
                        continue;
                    }

                    if (matched)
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

                Volatile.Write(ref _waitCount, _waits.Count);
            }

            if (completed is not null)
            {
                for (var i = 0; i < completed.Count; i++)
                {
                    completed[i].Cleanup();
                }
            }

            if (resolved is not null)
            {
                for (var i = 0; i < resolved.Count; i++)
                {
                    resolved[i].Cleanup();
                    resolved[i].Completion.TrySetResult(true);
                }
            }

            if (timedOut is not null)
            {
                for (var i = 0; i < timedOut.Count; i++)
                {
                    timedOut[i].Cleanup();
                    timedOut[i].Completion.TrySetResult(false);
                }
            }

            if (faulted is not null)
            {
                for (var i = 0; i < faulted.Count; i++)
                {
                    faulted[i].Wait.Cleanup();
                    faulted[i].Wait.Completion.TrySetException(faulted[i].Exception);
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

        private void InvokeEventSafely<T>(Action<T>? eventHandler, T arg, string eventName)
        {
            if (eventHandler is null)
            {
                return;
            }

            var delegates = eventHandler.GetInvocationList();
            for (var i = 0; i < delegates.Length; i++)
            {
                try
                {
                    ((Action<T>)delegates[i])(arg);
                }
                catch (Exception exception)
                {
                    _logEventHandlerFailed(_logger, eventName, exception);
                }
            }
        }

        private void InvokeEventSafely(Action? eventHandler, string eventName)
        {
            if (eventHandler is null)
            {
                return;
            }

            var delegates = eventHandler.GetInvocationList();
            for (var i = 0; i < delegates.Length; i++)
            {
                try
                {
                    ((Action)delegates[i])();
                }
                catch (Exception exception)
                {
                    _logEventHandlerFailed(_logger, eventName, exception);
                }
            }
        }
    }
}
