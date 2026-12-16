using System;
using System.Collections.Generic;
using UnityKits.SaveData.Sessions;

namespace UnityKits.SaveData.Documents;

public sealed class DocStore<T> : IDoc<T>
    where T : class
{
    private readonly struct MutationDispatch
    {
        public readonly bool HasWork;
        public readonly bool NotifyDirty;
        public readonly bool InvokeOnMutated;
        public readonly Action<DocChange<T>>? ChangedHandlers;
        public readonly DocChange<T> Change;

        public MutationDispatch(
            bool notifyDirty,
            bool invokeOnMutated,
            Action<DocChange<T>>? changedHandlers,
            DocChange<T> change
        )
        {
            HasWork = notifyDirty || invokeOnMutated || changedHandlers is not null;
            NotifyDirty = notifyDirty;
            InvokeOnMutated = invokeOnMutated;
            ChangedHandlers = changedHandlers;
            Change = change;
        }
    }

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

    /// <summary>
    /// 現在の値参照を返す。返却されたインスタンスを直接書き換えてはならない。
    /// </summary>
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
        MutationDispatch dispatch;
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

                var wasDirty = _version != _cleanVersion;
                _current = after;
                _version++;
                if (!wasDirty)
                    _owner?.OnParticipantBecameDirtyLocked();
                dispatch = PrepareMutationDispatchLocked(new DocChange<T>(before, after));
                break;
            }
        }

        DispatchMutation(in dispatch);
        return after;
    }

    public T Replace(T value)
    {
        if (value is null)
            throw new ArgumentNullException(nameof(value));

        MutationDispatch dispatch;
        lock (_mutationLock)
        {
            _owner?.ThrowIfClosingOrClosedLocked();
            var wasDirty = _version != _cleanVersion;
            var before = _current;
            _current = value;
            _version++;
            if (!wasDirty)
                _owner?.OnParticipantBecameDirtyLocked();
            dispatch = PrepareMutationDispatchLocked(new DocChange<T>(before, value));
        }

        DispatchMutation(in dispatch);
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

        MutationDispatch dispatch;
        lock (_mutationLock)
        {
            _owner?.ThrowIfClosingOrClosedLocked();
            if (_version != expected)
            {
                notify = null;
                return false;
            }

            var wasDirty = _version != _cleanVersion;
            var before = _current;
            _current = typed;
            _version++;
            if (!wasDirty)
                _owner?.OnParticipantBecameDirtyLocked();
            dispatch = PrepareMutationDispatchLocked(new DocChange<T>(before, typed));
        }

        notify = dispatch.HasWork ? () => DispatchMutation(in dispatch) : null;
        return true;
    }

    internal T CreateInitialValue() =>
        _initialValueFactory() ?? throw new InvalidOperationException("initialValueFactory must not return null.");

    internal void ApplyResetLocked(
        T initial,
        bool suppressed,
        out DocChange<T> change,
        out Action<DocChange<T>>? handlers
    )
    {
        var wasDirty = _version != _cleanVersion;
        var before = _current;
        _current = initial;
        _version++;
        if (!wasDirty)
            _owner?.OnParticipantBecameDirtyLocked();

        change = new DocChange<T>(before, initial);
        if (suppressed)
        {
            RecordPendingChangeLocked(change);
            handlers = null;
            return;
        }

        handlers = Changed;
    }

    internal void ApplyLoadedLocked(T value)
    {
        var wasDirty = _version != _cleanVersion;
        _current = value;
        _version++;
        _cleanVersion = _version;
        _pendingChange = null;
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

    internal void MarkCleanLocked()
    {
        var wasDirty = _version != _cleanVersion;
        _cleanVersion = _version;
        _pendingChange = null;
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
        DocChange<T>? pending;
        Action<DocChange<T>>? handlers;
        lock (_mutationLock)
        {
            pending = _pendingChange;
            if (pending is null)
                return;
            _pendingChange = null;
            handlers = Changed;
        }

        SaveSession.InvokeSubscribers(handlers, pending.Value, ref exceptions);
    }

    private MutationDispatch PrepareMutationDispatchLocked(DocChange<T> change)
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

    private void RecordPendingChangeLocked(DocChange<T> change)
    {
        if (_pendingChange is { } existing)
            _pendingChange = new DocChange<T>(existing.Previous, change.Current);
        else
            _pendingChange = change;
    }
}
