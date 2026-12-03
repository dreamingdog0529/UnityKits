using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.SignalRouter
{
    public enum KernelLifecycleState
    {
        Created,
        Running,
        Stopped,
        Disposed,
    }

    public sealed class SignalKernel : IDisposable
    {
        private sealed class PendingOperation
        {
            internal OperationId _id;
            internal string _nodeId = string.Empty;
            internal string _capability = string.Empty;
            internal IReadOnlyDictionary<string, StateValue> _arguments = Guard.CopyValues(null);
            internal long _submittedTick;
            internal CapabilityDescriptor? _descriptor;
            internal string? _immediateRejection;
        }

        private readonly SignalKernelOptions _options;
        private readonly Queue<PendingOperation> _pending = new Queue<PendingOperation>();
        private readonly Dictionary<long, PendingOperation> _inFlight = new Dictionary<long, PendingOperation>();
        private readonly Dictionary<long, Task<SideEffectResult>> _inFlightTasks = new Dictionary<long, Task<SideEffectResult>>();
        private readonly ConcurrentQueue<KeyValuePair<long, SideEffectResult>> _completions = new ConcurrentQueue<KeyValuePair<long, SideEffectResult>>();
        private readonly ConcurrentQueue<KeyValuePair<long, Exception>> _completionErrors = new ConcurrentQueue<KeyValuePair<long, Exception>>();
        private readonly List<OperationResult> _history = new List<OperationResult>();
        private readonly List<IKernelObserver> _observers = new List<IKernelObserver>();
        private ISideEffectExecutor? _executor;
        private long _nextOperation;
        private long _nextSequence;
        private bool _disposed;

        internal SignalKernel(SignalKernelOptions options, IReadOnlyList<NodeDescriptor> nodes, IReadOnlyList<StateDocumentSchema> documents)
        {
            _options = options ?? new SignalKernelOptions();
            if (string.IsNullOrWhiteSpace(_options.ApplicationName))
                _options.ApplicationName = "default";
            if (_options.HistoryCapacity < 1)
                throw new ArgumentOutOfRangeException(nameof(options), "HistoryCapacity must be at least 1.");
            if (_options.MaxConcurrentSideEffects < 1)
                throw new ArgumentOutOfRangeException(nameof(options), "MaxConcurrentSideEffects must be at least 1.");
            Nodes = new NodeCatalog(this, nodes);
            State = new StateStore(this, _options.StateCodec ?? CanonicalStateCodec.Instance, documents);
        }

        public static SignalKernelBuilder CreateBuilder() => new SignalKernelBuilder();

        public KernelLifecycleState Lifecycle { get; private set; } = KernelLifecycleState.Created;

        public bool IsRunning => Lifecycle == KernelLifecycleState.Running;

        public long CurrentTick { get; private set; }

        public string ApplicationName => _options.ApplicationName;

        public NodeCatalog Nodes { get; }

        public StateStore State { get; }

        public void Start(ISideEffectExecutor executor)
        {
            ThrowIfDisposed();
            if (Lifecycle == KernelLifecycleState.Running)
                throw new InvalidOperationException("The kernel is already running.");
            _executor = executor ?? throw new ArgumentNullException(nameof(executor));
            Lifecycle = KernelLifecycleState.Running;
        }

        public void Stop()
        {
            if (Lifecycle == KernelLifecycleState.Running)
                Lifecycle = KernelLifecycleState.Stopped;
        }

        public OperationId Submit(string nodeId, string capability, IReadOnlyDictionary<string, StateValue>? arguments = null, InvocationOptions? options = null)
        {
            ThrowIfDisposed();
            Guard.Name(nodeId, nameof(nodeId));
            Guard.Name(capability, nameof(capability));
            var id = new OperationId(++_nextOperation);
            var operation = new PendingOperation
            {
                _id = id,
                _nodeId = nodeId,
                _capability = capability,
                _arguments = Guard.CopyValues(arguments),
                _submittedTick = CurrentTick,
            };

            if (!Nodes.TryGet(nodeId, out var node))
            {
                operation._immediateRejection = "Unknown node '" + nodeId + "'.";
            }
            else
            {
                operation._descriptor = node.FindCapability(capability);
                if (operation._descriptor == null)
                {
                    operation._immediateRejection = "Unknown capability '" + capability + "' on node '" + nodeId + "'.";
                }
                else
                {
                    var error = operation._descriptor.ValidateArguments(operation._arguments);
                    if (error != null)
                        operation._immediateRejection = error;
                }
            }

            _pending.Enqueue(operation);
            Emit(new EvidenceEntry(NextSequence(), CurrentTick, EvidenceEntryKind.OperationSubmitted, id, nodeId, capability, null, null, operation._arguments, null, null, DetailOf(options)));
            return id;
        }

        public TickResult Tick(int maxOperations = int.MaxValue)
        {
            ThrowIfDisposed();
            if (!IsRunning)
                throw new InvalidOperationException("The kernel is not running.");
            if (maxOperations < 0)
                throw new ArgumentOutOfRangeException(nameof(maxOperations));
            CurrentTick++;
            var dispatched = 0;
            var completed = 0;

            completed += DrainCompletions();

            var budget = maxOperations;
            while (budget > 0 && _pending.Count > 0)
            {
                var operation = _pending.Peek();
                if (operation._immediateRejection == null && _inFlight.Count >= _options.MaxConcurrentSideEffects)
                    break;
                _pending.Dequeue();
                budget--;
                if (operation._immediateRejection != null)
                {
                    Complete(operation, OutcomeKind.Rejected, operation._immediateRejection, null, null);
                    completed++;
                    continue;
                }

                if (operation._descriptor!.Precondition != null && !State.Evaluate(operation._descriptor.Precondition))
                {
                    Complete(operation, OutcomeKind.Refused, "Precondition was not satisfied: " + operation._descriptor!.Precondition.ToCanonicalString(), null, null);
                    completed++;
                    continue;
                }

                dispatched++;
                var request = new SideEffectRequest(operation._id, operation._nodeId, operation._capability, operation._arguments, CurrentTick);
                ValueTask<SideEffectResult> task;
                try
                {
                    task = _executor!.ExecuteAsync(request, CancellationToken.None);
                }
                catch (Exception exception)
                {
                    Complete(operation, OutcomeKind.Failed, "The side effect executor threw: " + exception.Message, null, null);
                    completed++;
                    continue;
                }

                if (task.IsCompleted)
                {
                    completed += ApplyTaskResult(operation, task);
                }
                else
                {
                    _inFlight[operation._id.Value] = operation;
                    var captured = operation;
                    var asyncTask = task.AsTask();
                    _inFlightTasks[captured._id.Value] = asyncTask;
                    asyncTask.ContinueWith(
                        finished =>
                        {
                            if (finished.IsFaulted)
                            {
                                _completionErrors.Enqueue(new KeyValuePair<long, Exception>(captured._id.Value, finished.Exception));
                            }
                            else if (finished.IsCanceled)
                            {
                                _completionErrors.Enqueue(new KeyValuePair<long, Exception>(captured._id.Value, new TaskCanceledException(finished)));
                            }
                            else
                            {
                                _completions.Enqueue(new KeyValuePair<long, SideEffectResult>(captured._id.Value, finished.Result));
                            }
                        },
                        CancellationToken.None,
                        TaskContinuationOptions.ExecuteSynchronously,
                        TaskScheduler.Default
                    );
                }
            }

            return new TickResult(CurrentTick, dispatched, completed);
        }

        public OperationResult? GetOperation(OperationId operationId)
        {
            for (var i = _history.Count - 1; i >= 0; i--)
            {
                if (_history[i].OperationId == operationId)
                    return _history[i];
            }

            return null;
        }

        public IReadOnlyList<OperationResult> GetRecentOperations(int maxCount = 64)
        {
            if (maxCount < 0)
                throw new ArgumentOutOfRangeException(nameof(maxCount));
            var start = Math.Max(0, _history.Count - maxCount);
            var list = new List<OperationResult>();
            for (var i = start; i < _history.Count; i++)
                list.Add(_history[i]);
            return list;
        }

        public IDisposable Subscribe(IKernelObserver observer)
        {
            ThrowIfDisposed();
            if (observer == null)
                throw new ArgumentNullException(nameof(observer));
            _observers.Add(observer);
            return new Subscription(this, observer);
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            Lifecycle = KernelLifecycleState.Disposed;
            _observers.Clear();
        }

        internal void NotifyStatePublished(string documentId, IReadOnlyDictionary<string, StateValue> fields, ContentHash stateHash)
        {
            Emit(new EvidenceEntry(NextSequence(), CurrentTick, EvidenceEntryKind.StatePublished, null, null, null, null, null, fields, stateHash, documentId, null));
        }

        internal void NotifyTopologyChanged(string detail)
        {
            Emit(new EvidenceEntry(NextSequence(), CurrentTick, EvidenceEntryKind.TopologyChanged, null, null, null, null, null, null, null, null, detail));
        }

        internal void EmitCoverageGap(string detail)
        {
            Emit(new EvidenceEntry(NextSequence(), CurrentTick, EvidenceEntryKind.CoverageGap, null, null, null, null, null, null, null, null, detail));
        }

        private static string? DetailOf(InvocationOptions? options)
        {
            if (options == null)
                return null;
            if (options.CorrelationId != null && options.Source != null)
                return options.Source + "|" + options.CorrelationId;
            return options.CorrelationId ?? options.Source;
        }

        private int DrainCompletions()
        {
            var ready = new List<KeyValuePair<long, SideEffectResult>>();
            while (_completions.TryDequeue(out var item))
                ready.Add(item);
            var errors = new List<KeyValuePair<long, Exception>>();
            while (_completionErrors.TryDequeue(out var item))
                errors.Add(item);
            ready.Sort((a, b) => a.Key.CompareTo(b.Key));
            errors.Sort((a, b) => a.Key.CompareTo(b.Key));
            var completed = 0;
            foreach (var item in ready)
            {
                if (_inFlight.TryGetValue(item.Key, out var operation))
                {
                    _inFlight.Remove(item.Key);
                    _inFlightTasks.Remove(item.Key);
                    ApplyResult(operation, item.Value);
                    completed++;
                }
            }

            foreach (var item in errors)
            {
                if (_inFlight.TryGetValue(item.Key, out var operation))
                {
                    _inFlight.Remove(item.Key);
                    _inFlightTasks.Remove(item.Key);
                    Complete(operation, OutcomeKind.Failed, "The side effect executor threw: " + item.Value.Message, null, null);
                    completed++;
                }
            }

            return completed;
        }

        private int ApplyTaskResult(PendingOperation operation, ValueTask<SideEffectResult> task)
        {
            try
            {
                var result = task.GetAwaiter().GetResult();
                ApplyResult(operation, result);
            }
            catch (Exception exception)
            {
                Complete(operation, OutcomeKind.Failed, "The side effect executor threw: " + exception.Message, null, null);
            }

            return 1;
        }

        private void ApplyResult(PendingOperation operation, SideEffectResult result)
        {
            if (result == null)
            {
                Complete(operation, OutcomeKind.Failed, "The side effect executor returned null.", null, null);
                return;
            }

            Emit(new EvidenceEntry(NextSequence(), CurrentTick, EvidenceEntryKind.SideEffectCompleted, operation._id, operation._nodeId, operation._capability, result.Kind, result.Reason, result.Outputs, null, null, result.ErrorCode));
            if (result.Kind == OutcomeKind.Succeeded && operation._descriptor != null && operation._descriptor!.Postcondition != null && !State.Evaluate(operation._descriptor.Postcondition))
            {
                Complete(operation, OutcomeKind.Failed, "Postcondition was not satisfied: " + operation._descriptor!.Postcondition.ToCanonicalString(), null, null);
                return;
            }

            Complete(operation, result.Kind, result.Reason, result.Outputs, result.ErrorCode);
        }

        private void Complete(PendingOperation operation, OutcomeKind outcome, string? reason, IReadOnlyDictionary<string, StateValue>? outputs, string? errorCode)
        {
            var outputsCopy = Guard.CopyValues(outputs);
            var snapshot = State.GetSnapshot();
            var hash = ComputeSemanticHash(operation, outcome, reason, outputsCopy, snapshot.Hash);
            var result = new OperationResult(operation._id, operation._nodeId, operation._capability, operation._submittedTick, CurrentTick, outcome, reason, outputsCopy, hash);
            _history.Add(result);
            while (_history.Count > _options.HistoryCapacity)
                _history.RemoveAt(0);
            Emit(new EvidenceEntry(NextSequence(), CurrentTick, EvidenceEntryKind.OperationCompleted, operation._id, operation._nodeId, operation._capability, outcome, reason, outputsCopy, snapshot.Hash, null, errorCode));
        }

        private static ContentHash ComputeSemanticHash(PendingOperation operation, OutcomeKind outcome, string? reason, IReadOnlyDictionary<string, StateValue> outputs, ContentHash stateHash)
        {
            var documents = new Dictionary<string, IReadOnlyDictionary<string, StateValue>>(StringComparer.Ordinal)
            {
                ["operation"] = new Dictionary<string, StateValue>(StringComparer.Ordinal)
                {
                    ["node"] = StateValue.FromString(operation._nodeId),
                    ["capability"] = StateValue.FromString(operation._capability),
                    ["outcome"] = StateValue.FromString(outcome.ToString()),
                    ["reason"] = StateValue.FromString(reason ?? string.Empty),
                    ["state"] = StateValue.FromString(stateHash.ToString()),
                },
                ["outputs"] = outputs,
            };
            return CanonicalStateCodec.Instance.Hash(documents);
        }

        private long NextSequence() => ++_nextSequence;

        private void Emit(EvidenceEntry entry)
        {
            var observers = _observers.ToArray();
            foreach (var observer in observers)
                observer.OnEntry(entry);
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(SignalKernel));
        }

        private sealed class Subscription : IDisposable
        {
            private SignalKernel? _kernel;
            private readonly IKernelObserver _observer;

            internal Subscription(SignalKernel kernel, IKernelObserver observer)
            {
                _kernel = kernel;
                _observer = observer;
            }

            public void Dispose()
            {
                var kernel = _kernel;
                if (kernel == null)
                    return;
                _kernel = null;
                kernel._observers.Remove(_observer);
            }
        }
    }
}
