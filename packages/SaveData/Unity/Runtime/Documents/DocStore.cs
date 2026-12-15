using System;
using UnityKits.SaveData.Sessions;

namespace UnityKits.SaveData.Documents;

public sealed class DocStore<T> : IDoc<T>
    where T : class
{
    private readonly Func<T> _initialValueFactory;
    private readonly Func<bool>? _onMutated;
    private readonly SaveSession? _owner;
    private readonly object _mutationLock;
    private T _current;
    private long _version;
    private long _cleanVersion;
    private DocChange<T>? _pendingChange;

    public DocStore(Func<T> initialValueFactory, Func<bool>? onMutated = null)
        : this(initialValueFactory, onMutated, owner: null, mutationLock: new object()) { }

    internal DocStore(Func<T> initialValueFactory, SaveSession owner, object mutationLock)
        : this(initialValueFactory, onMutated: null, owner, mutationLock) { }

    private DocStore(Func<T> initialValueFactory, Func<bool>? onMutated, SaveSession? owner, object mutationLock)
    {
        _initialValueFactory = initialValueFactory ?? throw new ArgumentNullException(nameof(initialValueFactory));
        _current = _initialValueFactory()
            ?? throw new InvalidOperationException("initialValueFactory must not return null.");
        _onMutated = onMutated;
        _owner = owner;
        _mutationLock = mutationLock ?? throw new ArgumentNullException(nameof(mutationLock));
        _version = 0;
        _cleanVersion = 0;
    }

    public T Value
    {
        get
        {
            lock (_mutationLock)
                return _current;
        }
    }

    public event Action<DocChange<T>>? Changed;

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

    internal T ValueUnsafe => _current;

    internal long VersionUnsafe => _version;

    internal bool IsDirtyUnsafe => _version != _cleanVersion;

    public T Update(Func<T, T> updater)
    {
        if (updater is null)
            throw new ArgumentNullException(nameof(updater));
        return Update(updater, static (u, before) => u(before));
    }

    public T Update<TState>(TState state, Func<TState, T, T> updater)
    {
        if (updater is null)
            throw new ArgumentNullException(nameof(updater));

        T before;
        T after;
        long beforeVersion;
        Action? notify;
        while (true)
        {
            lock (_mutationLock)
            {
                _owner?.ThrowIfClosingOrClosedLocked();
                before = _current;
                beforeVersion = _version;
            }

            after = updater(state, before) ?? throw new InvalidOperationException("updater must not return null.");

            lock (_mutationLock)
            {
                _owner?.ThrowIfClosingOrClosedLocked();
                if (!ReferenceEquals(_current, before) || _version != beforeVersion)
                    continue;

                _current = after;
                _version++;
                notify = PrepareMutationNotificationLocked(new DocChange<T>(before, after));
                break;
            }
        }

        notify?.Invoke();
        return after;
    }

    public T Replace(T value)
    {
        if (value is null)
            throw new ArgumentNullException(nameof(value));

        Action? notify;
        lock (_mutationLock)
        {
            _owner?.ThrowIfClosingOrClosedLocked();
            var before = _current;
            _current = value;
            _version++;
            notify = PrepareMutationNotificationLocked(new DocChange<T>(before, value));
        }

        notify?.Invoke();
        return value;
    }

    internal EditSnapshot CaptureForEdit()
    {
        lock (_mutationLock)
            return new EditSnapshot(_version, _current);
    }

    internal bool TryReplaceForEdit(long expected, object prepared, out Action? notify)
    {
        if (prepared is null)
            throw new ArgumentNullException(nameof(prepared));
        if (prepared is not T typed)
            throw new ArgumentException($"Expected value of type '{typeof(T).FullName}'.", nameof(prepared));

        lock (_mutationLock)
        {
            _owner?.ThrowIfClosingOrClosedLocked();
            if (_version != expected)
            {
                notify = null;
                return false;
            }

            var before = _current;
            _current = typed;
            _version++;
            notify = PrepareMutationNotificationLocked(new DocChange<T>(before, typed));
            return true;
        }
    }

    internal T CreateInitialValue() =>
        _initialValueFactory() ?? throw new InvalidOperationException("initialValueFactory must not return null.");

    internal void ResetToDefault()
    {
        var initial = CreateInitialValue();
        Replace(initial);
    }

    internal void ApplyLoadedLocked(T value)
    {
        _current = value;
        _version++;
        _cleanVersion = _version;
        _pendingChange = null;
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

    internal void MarkCleanLocked()
    {
        _cleanVersion = _version;
        _pendingChange = null;
    }

    internal void FlushPendingNotifications()
    {
        DocChange<T>? pending;
        lock (_mutationLock)
        {
            pending = _pendingChange;
            if (pending is null)
                return;
            _pendingChange = null;
        }
        Changed?.Invoke(pending.Value);
    }

    private Action? PrepareMutationNotificationLocked(DocChange<T> change)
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

    private void RecordPendingChangeLocked(DocChange<T> change)
    {
        if (_pendingChange is { } existing)
            _pendingChange = new DocChange<T>(existing.Previous, change.Current);
        else
            _pendingChange = change;
    }
}
