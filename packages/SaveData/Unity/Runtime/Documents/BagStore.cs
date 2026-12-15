using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using UnityKits.SaveData.Sessions;

namespace UnityKits.SaveData.Documents;

public sealed class BagStore<TKey, T> : IBag<TKey, T>
    where TKey : notnull
    where T : class
{
    private readonly Func<T, TKey> _keySelector;
    private readonly Func<bool>? _onMutated;
    private readonly SaveSession? _owner;
    private readonly object _mutationLock;

    private ConcurrentDictionary<TKey, T> _items = new();
    private long _version;
    private long _cleanVersion;
    private List<BagChange<TKey, T>>? _pendingChanges;
    private List<BagChange<TKey, T>>? _pendingChangesSpare;

    public BagStore(Func<T, TKey> keySelector, Func<bool>? onMutated = null)
        : this(keySelector, onMutated, owner: null, mutationLock: new object()) { }

    internal BagStore(Func<T, TKey> keySelector, SaveSession owner, object mutationLock)
        : this(keySelector, onMutated: null, owner, mutationLock) { }

    private BagStore(Func<T, TKey> keySelector, Func<bool>? onMutated, SaveSession? owner, object mutationLock)
    {
        _keySelector = keySelector ?? throw new ArgumentNullException(nameof(keySelector));
        _onMutated = onMutated;
        _owner = owner;
        _mutationLock = mutationLock ?? throw new ArgumentNullException(nameof(mutationLock));
        _version = 0;
        _cleanVersion = 0;
    }

    public int Count
    {
        get
        {
            lock (_mutationLock)
                return _items.Count;
        }
    }

    public IReadOnlyDictionary<TKey, T> Snapshot
    {
        get
        {
            lock (_mutationLock)
                return _items;
        }
    }

    public IEnumerator<T> GetEnumerator()
    {
        T[] copy;
        lock (_mutationLock)
        {
            copy = new T[_items.Count];
            var index = 0;
            foreach (var pair in _items)
                copy[index++] = pair.Value;
        }

        return ((IEnumerable<T>)copy).GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public event Action<BagChange<TKey, T>>? Changed;

    internal bool IsDirty
    {
        get
        {
            lock (_mutationLock)
                return _version != _cleanVersion;
        }
    }

    internal long Version
    {
        get
        {
            lock (_mutationLock)
                return _version;
        }
    }

    internal long VersionUnsafe => _version;

    internal bool IsDirtyUnsafe => _version != _cleanVersion;

    public bool ContainsKey(TKey key)
    {
        lock (_mutationLock)
            return _items.ContainsKey(key);
    }

    public bool TryGetValue(TKey key, out T value)
    {
        lock (_mutationLock)
            return _items.TryGetValue(key, out value!);
    }

    public T this[TKey key]
    {
        get
        {
            if (TryGetValue(key, out var value))
                return value;
            throw new KeyNotFoundException($"No item with key '{key}' exists in the bag.");
        }
    }

    public T Upsert(T entity)
    {
        if (entity is null)
            throw new ArgumentNullException(nameof(entity));
        var key = _keySelector(entity);
        return SetCore(key, entity, validateKeyMatch: false);
    }

    public T Set(TKey key, T entity)
    {
        if (entity is null)
            throw new ArgumentNullException(nameof(entity));
        return SetCore(key, entity, validateKeyMatch: true);
    }

    public bool TryUpdate(TKey key, Func<T, T> updater, out T updated)
    {
        if (updater is null)
            throw new ArgumentNullException(nameof(updater));
        return TryUpdate(key, updater, static (u, before) => u(before), out updated);
    }

    public bool TryUpdate<TState>(TKey key, TState state, Func<TState, T, T> updater, out T updated)
    {
        if (updater is null)
            throw new ArgumentNullException(nameof(updater));

        while (true)
        {
            T existing;
            long beforeVersion;
            lock (_mutationLock)
            {
                _owner?.ThrowIfClosingOrClosedLocked();
                if (!_items.TryGetValue(key, out existing!))
                {
                    updated = null!;
                    return false;
                }
                beforeVersion = _version;
            }

            var next = updater(state, existing) ?? throw new InvalidOperationException("updater must not return null.");
            EnsureKeyMatches(key, next);

            Action? notify;
            lock (_mutationLock)
            {
                _owner?.ThrowIfClosingOrClosedLocked();
                if (
                    !_items.TryGetValue(key, out var current)
                    || !ReferenceEquals(current, existing)
                    || _version != beforeVersion
                )
                {
                    continue;
                }

                _items[key] = next;
                _version++;
                notify = PrepareMutationNotificationLocked(
                    new BagChange<TKey, T>(key, PlayerDataChangeKind.Upserted, existing, next)
                );
            }

            notify?.Invoke();
            updated = next;
            return true;
        }
    }

    public T Update(TKey key, Func<T, T> updater)
    {
        if (!TryUpdate(key, updater, out var updated))
            throw new KeyNotFoundException($"No item with key '{key}' exists in the bag.");
        return updated;
    }

    public T Update<TState>(TKey key, TState state, Func<TState, T, T> updater)
    {
        if (!TryUpdate(key, state, updater, out var updated))
            throw new KeyNotFoundException($"No item with key '{key}' exists in the bag.");
        return updated;
    }

    public T GetOrAdd(TKey key, Func<TKey, T> factory)
    {
        if (factory is null)
            throw new ArgumentNullException(nameof(factory));
        return GetOrAdd(key, factory, static (k, f) => f(k));
    }

    public T GetOrAdd<TState>(TKey key, TState state, Func<TKey, TState, T> factory)
    {
        if (factory is null)
            throw new ArgumentNullException(nameof(factory));

        while (true)
        {
            lock (_mutationLock)
            {
                _owner?.ThrowIfClosingOrClosedLocked();
                if (_items.TryGetValue(key, out var existing))
                    return existing;
            }

            var created = factory(key, state) ?? throw new InvalidOperationException("factory must not return null.");
            EnsureKeyMatches(key, created);

            Action? notify;
            lock (_mutationLock)
            {
                _owner?.ThrowIfClosingOrClosedLocked();
                if (_items.TryGetValue(key, out var current))
                    return current;

                _items[key] = created;
                _version++;
                notify = PrepareMutationNotificationLocked(
                    new BagChange<TKey, T>(key, PlayerDataChangeKind.Upserted, null, created)
                );
            }

            notify?.Invoke();
            return created;
        }
    }

    public bool Remove(TKey key)
    {
        Action? notify;
        lock (_mutationLock)
        {
            _owner?.ThrowIfClosingOrClosedLocked();
            if (!_items.TryRemove(key, out var previous))
                return false;

            _version++;
            notify = PrepareMutationNotificationLocked(
                new BagChange<TKey, T>(key, PlayerDataChangeKind.Removed, previous, null)
            );
        }

        notify?.Invoke();
        return true;
    }

    public void Clear()
    {
        Action? notify;
        lock (_mutationLock)
        {
            _owner?.ThrowIfClosingOrClosedLocked();
            if (_items.IsEmpty)
                return;

            _items.Clear();
            _version++;
            notify = PrepareMutationNotificationLocked(
                new BagChange<TKey, T>(default!, PlayerDataChangeKind.Cleared, null, null)
            );
        }

        notify?.Invoke();
    }

    internal EditSnapshot CaptureForEdit()
    {
        lock (_mutationLock)
        {
            var copy = new Dictionary<TKey, T>(_items);
            return new EditSnapshot(_version, copy);
        }
    }

    internal bool TryReplaceForEdit(long expected, object prepared, out Action? notify)
    {
        if (prepared is null)
            throw new ArgumentNullException(nameof(prepared));
        if (prepared is not IEnumerable<KeyValuePair<TKey, T>> entries)
        {
            throw new ArgumentException(
                $"Expected key-value entries for '{typeof(TKey).FullName}' and '{typeof(T).FullName}'.",
                nameof(prepared)
            );
        }

        var nextItems = new ConcurrentDictionary<TKey, T>();
        foreach (var pair in entries)
        {
            if (pair.Value is null)
                throw new InvalidOperationException("Bag entries must not contain null values.");
            EnsureKeyMatches(pair.Key, pair.Value);
            nextItems[pair.Key] = pair.Value;
        }

        lock (_mutationLock)
        {
            _owner?.ThrowIfClosingOrClosedLocked();
            if (_version != expected)
            {
                notify = null;
                return false;
            }

            var changes = ComputeEditChanges(_items, nextItems);
            _items = nextItems;
            _version++;
            notify = PrepareBatchMutationNotificationLocked(changes);
            return true;
        }
    }

    internal void ValidateLoadedItems(ConcurrentDictionary<TKey, T> items)
    {
        foreach (var pair in items)
        {
            if (pair.Value is null)
                throw new InvalidDataException($"Save collection contains a null entry for key '{pair.Key}'.");
            var entityKey = _keySelector(pair.Value);
            if (!EqualityComparer<TKey>.Default.Equals(pair.Key, entityKey))
            {
                throw new InvalidDataException(
                    $"Save collection entry key '{entityKey}' does not match dictionary key '{pair.Key}'."
                );
            }
        }
    }

    internal ConcurrentDictionary<TKey, T> CreateSnapshotCopyLocked() => new(_items);

    internal void ResetToDefault()
    {
        Clear();
    }

    internal void ApplyLoadedLocked(ConcurrentDictionary<TKey, T> items)
    {
        _items = items;
        _version++;
        _cleanVersion = _version;
        if (_pendingChanges is { } dropped)
        {
            dropped.Clear();
            _pendingChangesSpare ??= dropped;
            _pendingChanges = null;
        }
    }

    internal bool MarkCleanAtLocked(long version)
    {
        if (_version == version)
        {
            _cleanVersion = version;
            return true;
        }
        return false;
    }

    internal void MarkClean()
    {
        lock (_mutationLock)
            MarkCleanLocked();
    }

    internal void MarkCleanLocked()
    {
        _cleanVersion = _version;
        if (_pendingChanges is { } dropped)
        {
            dropped.Clear();
            _pendingChangesSpare ??= dropped;
            _pendingChanges = null;
        }
    }

    internal void FlushPendingNotifications()
    {
        List<BagChange<TKey, T>>? pending;
        lock (_mutationLock)
        {
            pending = _pendingChanges;
            if (pending is null)
                return;
            _pendingChanges = null;
        }

        foreach (var change in pending)
            Changed?.Invoke(change);

        pending.Clear();
        lock (_mutationLock)
            _pendingChangesSpare ??= pending;
    }

    private T SetCore(TKey key, T entity, bool validateKeyMatch)
    {
        if (validateKeyMatch)
            EnsureKeyMatches(key, entity);

        Action? notify;
        lock (_mutationLock)
        {
            _owner?.ThrowIfClosingOrClosedLocked();
            _items.TryGetValue(key, out var previous);
            _items[key] = entity;
            _version++;
            notify = PrepareMutationNotificationLocked(
                new BagChange<TKey, T>(key, PlayerDataChangeKind.Upserted, previous, entity)
            );
        }

        notify?.Invoke();
        return entity;
    }

    private void EnsureKeyMatches(TKey key, T entity)
    {
        var entityKey = _keySelector(entity);
        if (!EqualityComparer<TKey>.Default.Equals(key, entityKey))
            throw new InvalidOperationException($"Entity key '{entityKey}' does not match the provided key '{key}'.");
    }

    private Action? PrepareMutationNotificationLocked(BagChange<TKey, T> change)
    {
        Action? dirtyNotify = null;
        bool suppressed;
        if (_owner is not null)
        {
            suppressed = _owner.RecordMutationLocked(out dirtyNotify);
        }
        else if (_onMutated is not null)
        {
            var onMutated = _onMutated;
            return () =>
            {
                var isSuppressed = onMutated();
                if (isSuppressed)
                {
                    lock (_mutationLock)
                        RecordPendingChangeLocked(change);
                    return;
                }
                Changed?.Invoke(change);
            };
        }
        else
        {
            suppressed = false;
        }

        if (suppressed)
        {
            RecordPendingChangeLocked(change);
            return null;
        }

        if (dirtyNotify is null && Changed is null)
            return null;

        return () =>
        {
            dirtyNotify?.Invoke();
            Changed?.Invoke(change);
        };
    }

    private Action? PrepareBatchMutationNotificationLocked(List<BagChange<TKey, T>> changes)
    {
        Action? dirtyNotify = null;
        bool suppressed;
        if (_owner is not null)
        {
            suppressed = _owner.RecordMutationLocked(out dirtyNotify);
        }
        else if (_onMutated is not null)
        {
            var onMutated = _onMutated;
            return () =>
            {
                var isSuppressed = onMutated();
                if (isSuppressed)
                {
                    lock (_mutationLock)
                    {
                        for (var i = 0; i < changes.Count; i++)
                            RecordPendingChangeLocked(changes[i]);
                    }
                    return;
                }

                for (var i = 0; i < changes.Count; i++)
                    Changed?.Invoke(changes[i]);
            };
        }
        else
        {
            suppressed = false;
        }

        if (suppressed)
        {
            for (var i = 0; i < changes.Count; i++)
                RecordPendingChangeLocked(changes[i]);
            return null;
        }

        if (dirtyNotify is null && (Changed is null || changes.Count == 0))
            return null;

        return () =>
        {
            dirtyNotify?.Invoke();
            for (var i = 0; i < changes.Count; i++)
                Changed?.Invoke(changes[i]);
        };
    }

    private void RecordPendingChangeLocked(BagChange<TKey, T> change)
    {
        if (_pendingChanges is null)
        {
            _pendingChanges = _pendingChangesSpare ?? new List<BagChange<TKey, T>>();
            _pendingChangesSpare = null;
        }

        if (change.Kind == PlayerDataChangeKind.Upserted && _pendingChanges.Count > 0)
        {
            var lastIndex = _pendingChanges.Count - 1;
            var last = _pendingChanges[lastIndex];
            if (
                last.Kind == PlayerDataChangeKind.Upserted
                && EqualityComparer<TKey>.Default.Equals(last.Key, change.Key)
            )
            {
                _pendingChanges[lastIndex] = new BagChange<TKey, T>(
                    change.Key,
                    PlayerDataChangeKind.Upserted,
                    last.Previous,
                    change.Value
                );
                return;
            }
        }

        _pendingChanges.Add(change);
    }

    private static List<BagChange<TKey, T>> ComputeEditChanges(
        ConcurrentDictionary<TKey, T> previousItems,
        ConcurrentDictionary<TKey, T> nextItems
    )
    {
        var changes = new List<BagChange<TKey, T>>();
        if (!previousItems.IsEmpty && nextItems.IsEmpty)
        {
            changes.Add(new BagChange<TKey, T>(default!, PlayerDataChangeKind.Cleared, null, null));
            return changes;
        }

        foreach (var pair in previousItems)
        {
            if (!nextItems.ContainsKey(pair.Key))
                changes.Add(new BagChange<TKey, T>(pair.Key, PlayerDataChangeKind.Removed, pair.Value, null));
        }

        foreach (var pair in nextItems)
        {
            if (!previousItems.TryGetValue(pair.Key, out var previous))
            {
                changes.Add(new BagChange<TKey, T>(pair.Key, PlayerDataChangeKind.Upserted, null, pair.Value));
            }
            else if (!ReferenceEquals(previous, pair.Value))
            {
                changes.Add(new BagChange<TKey, T>(pair.Key, PlayerDataChangeKind.Upserted, previous, pair.Value));
            }
        }

        return changes;
    }
}
