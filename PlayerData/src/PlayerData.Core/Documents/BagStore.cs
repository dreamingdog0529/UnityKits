using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using R3;
using UnityKits.PlayerData.Sessions;

namespace UnityKits.PlayerData.Documents;

[SuppressMessage("Design", "CA1001", Justification = "Changed の Subject はストア自体と同じ寿命で、ストアに破棄の契約を持たせない設計のため")]
public sealed class BagStore<TKey, T> : IBag<TKey, T>
    where TKey : notnull
    where T : class
{
    private readonly Func<T, TKey> _keySelector;

    private readonly Func<bool>? _onMutated;
    private readonly object _pendingGate = new();

    // _items は readonly にしない。ReplaceFromLoad がデシリアライズしたディクショナリをまるごと入れ替えるためで、読み取り側には古いものか新しいものが丸ごと見え、空や半分だけ入った途中経過は見えない
    private ConcurrentDictionary<TKey, T> _items = new();
    private long _version;
    private long _cleanVersion;
    private List<BagChange<TKey, T>>? _pendingChanges;

    private List<BagChange<TKey, T>>? _pendingChangesSpare;

    public BagStore(Func<T, TKey> keySelector, Func<bool>? onMutated = null)
    {
        _keySelector = keySelector ?? throw new ArgumentNullException(nameof(keySelector));
        _onMutated = onMutated;
        _version = 0;
        _cleanVersion = 0;
    }

    public int Count => _items.Count;

    public IReadOnlyDictionary<TKey, T> Snapshot => _items;

    public IEnumerator<T> GetEnumerator()
    {
        // 列挙中の書き込みで壊れないよう、列挙子は取得時点の値の写しを回す。生きている辞書の列挙は使わない
        var snapshot = new List<T>(_items.Values);
        return snapshot.GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    internal ConcurrentDictionary<TKey, T> SnapshotItems => _items;

    private readonly Subject<BagChange<TKey, T>> _changed = new();

    public Observable<BagChange<TKey, T>> Changed => _changed;

    internal bool IsDirty
    {
        get
        {
            var version = Volatile.Read(ref _version);
            return version != Volatile.Read(ref _cleanVersion);
        }
    }

    internal long Version => Volatile.Read(ref _version);

    public bool ContainsKey(TKey key) => _items.ContainsKey(key);

    public bool TryGetValue(TKey key, out T value) => _items.TryGetValue(key, out value!);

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

        if (!_items.ContainsKey(key))
        {
            updated = null!;
            return false;
        }

        T result;
        _capturedPrevious = null;
        try
        {
            result = _items.AddOrUpdate(
                key,
                addValueFactory: static (_, _) => throw KeyMissingSignal.Instance,
                updateValueFactory: static (k, existing, ctx) =>
                {
                    var next = ctx.Updater(ctx.State, existing) ?? throw new InvalidOperationException("updater must not return null.");
                    ctx.Self.EnsureKeyMatches(k, next);
                    _capturedPrevious = existing;
                    return next;
                },
                new UpdateContext<TState>(state, updater, this)
            );
        }
        catch (KeyMissingSignal)
        {
            _capturedPrevious = null;
            updated = null!;
            return false;
        }

        updated = result;
        var previous = _capturedPrevious;
        _capturedPrevious = null;
        BumpAndNotify(key, PlayerDataChangeKind.Upserted, previous, updated);
        return true;
    }

    private readonly struct UpdateContext<TState>
    {
        public UpdateContext(TState state, Func<TState, T, T> updater, BagStore<TKey, T> self)
        {
            State = state;
            Updater = updater;
            Self = self;
        }

        public TState State { get; }
        public Func<TState, T, T> Updater { get; }
        public BagStore<TKey, T> Self { get; }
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
            if (_items.TryGetValue(key, out var existing))
                return existing;

            var created = factory(key, state) ?? throw new InvalidOperationException("factory must not return null.");
            EnsureKeyMatches(key, created);

            if (_items.TryAdd(key, created))
            {
                BumpAndNotify(key, PlayerDataChangeKind.Upserted, null, created);
                return created;
            }
        }
    }

    public bool Remove(TKey key)
    {
        if (!_items.TryRemove(key, out var previous))
            return false;
        BumpAndNotify(key, PlayerDataChangeKind.Removed, previous, null);
        return true;
    }

    public void Clear()
    {
        if (_items.IsEmpty)
            return;
        _items.Clear();

        Interlocked.Increment(ref _version);
        var suppressed = _onMutated?.Invoke() ?? false;
        RaiseChanged(new BagChange<TKey, T>(default!, PlayerDataChangeKind.Cleared, null, null), suppressed);
    }

    internal void ReplaceFromLoad(ConcurrentDictionary<TKey, T> items)
    {
        if (items is null)
            throw new ArgumentNullException(nameof(items));
        Volatile.Write(ref _items, items);

        var v = Volatile.Read(ref _version);
        Volatile.Write(ref _cleanVersion, v);
        lock (_pendingGate)
        {
            if (_pendingChanges is { } dropped)
            {
                dropped.Clear();
                _pendingChangesSpare ??= dropped;
                _pendingChanges = null;
            }
        }
    }

    internal void MarkCleanAt(long version)
    {
        if (Volatile.Read(ref _version) == version)
            Volatile.Write(ref _cleanVersion, version);
    }

    internal void MarkClean()
    {
        Volatile.Write(ref _cleanVersion, Volatile.Read(ref _version));
    }

    internal void FlushPendingNotifications()
    {
        if (Volatile.Read(ref _pendingChanges) is null)
            return;

        List<BagChange<TKey, T>>? pending;
        lock (_pendingGate)
        {
            pending = _pendingChanges;
            _pendingChanges = null;
        }

        if (pending is null)
            return;
        foreach (var change in pending)
            _changed.OnNext(change);

        pending.Clear();
        lock (_pendingGate)
            _pendingChangesSpare ??= pending;
    }

    [ThreadStatic]
    private static T? _capturedPrevious;

    private T SetCore(TKey key, T entity, bool validateKeyMatch)
    {
        if (validateKeyMatch)
            EnsureKeyMatches(key, entity);

        _capturedPrevious = null;
        _items.AddOrUpdate(
            key,
            addValueFactory: static (_, e) => e,
            updateValueFactory: static (_, existing, e) =>
            {
                _capturedPrevious = existing;
                return e;
            },
            entity
        );

        var previous = _capturedPrevious;
        _capturedPrevious = null;

        BumpAndNotify(key, PlayerDataChangeKind.Upserted, previous, entity);
        return entity;
    }

    private void EnsureKeyMatches(TKey key, T entity)
    {
        var entityKey = _keySelector(entity);
        if (!EqualityComparer<TKey>.Default.Equals(key, entityKey))
            throw new InvalidOperationException($"Entity key '{entityKey}' does not match the provided key '{key}'.");
    }

    private void BumpAndNotify(TKey key, PlayerDataChangeKind kind, T? previous, T? value)
    {
        Interlocked.Increment(ref _version);
        var suppressed = _onMutated?.Invoke() ?? false;
        RaiseChanged(new BagChange<TKey, T>(key, kind, previous, value), suppressed);
    }

    private void RaiseChanged(BagChange<TKey, T> change, bool suppressed)
    {
        if (suppressed)
        {
            lock (_pendingGate)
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
                    if (last.Kind == PlayerDataChangeKind.Upserted && EqualityComparer<TKey>.Default.Equals(last.Key, change.Key))
                    {
                        _pendingChanges[lastIndex] = new BagChange<TKey, T>(change.Key, PlayerDataChangeKind.Upserted, last.Previous, change.Value);
                        return;
                    }
                }

                _pendingChanges.Add(change);
            }
            return;
        }

        _changed.OnNext(change);
    }

    private sealed class KeyMissingSignal : Exception
    {
        public static readonly KeyMissingSignal Instance = new();

        private KeyMissingSignal() { }
    }
}
