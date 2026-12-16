using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using UnityKits.SaveData.Sessions;

namespace UnityKits.SaveData.Documents;

public sealed class BagStore<TKey, T> : IBag<TKey, T>
    where TKey : notnull
    where T : class
{
    private readonly struct MutationDispatch
    {
        public readonly bool HasWork;
        public readonly bool NotifyDirty;
        public readonly bool InvokeOnMutated;
        public readonly Action<BagChange<TKey, T>>? ChangedHandlers;
        public readonly BagChange<TKey, T> Change;

        public MutationDispatch(
            bool notifyDirty,
            bool invokeOnMutated,
            Action<BagChange<TKey, T>>? changedHandlers,
            BagChange<TKey, T> change
        )
        {
            HasWork = notifyDirty || invokeOnMutated || changedHandlers is not null;
            NotifyDirty = notifyDirty;
            InvokeOnMutated = invokeOnMutated;
            ChangedHandlers = changedHandlers;
            Change = change;
        }
    }

    private readonly Func<T, TKey> _keySelector;
    private readonly Func<bool>? _onMutated;
    private readonly SaveSession? _owner;
    private readonly object _mutationLock;

    private ConcurrentDictionary<TKey, T> _items = new();
    private ReadOnlyDictionary<TKey, T>? _cachedSnapshot;
    private long _cachedSnapshotVersion = -1;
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

    /// <summary>
    /// 呼び出し時点の内容を固定した読み取り専用スナップショットを返す。後続の更新で内容は変化しない。
    /// 要素インスタンス自体の直接書き換えは禁止される。
    /// </summary>
    public IReadOnlyDictionary<TKey, T> Snapshot
    {
        get
        {
            lock (_mutationLock)
            {
                if (_cachedSnapshot is not null && _cachedSnapshotVersion == _version)
                    return _cachedSnapshot;

                var copy = new Dictionary<TKey, T>(_items);
                _cachedSnapshot = new ReadOnlyDictionary<TKey, T>(copy);
                _cachedSnapshotVersion = _version;
                return _cachedSnapshot;
            }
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

            MutationDispatch dispatch;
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

                var wasDirty = _version != _cleanVersion;
                _items[key] = next;
                _version++;
                if (!wasDirty)
                    _owner?.OnParticipantBecameDirtyLocked();
                dispatch = PrepareMutationDispatchLocked(
                    new BagChange<TKey, T>(key, PlayerDataChangeKind.Upserted, existing, next)
                );
            }

            DispatchMutation(in dispatch);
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
            ConcurrentDictionary<TKey, T> beforeItems;
            long beforeVersion;
            lock (_mutationLock)
            {
                _owner?.ThrowIfClosingOrClosedLocked();
                if (_items.TryGetValue(key, out var existing))
                    return existing;
                beforeItems = _items;
                beforeVersion = _version;
            }

            var created = factory(key, state) ?? throw new InvalidOperationException("factory must not return null.");
            EnsureKeyMatches(key, created);

            MutationDispatch dispatch;
            lock (_mutationLock)
            {
                _owner?.ThrowIfClosingOrClosedLocked();
                if (_items.TryGetValue(key, out var current))
                    return current;
                if (!ReferenceEquals(_items, beforeItems) || _version != beforeVersion)
                    continue;

                var wasDirty = _version != _cleanVersion;
                _items[key] = created;
                _version++;
                if (!wasDirty)
                    _owner?.OnParticipantBecameDirtyLocked();
                dispatch = PrepareMutationDispatchLocked(
                    new BagChange<TKey, T>(key, PlayerDataChangeKind.Upserted, null, created)
                );
            }

            DispatchMutation(in dispatch);
            return created;
        }
    }

    public bool Remove(TKey key)
    {
        MutationDispatch dispatch;
        lock (_mutationLock)
        {
            _owner?.ThrowIfClosingOrClosedLocked();
            if (!_items.TryRemove(key, out var previous))
                return false;

            var wasDirty = _version != _cleanVersion;
            _version++;
            if (!wasDirty)
                _owner?.OnParticipantBecameDirtyLocked();
            dispatch = PrepareMutationDispatchLocked(
                new BagChange<TKey, T>(key, PlayerDataChangeKind.Removed, previous, null)
            );
        }

        DispatchMutation(in dispatch);
        return true;
    }

    public void Clear()
    {
        MutationDispatch dispatch;
        lock (_mutationLock)
        {
            _owner?.ThrowIfClosingOrClosedLocked();
            if (_items.IsEmpty)
                return;

            var wasDirty = _version != _cleanVersion;
            _items.Clear();
            _version++;
            if (!wasDirty)
                _owner?.OnParticipantBecameDirtyLocked();
            dispatch = PrepareMutationDispatchLocked(
                new BagChange<TKey, T>(default!, PlayerDataChangeKind.Cleared, null, null)
            );
        }

        DispatchMutation(in dispatch);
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

            var wasDirty = _version != _cleanVersion;
            var changes = ComputeEditChanges(_items, nextItems);
            _items = nextItems;
            _version++;
            if (!wasDirty)
                _owner?.OnParticipantBecameDirtyLocked();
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

    internal void ApplyResetLocked(
        ConcurrentDictionary<TKey, T> emptyItems,
        bool suppressed,
        out bool hasChange,
        out Action<BagChange<TKey, T>>? handlers
    )
    {
        if (_items.IsEmpty)
        {
            hasChange = false;
            handlers = null;
            return;
        }

        var wasDirty = _version != _cleanVersion;
        _items = emptyItems;
        _version++;
        if (!wasDirty)
            _owner?.OnParticipantBecameDirtyLocked();

        var change = new BagChange<TKey, T>(default!, PlayerDataChangeKind.Cleared, null, null);
        if (suppressed)
        {
            RecordPendingChangeLocked(change);
            hasChange = false;
            handlers = null;
            return;
        }

        hasChange = true;
        handlers = Changed;
    }

    internal void ApplyLoadedLocked(ConcurrentDictionary<TKey, T> items)
    {
        var wasDirty = _version != _cleanVersion;
        _items = items;
        _version++;
        _cleanVersion = _version;
        if (_pendingChanges is { } dropped)
        {
            dropped.Clear();
            _pendingChangesSpare ??= dropped;
            _pendingChanges = null;
        }
        if (wasDirty)
            _owner?.OnParticipantBecameCleanLocked();
    }

    internal bool MarkCleanAtLocked(long version)
    {
        if (_version == version)
        {
            var wasDirty = _version != _cleanVersion;
            _cleanVersion = version;
            if (wasDirty)
                _owner?.OnParticipantBecameCleanLocked();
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
        var wasDirty = _version != _cleanVersion;
        _cleanVersion = _version;
        if (_pendingChanges is { } dropped)
        {
            dropped.Clear();
            _pendingChangesSpare ??= dropped;
            _pendingChanges = null;
        }
        if (wasDirty)
            _owner?.OnParticipantBecameCleanLocked();
    }

    internal void FlushPendingNotifications()
    {
        List<Exception>? exceptions = null;
        FlushPendingNotifications(ref exceptions);
        SaveSession.RethrowIfAny(exceptions);
    }

    internal void FlushPendingNotifications(ref List<Exception>? exceptions)
    {
        List<BagChange<TKey, T>>? pending;
        lock (_mutationLock)
        {
            pending = _pendingChanges;
            if (pending is null)
                return;
            _pendingChanges = null;
        }

        try
        {
            for (var i = 0; i < pending.Count; i++)
                SaveSession.InvokeSubscribers(Changed, pending[i], ref exceptions);
        }
        finally
        {
            pending.Clear();
            lock (_mutationLock)
                _pendingChangesSpare ??= pending;
        }
    }

    private T SetCore(TKey key, T entity, bool validateKeyMatch)
    {
        if (validateKeyMatch)
            EnsureKeyMatches(key, entity);

        MutationDispatch dispatch;
        lock (_mutationLock)
        {
            _owner?.ThrowIfClosingOrClosedLocked();
            var wasDirty = _version != _cleanVersion;
            _items.TryGetValue(key, out var previous);
            _items[key] = entity;
            _version++;
            if (!wasDirty)
                _owner?.OnParticipantBecameDirtyLocked();
            dispatch = PrepareMutationDispatchLocked(
                new BagChange<TKey, T>(key, PlayerDataChangeKind.Upserted, previous, entity)
            );
        }

        DispatchMutation(in dispatch);
        return entity;
    }

    private void EnsureKeyMatches(TKey key, T entity)
    {
        var entityKey = _keySelector(entity);
        if (!EqualityComparer<TKey>.Default.Equals(key, entityKey))
            throw new InvalidOperationException($"Entity key '{entityKey}' does not match the provided key '{key}'.");
    }

    private MutationDispatch PrepareMutationDispatchLocked(BagChange<TKey, T> change)
    {
        if (_owner is not null)
        {
            if (_owner.IsSuppressedLocked)
            {
                RecordPendingChangeLocked(change);
                return default;
            }

            return new MutationDispatch(
                notifyDirty: _owner.NeedsDirtyNotificationLocked(),
                invokeOnMutated: false,
                Changed,
                change
            );
        }

        if (_onMutated is not null)
            return new MutationDispatch(notifyDirty: false, invokeOnMutated: true, Changed, change);

        return new MutationDispatch(notifyDirty: false, invokeOnMutated: false, Changed, change);
    }

    private void DispatchMutation(in MutationDispatch dispatch)
    {
        if (!dispatch.HasWork)
            return;

        if (dispatch.InvokeOnMutated)
        {
            var isSuppressed = _onMutated!();
            if (isSuppressed)
            {
                lock (_mutationLock)
                    RecordPendingChangeLocked(dispatch.Change);
                return;
            }

            List<Exception>? standaloneExceptions = null;
            SaveSession.InvokeSubscribers(Changed, dispatch.Change, ref standaloneExceptions);
            SaveSession.RethrowIfAny(standaloneExceptions);
            return;
        }

        List<Exception>? exceptions = null;
        if (dispatch.NotifyDirty)
            _owner!.FlushDirtyNotifications(ref exceptions);
        SaveSession.InvokeSubscribers(dispatch.ChangedHandlers, dispatch.Change, ref exceptions);
        SaveSession.RethrowIfAny(exceptions);
    }

    private Action? PrepareBatchMutationNotificationLocked(List<BagChange<TKey, T>> changes)
    {
        if (_owner is not null)
        {
            if (_owner.IsSuppressedLocked)
            {
                for (var i = 0; i < changes.Count; i++)
                    RecordPendingChangeLocked(changes[i]);
                return null;
            }

            var notifyDirty = _owner.NeedsDirtyNotificationLocked();
            var changedHandlers = changes.Count > 0 ? Changed : null;
            if (!notifyDirty && changedHandlers is null)
                return null;

            return () =>
            {
                List<Exception>? exceptions = null;
                if (notifyDirty)
                    _owner.FlushDirtyNotifications(ref exceptions);
                for (var i = 0; i < changes.Count; i++)
                    SaveSession.InvokeSubscribers(changedHandlers, changes[i], ref exceptions);
                SaveSession.RethrowIfAny(exceptions);
            };
        }

        if (_onMutated is not null)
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

                List<Exception>? exceptions = null;
                for (var i = 0; i < changes.Count; i++)
                    SaveSession.InvokeSubscribers(Changed, changes[i], ref exceptions);
                SaveSession.RethrowIfAny(exceptions);
            };
        }

        var handlers = changes.Count > 0 ? Changed : null;
        if (handlers is null)
            return null;

        return () =>
        {
            List<Exception>? exceptions = null;
            for (var i = 0; i < changes.Count; i++)
                SaveSession.InvokeSubscribers(handlers, changes[i], ref exceptions);
            SaveSession.RethrowIfAny(exceptions);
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
