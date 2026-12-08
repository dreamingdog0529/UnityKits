using System;
using System.Threading;

namespace UnityKits.SaveData.Documents;

public sealed class DocStore<T> : IDoc<T>
    where T : class
{
    private readonly Func<T> _initialValueFactory;
    private readonly Func<bool>? _onMutated;
    private readonly object _pendingGate = new();
    private T _current;
    private long _version;
    private long _cleanVersion;
    private DocChange<T>? _pendingChange;

    public DocStore(Func<T> initialValueFactory, Func<bool>? onMutated = null)
    {
        _initialValueFactory = initialValueFactory ?? throw new ArgumentNullException(nameof(initialValueFactory));
        _current = _initialValueFactory()
            ?? throw new InvalidOperationException("initialValueFactory must not return null.");
        _onMutated = onMutated;
        _version = 0;
        _cleanVersion = 0;
    }

    public T Value => Volatile.Read(ref _current)!;

    public event Action<DocChange<T>>? Changed;

    internal bool IsDirty
    {
        get
        {
            var version = Volatile.Read(ref _version);
            return version != Volatile.Read(ref _cleanVersion);
        }
    }

    internal long Version => Volatile.Read(ref _version);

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

        T before,
            after;
        do
        {
            before = Volatile.Read(ref _current)!;
            after = updater(state, before) ?? throw new InvalidOperationException("updater must not return null.");
        } while (Interlocked.CompareExchange(ref _current, after, before) != before);

        Interlocked.Increment(ref _version);
        var suppressed = _onMutated?.Invoke() ?? false;
        RaiseChanged(new DocChange<T>(before, after), suppressed);
        return after;
    }

    public T Replace(T value)
    {
        if (value is null)
            throw new ArgumentNullException(nameof(value));

        var before = Interlocked.Exchange(ref _current, value)!;
        Interlocked.Increment(ref _version);
        var suppressed = _onMutated?.Invoke() ?? false;
        RaiseChanged(new DocChange<T>(before, value), suppressed);
        return value;
    }

    internal void ResetToDefault()
    {
        var initial = _initialValueFactory()
            ?? throw new InvalidOperationException("initialValueFactory must not return null.");
        Replace(initial);
    }

    internal void ReplaceFromLoad(T value)
    {
        if (value is null)
            throw new ArgumentNullException(nameof(value));
        Volatile.Write(ref _current, value);
        var v = Interlocked.Increment(ref _version);
        Volatile.Write(ref _cleanVersion, v);
        lock (_pendingGate)
            _pendingChange = null;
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
        DocChange<T>? pending;
        lock (_pendingGate)
        {
            pending = _pendingChange;
            if (pending is null)
                return;
            _pendingChange = null;
        }
        Changed?.Invoke(pending.Value);
    }

    private void RaiseChanged(DocChange<T> change, bool suppressed)
    {
        if (suppressed)
        {
            lock (_pendingGate)
            {
                if (_pendingChange is { } existing)
                    _pendingChange = new DocChange<T>(existing.Previous, change.Current);
                else
                    _pendingChange = change;
            }
            return;
        }

        Changed?.Invoke(change);
    }
}
