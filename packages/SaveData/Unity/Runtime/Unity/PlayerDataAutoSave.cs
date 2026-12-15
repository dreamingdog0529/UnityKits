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
    [Flags]
    private enum CommitReason
    {
        None = 0,
        Periodic = 1 << 0,
        ForegroundCheckpoint = 1 << 1,
        Pause = 1 << 2,
        ResumeRetry = 1 << 3,
        Quit = 1 << 4,
        ExplicitFlush = 1 << 5,
    }

    private sealed class BindingState
    {
        private int _detached;
        private int _dirtyTransitionPending;

        public BindingState(
            PlayerDataAutoSave owner,
            long generation,
            ISaveSession session,
            ILogger<PlayerDataAutoSave> logger,
            SynchronizationContext? mainThreadContext,
            int mainThreadId
        )
        {
            Owner = owner;
            Generation = generation;
            Session = session;
            Logger = logger;
            MainThreadContext = mainThreadContext;
            MainThreadId = mainThreadId;
            DirtyChangedHandler = isDirty => owner.OnDirtyChanged(this, isDirty);
        }

        public PlayerDataAutoSave Owner { get; }
        public long Generation { get; }
        public ISaveSession Session { get; }
        public ILogger<PlayerDataAutoSave> Logger { get; }
        public SynchronizationContext? MainThreadContext { get; }
        public int MainThreadId { get; }
        public Action<bool> DirtyChangedHandler { get; }

        public bool IsDetached => Volatile.Read(ref _detached) != 0;

        public bool MarkDetached() => Interlocked.Exchange(ref _detached, 1) == 0;

        public void SignalDirtyTransition() => Interlocked.Exchange(ref _dirtyTransitionPending, 1);

        public bool ConsumeDirtyTransition() => Interlocked.Exchange(ref _dirtyTransitionPending, 0) != 0;

        public CommitReason PendingReasons;
        public TaskCompletionSource<bool>? PendingFlushTcs;
        public bool ForegroundCheckpointQueued;
        public bool RetryOnResume;
        public bool PauseCommitNeedsConfirmation;
        public bool LastCommitFailed;
    }

    private sealed class CommitRun
    {
        public CommitRun(BindingState binding, CommitReason reasons, TaskCompletionSource<bool>? flushTcs)
        {
            Binding = binding;
            Reasons = reasons;
            FlushTcs = flushTcs;
            DoneTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        public BindingState Binding { get; }
        public CommitReason Reasons { get; }
        public TaskCompletionSource<bool>? FlushTcs { get; }
        public TaskCompletionSource<bool> DoneTcs { get; }
        public Task DoneTask => DoneTcs.Task;
    }

    [SerializeField]
    private float _intervalSeconds;

    [SerializeField]
    private bool _commitOnPause = true;

    [SerializeField]
    private bool _commitOnQuit = true;

    private static readonly Action<Microsoft.Extensions.Logging.ILogger, Exception?> _commitFailed =
        LoggerMessage.Define(LogLevel.Error, new EventId(1, "CommitFailed"), "自動セーブのコミットに失敗しました");

    private static readonly SendOrPostCallback _onMainThreadDirtyPostCallback = static state =>
    {
        if (state is BindingState binding)
            binding.Owner.HandleMainThreadDirtyNotification(binding);
    };

    private readonly object _stateLock = new();
    private BindingState? _activeBinding;
    private CommitRun? _activeCommit;
    private long _bindingGeneration;
    private float _elapsed;
    private int _destroyed;
    private bool _isPaused;
    private bool _isAndroidPlatform;
    private SynchronizationContext? _awakeMainThreadContext;
    private SynchronizationContext? _mainThreadContextOverride;
    private bool? _foregroundCheckpointOverride;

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

    internal SynchronizationContext? MainThreadContextOverrideForTests
    {
        get => _mainThreadContextOverride;
        set => _mainThreadContextOverride = value;
    }

    internal bool? ForegroundCheckpointOverrideForTests
    {
        get => _foregroundCheckpointOverride;
        set => _foregroundCheckpointOverride = value;
    }

    internal long BindingGenerationForTests => Interlocked.Read(ref _bindingGeneration);

    internal bool HasPendingRetryForTests
    {
        get
        {
            lock (_stateLock)
                return _activeBinding is not null
                    && (_activeBinding.RetryOnResume || _activeBinding.PauseCommitNeedsConfirmation);
        }
    }

    internal bool LastCommitFailedForTests
    {
        get
        {
            lock (_stateLock)
                return _activeBinding is not null && _activeBinding.LastCommitFailed;
        }
    }

    internal bool HasInFlightCommitForTests
    {
        get
        {
            lock (_stateLock)
                return _activeCommit is not null;
        }
    }

    internal Task? GetInFlightCommitTaskForTests()
    {
        lock (_stateLock)
            return _activeCommit?.DoneTask;
    }

    internal void TickForTests(float unscaledDeltaTime) => Tick(unscaledDeltaTime);

    internal void SimulateApplicationPauseForTests(bool pauseStatus) => OnApplicationPause(pauseStatus);

    internal void SimulateApplicationQuitForTests() => OnApplicationQuit();

    public void Bind(ISaveSession session, ILogger<PlayerDataAutoSave>? logger = null)
    {
        if (session is null)
            throw new ArgumentNullException(nameof(session));
        if (Volatile.Read(ref _destroyed) != 0)
            throw new ObjectDisposedException(nameof(PlayerDataAutoSave));

        _isAndroidPlatform = Application.platform == RuntimePlatform.Android;
        var mainThreadId = Environment.CurrentManagedThreadId;
        var mainThreadContext = _mainThreadContextOverride ?? SynchronizationContext.Current ?? _awakeMainThreadContext;
        var resolvedLogger = logger ?? NullLogger<PlayerDataAutoSave>.Instance;

        BindingState? previousBinding;
        TaskCompletionSource<bool>? canceledPendingFlush = null;
        BindingState nextBinding;

        lock (_stateLock)
        {
            previousBinding = _activeBinding;
            if (previousBinding is not null)
            {
                previousBinding.MarkDetached();
                previousBinding.PendingReasons = CommitReason.None;
                previousBinding.ForegroundCheckpointQueued = false;
                canceledPendingFlush = previousBinding.PendingFlushTcs;
                previousBinding.PendingFlushTcs = null;
            }

            var generation = Interlocked.Increment(ref _bindingGeneration);
            nextBinding = new BindingState(this, generation, session, resolvedLogger, mainThreadContext, mainThreadId);
            _activeBinding = nextBinding;
            _elapsed = 0f;
        }

        if (previousBinding is not null)
            previousBinding.Session.DirtyChanged -= previousBinding.DirtyChangedHandler;

        canceledPendingFlush?.TrySetCanceled();

        session.DirtyChanged += nextBinding.DirtyChangedHandler;
        enabled = true;
    }

    public Task FlushAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
            return Task.FromCanceled(cancellationToken);

        CommitRun? runToStart = null;
        Task targetTask;

        lock (_stateLock)
        {
            if (Volatile.Read(ref _destroyed) != 0 || _activeBinding is null || _activeBinding.IsDetached)
                return Task.CompletedTask;

            var binding = _activeBinding;
            var isDirty = binding.Session.IsDirty;

            if (_activeCommit is null)
            {
                if (!isDirty)
                    return Task.CompletedTask;

                var flushTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                runToStart = new CommitRun(binding, CommitReason.ExplicitFlush, flushTcs);
                _activeCommit = runToStart;
                targetTask = flushTcs.Task;
            }
            else if (ReferenceEquals(_activeCommit.Binding, binding))
            {
                binding.PendingReasons |= CommitReason.ExplicitFlush;
                binding.PendingFlushTcs ??= new TaskCompletionSource<bool>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
                targetTask = binding.PendingFlushTcs.Task;
            }
            else
            {
                if (!isDirty)
                    return Task.CompletedTask;

                binding.PendingReasons |= CommitReason.ExplicitFlush;
                binding.PendingFlushTcs ??= new TaskCompletionSource<bool>(
                    TaskCreationOptions.RunContinuationsAsynchronously
                );
                targetTask = binding.PendingFlushTcs.Task;
            }
        }

        if (runToStart is not null)
            _ = RunCommitLoopAsync(runToStart);

        return cancellationToken.CanBeCanceled ? WaitWithCancellationAsync(targetTask, cancellationToken) : targetTask;
    }

    private void Awake()
    {
        _isAndroidPlatform = Application.platform == RuntimePlatform.Android;
        _awakeMainThreadContext = SynchronizationContext.Current;
    }

    private void OnDestroy()
    {
        if (Interlocked.Exchange(ref _destroyed, 1) != 0)
            return;

        BindingState? previousBinding;
        TaskCompletionSource<bool>? canceledPendingFlush = null;

        lock (_stateLock)
        {
            previousBinding = _activeBinding;
            _activeBinding = null;
            if (previousBinding is not null)
            {
                previousBinding.MarkDetached();
                previousBinding.PendingReasons = CommitReason.None;
                previousBinding.ForegroundCheckpointQueued = false;
                canceledPendingFlush = previousBinding.PendingFlushTcs;
                previousBinding.PendingFlushTcs = null;
            }
        }

        if (previousBinding is not null)
            previousBinding.Session.DirtyChanged -= previousBinding.DirtyChangedHandler;

        canceledPendingFlush?.TrySetCanceled();
    }

    private void Update()
    {
        Tick(UnityEngine.Time.unscaledDeltaTime);
    }

    private void Tick(float unscaledDeltaTime)
    {
        if (Volatile.Read(ref _destroyed) != 0)
            return;

        BindingState? binding;
        var runForegroundCheckpoint = false;

        lock (_stateLock)
        {
            binding = _activeBinding;
            if (binding is null || binding.IsDetached)
                return;

            if (binding.ConsumeDirtyTransition())
            {
                if (ShouldUseForegroundCheckpoint() && _intervalSeconds > 0f && _commitOnPause)
                    binding.ForegroundCheckpointQueued = true;
            }

            if (_intervalSeconds <= 0f)
            {
                binding.ForegroundCheckpointQueued = false;
                _elapsed = 0f;
                return;
            }

            if (binding.ForegroundCheckpointQueued && _commitOnPause && ShouldUseForegroundCheckpoint())
            {
                binding.ForegroundCheckpointQueued = false;
                runForegroundCheckpoint = true;
            }
        }

        if (!binding.Session.IsDirty)
        {
            _elapsed = 0f;
            return;
        }

        if (runForegroundCheckpoint)
        {
            _elapsed = 0f;
            RequestFireAndForgetCommit(binding, CommitReason.ForegroundCheckpoint, queueIfBusy: false);
            return;
        }

        _elapsed += unscaledDeltaTime;
        if (_elapsed < _intervalSeconds)
            return;

        _elapsed = 0f;
        RequestFireAndForgetCommit(binding, CommitReason.Periodic, queueIfBusy: false);
    }

    private void OnApplicationPause(bool pauseStatus)
    {
        if (Volatile.Read(ref _destroyed) != 0)
            return;

        BindingState? binding;
        var shouldRetryOnResume = false;
        var shouldCommitOnPause = false;

        lock (_stateLock)
        {
            _isPaused = pauseStatus;
            binding = _activeBinding;
            if (binding is null || binding.IsDetached)
                return;

            if (pauseStatus)
            {
                if (!_commitOnPause)
                    return;

                var inFlightForBinding = _activeCommit is not null && ReferenceEquals(_activeCommit.Binding, binding);
                if (binding.Session.IsDirty || inFlightForBinding)
                {
                    binding.PauseCommitNeedsConfirmation = true;
                    shouldCommitOnPause = binding.Session.IsDirty;
                }
            }
            else
            {
                if (binding.RetryOnResume || binding.PauseCommitNeedsConfirmation)
                {
                    if (binding.Session.IsDirty)
                    {
                        var inFlightForBinding =
                            _activeCommit is not null && ReferenceEquals(_activeCommit.Binding, binding);
                        if (!inFlightForBinding)
                        {
                            binding.RetryOnResume = false;
                            binding.PauseCommitNeedsConfirmation = false;
                            shouldRetryOnResume = true;
                        }
                    }
                    else
                    {
                        binding.RetryOnResume = false;
                        binding.PauseCommitNeedsConfirmation = false;
                    }
                }
            }
        }

        if (shouldCommitOnPause)
            RequestFireAndForgetCommit(binding, CommitReason.Pause, queueIfBusy: true);
        else if (shouldRetryOnResume)
            RequestFireAndForgetCommit(binding, CommitReason.ResumeRetry, queueIfBusy: true);
    }

    private void OnApplicationQuit()
    {
        if (!_commitOnQuit || Volatile.Read(ref _destroyed) != 0)
            return;

        BindingState? binding;
        Task? inFlightDone;
        lock (_stateLock)
        {
            binding = _activeBinding;
            inFlightDone = _activeCommit?.DoneTask;
        }

        if (binding is null || binding.IsDetached)
            return;

        if (inFlightDone is not null && !inFlightDone.IsCompleted)
        {
            try
            {
                inFlightDone.Wait(TimeSpan.FromSeconds(2));
            }
            catch (AggregateException) { }
        }

        if (!binding.Session.IsDirty)
            return;

        CommitRun? quitRun = null;
        lock (_stateLock)
        {
            if (
                Volatile.Read(ref _destroyed) != 0
                || !ReferenceEquals(_activeBinding, binding)
                || binding.IsDetached
                || _activeCommit is not null
            )
            {
                return;
            }

            quitRun = new CommitRun(binding, CommitReason.Quit, flushTcs: null);
            _activeCommit = quitRun;
        }

        _ = RunCommitLoopAsync(quitRun);
        try
        {
            quitRun.DoneTask.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException) { }
    }

    private void OnDirtyChanged(BindingState binding, bool isDirty)
    {
        if (binding.IsDetached || Volatile.Read(ref _destroyed) != 0)
            return;

        if (!isDirty)
            return;

        binding.SignalDirtyTransition();

        if (Environment.CurrentManagedThreadId == binding.MainThreadId)
        {
            HandleMainThreadDirtyNotification(binding);
            return;
        }

        var context = binding.MainThreadContext;
        if (context is not null)
        {
            try
            {
                context.Post(_onMainThreadDirtyPostCallback, binding);
            }
            catch (Exception) { }
        }
    }

    private void HandleMainThreadDirtyNotification(BindingState binding)
    {
        if (binding.IsDetached || Volatile.Read(ref _destroyed) != 0)
            return;

        lock (_stateLock)
        {
            if (binding.IsDetached || Volatile.Read(ref _destroyed) != 0 || !ReferenceEquals(_activeBinding, binding))
                return;

            if (!binding.Session.IsDirty)
                return;

            if (
                binding.ConsumeDirtyTransition()
                && ShouldUseForegroundCheckpoint()
                && _intervalSeconds > 0f
                && _commitOnPause
            )
            {
                binding.ForegroundCheckpointQueued = true;
            }
        }
    }

    private bool ShouldUseForegroundCheckpoint()
    {
        if (_foregroundCheckpointOverride.HasValue)
            return _foregroundCheckpointOverride.Value;
        return _isAndroidPlatform;
    }

    private void RequestFireAndForgetCommit(BindingState binding, CommitReason reason, bool queueIfBusy)
    {
        CommitRun? runToStart = null;

        lock (_stateLock)
        {
            if (Volatile.Read(ref _destroyed) != 0 || binding.IsDetached || !ReferenceEquals(_activeBinding, binding))
                return;

            if (!binding.Session.IsDirty)
                return;

            if (_activeCommit is not null)
            {
                if (queueIfBusy)
                    binding.PendingReasons |= reason;
                return;
            }

            runToStart = new CommitRun(binding, reason, flushTcs: null);
            _activeCommit = runToStart;
        }

        _ = RunCommitLoopAsync(runToStart);
    }

    private async Task RunCommitLoopAsync(CommitRun initialRun)
    {
        var current = initialRun;
        while (true)
        {
            Exception? failure = null;
            var persistedCleanly = false;
            try
            {
                await current.Binding.Session.CommitAsync().ConfigureAwait(false);
                persistedCleanly = true;
            }
            catch (SaveNotificationException ex)
            {
                _commitFailed(current.Binding.Logger, ex);
                failure = ex;
                persistedCleanly = !ex.IsDirty;
            }
            catch (Exception ex)
            {
                _commitFailed(current.Binding.Logger, ex);
                failure = ex;
            }

            var sessionStillDirty = false;
            try
            {
                sessionStillDirty = current.Binding.Session.IsDirty;
            }
            catch (ObjectDisposedException)
            {
                sessionStillDirty = false;
            }

            CommitRun? nextRun = null;
            TaskCompletionSource<bool>? redundantFlushToResolve = null;
            Exception? redundantFlushFailure = null;

            lock (_stateLock)
            {
                if (ReferenceEquals(_activeCommit, current))
                    _activeCommit = null;

                var binding = current.Binding;
                if (failure is null)
                {
                    binding.LastCommitFailed = false;
                    if (!sessionStillDirty)
                    {
                        binding.RetryOnResume = false;
                        binding.PauseCommitNeedsConfirmation = false;
                    }
                    else if (
                        current.Reasons.HasFlag(CommitReason.ForegroundCheckpoint)
                        && !binding.IsDetached
                        && Volatile.Read(ref _destroyed) == 0
                        && ShouldUseForegroundCheckpoint()
                        && _intervalSeconds > 0f
                        && _commitOnPause
                    )
                    {
                        binding.ForegroundCheckpointQueued = true;
                    }
                }
                else if (failure is SaveNotificationException)
                {
                    binding.LastCommitFailed = false;
                    if (persistedCleanly && !sessionStillDirty)
                    {
                        binding.RetryOnResume = false;
                        binding.PauseCommitNeedsConfirmation = false;
                    }
                }
                else
                {
                    binding.LastCommitFailed = true;
                    if (
                        _isPaused
                        || current.Reasons.HasFlag(CommitReason.Pause)
                        || current.Reasons.HasFlag(CommitReason.ForegroundCheckpoint)
                        || current.Reasons.HasFlag(CommitReason.ResumeRetry)
                    )
                    {
                        binding.RetryOnResume = true;
                    }
                }

                var active = _activeBinding;
                if (active is not null && !active.IsDetached && Volatile.Read(ref _destroyed) == 0)
                {
                    if (active.PendingReasons != CommitReason.None)
                    {
                        var pendingReasons = active.PendingReasons;
                        var pendingFlushTcs = active.PendingFlushTcs;
                        active.PendingReasons = CommitReason.None;
                        active.PendingFlushTcs = null;

                        var activeDirty = false;
                        try
                        {
                            activeDirty = active.Session.IsDirty;
                        }
                        catch (ObjectDisposedException)
                        {
                            activeDirty = false;
                        }

                        if (activeDirty)
                        {
                            nextRun = new CommitRun(active, pendingReasons, pendingFlushTcs);
                            _activeCommit = nextRun;
                        }
                        else if (pendingFlushTcs is not null)
                        {
                            redundantFlushToResolve = pendingFlushTcs;
                            if (ReferenceEquals(active, binding) && failure is not null)
                                redundantFlushFailure = failure;
                        }
                    }
                }
            }

            if (current.FlushTcs is not null)
            {
                if (failure is not null)
                    current.FlushTcs.TrySetException(failure);
                else
                    current.FlushTcs.TrySetResult(true);
            }

            current.DoneTcs.TrySetResult(true);

            if (redundantFlushToResolve is not null)
            {
                if (redundantFlushFailure is not null)
                    redundantFlushToResolve.TrySetException(redundantFlushFailure);
                else
                    redundantFlushToResolve.TrySetResult(true);
            }

            if (nextRun is null)
                return;

            current = nextRun;
        }
    }

    private static async Task WaitWithCancellationAsync(Task task, CancellationToken cancellationToken)
    {
        if (task.IsCompleted)
        {
            await task.ConfigureAwait(false);
            return;
        }

        var cancelTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = cancellationToken.Register(
            state =>
            {
                if (state is TaskCompletionSource<bool> tcs)
                    tcs.TrySetCanceled();
            },
            cancelTcs
        );

        var completed = await Task.WhenAny(task, cancelTcs.Task).ConfigureAwait(false);
        if (ReferenceEquals(completed, cancelTcs.Task))
            cancellationToken.ThrowIfCancellationRequested();

        await task.ConfigureAwait(false);
    }
}
