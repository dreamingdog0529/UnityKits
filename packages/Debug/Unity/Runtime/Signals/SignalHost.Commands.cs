using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace UnityKits.Debug.Signals
{
    public sealed partial class SignalHost
    {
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

                if (_runningById.TryGetValue(commandId, out var runningCommand))
                {
                    result = new SignalCommandResult(
                        commandId,
                        runningCommand,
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
            RecordCompletedCommand(commandId, pending.Command, SignalResult.Cancelled(), pending.Completion);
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
                            _runningById[candidate.CommandId] = candidate.Command;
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
                    RecordCompletedCommand(next.CommandId, next.Command, SignalResult.Cancelled(), next.Completion);
                    continue;
                }

                var valueTask = ExecuteNodeCore(next.Command, next.CancellationToken);
                if (valueTask.IsCompleted)
                {
                    var signalResult = CompleteValueTaskSafely(valueTask);
                    RecordCompletedCommand(next.CommandId, next.Command, signalResult, next.Completion);
                }
                else
                {
                    _ = CompletePendingAsync(next, valueTask);
                }
            }

            return processed;
        }

        private Task<SignalCommandResult> ExecuteImmediateAsync(
            string commandId,
            SignalCommand command,
            CancellationToken cancellationToken
        )
        {
            var valueTask = ExecuteNodeCore(command, cancellationToken);
            if (valueTask.IsCompleted)
            {
                var signalResult = CompleteValueTaskSafely(valueTask);
                var completed = RecordCompletedCommand(commandId, command, signalResult);
                return Task.FromResult(completed);
            }

            lock (_gate)
            {
                _runningById[commandId] = command;
            }

            return FinishAsyncCommand(commandId, command, valueTask);
        }

        private async Task CompletePendingAsync(PendingCommand pending, ValueTask<SignalResult> valueTask)
        {
            try
            {
                await FinishAsyncCommand(pending.CommandId, pending.Command, valueTask, pending.Completion)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logCommandException(_logger, pending.CommandId, pending.Command.NodeId, ex);
            }
        }

        private async Task<SignalCommandResult> FinishAsyncCommand(
            string commandId,
            SignalCommand command,
            ValueTask<SignalResult> valueTask,
            TaskCompletionSource<SignalCommandResult>? completion = null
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

            return RecordCompletedCommand(commandId, command, result, completion);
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

        private SignalCommandResult RecordCompletedCommand(
            string commandId,
            SignalCommand command,
            SignalResult result,
            TaskCompletionSource<SignalCommandResult>? completion = null
        )
        {
            var rev = result.IsSuccess ? BumpRevision() : Revision;
            var now = _timeProvider.GetUtcNow();
            var completed = new SignalCommandResult(commandId, command, result, rev, now);

            lock (_gate)
            {
                _runningById.Remove(commandId);
                StoreCompletedResultUnsafe(completed);
                if (_activeRecording is not null)
                {
                    var elapsed = now - _activeRecording.StartedAtUtc;
                    _activeRecording.Steps.Add(new SignalRecordingStep(elapsed, command, result));
                }
            }

            completion?.TrySetResult(completed);

            try
            {
                CommandCompleted?.Invoke(completed);
                if (result.IsSuccess)
                {
                    RevisionChanged?.Invoke(rev);
                    Changed?.Invoke();
                }
            }
            finally
            {
                _waiter.NotifyStateChanged(CaptureSnapshot);
            }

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
    }
}
