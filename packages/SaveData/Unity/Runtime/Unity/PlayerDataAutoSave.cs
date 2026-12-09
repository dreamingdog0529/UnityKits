using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UnityEngine;
using UnityKits.SaveData.Sessions;

namespace UnityKits.SaveData.Unity;

[DisallowMultipleComponent]
public sealed class PlayerDataAutoSave : MonoBehaviour
{
    [SerializeField]
    private float _intervalSeconds;

    [SerializeField]
    private bool _commitOnPause = true;

    [SerializeField]
    private bool _commitOnQuit = true;

    private static readonly Action<Microsoft.Extensions.Logging.ILogger, Exception?> _commitFailed =
        LoggerMessage.Define(LogLevel.Error, new EventId(1, "CommitFailed"), "自動セーブのコミットに失敗しました");

    private ISaveSession? _session;
    private ILogger<PlayerDataAutoSave> _logger = NullLogger<PlayerDataAutoSave>.Instance;
    private float _elapsed;
    private int _commitGate;
    private int _pendingCommit;
    private int _mainThreadId;
    private Task? _inFlightCommit;

    public float IntervalSeconds
    {
        get => _intervalSeconds;
        set
        {
            if (value < 0f || float.IsNaN(value) || float.IsInfinity(value))
                throw new ArgumentOutOfRangeException(
                    nameof(value),
                    value,
                    "Interval seconds must be a finite non-negative number."
                );
            _intervalSeconds = value;
        }
    }

    public bool CommitOnPause
    {
        get => _commitOnPause;
        set => _commitOnPause = value;
    }

    public bool CommitOnQuit
    {
        get => _commitOnQuit;
        set => _commitOnQuit = value;
    }

    public void Bind(ISaveSession session, ILogger<PlayerDataAutoSave>? logger = null)
    {
        if (session is null)
            throw new ArgumentNullException(nameof(session));

        if (_session is not null)
            _session.DirtyChanged -= OnDirtyChanged;

        _mainThreadId = Environment.CurrentManagedThreadId;
        _session = session;
        _logger = logger ?? NullLogger<PlayerDataAutoSave>.Instance;
        _elapsed = 0f;
        _session.DirtyChanged += OnDirtyChanged;
        enabled = _session.IsDirty;
    }

    private void OnDestroy()
    {
        if (_session is not null)
        {
            _session.DirtyChanged -= OnDirtyChanged;
            _session = null;
        }
    }

    private void OnDirtyChanged(bool isDirty)
    {
        if (Environment.CurrentManagedThreadId == _mainThreadId)
            enabled = isDirty;
    }

    private void Update()
    {
        if (_session is null)
        {
            enabled = false;
            return;
        }

        if (!_session.IsDirty)
        {
            enabled = false;
            return;
        }

        if (_intervalSeconds <= 0f)
            return;

        _elapsed += UnityEngine.Time.unscaledDeltaTime;
        if (_elapsed < _intervalSeconds)
            return;
        _elapsed = 0f;
        CommitFireAndForget();
    }

    private void OnApplicationPause(bool pauseStatus)
    {
        if (pauseStatus && _commitOnPause)
            CommitFireAndForget(queueIfBusy: true);
    }

    private void OnApplicationQuit()
    {
        if (!_commitOnQuit || _session is null)
            return;

        var inFlight = Volatile.Read(ref _inFlightCommit);
        if (inFlight is not null && !inFlight.IsCompleted)
        {
            try
            {
                inFlight.Wait(TimeSpan.FromSeconds(2));
            }
            catch (AggregateException) { }
        }

        if (!_session.IsDirty)
            return;

        if (Interlocked.CompareExchange(ref _commitGate, 1, 0) != 0)
            return;

        var quitCommit = StartCommit(_session);
        try
        {
            quitCommit.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException) { }
    }

    private void CommitFireAndForget(bool queueIfBusy = false)
    {
        if (_session is null || !_session.IsDirty)
            return;
        if (Interlocked.CompareExchange(ref _commitGate, 1, 0) != 0)
        {
            if (queueIfBusy)
                Interlocked.Exchange(ref _pendingCommit, 1);
            return;
        }

        _ = StartCommit(_session);
    }

    private Task StartCommit(ISaveSession session)
    {
        var task = CommitAsync(session);
        Volatile.Write(ref _inFlightCommit, task);
        return task;
    }

    private async Task CommitAsync(ISaveSession session)
    {
        try
        {
            await session.CommitAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _commitFailed(_logger, ex);
        }
        finally
        {
            Volatile.Write(ref _inFlightCommit, null);
            Interlocked.Exchange(ref _commitGate, 0);
        }

        if (Interlocked.Exchange(ref _pendingCommit, 0) != 0 && session.IsDirty)
            CommitFireAndForget();
    }
}
