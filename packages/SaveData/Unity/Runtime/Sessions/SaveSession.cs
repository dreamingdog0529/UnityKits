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

public abstract class SaveSession : ISaveSession
{
    public const int CurrentFormatVersion = 1;

    private const int MaxCommitAttempts = 3;

    private readonly ISaveBackend _backend;
    private readonly IReadOnlyList<ISaveMigration> _migrations;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _commitGate = new(1, 1);

    private Dictionary<string, byte[]> _preservedDocuments = new();
    private int _suppressDepth;
    private bool _isLoaded;
    private int _lastLoadedFormatVersion;
    private int _lastDirtyNotified;
    private int _disposed;

    private ISessionParticipant[] _participants = Array.Empty<ISessionParticipant>();
    private string[] _documentKeys = Array.Empty<string>();
    private ISaveValidator[] _validators = Array.Empty<ISaveValidator>();

    private (ISessionParticipant Participant, long Version, byte[] Bytes)[]? _snapshotScratch;
    private Dictionary<string, byte[]>? _documentsScratch;

    protected SaveSession(ISaveBackend backend, IEnumerable<ISaveMigration>? migrations = null)
    {
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        _migrations = NormalizeMigrations(migrations);
    }

    public bool IsDirty => AnyDirty(Volatile.Read(ref _participants));

    public bool IsLoaded => _isLoaded;

    public int LastLoadedFormatVersion => Volatile.Read(ref _lastLoadedFormatVersion);

    public IReadOnlyList<string> DocumentKeys => Volatile.Read(ref _documentKeys);

    public event Action? Loaded;

    public event Action? Committed;

    public event Action<bool>? DirtyChanged;

    public IReadOnlyList<string> GetDirtyDocumentKeys()
    {
        var participants = Volatile.Read(ref _participants);
        var dirty = new List<string>();
        foreach (var p in participants)
        {
            if (p.IsDirty)
                dirty.Add(p.Key);
        }
        return dirty;
    }

    public void ResetToDefaults()
    {
        using var scope = SuppressNotifications();
        foreach (var p in Volatile.Read(ref _participants))
            p.ResetToDefault();
    }

    protected IDoc<T> AddDocument<T>(string key, Func<T> initialValueFactory)
        where T : class
    {
        if (string.IsNullOrEmpty(key))
            throw new ArgumentException("Document key must be non-empty.", nameof(key));
        if (initialValueFactory is null)
            throw new ArgumentNullException(nameof(initialValueFactory));

        var store = new DocStore<T>(initialValueFactory, OnMutated);
        var participant = new DocumentParticipant<T>(key, store);
        lock (_gate)
        {
            EnsureKeyUnique(key);
            AppendParticipant(participant);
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

        var store = new BagStore<TKey, T>(keySelector, OnMutated);
        var participant = new CollectionParticipant<TKey, T>(key, store);
        lock (_gate)
        {
            EnsureKeyUnique(key);
            AppendParticipant(participant);
        }
        return store;
    }

    public SuppressionScope SuppressNotifications()
    {
        Interlocked.Increment(ref _suppressDepth);
        return new SuppressionScope(this);
    }

    public ISaveSession AddValidator(ISaveValidator validator)
    {
        if (validator is null)
            throw new ArgumentNullException(nameof(validator));
        lock (_gate)
        {
            var current = _validators;
            var next = new ISaveValidator[current.Length + 1];
            Array.Copy(current, next, current.Length);
            next[current.Length] = validator;
            Volatile.Write(ref _validators, next);
        }
        return this;
    }

    public ISaveSession AddValidator(Action<ISaveSession> validate)
    {
        if (validate is null)
            throw new ArgumentNullException(nameof(validate));
        return AddValidator(new DelegateSaveValidator(validate));
    }

    public async ValueTask<LoadResult> LoadAsync(CancellationToken cancellationToken = default)
    {
        await _commitGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var bundle = await _backend.ReadAsync(cancellationToken).ConfigureAwait(false);
            if (bundle is null)
            {
                Volatile.Write(ref _preservedDocuments, new Dictionary<string, byte[]>());
                foreach (var p in Volatile.Read(ref _participants))
                    p.MarkClean();
                Volatile.Write(ref _lastLoadedFormatVersion, 0);
                _isLoaded = true;
                Loaded?.Invoke();
                PublishDirty(force: true);
                return LoadResult.NotFound;
            }

            bundle = ApplyMigrations(bundle);

            var participants = Volatile.Read(ref _participants);

            var participantKeys = new HashSet<string>(participants.Length);
            foreach (var p in participants)
                participantKeys.Add(p.Key);

            var preserved = new Dictionary<string, byte[]>(bundle.Documents.Count);
            foreach (var pair in bundle.Documents)
            {
                if (!participantKeys.Contains(pair.Key))
                    preserved[pair.Key] = pair.Value;
            }

            var prepared = new (ISessionParticipant Participant, object? Deserialized, byte[]? Bytes)[
                participants.Length
            ];

#if UNITY_WEBGL && !UNITY_EDITOR
            for (var i = 0; i < participants.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var participant = participants[i];
                if (bundle.Documents.TryGetValue(participant.Key, out var bytes))
                    prepared[i] = (participant, participant.Deserialize(bytes), bytes);
                else
                    prepared[i] = (participant, null, null);
            }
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
                        prepared[i] = (participant, participant.Deserialize(bytes), bytes);
                    else
                        prepared[i] = (participant, null, null);
                }
            }
            else
            {
                var tasks = new List<Task<(int Index, object Deserialized, byte[] Bytes)>>(loadableCount);
                for (var i = 0; i < participants.Length; i++)
                {
                    var participant = participants[i];
                    if (bundle.Documents.TryGetValue(participant.Key, out var bytes))
                    {
                        var index = i;
                        var (p, b) = (participant, bytes);
                        tasks.Add(Task.Run(() => (index, p.Deserialize(b), b), cancellationToken));
                    }
                    else
                    {
                        prepared[i] = (participant, null, null);
                    }
                }

                await Task.WhenAll(tasks).ConfigureAwait(false);

                foreach (var task in tasks)
                {
                    var (index, deserialized, bytes) = task.Result;
                    prepared[index] = (participants[index], deserialized, bytes);
                }
            }
#endif

            Volatile.Write(ref _preservedDocuments, preserved);
            foreach (var (participant, deserialized, bytes) in prepared)
            {
                if (deserialized is not null)
                    participant.ApplyLoaded(deserialized, bytes!);
                else
                    participant.MarkClean();
            }

            Volatile.Write(ref _lastLoadedFormatVersion, bundle.FormatVersion);
            _isLoaded = true;
            Loaded?.Invoke();
            PublishDirty(force: true);
            return new LoadResult(Found: true, FormatVersion: bundle.FormatVersion);
        }
        finally
        {
            _commitGate.Release();
        }
    }

    public async ValueTask CommitAsync(CancellationToken cancellationToken = default)
    {
        if (!AnyDirty(Volatile.Read(ref _participants)))
            return;

        await _commitGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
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
        finally
        {
            _commitGate.Release();
        }
    }

    public virtual ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return default;

        _commitGate.Dispose();
        return default;
    }

    internal void EndSuppress()
    {
        var depth = Interlocked.Decrement(ref _suppressDepth);
        if (depth < 0)
        {
            Interlocked.Exchange(ref _suppressDepth, 0);
            throw new InvalidOperationException("SuppressNotifications dispose called too many times.");
        }

        if (depth != 0)
            return;

        List<Exception>? exceptions = null;
        try
        {
            foreach (var p in Volatile.Read(ref _participants))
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
                PublishDirty(force: false);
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

    private async ValueTask CommitCoreAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var participants = Volatile.Read(ref _participants);
        if (!AnyDirty(participants))
            return;

        foreach (var validator in Volatile.Read(ref _validators))
            validator.Validate(this);

        var current = Volatile.Read(ref _participants);
        if (!AnyDirty(current))
            return;

        var scratch = Interlocked.Exchange(ref _snapshotScratch, null);
        var snapshot =
            scratch is not null && scratch.Length == current.Length
                ? scratch
                : new (ISessionParticipant, long, byte[])[current.Length];
        var allDocuments = Interlocked.Exchange(ref _documentsScratch, null)
            ?? new Dictionary<string, byte[]>(current.Length);

        foreach (var pair in Volatile.Read(ref _preservedDocuments))
            allDocuments[pair.Key] = pair.Value;

#if UNITY_WEBGL && !UNITY_EDITOR
        for (var i = 0; i < current.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var p = current[i];
            var version = p.Version;
            p.Validate();
            var bytes = p.GetBytes();
            if (p.Version != version)
                throw new CommitConflictException();
            snapshot[i] = (p, version, bytes);
            allDocuments[p.Key] = bytes;
        }
#else
        var dirtyCount = 0;
        foreach (var p in current)
        {
            if (p.IsDirty)
                dirtyCount++;
        }

        if (dirtyCount <= 1)
        {
            for (var i = 0; i < current.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var p = current[i];
                var version = p.Version;
                p.Validate();
                var bytes = p.GetBytes();
                if (p.Version != version)
                    throw new CommitConflictException();
                snapshot[i] = (p, version, bytes);
                allDocuments[p.Key] = bytes;
            }
        }
        else
        {
            var tasks = new List<Task<(int Index, long Version, byte[] Bytes)>>(dirtyCount);
            for (var i = 0; i < current.Length; i++)
            {
                var p = current[i];
                if (p.IsDirty)
                {
                    var index = i;
                    tasks.Add(
                        Task.Run(
                            () =>
                            {
                                var version = p.Version;
                                p.Validate();
                                var bytes = p.GetBytes();
                                if (p.Version != version)
                                    throw new CommitConflictException();
                                return (index, version, bytes);
                            },
                            cancellationToken
                        )
                    );
                }
                else
                {
                    var version = p.Version;
                    p.Validate();
                    var bytes = p.GetBytes();
                    if (p.Version != version)
                        throw new CommitConflictException();
                    snapshot[i] = (p, version, bytes);
                    allDocuments[p.Key] = bytes;
                }
            }

            await Task.WhenAll(tasks).ConfigureAwait(false);

            foreach (var task in tasks)
            {
                var (index, version, bytes) = task.Result;
                var p = current[index];
                snapshot[index] = (p, version, bytes);
                allDocuments[p.Key] = bytes;
            }
        }
#endif

        foreach (var (participant, version, _) in snapshot)
        {
            if (participant.Version != version)
                throw new CommitConflictException();
        }

        var bundle = new SaveBundle(CurrentFormatVersion, allDocuments);
        await _backend.WriteAsync(bundle, cancellationToken).ConfigureAwait(false);

        foreach (var (participant, version, bytes) in snapshot)
            participant.MarkCleanAt(version, bytes);

        Array.Clear(snapshot, 0, snapshot.Length);
        Volatile.Write(ref _snapshotScratch, snapshot);

        allDocuments.Clear();
        Volatile.Write(ref _documentsScratch, allDocuments);

        Committed?.Invoke();
        PublishDirty(force: true);
    }

    private bool IsNotificationSuppressed() => Volatile.Read(ref _suppressDepth) > 0;

    private bool OnMutated()
    {
        var suppressed = IsNotificationSuppressed();
        if (!suppressed && Interlocked.Exchange(ref _lastDirtyNotified, 1) == 0)
            DirtyChanged?.Invoke(true);
        return suppressed;
    }

    private void PublishDirty(bool force)
    {
        var dirty = IsDirty ? 1 : 0;
        var previous = Interlocked.Exchange(ref _lastDirtyNotified, dirty);
        if (!force && previous == dirty)
            return;
        DirtyChanged?.Invoke(dirty != 0);
    }

    private void EnsureKeyUnique(string key)
    {
        foreach (var p in _participants)
        {
            if (string.Equals(p.Key, key, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    $"A document with key '{key}' is already registered on this session."
                );
        }
    }

    private void AppendParticipant(ISessionParticipant participant)
    {
        var current = _participants;
        var next = new ISessionParticipant[current.Length + 1];
        Array.Copy(current, next, current.Length);
        next[current.Length] = participant;
        Volatile.Write(ref _participants, next);

        var nextKeys = new string[next.Length];
        for (var i = 0; i < next.Length; i++)
            nextKeys[i] = next[i].Key;
        Volatile.Write(ref _documentKeys, nextKeys);
    }

    private static bool AnyDirty(ISessionParticipant[] participants)
    {
        foreach (var p in participants)
        {
            if (p.IsDirty)
                return true;
        }
        return false;
    }

    private SaveBundle ApplyMigrations(SaveBundle bundle)
    {
        var version = bundle.FormatVersion;
        if (version > CurrentFormatVersion)
            throw new InvalidDataException(
                $"Save format version {version} is newer than supported version {CurrentFormatVersion}."
            );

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
                throw new InvalidDataException(
                    $"No migration registered from save format version {version} to {CurrentFormatVersion}."
                );

            if (migration.ToVersion <= version)
                throw new InvalidOperationException(
                    $"Migration {migration.FromVersion}->{migration.ToVersion} does not advance the format version."
                );

            if (migration.ToVersion > CurrentFormatVersion)
                throw new InvalidOperationException(
                    $"Migration {migration.FromVersion}->{migration.ToVersion} targets version {migration.ToVersion}, which exceeds supported version {CurrentFormatVersion}."
                );

            bundle = migration.Migrate(bundle)
                ?? throw new InvalidOperationException(
                    $"Migration {migration.FromVersion}->{migration.ToVersion} returned null."
                );

            if (bundle.FormatVersion != migration.ToVersion)
                throw new InvalidOperationException(
                    $"Migration {migration.FromVersion}->{migration.ToVersion} produced format version {bundle.FormatVersion}."
                );

            version = bundle.FormatVersion;
        }

        if (version != CurrentFormatVersion)
            throw new InvalidOperationException(
                $"Migration chain ended at format version {version}, expected {CurrentFormatVersion}."
            );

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
        bool IsDirty { get; }
        long Version { get; }
        byte[] GetBytes();
        object Deserialize(byte[] bytes);
        void ApplyLoaded(object deserialized, byte[] bytes);
        void MarkClean();
        void MarkCleanAt(long version, byte[] committedBytes);
        void ResetToDefault();
        void Validate();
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
        public bool IsDirty => _store.IsDirty;
        public long Version => _store.Version;

        public byte[] GetBytes()
        {
            if (!IsDirty && _cachedBytes is not null)
                return _cachedBytes;

            var versionBefore = _store.Version;
            var bytes = MemoryPackSerializer.Serialize(_store.Value);
            if (_store.Version != versionBefore)
                throw new CommitConflictException();

            _cachedBytes = bytes;
            return bytes;
        }

        public object Deserialize(byte[] bytes)
        {
            return MemoryPackSerializer.Deserialize<T>(bytes)
                ?? throw new InvalidDataException($"Save data for key '{Key}' deserialized to null.");
        }

        public void ApplyLoaded(object deserialized, byte[] bytes)
        {
            _store.ReplaceFromLoad((T)deserialized);
            _cachedBytes = bytes;
        }

        public void MarkClean()
        {
            _store.MarkClean();
            _cachedBytes = null;
        }

        public void MarkCleanAt(long version, byte[] committedBytes)
        {
            _store.MarkCleanAt(version);
            if (!IsDirty)
                _cachedBytes = committedBytes;
        }

        public void ResetToDefault() => _store.ResetToDefault();

        public void Validate()
        {
            if (_isValidatable && _store.Value is IValidatable validatable)
                validatable.Validate();
        }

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
        public bool IsDirty => _store.IsDirty;
        public long Version => _store.Version;

        public byte[] GetBytes()
        {
            if (!IsDirty && _cachedBytes is not null)
                return _cachedBytes;

            var versionBefore = _store.Version;
            var bytes = MemoryPackSerializer.Serialize(_store.SnapshotItems);
            if (_store.Version != versionBefore)
                throw new CommitConflictException();

            _cachedBytes = bytes;
            return bytes;
        }

        public object Deserialize(byte[] bytes)
        {
            return MemoryPackSerializer.Deserialize<ConcurrentDictionary<TKey, T>>(bytes)
                ?? throw new InvalidDataException($"Save data for key '{Key}' deserialized to null.");
        }

        public void ApplyLoaded(object deserialized, byte[] bytes)
        {
            _store.ReplaceFromLoad((ConcurrentDictionary<TKey, T>)deserialized);
            _cachedBytes = bytes;
        }

        public void MarkClean()
        {
            _store.MarkClean();
            _cachedBytes = null;
        }

        public void MarkCleanAt(long version, byte[] committedBytes)
        {
            _store.MarkCleanAt(version);
            if (!IsDirty)
                _cachedBytes = committedBytes;
        }

        public void ResetToDefault() => _store.ResetToDefault();

        public void Validate()
        {
            if (!_isValidatable)
                return;

            foreach (var kvp in _store.SnapshotItems)
            {
                if (kvp.Value is IValidatable validatable)
                    validatable.Validate();
            }
        }

        public void FlushPendingNotifications() => _store.FlushPendingNotifications();
    }
}
