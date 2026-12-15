using System;
using System.Collections.Generic;
using System.Threading;
using UnityKits.SaveData.Sessions;
#if UNITY_EDITOR
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
#endif

namespace UnityKits.SaveData.Unity;

public readonly struct LiveSessionEntry
{
    public long Id { get; }
    public string Name { get; }
    public ISaveSession Session { get; }

    public LiveSessionEntry(string name, ISaveSession session)
        : this(0, name, session) { }

    public LiveSessionEntry(long id, string name, ISaveSession session)
    {
        Id = id;
        Name = name;
        Session = session;
    }
}

public static partial class LiveSessionRegistry
{
#if UNITY_EDITOR
    private static readonly object _gate = new();
    private static readonly List<Registration> _registrations = new();
    private static long _nextId;

    public static event Action? Changed;
#else
    public static event Action? Changed
    {
        add { }
        remove { }
    }
#endif

    public static IDisposable Register(string name, ISaveSession session)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Name must be a non-empty, non-whitespace string.", nameof(name));
        if (session is null)
            throw new ArgumentNullException(nameof(session));

#if UNITY_EDITOR
        long id = Interlocked.Increment(ref _nextId);
        var registration = new Registration(id, name, session);
        lock (_gate)
        {
            _registrations.Add(registration);
        }
        Changed?.Invoke();
        return registration;
#else
        return NoOpToken.Instance;
#endif
    }

    public static IReadOnlyList<LiveSessionEntry> Entries
    {
        get
        {
#if UNITY_EDITOR
            lock (_gate)
            {
                var snapshot = new LiveSessionEntry[_registrations.Count];
                for (int i = 0; i < snapshot.Length; i++)
                    snapshot[i] = new LiveSessionEntry(
                        _registrations[i].Id,
                        _registrations[i].Name,
                        _registrations[i].Session
                    );
                return snapshot;
            }
#else
            return Array.Empty<LiveSessionEntry>();
#endif
        }
    }

#if UNITY_EDITOR
    internal static void ClearForTests() => Clear();

    [OnExitingPlayMode]
    private static void OnExitingPlayMode()
    {
        Clear();
    }

    [OnCodeUnloading]
    private static void OnCodeUnloading()
    {
        lock (_gate)
        {
            _registrations.Clear();
        }

        Changed = null;
    }

    private static void Clear()
    {
        bool removedAny;
        lock (_gate)
        {
            removedAny = _registrations.Count > 0;
            _registrations.Clear();
        }
        if (removedAny)
            Changed?.Invoke();
    }

    private sealed class Registration : IDisposable
    {
        public readonly long Id;
        public readonly string Name;
        public readonly ISaveSession Session;

        public Registration(long id, string name, ISaveSession session)
        {
            Id = id;
            Name = name;
            Session = session;
        }

        public void Dispose()
        {
            bool removed;
            lock (_gate)
            {
                removed = _registrations.Remove(this);
            }
            if (removed)
                Changed?.Invoke();
        }
    }
#else
    private sealed class NoOpToken : IDisposable
    {
        public static readonly NoOpToken Instance = new();

        private NoOpToken() { }

        public void Dispose() { }
    }
#endif
}
