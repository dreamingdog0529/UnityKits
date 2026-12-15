using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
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

    private readonly ISaveBackend _backend;
    private readonly IReadOnlyList<ISaveMigration> _migrations;
    private readonly object _mutationLock = new();
    private readonly SemaphoreSlim _operationGate = new(1, 1);

    private Dictionary<string, byte[]> _preservedDocuments = new();
    private int _suppressDepth;
    private bool _isLoaded;
    private int _lastLoadedFormatVersion;
    private int _lastDirtyNotified;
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
    }

    protected virtual bool AutoCommitOnDispose => false;

    public bool IsDirty
    {
        get
        {
            lock (_mutationLock)
                return AnyDirtyUnsafe(_participants);
        }
    }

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
        ISessionParticipant[] participants;
        lock (_mutationLock)
        {
            ThrowIfClosingOrClosedLocked();
            participants = _participants;
        }

        using var scope = SuppressNotifications();
        foreach (var p in participants)
            p.ResetToDefault();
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

    public virtual ValueTask DisposeAsync()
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

    internal void ThrowIfClosingOrClosedLocked()
    {
        if (_lifecycleState != SessionLifecycleState.Open)
            throw new ObjectDisposedException(GetType().Name);
    }

    internal bool RecordMutationLocked(out Action? dirtyNotify)
    {
        var suppressed = _suppressDepth > 0;
        if (!suppressed && _lastDirtyNotified == 0)
        {
            _lastDirtyNotified = 1;
            var handlers = DirtyChanged;
            dirtyNotify = handlers is not null ? () => handlers.Invoke(true) : null;
        }
        else
        {
            dirtyNotify = null;
        }

        return suppressed;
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
        try
        {
            foreach (var p in participants)
            {
                try
                {
                    p.FlushPendingNotifications();
                }
                catch (Exception ex)
                {
                    exceptions ??= new List<Exception>();
                    exceptions.Add(ex);
                }
            }
        }
        finally
        {
            try
            {
                PublishDirtyIfChanged();
            }
            catch (Exception ex)
            {
                exceptions ??= new List<Exception>();
                exceptions.Add(ex);
            }
        }

        if (exceptions is not null)
        {
            if (exceptions.Count == 1)
                ExceptionDispatchInfo.Capture(exceptions[0]).Throw();
            throw new AggregateException(exceptions);
        }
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
        Exception? disposeFailure = null;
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
            disposeFailure = ex;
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

        if (disposeFailure is not null)
            completionTcs.TrySetException(disposeFailure);
        else
            completionTcs.TrySetResult(true);
    }

    private async ValueTask<LoadResult> LoadCoreAsync(bool discardUnsavedChanges, CancellationToken cancellationToken)
    {
        EnterOperation();
        var gateAcquired = false;
        try
        {
            await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            gateAcquired = true;

            ISessionParticipant[] participants;
            long[] initialVersions;
            bool wasDirty;
            bool wasLoaded;
            lock (_mutationLock)
            {
                participants = _participants;
                initialVersions = new long[participants.Length];
                wasDirty = false;
                for (var i = 0; i < participants.Length; i++)
                {
                    initialVersions[i] = participants[i].VersionUnsafe;
                    if (participants[i].IsDirtyUnsafe)
                        wasDirty = true;
                }
                wasLoaded = _isLoaded;
            }

            if (!discardUnsavedChanges && wasDirty)
            {
                throw new InvalidOperationException(
                    "Cannot load into a session with unsaved changes. Commit or explicitly discard changes first."
                );
            }

            var bundle = await _backend.ReadAsync(cancellationToken).ConfigureAwait(false);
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

            bool isDirtyNow;
            Action? loadedHandlers;
            Action<bool>? dirtyHandlers;
            lock (_mutationLock)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (!ReferenceEquals(_participants, participants))
                {
                    throw new InvalidOperationException(
                        "The session participant set changed while loading; the load was aborted."
                    );
                }

                if (!discardUnsavedChanges)
                {
                    for (var i = 0; i < participants.Length; i++)
                    {
                        if (participants[i].VersionUnsafe != initialVersions[i] || participants[i].IsDirtyUnsafe)
                        {
                            throw new InvalidOperationException(
                                "The session was modified while loading; the load was aborted."
                            );
                        }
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

                _lastLoadedFormatVersion = loadedFormatVersion;
                _isLoaded = true;
                isDirtyNow = AnyDirtyUnsafe(_participants);
                _lastDirtyNotified = isDirtyNow ? 1 : 0;
                loadedHandlers = Loaded;
                dirtyHandlers = DirtyChanged;
            }

            List<Exception>? notificationExceptions = null;
            InvokeSubscribers(loadedHandlers, notificationExceptions, out notificationExceptions);
            InvokeSubscribers(dirtyHandlers, isDirtyNow, notificationExceptions, out notificationExceptions);
            if (notificationExceptions is not null)
            {
                var inner =
                    notificationExceptions.Count == 1
                        ? notificationExceptions[0]
                        : new AggregateException(notificationExceptions);
                throw new SaveNotificationException(
                    discardUnsavedChanges ? "ReloadDiscardingChanges" : "Load",
                    isDirtyNow,
                    inner,
                    loadResult
                );
            }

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
        }

        foreach (var validator in validators)
        {
            cancellationToken.ThrowIfCancellationRequested();
            validator.Validate(this);
        }

        var capturedValues = new object[participants.Length];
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

                capturedValues[i] = p.CaptureValueForCommitLocked();
                capturedCachedBytes[i] = !capturedDirty[i] ? p.CachedBytesUnsafe : null;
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
        await _backend.WriteAsync(bundle, cancellationToken).ConfigureAwait(false);

        bool isDirtyNow;
        Action? committedHandlers;
        Action<bool>? dirtyHandlers;
        lock (_mutationLock)
        {
            for (var i = 0; i < participants.Length; i++)
                participants[i].MarkCleanAtLocked(capturedVersions[i], serializedBytes[i]!);

            isDirtyNow = AnyDirtyUnsafe(_participants);
            _lastDirtyNotified = isDirtyNow ? 1 : 0;
            committedHandlers = Committed;
            dirtyHandlers = DirtyChanged;
        }

        List<Exception>? notificationExceptions = null;
        InvokeSubscribers(committedHandlers, notificationExceptions, out notificationExceptions);
        InvokeSubscribers(dirtyHandlers, isDirtyNow, notificationExceptions, out notificationExceptions);
        if (notificationExceptions is not null)
        {
            var inner =
                notificationExceptions.Count == 1
                    ? notificationExceptions[0]
                    : new AggregateException(notificationExceptions);
            throw new SaveNotificationException("Commit", isDirtyNow, inner);
        }
    }

    private void PublishDirtyIfChanged()
    {
        bool isDirty;
        Action<bool>? handlers;
        lock (_mutationLock)
        {
            var dirty = AnyDirtyUnsafe(_participants) ? 1 : 0;
            if (_lastDirtyNotified == dirty)
                return;
            _lastDirtyNotified = dirty;
            isDirty = dirty != 0;
            handlers = DirtyChanged;
        }

        handlers?.Invoke(isDirty);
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

    private static bool AnyDirtyUnsafe(ISessionParticipant[] participants)
    {
        foreach (var p in participants)
        {
            if (p.IsDirtyUnsafe)
                return true;
        }
        return false;
    }

    private static void InvokeSubscribers(Action? multicast, List<Exception>? exceptions, out List<Exception>? updated)
    {
        updated = exceptions;
        if (multicast is null)
            return;

        foreach (var entry in multicast.GetInvocationList())
        {
            try
            {
                ((Action)entry).Invoke();
            }
            catch (Exception ex)
            {
                updated ??= new List<Exception>();
                updated.Add(ex);
            }
        }
    }

    private static void InvokeSubscribers(
        Action<bool>? multicast,
        bool value,
        List<Exception>? exceptions,
        out List<Exception>? updated
    )
    {
        updated = exceptions;
        if (multicast is null)
            return;

        foreach (var entry in multicast.GetInvocationList())
        {
            try
            {
                ((Action<bool>)entry).Invoke(value);
            }
            catch (Exception ex)
            {
                updated ??= new List<Exception>();
                updated.Add(ex);
            }
        }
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
        byte[]? CachedBytesUnsafe { get; }
        object CaptureValueForCommitLocked();
        byte[] ValidateAndSerialize(object capturedValue, byte[]? cachedBytes);
        object Deserialize(byte[] bytes);
        object CreateDefaultValue();
        void ApplyLoadedLocked(object value, byte[]? bytes);
        void MarkCleanLocked();
        void MarkCleanAtLocked(long version, byte[] committedBytes);
        void ResetToDefault();
        void FlushPendingNotifications();
    }

    private sealed class DocumentParticipant<T> : ISessionParticipant
        where T : class
    {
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
        public byte[]? CachedBytesUnsafe => _cachedBytes;

        public object CaptureValueForCommitLocked() => _store.ValueUnsafe;

        public byte[] ValidateAndSerialize(object capturedValue, byte[]? cachedBytes)
        {
            var value = (T)capturedValue;
            if (_isValidatable && value is IValidatable validatable)
                validatable.Validate();

            if (cachedBytes is not null)
                return cachedBytes;

            return MemoryPackSerializer.Serialize(value);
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

        public void ResetToDefault() => _store.ResetToDefault();

        public void FlushPendingNotifications() => _store.FlushPendingNotifications();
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
        public byte[]? CachedBytesUnsafe => _cachedBytes;

        public object CaptureValueForCommitLocked() => _store.CreateSnapshotCopyLocked();

        public byte[] ValidateAndSerialize(object capturedValue, byte[]? cachedBytes)
        {
            var items = (ConcurrentDictionary<TKey, T>)capturedValue;
            if (_isValidatable)
            {
                foreach (var kvp in items)
                {
                    if (kvp.Value is IValidatable validatable)
                        validatable.Validate();
                }
            }

            if (cachedBytes is not null)
                return cachedBytes;

            return MemoryPackSerializer.Serialize(items);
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

        public void ResetToDefault() => _store.ResetToDefault();

        public void FlushPendingNotifications() => _store.FlushPendingNotifications();
    }
}
