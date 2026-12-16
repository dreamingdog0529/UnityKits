using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.Debug.Signals;
using UnityKits.SaveData.Sessions;

namespace UnityKits.SaveData.Debug;

public static class SaveDataDebugExtensions
{
    public static IDisposable BindDebug(
        this ISaveSession session,
        SignalHost host,
        string sectionName = "savedata",
        string controlPrefix = "savedata"
    )
    {
        if (session is null)
            throw new ArgumentNullException(nameof(session));
        if (host is null)
            throw new ArgumentNullException(nameof(host));
        if (string.IsNullOrWhiteSpace(sectionName))
            throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
        if (string.IsNullOrWhiteSpace(controlPrefix))
            throw new ArgumentException("Control prefix must not be empty or whitespace.", nameof(controlPrefix));

        var actionGate = new AsyncActionGate();
        var section = new SaveDataDebugSection(session, actionGate, sectionName);
        var controls = new List<ISignalNode>
        {
            SignalNode.Button(
                $"{controlPrefix}.commit",
                () => actionGate.RunAsync("commit", () => session.CommitAsync()),
                label: "Commit",
                isEnabled: () => session.IsDirty && !actionGate.IsRunning
            ),
            SignalNode.Button(
                $"{controlPrefix}.reload",
                () => actionGate.RunAsync("reload", () => session.ReloadDiscardingChangesAsync()),
                label: "Reload (Discard Unsaved)",
                isEnabled: () => !actionGate.IsRunning
            ),
            SignalNode.Button(
                $"{controlPrefix}.resetToDefaults",
                () => actionGate.RunSync("resetToDefaults", () => session.ResetToDefaults()),
                label: "Reset To Defaults",
                isEnabled: () => !actionGate.IsRunning
            ),
        };

        var registration = host.Register(section, controls);
        return new CompositeSubscription(section, registration);
    }

    private readonly struct OperationSnapshot
    {
        public readonly bool IsRunning;
        public readonly string? ActiveOperation;
        public readonly long LastOperationId;
        public readonly string? LastOperation;
        public readonly string LastOperationState;
        public readonly string? LastOperationError;

        public OperationSnapshot(
            bool isRunning,
            string? activeOperation,
            long lastOperationId,
            string? lastOperation,
            string lastOperationState,
            string? lastOperationError
        )
        {
            IsRunning = isRunning;
            ActiveOperation = activeOperation;
            LastOperationId = lastOperationId;
            LastOperation = lastOperation;
            LastOperationState = lastOperationState;
            LastOperationError = lastOperationError;
        }
    }

    private sealed class AsyncActionGate
    {
        private readonly object _gateLock = new();
        private bool _isRunning;
        private long _lastOperationId;
        private string? _activeOperation;
        private string? _lastOperation;
        private string _lastOperationState = "idle";
        private string? _lastOperationError;

        public bool IsRunning
        {
            get
            {
                lock (_gateLock)
                    return _isRunning;
            }
        }

        public void RunAsync(string operationName, Func<ValueTask> action)
        {
            long operationId;
            lock (_gateLock)
            {
                if (_isRunning)
                    return;

                _isRunning = true;
                operationId = ++_lastOperationId;
                _activeOperation = operationName;
                _lastOperation = operationName;
                _lastOperationState = "running";
                _lastOperationError = null;
            }

            _ = ExecuteAsync(operationId, operationName, action);
        }

        public void RunSync(string operationName, Action action)
        {
            long operationId;
            lock (_gateLock)
            {
                if (_isRunning)
                    return;

                _isRunning = true;
                operationId = ++_lastOperationId;
                _activeOperation = operationName;
                _lastOperation = operationName;
                _lastOperationState = "running";
                _lastOperationError = null;
            }

            try
            {
                action();
                Complete(operationId, succeeded: true, error: null);
            }
            catch (Exception ex)
            {
                Trace.TraceError($"[SaveDataDebug] {operationName} failed: {ex}");
                Complete(operationId, succeeded: false, error: ex.Message);
                throw;
            }
        }

        public OperationSnapshot CaptureSnapshot()
        {
            lock (_gateLock)
            {
                return new OperationSnapshot(
                    _isRunning,
                    _activeOperation,
                    _lastOperationId,
                    _lastOperation,
                    _lastOperationState,
                    _lastOperationError
                );
            }
        }

        private async Task ExecuteAsync(long operationId, string operationName, Func<ValueTask> action)
        {
            try
            {
                await action().ConfigureAwait(false);
                Complete(operationId, succeeded: true, error: null);
            }
            catch (Exception ex)
            {
                Trace.TraceError($"[SaveDataDebug] {operationName} failed: {ex}");
                Complete(operationId, succeeded: false, error: ex.Message);
            }
        }

        private void Complete(long operationId, bool succeeded, string? error)
        {
            lock (_gateLock)
            {
                if (_lastOperationId == operationId)
                {
                    _lastOperationState = succeeded ? "succeeded" : "failed";
                    _lastOperationError = error;
                }
                _activeOperation = null;
                _isRunning = false;
            }
        }
    }

    private sealed class SaveDataDebugSection : ISignalSection, IDisposable
    {
        private readonly ISaveSession _session;
        private readonly AsyncActionGate _actionGate;
        private int _loadCount;
        private int _commitCount;
        private int _disposed;

        public SaveDataDebugSection(ISaveSession session, AsyncActionGate actionGate, string name)
        {
            _session = session;
            _actionGate = actionGate;
            Name = name;
            _session.Loaded += OnLoaded;
            _session.Committed += OnCommitted;
        }

        public string Name { get; }

        public JsonElement CaptureSnapshot()
        {
            var op = _actionGate.CaptureSnapshot();
            return JsonSerializer.SerializeToElement(
                new
                {
                    isLoaded = _session.IsLoaded,
                    isDirty = _session.IsDirty,
                    lastLoadedFormatVersion = _session.LastLoadedFormatVersion,
                    loadCount = Volatile.Read(ref _loadCount),
                    commitCount = Volatile.Read(ref _commitCount),
                    documentKeys = _session.DocumentKeys,
                    dirtyDocumentKeys = _session.GetDirtyDocumentKeys(),
                    isOperationRunning = op.IsRunning,
                    activeOperation = op.ActiveOperation,
                    lastOperationId = op.LastOperationId,
                    lastOperation = op.LastOperation,
                    lastOperationState = op.LastOperationState,
                    lastOperationError = op.LastOperationError,
                }
            );
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            _session.Loaded -= OnLoaded;
            _session.Committed -= OnCommitted;
        }

        private void OnLoaded() => Interlocked.Increment(ref _loadCount);

        private void OnCommitted() => Interlocked.Increment(ref _commitCount);
    }

    private sealed class CompositeSubscription : IDisposable
    {
        private readonly IDisposable _first;
        private readonly IDisposable _second;
        private int _disposed;

        public CompositeSubscription(IDisposable first, IDisposable second)
        {
            _first = first;
            _second = second;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            _second.Dispose();
            _first.Dispose();
        }
    }
}
