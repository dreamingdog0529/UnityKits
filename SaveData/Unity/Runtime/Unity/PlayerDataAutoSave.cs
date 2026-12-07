using System;
using System.Threading;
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

    public float IntervalSeconds
    {
        get => _intervalSeconds;
        set => _intervalSeconds = value;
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

    public PlayerDataAutoSave Bind(ISaveSession session, ILogger<PlayerDataAutoSave>? logger = null)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _logger = logger ?? NullLogger<PlayerDataAutoSave>.Instance;
        return this;
    }

    public PlayerDataAutoSave WithInterval(float seconds)
    {
        if (seconds < 0f || float.IsNaN(seconds) || float.IsInfinity(seconds))
            throw new ArgumentOutOfRangeException(
                nameof(seconds),
                seconds,
                "Interval seconds must be a finite non-negative number."
            );
        _intervalSeconds = seconds;
        return this;
    }

    public PlayerDataAutoSave WithCommitOnPause(bool enabled)
    {
        _commitOnPause = enabled;
        return this;
    }

    public PlayerDataAutoSave WithCommitOnQuit(bool enabled)
    {
        _commitOnQuit = enabled;
        return this;
    }

    private void Update()
    {
        if (_session is null || _intervalSeconds <= 0f)
            return;
        if (!_session.IsDirty)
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
            CommitFireAndForget();
    }

    private void OnApplicationQuit()
    {
        if (_commitOnQuit)
            CommitFireAndForget();
    }

    private void CommitFireAndForget()
    {
        if (_session is null || !_session.IsDirty)
            return;
        if (Interlocked.CompareExchange(ref _commitGate, 1, 0) != 0)
            return;

        var session = _session;
        _ = CommitAsync(session);
    }

    private async System.Threading.Tasks.Task CommitAsync(ISaveSession session)
    {
        try
        {
            await session.CommitAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            _commitFailed(_logger, ex);
        }
        finally
        {
            Interlocked.Exchange(ref _commitGate, 0);
        }
    }
}
