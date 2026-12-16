using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using MemoryPack;
using UnityKits.SaveData.Documents;
using UnityKits.SaveData.Migrations;
using UnityKits.SaveData.Persistence;
using UnityKits.SaveData.Validation;

namespace UnityKits.SaveData.Sessions;

internal readonly record struct EditSnapshot(long Version, object Value);

public abstract class SaveSession : ISaveSession
{
    public const int CurrentFormatVersion = 1;

    private const int MaxCommitAttempts = 3;

    private enum SessionLifecycleState
    {
        Open = 0,
        Closing = 1,
        Closed = 2,
    }

    private sealed class OperationNotificationWork
    {
        public OperationNotificationWork(
            SaveSession session,
            string operation,
            Action? primaryHandlers,
            LoadResult? loadResult,
            TaskCompletionSource<bool> completion
        )
        {
            Session = session;
            Operation = operation;
            PrimaryHandlers = primaryHandlers;
            LoadResult = loadResult;
            Completion = completion;
        }

        public SaveSession Session { get; }
        public string Operation { get; }
        public Action? PrimaryHandlers { get; }
        public LoadResult? LoadResult { get; }
        public TaskCompletionSource<bool> Completion { get; }
    }

    private static readonly SendOrPostCallback _dispatchOperationNotificationsCallback = static state =>
    {
        var work = (OperationNotificationWork)state!;
        try
        {
            work.Session.InvokeOperationNotifications(work.Operation, work.PrimaryHandlers, work.LoadResult);
            work.Completion.TrySetResult(true);
        }
        catch (Exception ex)
        {
            work.Completion.TrySetException(ex);
        }
    };

    private static readonly SendOrPostCallback _flushDirtyOnContextCallback = static state =>
    {
        var session = (SaveSession)state!;
        List<Exception>? exceptions = null;
        session.FlushDirtyNotificationsInline(ref exceptions);
        if (exceptions is not null)
        {
            for (var i = 0; i < exceptions.Count; i++)
                Trace.TraceError($"[SaveData] DirtyChanged subscriber threw an exception: {exceptions[i]}");
        }
    };

    private readonly ISaveBackend _backend;
    private readonly IReadOnlyList<ISaveMigration> _migrations;
    private readonly object _mutationLock = new();
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private readonly SynchronizationContext? _notificationContext;

    private Dictionary<string, byte[]> _preservedDocuments = new();
    private int _suppressDepth;
    private bool _isLoaded;
    private int _lastLoadedFormatVersion;
    private long? _knownBackendGeneration;
    private int _dirtyCount;
    private bool _lastDirtyNotified;
    private bool _dirtyDispatchActive;
    private SessionLifecycleState _lifecycleState = SessionLifecycleState.Open;
    private int _activeOperations;
    private TaskCompletionSource<bool>? _drainTcs;
    private Task? _disposeTask;

    private ISessionParticipant[] _participants = Array.Empty<ISessionParticipant>();
    private string[] _documentKeys = Array.Empty<string>();
    private ISaveValidator[] _validators = Array.Empty<ISaveValidator>();

    protected SaveSession(ISaveBackend backend, IEnumerable<ISaveMigration>? migrations = null)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _migrations = NormalizeMigrations(migrations);
        _notificationContext = SynchronizationContext.Current;
    }

    protected virtual bool AutoCommitOnDispose => false;

    public bool IsDirty => Volatile.Read(ref _dirtyCount) > 0;

    public bool IsLoaded
    {
        get
        {
            lock (_mutationLock)
                return _isLoaded;
        }
    }

    public int LastLoadedFormatVersion
    {
        get
        {
            lock (_mutationLock)
                return _lastLoadedFormatVersion;
        }
    }

    public IReadOnlyList<string> DocumentKeys
    {
        get
        {
            lock (_mutationLock)
                return _documentKeys;
        }
    }

    public event Action? Loaded;

    public event Action? Committed;

    public event Action<bool>? DirtyChanged;

    public IReadOnlyList<string> GetDirtyDocumentKeys()
    {
        lock (_mutationLock)
        {
            var dirty = new List<string>();
            foreach (var p in _participants)
            {
                if (p.IsDirtyUnsafe)
                    dirty.Add(p.Key);
            }
            return dirty;
        }
    }

    public void ResetToDefaults()
    {
        EnterOperation();
        try
        {
            ISessionParticipant[] participants;
            long[] initialVersions;
            lock (_mutationLock)
            {
                ThrowIfClosingOrClosedLocked();
                participants = _participants;
                initialVersions = new long[participants.Length];
                for (var i = 0; i < participants.Length; i++)
                    initialVersions[i] = participants[i].VersionUnsafe;
            }

            var defaults = new object[participants.Length];
            for (var i = 0; i < participants.Length; i++)
                defaults[i] = participants[i].CreateDefaultValue();

            var resetTokens = new object?[participants.Length];
            bool suppressed;
            lock (_mutationLock)
            {
                ThrowIfClosingOrClosedLocked();

                if (!ReferenceEquals(_participants, participants))
                {
                    throw new InvalidOperationException(
                        "The session participant set changed while resetting to defaults; the reset was aborted."
                    );
                }

                for (var i = 0; i < participants.Length; i++)
                {
                    if (participants[i].VersionUnsafe != initialVersions[i])
                    {
                        throw new InvalidOperationException(
                            "The session was modified while resetting to defaults; the reset was aborted."
                        );
                    }
                }

                suppressed = _suppressDepth > 0;
                for (var i = 0; i < participants.Length; i++)
                    participants[i].ApplyResetLocked(defaults[i], suppressed, out resetTokens[i]);

                Volatile.Write(ref _dirtyCount, CountDirtyUnsafe(_participants));
            }

            if (suppressed)
                return;

            List<Exception>? exceptions = null;
            for (var i = 0; i < participants.Length; i++)
                participants[i].DispatchResetNotification(resetTokens[i], ref exceptions);

            FlushDirtyNotifications(ref exceptions);
            RethrowIfAny(exceptions);
        }
        finally
        {
            ExitOperation();
        }
    }

    protected IDoc<T> AddDocument<T>(string key, Func<T> initialValueFactory)
        where T : class
    {
        if (string.IsNullOrEmpty(key))
            throw new ArgumentException("Document key must be non-empty.", nameof(key));
        if (initialValueFactory is null)
            throw new ArgumentNullException(nameof(initialValueFactory));

        var store = new DocStore<T>(initialValueFactory, this, _mutationLock);
        var participant = new DocumentParticipant<T>(key, store);
        lock (_mutationLock)
        {
            ThrowIfClosingOrClosedLocked();
            EnsureKeyUniqueLocked(key);
            AppendParticipantLocked(participant);
        }
        return store;
    }

    protected IBag<TKey, T> AddCollection<TKey, T>(string key, Func<T, TKey> keySelector)
        where TKey : notnull
        where T : class
    {
        if (string.IsNullOrEmpty(key))
            throw new ArgumentException("Document key must be non-empty.", nameof(key));
        if (keySelector is null)
            throw new ArgumentNullException(nameof(keySelector));

        var store = new BagStore<TKey, T>(keySelector, this, _mutationLock);
        var participant = new CollectionParticipant<TKey, T>(key, store);
        lock (_mutationLock)
        {
            ThrowIfClosingOrClosedLocked();
            EnsureKeyUniqueLocked(key);
            AppendParticipantLocked(participant);
        }
        return store;
    }

    public SuppressionScope SuppressNotifications()
    {
        lock (_mutationLock)
        {
            ThrowIfClosingOrClosedLocked();
            _suppressDepth++;
        }
        return new SuppressionScope(this);
    }

    public ISaveSession AddValidator(ISaveValidator validator)
    {
        if (validator is null)
            throw new ArgumentNullException(nameof(validator));
        lock (_mutationLock)
        {
            ThrowIfClosingOrClosedLocked();
            var current = _validators;
            var next = new ISaveValidator[current.Length + 1];
            Array.Copy(current, next, current.Length);
            next[current.Length] = validator;
            _validators = next;
        }
        return this;
    }

    public ISaveSession AddValidator(Action<ISaveSession> validate)
    {
        if (validate is null)
            throw new ArgumentNullException(nameof(validate));
        return AddValidator(new DelegateSaveValidator(validate));
    }

    public ValueTask<LoadResult> LoadAsync(CancellationToken cancellationToken = default) =>
        LoadCoreAsync(discardUnsavedChanges: false, cancellationToken);

    public async ValueTask ReloadDiscardingChangesAsync(CancellationToken cancellationToken = default)
    {
        await LoadCoreAsync(discardUnsavedChanges: true, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask CommitAsync(CancellationToken cancellationToken = default)
    {
        EnterOperation();
        var gateAcquired = false;
        try
        {
            if (!IsDirty)
                return;

            await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            gateAcquired = true;

            await CommitWithRetriesAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (gateAcquired)
                _operationGate.Release();
            ExitOperation();
        }
    }

    public ValueTask DisposeAsync()
    {
        Task disposeTask;
        TaskCompletionSource<bool>? drainTcs = null;
        TaskCompletionSource<bool>? completionTcs;

        lock (_mutationLock)
        {
            if (_disposeTask is not null)
                return new ValueTask(_disposeTask);

            _lifecycleState = SessionLifecycleState.Closing;
            if (_activeOperations > 0)
            {
                drainTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _drainTcs = drainTcs;
            }

            completionTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _disposeTask = completionTcs.Task;
            disposeTask = _disposeTask;
        }

        _ = RunDisposeCoreAsync(drainTcs, completionTcs);
        return new ValueTask(disposeTask);
    }

    protected virtual ValueTask DisposeAsyncCore() => default;

    internal void ThrowIfClosingOrClosedLocked()
    {
        if (_lifecycleState != SessionLifecycleState.Open)
            throw new ObjectDisposedException(GetType().Name);
    }

    internal bool IsSuppressedLocked => _suppressDepth > 0;

    internal bool NeedsDirtyNotificationLocked() => _suppressDepth == 0 && (_dirtyCount > 0) != _lastDirtyNotified;

    internal void OnParticipantBecameDirtyLocked()
    {
        Volatile.Write(ref _dirtyCount, _dirtyCount + 1);
    }

    internal void OnParticipantBecameCleanLocked()
    {
        var next = _dirtyCount > 0 ? _dirtyCount - 1 : 0;
        Volatile.Write(ref _dirtyCount, next);
    }

    internal void FlushDirtyNotifications(ref List<Exception>? exceptions)
    {
        var context = _notificationContext;
        if (context is not null && !ReferenceEquals(SynchronizationContext.Current, context))
        {
            try
            {
                context.Post(_flushDirtyOnContextCallback, this);
            }
            catch (Exception ex)
            {
                exceptions ??= new List<Exception>();
                exceptions.Add(ex);
            }
            return;
        }

        FlushDirtyNotificationsInline(ref exceptions);
    }

    internal void EndSuppress()
    {
        ISessionParticipant[] participants;
        lock (_mutationLock)
        {
            var depth = --_suppressDepth;
            if (depth < 0)
            {
                _suppressDepth = 0;
                throw new InvalidOperationException("SuppressNotifications dispose called too many times.");
            }

            if (depth != 0)
                return;

            participants = _participants;
        }

        List<Exception>? exceptions = null;
        for (var i = 0; i < participants.Length; i++)
            participants[i].FlushPendingNotifications(ref exceptions);

        FlushDirtyNotifications(ref exceptions);
        RethrowIfAny(exceptions);
    }

    private void EnterOperation()
    {
        lock (_mutationLock)
        {
            ThrowIfClosingOrClosedLocked();
            _activeOperations++;
        }
    }

    private void ExitOperation()
    {
        TaskCompletionSource<bool>? drainToComplete = null;
        lock (_mutationLock)
        {
            _activeOperations--;
            if (_activeOperations == 0 && _lifecycleState == SessionLifecycleState.Closing)
                drainToComplete = _drainTcs;
        }

        drainToComplete?.TrySetResult(true);
    }

    private async Task RunDisposeCoreAsync(
        TaskCompletionSource<bool>? drainTcs,
        TaskCompletionSource<bool> completionTcs
    )
    {
        List<Exception>? disposeFailures = null;
        try
        {
            if (drainTcs is not null)
                await drainTcs.Task.ConfigureAwait(false);

            if (AutoCommitOnDispose && IsDirty)
            {
                var gateAcquired = false;
                try
                {
                    await _operationGate.WaitAsync().ConfigureAwait(false);
                    gateAcquired = true;
                    await CommitWithRetriesAsync(CancellationToken.None).ConfigureAwait(false);
                }
                finally
                {
                    if (gateAcquired)
                        _operationGate.Release();
                }
            }
        }
        catch (Exception ex)
        {
            disposeFailures ??= new List<Exception>();
            disposeFailures.Add(ex);
        }

        try
        {
            await DisposeAsyncCore().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            disposeFailures ??= new List<Exception>();
            disposeFailures.Add(ex);
        }
        finally
        {
            lock (_mutationLock)
            {
                _lifecycleState = SessionLifecycleState.Closed;
                _drainTcs = null;
            }

            _operationGate.Dispose();
        }

        if (disposeFailures is not null)
        {
            var failure = disposeFailures.Count == 1 ? disposeFailures[0] : new AggregateException(disposeFailures);
            completionTcs.TrySetException(failure);
        }
        else
        {
            completionTcs.TrySetResult(true);
        }
    }

    private async ValueTask<LoadResult> LoadCoreAsync(bool discardUnsavedChanges, CancellationToken cancellationToken)
    {
        EnterOperation();
        var gateAcquired = false;
        try
        {
            ISessionParticipant[] participants;
            long[] initialVersions;
            bool wasDirtyAtAcceptance;
            lock (_mutationLock)
            {
                participants = _participants;
                initialVersions = new long[participants.Length];
                for (var i = 0; i < participants.Length; i++)
                    initialVersions[i] = participants[i].VersionUnsafe;
                wasDirtyAtAcceptance = _dirtyCount > 0;
            }

            if (!discardUnsavedChanges && wasDirtyAtAcceptance)
            {
                throw new InvalidOperationException(
                    "Cannot load into a session with unsaved changes. Commit or explicitly discard changes first."
                );
            }

            await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            gateAcquired = true;

            bool wasLoaded;
            lock (_mutationLock)
            {
                if (!ReferenceEquals(_participants, participants))
                {
                    throw new InvalidOperationException(
                        "The session participant set changed while loading; the load was aborted."
                    );
                }

                for (var i = 0; i < participants.Length; i++)
                {
                    if (participants[i].VersionUnsafe != initialVersions[i])
                    {
                        throw new InvalidOperationException(
                            "The session was modified while loading; the load was aborted."
                        );
                    }
                }

                if (!discardUnsavedChanges && _dirtyCount > 0)
                {
                    throw new InvalidOperationException(
                        "Cannot load into a session with unsaved changes. Commit or explicitly discard changes first."
                    );
                }

                wasLoaded = _isLoaded;
            }

            SaveBundle? bundle;
            long? loadedGeneration = null;
            if (_backend is IVersionedSaveBackend versionedBackend)
            {
                var readResult = await versionedBackend.ReadDetailedAsync(cancellationToken).ConfigureAwait(false);
                bundle = readResult.Bundle;
                loadedGeneration = readResult.Metadata is not null ? readResult.Metadata.Generation : 0L;
            }
            else
            {
                bundle = await _backend.ReadAsync(cancellationToken).ConfigureAwait(false);
            }

            var resetMissingToDefault = wasLoaded || discardUnsavedChanges;
            var prepared = new (ISessionParticipant Participant, object? Value, byte[]? Bytes, bool ShouldApply)[
                participants.Length
            ];

            Dictionary<string, byte[]> preserved;
            int loadedFormatVersion;
            LoadResult loadResult;

            if (bundle is null)
            {
                preserved = new Dictionary<string, byte[]>();
                loadedFormatVersion = 0;
                loadResult = LoadResult.NotFound;

                for (var i = 0; i < participants.Length; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (resetMissingToDefault)
                    {
                        var defaultValue = participants[i].CreateDefaultValue();
                        prepared[i] = (participants[i], defaultValue, null, true);
                    }
                    else
                    {
                        prepared[i] = (participants[i], null, null, false);
                    }
                }
            }
            else
            {
                bundle = ApplyMigrations(bundle);
                loadedFormatVersion = bundle.FormatVersion;
                loadResult = new LoadResult(Found: true, FormatVersion: loadedFormatVersion);

                var participantKeys = new HashSet<string>(participants.Length);
                foreach (var p in participants)
                    participantKeys.Add(p.Key);

                preserved = new Dictionary<string, byte[]>(bundle.Documents.Count);
                foreach (var pair in bundle.Documents)
                {
                    if (!participantKeys.Contains(pair.Key))
                        preserved[pair.Key] = pair.Value;
                }

                await PrepareLoadedParticipantsAsync(
                        participants,
                        bundle,
                        resetMissingToDefault,
                        prepared,
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();

            Action? loadedHandlers;
            lock (_mutationLock)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!ReferenceEquals(_participants, participants))
                {
                    throw new InvalidOperationException(
                        "The session participant set changed while loading; the load was aborted."
                    );
                }

                for (var i = 0; i < participants.Length; i++)
                {
                    if (participants[i].VersionUnsafe != initialVersions[i])
                    {
                        throw new InvalidOperationException(
                            "The session was modified while loading; the load was aborted."
                        );
                    }

                    if (!discardUnsavedChanges && participants[i].IsDirtyUnsafe)
                    {
                        throw new InvalidOperationException(
                            "The session was modified while loading; the load was aborted."
                        );
                    }
                }

                _preservedDocuments = preserved;
                for (var i = 0; i < prepared.Length; i++)
                {
                    var item = prepared[i];
                    if (item.ShouldApply)
                        item.Participant.ApplyLoadedLocked(item.Value!, item.Bytes);
                    else
                        item.Participant.MarkCleanLocked();
                }

                Volatile.Write(ref _dirtyCount, CountDirtyUnsafe(_participants));
                _lastLoadedFormatVersion = loadedFormatVersion;
                _knownBackendGeneration = loadedGeneration;
                _isLoaded = true;
                loadedHandlers = Loaded;
            }

            await DispatchOperationNotificationsAsync(
                    discardUnsavedChanges ? "ReloadDiscardingChanges" : "Load",
                    loadedHandlers,
                    loadResult
                )
                .ConfigureAwait(false);

            return loadResult;
        }
        finally
        {
            if (gateAcquired)
                _operationGate.Release();
            ExitOperation();
        }
    }

    private static async Task PrepareLoadedParticipantsAsync(
        ISessionParticipant[] participants,
        SaveBundle bundle,
        bool resetMissingToDefault,
        (ISessionParticipant Participant, object? Value, byte[]? Bytes, bool ShouldApply)[] prepared,
        CancellationToken cancellationToken
    )
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        for (var i = 0; i < participants.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var participant = participants[i];
            if (bundle.Documents.TryGetValue(participant.Key, out var bytes))
                prepared[i] = (participant, participant.Deserialize(bytes), bytes, true);
            else if (resetMissingToDefault)
                prepared[i] = (participant, participant.CreateDefaultValue(), null, true);
            else
                prepared[i] = (participant, null, null, false);
        }

        await Task.CompletedTask.ConfigureAwait(false);
#else
        var loadableCount = 0;
        for (var i = 0; i < participants.Length; i++)
        {
            if (bundle.Documents.ContainsKey(participants[i].Key))
                loadableCount++;
        }

        if (loadableCount <= 1)
        {
            for (var i = 0; i < participants.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var participant = participants[i];
                if (bundle.Documents.TryGetValue(participant.Key, out var bytes))
                    prepared[i] = (participant, participant.Deserialize(bytes), bytes, true);
                else if (resetMissingToDefault)
                    prepared[i] = (participant, participant.CreateDefaultValue(), null, true);
                else
                    prepared[i] = (participant, null, null, false);
            }
            return;
        }

        var tasks = new List<Task<(int Index, object Deserialized, byte[] Bytes)>>(loadableCount);
        Exception? syncFailure = null;
        try
        {
            for (var i = 0; i < participants.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var participant = participants[i];
                if (bundle.Documents.TryGetValue(participant.Key, out var bytes))
                {
                    var index = i;
                    var (p, b) = (participant, bytes);
                    tasks.Add(Task.Run(() => (index, p.Deserialize(b), b), cancellationToken));
                }
                else if (resetMissingToDefault)
                {
                    prepared[i] = (participant, participant.CreateDefaultValue(), null, true);
                }
                else
                {
                    prepared[i] = (participant, null, null, false);
                }
            }
        }
        catch (Exception ex)
        {
            syncFailure = ex;
        }

        if (tasks.Count > 0)
        {
            try
            {
                await Task.WhenAll(tasks).ConfigureAwait(false);
            }
            catch
            {
                var failure = CollectTaskFailure(syncFailure, tasks);
                ExceptionDispatchInfo.Capture(failure).Throw();
            }
        }

        if (syncFailure is not null)
            ExceptionDispatchInfo.Capture(syncFailure).Throw();

        foreach (var task in tasks)
        {
            var (index, deserialized, bytes) = task.Result;
            prepared[index] = (participants[index], deserialized, bytes, true);
        }
#endif
    }

    private async ValueTask CommitWithRetriesAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await CommitCoreAsync(cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (CommitConflictException) when (attempt < MaxCommitAttempts) { }
            catch (CommitConflictException)
            {
                throw new InvalidOperationException(
                    "The session kept changing while a commit was being validated; the commit was aborted."
                );
            }
        }
    }

    private async ValueTask CommitCoreAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ISessionParticipant[] participants;
        ISaveValidator[] validators;
        long[] capturedVersions;
        bool[] capturedDirty;
        Dictionary<string, byte[]> preservedSnapshot;
        long? expectedGeneration;

        lock (_mutationLock)
        {
            participants = _participants;
            validators = _validators;
            capturedVersions = new long[participants.Length];
            capturedDirty = new bool[participants.Length];

            var anyDirty = false;
            for (var i = 0; i < participants.Length; i++)
            {
                var p = participants[i];
                capturedVersions[i] = p.VersionUnsafe;
                var isDirty = p.IsDirtyUnsafe;
                capturedDirty[i] = isDirty;
                if (isDirty)
                    anyDirty = true;
            }

            if (!anyDirty)
                return;

            preservedSnapshot = new Dictionary<string, byte[]>(_preservedDocuments);
            expectedGeneration = _knownBackendGeneration;
        }

        foreach (var validator in validators)
        {
            cancellationToken.ThrowIfCancellationRequested();
            validator.Validate(this);
        }

        var capturedValues = new object?[participants.Length];
        var capturedCachedBytes = new byte[]?[participants.Length];
        lock (_mutationLock)
        {
            if (!ReferenceEquals(_participants, participants) || !ReferenceEquals(_validators, validators))
                throw new CommitConflictException();

            for (var i = 0; i < participants.Length; i++)
            {
                var p = participants[i];
                if (p.VersionUnsafe != capturedVersions[i] || p.IsDirtyUnsafe != capturedDirty[i])
                    throw new CommitConflictException();

                capturedValues[i] = p.CaptureValueForCommitLocked(capturedDirty[i], out capturedCachedBytes[i]);
            }
        }

        var serializedBytes = new byte[]?[participants.Length];
        var allDocuments = new Dictionary<string, byte[]>(preservedSnapshot.Count + participants.Length);
        foreach (var pair in preservedSnapshot)
            allDocuments[pair.Key] = pair.Value;

#if UNITY_WEBGL && !UNITY_EDITOR
        for (var i = 0; i < participants.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bytes = participants[i].ValidateAndSerialize(capturedValues[i], capturedCachedBytes[i]);
            serializedBytes[i] = bytes;
            allDocuments[participants[i].Key] = bytes;
        }
#else
        var dirtyCount = 0;
        for (var i = 0; i < capturedDirty.Length; i++)
        {
            if (capturedDirty[i])
                dirtyCount++;
        }

        if (dirtyCount <= 1)
        {
            for (var i = 0; i < participants.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var bytes = participants[i].ValidateAndSerialize(capturedValues[i], capturedCachedBytes[i]);
                serializedBytes[i] = bytes;
                allDocuments[participants[i].Key] = bytes;
            }
        }
        else
        {
            var tasks = new List<Task<(int Index, byte[] Bytes)>>(dirtyCount);
            Exception? syncFailure = null;
            try
            {
                for (var i = 0; i < participants.Length; i++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var p = participants[i];
                    var value = capturedValues[i];
                    var cached = capturedCachedBytes[i];
                    if (capturedDirty[i])
                    {
                        var index = i;
                        tasks.Add(Task.Run(() => (index, p.ValidateAndSerialize(value, cached)), cancellationToken));
                    }
                    else
                    {
                        var bytes = p.ValidateAndSerialize(value, cached);
                        serializedBytes[i] = bytes;
                        allDocuments[p.Key] = bytes;
                    }
                }
            }
            catch (Exception ex)
            {
                syncFailure = ex;
            }

            if (tasks.Count > 0)
            {
                try
                {
                    await Task.WhenAll(tasks).ConfigureAwait(false);
                }
                catch
                {
                    var failure = CollectTaskFailure(syncFailure, tasks);
                    ExceptionDispatchInfo.Capture(failure).Throw();
                }
            }

            if (syncFailure is not null)
                ExceptionDispatchInfo.Capture(syncFailure).Throw();

            foreach (var task in tasks)
            {
                var (index, bytes) = task.Result;
                serializedBytes[index] = bytes;
                allDocuments[participants[index].Key] = bytes;
            }
        }
#endif

        lock (_mutationLock)
        {
            if (!ReferenceEquals(_participants, participants) || !ReferenceEquals(_validators, validators))
                throw new CommitConflictException();

            for (var i = 0; i < participants.Length; i++)
            {
                var p = participants[i];
                if (p.VersionUnsafe != capturedVersions[i] || p.IsDirtyUnsafe != capturedDirty[i])
                    throw new CommitConflictException();
            }
        }

        var bundle = new SaveBundle(CurrentFormatVersion, allDocuments);
        long? committedGeneration = null;
        if (_backend is IVersionedSaveBackend versionedBackend)
        {
            var writeResult = await versionedBackend
                .WriteConditionalAsync(bundle, expectedGeneration, cancellationToken)
                .ConfigureAwait(false);
            committedGeneration = writeResult.Stamp.Generation;
        }
        else
        {
            await _backend.WriteAsync(bundle, cancellationToken).ConfigureAwait(false);
        }

        Action? committedHandlers;
        lock (_mutationLock)
        {
            for (var i = 0; i < participants.Length; i++)
                participants[i].MarkCleanAtLocked(capturedVersions[i], serializedBytes[i]!);

            Volatile.Write(ref _dirtyCount, CountDirtyUnsafe(_participants));
            if (committedGeneration.HasValue)
                _knownBackendGeneration = committedGeneration;
            committedHandlers = Committed;
        }

        await DispatchOperationNotificationsAsync("Commit", committedHandlers, loadResult: null).ConfigureAwait(false);
    }

    private ValueTask DispatchOperationNotificationsAsync(
        string operation,
        Action? primaryHandlers,
        LoadResult? loadResult
    )
    {
        var context = _notificationContext;
        if (context is null || ReferenceEquals(SynchronizationContext.Current, context))
        {
            InvokeOperationNotifications(operation, primaryHandlers, loadResult);
            return default;
        }

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var work = new OperationNotificationWork(this, operation, primaryHandlers, loadResult, tcs);
        try
        {
            context.Post(_dispatchOperationNotificationsCallback, work);
        }
        catch (Exception ex)
        {
            throw new SaveNotificationException(operation, IsDirty, ex, loadResult);
        }

        return new ValueTask(tcs.Task);
    }

    private void InvokeOperationNotifications(string operation, Action? primaryHandlers, LoadResult? loadResult)
    {
        List<Exception>? exceptions = null;
        InvokeSubscribers(primaryHandlers, ref exceptions);
        FlushDirtyNotificationsInline(ref exceptions, forceNotifyIfClean: loadResult.HasValue);
        if (exceptions is not null)
        {
            var isDirtyNow = IsDirty;
            var inner = exceptions.Count == 1 ? exceptions[0] : new AggregateException(exceptions);
            throw new SaveNotificationException(operation, isDirtyNow, inner, loadResult);
        }
    }

    private void FlushDirtyNotificationsInline(ref List<Exception>? exceptions, bool forceNotifyIfClean = false)
    {
        var forceClean = forceNotifyIfClean;
        while (true)
        {
            bool targetDirty;
            Action<bool>? handlers;
            lock (_mutationLock)
            {
                if (_suppressDepth > 0 || _dirtyDispatchActive)
                    return;

                var currentDirty = _dirtyCount > 0;
                if (currentDirty == _lastDirtyNotified && !(forceClean && !currentDirty))
                    return;

                forceClean = false;
                _dirtyDispatchActive = true;
                _lastDirtyNotified = currentDirty;
                targetDirty = currentDirty;
                handlers = DirtyChanged;
            }

            try
            {
                InvokeSubscribers(handlers, targetDirty, ref exceptions);
            }
            finally
            {
                lock (_mutationLock)
                    _dirtyDispatchActive = false;
            }
        }
    }

    private void EnsureKeyUniqueLocked(string key)
    {
        foreach (var p in _participants)
        {
            if (string.Equals(p.Key, key, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"A document with key '{key}' is already registered on this session."
                );
            }
        }
    }

    private void AppendParticipantLocked(ISessionParticipant participant)
    {
        var current = _participants;
        var next = new ISessionParticipant[current.Length + 1];
        Array.Copy(current, next, current.Length);
        next[current.Length] = participant;
        _participants = next;

        var nextKeys = new string[next.Length];
        for (var i = 0; i < next.Length; i++)
            nextKeys[i] = next[i].Key;
        _documentKeys = nextKeys;
    }

    private static int CountDirtyUnsafe(ISessionParticipant[] participants)
    {
        var count = 0;
        for (var i = 0; i < participants.Length; i++)
        {
            if (participants[i].IsDirtyUnsafe)
                count++;
        }
        return count;
    }

    internal static void InvokeSubscribers(Action? multicast, ref List<Exception>? exceptions)
    {
        if (multicast is null)
            return;

        var list = multicast.GetInvocationList();
        if (list.Length == 1)
        {
            try
            {
                multicast.Invoke();
            }
            catch (Exception ex)
            {
                exceptions ??= new List<Exception>();
                exceptions.Add(ex);
            }
            return;
        }

        for (var i = 0; i < list.Length; i++)
        {
            try
            {
                ((Action)list[i]).Invoke();
            }
            catch (Exception ex)
            {
                exceptions ??= new List<Exception>();
                exceptions.Add(ex);
            }
        }
    }

    internal static void InvokeSubscribers<TArg>(Action<TArg>? multicast, TArg arg, ref List<Exception>? exceptions)
    {
        if (multicast is null)
            return;

        var list = multicast.GetInvocationList();
        if (list.Length == 1)
        {
            try
            {
                multicast.Invoke(arg);
            }
            catch (Exception ex)
            {
                exceptions ??= new List<Exception>();
                exceptions.Add(ex);
            }
            return;
        }

        for (var i = 0; i < list.Length; i++)
        {
            try
            {
                ((Action<TArg>)list[i]).Invoke(arg);
            }
            catch (Exception ex)
            {
                exceptions ??= new List<Exception>();
                exceptions.Add(ex);
            }
        }
    }

    internal static void RethrowIfAny(List<Exception>? exceptions)
    {
        if (exceptions is null || exceptions.Count == 0)
            return;

        if (exceptions.Count == 1)
            ExceptionDispatchInfo.Capture(exceptions[0]).Throw();

        throw new AggregateException(exceptions);
    }

#if !(UNITY_WEBGL && !UNITY_EDITOR)
    private static Exception CollectTaskFailure<TResult>(Exception? syncFailure, List<Task<TResult>> tasks)
    {
        Exception? firstRealFailure = syncFailure is not null and not CommitConflictException ? syncFailure : null;
        Exception? firstConflict = syncFailure as CommitConflictException;

        foreach (var task in tasks)
        {
            if (task.IsFaulted)
            {
                var agg = task.Exception;
                if (agg is not null)
                {
                    foreach (var inner in agg.InnerExceptions)
                    {
                        if (inner is CommitConflictException)
                            firstConflict ??= inner;
                        else
                            firstRealFailure ??= inner;
                    }
                }
            }
            else if (task.IsCanceled)
            {
                firstRealFailure ??= new TaskCanceledException(task);
            }
        }

        return firstRealFailure ?? firstConflict ?? new InvalidOperationException("A parallel save operation failed.");
    }
#endif

    private SaveBundle ApplyMigrations(SaveBundle bundle)
    {
        var version = bundle.FormatVersion;
        if (version > CurrentFormatVersion)
        {
            throw new InvalidDataException(
                $"Save format version {version} is newer than supported version {CurrentFormatVersion}."
            );
        }

        while (version < CurrentFormatVersion)
        {
            ISaveMigration? migration = null;
            foreach (var m in _migrations)
            {
                if (m.FromVersion != version)
                    continue;
                migration = m;
                break;
            }

            if (migration is null)
            {
                throw new InvalidDataException(
                    $"No migration registered from save format version {version} to {CurrentFormatVersion}."
                );
            }

            if (migration.ToVersion <= version)
            {
                throw new InvalidOperationException(
                    $"Migration {migration.FromVersion}->{migration.ToVersion} does not advance the format version."
                );
            }

            if (migration.ToVersion > CurrentFormatVersion)
            {
                throw new InvalidOperationException(
                    $"Migration {migration.FromVersion}->{migration.ToVersion} targets version {migration.ToVersion}, which exceeds supported version {CurrentFormatVersion}."
                );
            }

            bundle = migration.Migrate(bundle)
                ?? throw new InvalidOperationException(
                    $"Migration {migration.FromVersion}->{migration.ToVersion} returned null."
                );

            if (bundle.FormatVersion != migration.ToVersion)
            {
                throw new InvalidOperationException(
                    $"Migration {migration.FromVersion}->{migration.ToVersion} produced format version {bundle.FormatVersion}."
                );
            }

            version = bundle.FormatVersion;
        }

        if (version != CurrentFormatVersion)
        {
            throw new InvalidOperationException(
                $"Migration chain ended at format version {version}, expected {CurrentFormatVersion}."
            );
        }

        return bundle;
    }

    private static IReadOnlyList<ISaveMigration> NormalizeMigrations(IEnumerable<ISaveMigration>? migrations)
    {
        if (migrations is null)
            return Array.Empty<ISaveMigration>();

        var list = migrations is ICollection<ISaveMigration> col
            ? new List<ISaveMigration>(col.Count)
            : new List<ISaveMigration>();
        var seenFromVersions = new HashSet<int>();
        foreach (var migration in migrations)
        {
            if (migration is null)
                throw new ArgumentException("Migrations collection must not contain null entries.", nameof(migrations));

            if (migration.FromVersion < 0)
            {
                throw new ArgumentException(
                    $"Migration {migration.FromVersion}->{migration.ToVersion} has a negative FromVersion.",
                    nameof(migrations)
                );
            }

            if (migration.ToVersion <= migration.FromVersion)
            {
                throw new ArgumentException(
                    $"Migration {migration.FromVersion}->{migration.ToVersion} does not advance the format version; applying it would loop forever during load.",
                    nameof(migrations)
                );
            }

            if (!seenFromVersions.Add(migration.FromVersion))
            {
                throw new ArgumentException(
                    $"Duplicate migration registered for FromVersion {migration.FromVersion}.",
                    nameof(migrations)
                );
            }

            list.Add(migration);
        }

        list.Sort(static (a, b) => a.FromVersion.CompareTo(b.FromVersion));
        return list;
    }

    private sealed class CommitConflictException : Exception { }

    private sealed class DelegateSaveValidator : ISaveValidator
    {
        private readonly Action<ISaveSession> _validate;

        public DelegateSaveValidator(Action<ISaveSession> validate) => _validate = validate;

        public void Validate(ISaveSession session) => _validate(session);
    }

    private interface ISessionParticipant
    {
        string Key { get; }
        bool IsDirtyUnsafe { get; }
        long VersionUnsafe { get; }
        object? CaptureValueForCommitLocked(bool isDirty, out byte[]? cachedBytes);
        byte[] ValidateAndSerialize(object? capturedValue, byte[]? cachedBytes);
        object Deserialize(byte[] bytes);
        object CreateDefaultValue();
        void ApplyLoadedLocked(object value, byte[]? bytes);
        void MarkCleanLocked();
        void MarkCleanAtLocked(long version, byte[] committedBytes);
        void ApplyResetLocked(object defaultValue, bool suppressed, out object? pendingNotification);
        void DispatchResetNotification(object? pendingNotification, ref List<Exception>? exceptions);
        void FlushPendingNotifications(ref List<Exception>? exceptions);
    }

    private sealed class DocumentParticipant<T> : ISessionParticipant
        where T : class
    {
        private sealed class ResetNotification
        {
            public ResetNotification(Action<DocChange<T>> handlers, DocChange<T> change)
            {
                Handlers = handlers;
                Change = change;
            }

            public Action<DocChange<T>> Handlers { get; }
            public DocChange<T> Change { get; }
        }

        private static readonly bool _isValidatable = typeof(IValidatable).IsAssignableFrom(typeof(T));
        private readonly DocStore<T> _store;
        private byte[]? _cachedBytes;

        public DocumentParticipant(string key, DocStore<T> store)
        {
            Key = key;
            _store = store;
        }

        public string Key { get; }
        public bool IsDirtyUnsafe => _store.IsDirtyUnsafe;
        public long VersionUnsafe => _store.VersionUnsafe;

        public object? CaptureValueForCommitLocked(bool isDirty, out byte[]? cachedBytes)
        {
            cachedBytes = !isDirty ? _cachedBytes : null;
            if (cachedBytes is not null && !_isValidatable)
                return null;
            return _store.ValueUnsafe;
        }

        public byte[] ValidateAndSerialize(object? capturedValue, byte[]? cachedBytes)
        {
            if (_isValidatable && capturedValue is IValidatable validatable)
                validatable.Validate();

            if (cachedBytes is not null)
                return cachedBytes;

            return MemoryPackSerializer.Serialize((T)capturedValue!);
        }

        public object Deserialize(byte[] bytes)
        {
            return MemoryPackSerializer.Deserialize<T>(bytes)
                ?? throw new InvalidDataException($"Save data for key '{Key}' deserialized to null.");
        }

        public object CreateDefaultValue() => _store.CreateInitialValue();

        public void ApplyLoadedLocked(object value, byte[]? bytes)
        {
            _store.ApplyLoadedLocked((T)value);
            _cachedBytes = bytes;
        }

        public void MarkCleanLocked()
        {
            _store.MarkCleanLocked();
            _cachedBytes = null;
        }

        public void MarkCleanAtLocked(long version, byte[] committedBytes)
        {
            if (_store.MarkCleanAtLocked(version))
                _cachedBytes = committedBytes;
        }

        public void ApplyResetLocked(object defaultValue, bool suppressed, out object? pendingNotification)
        {
            _store.ApplyResetLocked((T)defaultValue, suppressed, out var change, out var handlers);
            pendingNotification = handlers is not null ? new ResetNotification(handlers, change) : null;
        }

        public void DispatchResetNotification(object? pendingNotification, ref List<Exception>? exceptions)
        {
            if (pendingNotification is ResetNotification notification)
                InvokeSubscribers(notification.Handlers, notification.Change, ref exceptions);
        }

        public void FlushPendingNotifications(ref List<Exception>? exceptions) =>
            _store.FlushPendingNotifications(ref exceptions);
    }

    private sealed class CollectionParticipant<TKey, T> : ISessionParticipant
        where TKey : notnull
        where T : class
    {
        private static readonly bool _isValidatable = typeof(IValidatable).IsAssignableFrom(typeof(T));
        private readonly BagStore<TKey, T> _store;
        private byte[]? _cachedBytes;

        public CollectionParticipant(string key, BagStore<TKey, T> store)
        {
            Key = key;
            _store = store;
        }

        public string Key { get; }
        public bool IsDirtyUnsafe => _store.IsDirtyUnsafe;
        public long VersionUnsafe => _store.VersionUnsafe;

        public object? CaptureValueForCommitLocked(bool isDirty, out byte[]? cachedBytes)
        {
            cachedBytes = !isDirty ? _cachedBytes : null;
            if (cachedBytes is not null && !_isValidatable)
                return null;
            return _store.CreateSnapshotCopyLocked();
        }

        public byte[] ValidateAndSerialize(object? capturedValue, byte[]? cachedBytes)
        {
            if (_isValidatable && capturedValue is ConcurrentDictionary<TKey, T> validatableItems)
            {
                foreach (var kvp in validatableItems)
                {
                    if (kvp.Value is IValidatable validatable)
                        validatable.Validate();
                }
            }

            if (cachedBytes is not null)
                return cachedBytes;

            return MemoryPackSerializer.Serialize((ConcurrentDictionary<TKey, T>)capturedValue!);
        }

        public object Deserialize(byte[] bytes)
        {
            var items = MemoryPackSerializer.Deserialize<ConcurrentDictionary<TKey, T>>(bytes)
                ?? throw new InvalidDataException($"Save data for key '{Key}' deserialized to null.");
            _store.ValidateLoadedItems(items);
            return items;
        }

        public object CreateDefaultValue() => new ConcurrentDictionary<TKey, T>();

        public void ApplyLoadedLocked(object value, byte[]? bytes)
        {
            _store.ApplyLoadedLocked((ConcurrentDictionary<TKey, T>)value);
            _cachedBytes = bytes;
        }

        public void MarkCleanLocked()
        {
            _store.MarkCleanLocked();
            _cachedBytes = null;
        }

        public void MarkCleanAtLocked(long version, byte[] committedBytes)
        {
            if (_store.MarkCleanAtLocked(version))
                _cachedBytes = committedBytes;
        }

        public void ApplyResetLocked(object defaultValue, bool suppressed, out object? pendingNotification)
        {
            _store.ApplyResetLocked(
                (ConcurrentDictionary<TKey, T>)defaultValue,
                suppressed,
                out var hasChange,
                out var handlers
            );
            pendingNotification = hasChange ? handlers : null;
        }

        public void DispatchResetNotification(object? pendingNotification, ref List<Exception>? exceptions)
        {
            if (pendingNotification is Action<BagChange<TKey, T>> handlers)
            {
                InvokeSubscribers(
                    handlers,
                    new BagChange<TKey, T>(default!, PlayerDataChangeKind.Cleared, null, null),
                    ref exceptions
                );
            }
        }

        public void FlushPendingNotifications(ref List<Exception>? exceptions) =>
            _store.FlushPendingNotifications(ref exceptions);
    }
}
