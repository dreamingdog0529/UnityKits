using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.Debug.Signals;
using UnityKits.SaveData.Sessions;

namespace UnityKits.SaveData.Debug;

public static class SaveDataDebugExtensions
{
    public static IDisposable BindDebug(
        this ISaveSession session,
        SignalHost host,
        string sectionName = "savedata",
        string controlPrefix = "savedata"
    )
    {
        if (session is null)
            throw new ArgumentNullException(nameof(session));
        if (host is null)
            throw new ArgumentNullException(nameof(host));
        if (string.IsNullOrWhiteSpace(sectionName))
            throw new ArgumentException("Section name must not be empty or whitespace.", nameof(sectionName));
        if (string.IsNullOrWhiteSpace(controlPrefix))
            throw new ArgumentException("Control prefix must not be empty or whitespace.", nameof(controlPrefix));

        var section = new SaveDataDebugSection(session, sectionName);
        var actionGate = new AsyncActionGate();
        var controls = new List<ISignalNode>
        {
            SignalNode.Button(
                $"{controlPrefix}.commit",
                () => actionGate.Run(() => session.CommitAsync()),
                label: "Commit",
                isEnabled: () => session.IsDirty && !actionGate.IsRunning
            ),
            SignalNode.Button(
                $"{controlPrefix}.reload",
                () => actionGate.Run(async () => await session.LoadAsync().ConfigureAwait(false)),
                label: "Reload",
                isEnabled: () => !actionGate.IsRunning
            ),
            SignalNode.Button(
                $"{controlPrefix}.resetToDefaults",
                () => session.ResetToDefaults(),
                label: "Reset To Defaults"
            ),
        };

        var registration = host.Register(section, controls);
        return new CompositeSubscription(section, registration);
    }

    private sealed class AsyncActionGate
    {
        private int _running;

        public bool IsRunning => Volatile.Read(ref _running) != 0;

        public void Run(Func<ValueTask> action)
        {
            if (Interlocked.CompareExchange(ref _running, 1, 0) != 0)
                return;

            _ = ExecuteAsync(action);
        }

        private async Task ExecuteAsync(Func<ValueTask> action)
        {
            try
            {
                await action().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Trace.TraceError($"[SaveDataDebug] {ex}");
            }
            finally
            {
                Interlocked.Exchange(ref _running, 0);
            }
        }
    }

    private sealed class SaveDataDebugSection : ISignalSection, IDisposable
    {
        private readonly ISaveSession _session;
        private int _loadCount;
        private int _commitCount;
        private int _disposed;

        public SaveDataDebugSection(ISaveSession session, string name)
        {
            _session = session;
            Name = name;
            _session.Loaded += OnLoaded;
            _session.Committed += OnCommitted;
        }

        public string Name { get; }

        public JsonElement CaptureSnapshot()
        {
            return JsonSerializer.SerializeToElement(
                new
                {
                    isLoaded = _session.IsLoaded,
                    isDirty = _session.IsDirty,
                    lastLoadedFormatVersion = _session.LastLoadedFormatVersion,
                    loadCount = Volatile.Read(ref _loadCount),
                    commitCount = Volatile.Read(ref _commitCount),
                    documentKeys = _session.DocumentKeys,
                    dirtyDocumentKeys = _session.GetDirtyDocumentKeys(),
                }
            );
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            _session.Loaded -= OnLoaded;
            _session.Committed -= OnCommitted;
        }

        private void OnLoaded() => Interlocked.Increment(ref _loadCount);

        private void OnCommitted() => Interlocked.Increment(ref _commitCount);
    }

    private sealed class CompositeSubscription : IDisposable
    {
        private readonly IDisposable _first;
        private readonly IDisposable _second;
        private int _disposed;

        public CompositeSubscription(IDisposable first, IDisposable second)
        {
            _first = first;
            _second = second;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            _second.Dispose();
            _first.Dispose();
        }
    }
}
