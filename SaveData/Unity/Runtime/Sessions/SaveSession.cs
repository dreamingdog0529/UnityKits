using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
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
    private bool _lastDirtyNotified;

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

    [SuppressMessage(
        "Performance",
        "CA2016",
        Justification = "Task.Run へトークンを渡すと、キュー済みのデリゲートが実行前にキャンセルされ、複数文書の読み込みが部分的にしか行われなくなる。読み込みの原子性を保つため、トークンはスケジューリングには使わない。"
    )]
    public async ValueTask<LoadResult> LoadAsync(CancellationToken cancellationToken = default)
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

        {
            var participantKeys = new HashSet<string>(participants.Length);
            foreach (var p in participants)
                participantKeys.Add(p.Key);

            var preserved = new Dictionary<string, byte[]>(bundle.Documents.Count);
            foreach (var pair in bundle.Documents)
            {
                if (!participantKeys.Contains(pair.Key))
                    preserved[pair.Key] = pair.Value;
            }
            Volatile.Write(ref _preservedDocuments, preserved);
        }

        if (participants.Length <= 1)
        {
            foreach (var participant in participants)
            {
                if (bundle.Documents.TryGetValue(participant.Key, out var bytes))
                    participant.LoadBytes(bytes);
                else
                    participant.MarkClean();
            }
        }
        else
        {
            var tasks = new List<Task>(participants.Length);
            foreach (var participant in participants)
            {
                if (bundle.Documents.TryGetValue(participant.Key, out var bytes))
                {
                    var (p, b) = (participant, bytes);
                    tasks.Add(Task.Run(() => p.LoadBytes(b)));
                }
                else
                {
                    participant.MarkClean();
                }
            }

            await Task.WhenAll(tasks).ConfigureAwait(false);
        }

        Volatile.Write(ref _lastLoadedFormatVersion, bundle.FormatVersion);
        _isLoaded = true;
        Loaded?.Invoke();
        PublishDirty(force: true);
        return new LoadResult(Found: true, FormatVersion: bundle.FormatVersion);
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

    public virtual ValueTask DisposeAsync() => default;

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

        foreach (var p in Volatile.Read(ref _participants))
            p.FlushPendingNotifications();

        PublishDirty(force: true);
    }

    private async ValueTask CommitCoreAsync(CancellationToken cancellationToken)
    {
        (ISessionParticipant Participant, long Version, byte[] Bytes)[] snapshot;
        Dictionary<string, byte[]> allDocuments;

        var participants = Volatile.Read(ref _participants);
        if (!AnyDirty(participants))
            return;

        foreach (var participant in participants)
            participant.Validate();
        foreach (var validator in Volatile.Read(ref _validators))
            validator.Validate(this);

        {
            var current = Volatile.Read(ref _participants);
            if (!AnyDirty(current))
                return;

            var scratch = Interlocked.Exchange(ref _snapshotScratch, null);
            snapshot =
                scratch is not null && scratch.Length == current.Length
                    ? scratch
                    : new (ISessionParticipant, long, byte[])[current.Length];
            allDocuments = Interlocked.Exchange(ref _documentsScratch, null)
                ?? new Dictionary<string, byte[]>(current.Length);

            foreach (var pair in Volatile.Read(ref _preservedDocuments))
                allDocuments[pair.Key] = pair.Value;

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
                    var p = current[i];
                    var version = p.Version;
                    var bytes = p.GetBytes();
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
                            Task.Run(() =>
                            {
                                var version = p.Version;
                                return (index, version, p.GetBytes());
                            })
                        );
                    }
                    else
                    {
                        var version = p.Version;
                        var bytes = p.GetBytes();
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
        }

        foreach (var (participant, _, bytes) in snapshot)
            participant.ValidateSnapshot(bytes);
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
        if (!suppressed && !Volatile.Read(ref _lastDirtyNotified))
        {
            Volatile.Write(ref _lastDirtyNotified, true);
            DirtyChanged?.Invoke(true);
        }
        return suppressed;
    }

    private void PublishDirty(bool force)
    {
        var dirty = IsDirty;
        if (!force && dirty == Volatile.Read(ref _lastDirtyNotified))
            return;
        Volatile.Write(ref _lastDirtyNotified, dirty);
        DirtyChanged?.Invoke(dirty);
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

        return bundle;
    }

    private static IReadOnlyList<ISaveMigration> NormalizeMigrations(IEnumerable<ISaveMigration>? migrations)
    {
        if (migrations is null)
            return Array.Empty<ISaveMigration>();

        var list = migrations is ICollection<ISaveMigration> col
            ? new List<ISaveMigration>(col.Count)
            : new List<ISaveMigration>();
        foreach (var migration in migrations)
        {
            if (migration.ToVersion <= migration.FromVersion)
            {
                throw new ArgumentException(
                    $"Migration {migration.FromVersion}->{migration.ToVersion} does not advance the format version; applying it would loop forever during load.",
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
        void LoadBytes(byte[] bytes);
        void MarkClean();
        void MarkCleanAt(long version, byte[] committedBytes);
        void ResetToDefault();
        void Validate();
        void ValidateSnapshot(byte[] bytes);
        void FlushPendingNotifications();
    }

    private sealed class DocumentParticipant<T> : ISessionParticipant
        where T : class
    {
        private readonly DocStore<T> _store;
        private byte[]? _cachedBytes;
        private byte[]? _validatedBytes;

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

            var bytes = MemoryPackSerializer.Serialize(_store.Value);
            _cachedBytes = bytes;
            return bytes;
        }

        public void LoadBytes(byte[] bytes)
        {
            var loaded = MemoryPackSerializer.Deserialize<T>(bytes)
                ?? throw new InvalidDataException($"Save data for key '{Key}' deserialized to null.");
            _store.ReplaceFromLoad(loaded);
            _cachedBytes = bytes;
        }

        public void MarkClean() => _store.MarkClean();

        public void MarkCleanAt(long version, byte[] committedBytes)
        {
            _store.MarkCleanAt(version);
            if (!IsDirty)
                _cachedBytes = committedBytes;
        }

        public void ResetToDefault() => _store.ResetToDefault();

        public void Validate()
        {
            if (_store.Value is IValidatable validatable)
                validatable.Validate();
        }

        public void ValidateSnapshot(byte[] bytes)
        {
            if (!typeof(IValidatable).IsAssignableFrom(typeof(T)))
                return;
            if (ReferenceEquals(bytes, _validatedBytes))
                return;

            var value = MemoryPackSerializer.Deserialize<T>(bytes)
                ?? throw new InvalidDataException($"Save data for key '{Key}' deserialized to null.");
            if (value is IValidatable validatable)
                validatable.Validate();
            _validatedBytes = bytes;
        }

        public void FlushPendingNotifications() => _store.FlushPendingNotifications();
    }

    private sealed class CollectionParticipant<TKey, T> : ISessionParticipant
        where TKey : notnull
        where T : class
    {
        private readonly BagStore<TKey, T> _store;
        private byte[]? _cachedBytes;
        private byte[]? _validatedBytes;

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

            var bytes = MemoryPackSerializer.Serialize(_store.SnapshotItems);
            _cachedBytes = bytes;
            return bytes;
        }

        public void LoadBytes(byte[] bytes)
        {
            var loaded = MemoryPackSerializer.Deserialize<ConcurrentDictionary<TKey, T>>(bytes)
                ?? throw new InvalidDataException($"Save data for key '{Key}' deserialized to null.");
            _store.ReplaceFromLoad(loaded);
            _cachedBytes = bytes;
        }

        public void MarkClean() => _store.MarkClean();

        public void MarkCleanAt(long version, byte[] committedBytes)
        {
            _store.MarkCleanAt(version);
            if (!IsDirty)
                _cachedBytes = committedBytes;
        }

        public void ResetToDefault() => _store.ResetToDefault();

        public void Validate()
        {
            foreach (var kvp in _store.SnapshotItems)
            {
                if (kvp.Value is IValidatable validatable)
                    validatable.Validate();
            }
        }

        public void ValidateSnapshot(byte[] bytes)
        {
            if (!typeof(IValidatable).IsAssignableFrom(typeof(T)))
                return;
            if (ReferenceEquals(bytes, _validatedBytes))
                return;

            var items = MemoryPackSerializer.Deserialize<ConcurrentDictionary<TKey, T>>(bytes)
                ?? throw new InvalidDataException($"Save data for key '{Key}' deserialized to null.");
            foreach (var kvp in items)
            {
                if (kvp.Value is IValidatable validatable)
                    validatable.Validate();
            }
            _validatedBytes = bytes;
        }

        public void FlushPendingNotifications() => _store.FlushPendingNotifications();
    }
}
