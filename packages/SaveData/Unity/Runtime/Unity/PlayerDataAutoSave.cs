using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using UnityEngine;
using UnityKits.SaveData.Sessions;

namespace UnityKits.SaveData.Unity;

// Run after gameplay components so mutations inside their pause/focus/quit callbacks are captured.
[DefaultExecutionOrder(32000)]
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
            bool hasExplicitLogger,
            SynchronizationContext? mainThreadContext,
            int mainThreadId
        )
        {
            Owner = owner;
            Generation = generation;
            Session = session;
            Logger = logger;
            HasExplicitLogger = hasExplicitLogger;
            MainThreadContext = mainThreadContext;
            MainThreadId = mainThreadId;
            DirtyChangedHandler = isDirty => owner.OnDirtyChanged(this, isDirty);
        }

        public PlayerDataAutoSave Owner { get; }
        public long Generation { get; }
        public ISaveSession Session { get; }
        public ILogger<PlayerDataAutoSave> Logger { get; }
        public bool HasExplicitLogger { get; }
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
        public Exception? LastCommitException;
        public bool LastQuitFlushTimedOut;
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
        public Exception? Failure { get; set; }
    }

    [SerializeField]
    private float _intervalSeconds;

    [SerializeField]
    private bool _commitOnPause = true;

    [SerializeField]
    private bool _commitOnQuit = true;

    private static readonly TimeSpan _quitFlushBudget = TimeSpan.FromSeconds(2);

    private static readonly Action<Microsoft.Extensions.Logging.ILogger, Exception?> _commitFailed =
        LoggerMessage.Define(LogLevel.Error, new EventId(1, "CommitFailed"), "自動セーブのコミットに失敗しました");

    private static readonly Action<Microsoft.Extensions.Logging.ILogger, Exception?> _commitNotificationFailed =
        LoggerMessage.Define(
            LogLevel.Warning,
            new EventId(2, "CommitNotificationFailed"),
            "自動セーブのコミットは完了しましたが、通知購読者の処理に失敗しました"
        );

    private static readonly Action<Microsoft.Extensions.Logging.ILogger, Exception?> _quitCommitTimedOut =
        LoggerMessage.Define(
            LogLevel.Error,
            new EventId(3, "QuitCommitTimedOut"),
            "アプリ終了時の自動セーブが待機予算内に完了しませんでした"
        );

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
    private bool _isFocusLost;
    private bool _isAndroidPlatform;
    private SynchronizationContext? _awakeMainThreadContext;
    private SynchronizationContext? _mainThreadContextOverride;
    private bool? _foregroundCheckpointOverride;
    private TimeSpan? _quitFlushBudgetOverride;

    public event Action<Exception>? CommitFailed;

    public event Action<SaveNotificationException>? CommitNotificationFailed;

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

    public bool HasPendingRetry
    {
        get
        {
            lock (_stateLock)
                return _activeBinding is not null
                    && (_activeBinding.RetryOnResume || _activeBinding.PauseCommitNeedsConfirmation);
        }
    }

    public bool LastCommitFailed
    {
        get
        {
            lock (_stateLock)
                return _activeBinding is not null && _activeBinding.LastCommitFailed;
        }
    }

    public Exception? LastCommitException
    {
        get
        {
            lock (_stateLock)
                return _activeBinding?.LastCommitException;
        }
    }

    public bool LastQuitFlushTimedOut
    {
        get
        {
            lock (_stateLock)
                return _activeBinding is not null && _activeBinding.LastQuitFlushTimedOut;
        }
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

    internal TimeSpan? QuitFlushBudgetOverrideForTests
    {
        get => _quitFlushBudgetOverride;
        set => _quitFlushBudgetOverride = value;
    }

    internal long BindingGenerationForTests => Interlocked.Read(ref _bindingGeneration);

    internal bool HasPendingRetryForTests => HasPendingRetry;

    internal bool LastCommitFailedForTests => LastCommitFailed;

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

    internal void SimulateApplicationFocusForTests(bool hasFocus) => OnApplicationFocus(hasFocus);

    internal void SimulateApplicationQuitForTests() => OnApplicationQuit();

    private bool IsSuspendedLocked => _isPaused || _isFocusLost;

    public void Bind(ISaveSession session, ILogger<PlayerDataAutoSave>? logger = null)
    {
        if (session is null)
            throw new ArgumentNullException(nameof(session));
        if (Volatile.Read(ref _destroyed) != 0 || this == null)
            throw new ObjectDisposedException(nameof(PlayerDataAutoSave));

        _isAndroidPlatform = Application.platform == RuntimePlatform.Android;
        var mainThreadId = Environment.CurrentManagedThreadId;
        var mainThreadContext = _mainThreadContextOverride ?? SynchronizationContext.Current ?? _awakeMainThreadContext;
        var hasExplicitLogger = logger is not null;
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
            nextBinding = new BindingState(
                this,
                generation,
                session,
                resolvedLogger,
                hasExplicitLogger,
                mainThreadContext,
                mainThreadId
            );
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
            if (Volatile.Read(ref _destroyed) != 0 || this == null)
                return Task.FromException(new ObjectDisposedException(nameof(PlayerDataAutoSave)));

            var binding = _activeBinding;
            if (binding is null || binding.IsDetached)
            {
                return Task.FromException(
                    new InvalidOperationException("No active save session is bound to PlayerDataAutoSave.")
                );
            }

            if (!TryReadIsDirty(binding.Session, out var isDirty, out var dirtyReadException))
                return Task.FromException(dirtyReadException!);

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
        CommitRun? runToStart = null;
        Exception? dirtyReadFailure = null;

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
                if (_activeCommit is not null)
                {
                    // Keep the reservation until a commit slot is actually accepted.
                    _elapsed = 0f;
                    return;
                }

                if (!TryReadIsDirty(binding.Session, out var dirtyForCheckpoint, out dirtyReadFailure))
                {
                    binding.ForegroundCheckpointQueued = false;
                    binding.LastCommitFailed = true;
                    binding.LastCommitException = dirtyReadFailure;
                    _elapsed = 0f;
                }
                else if (dirtyForCheckpoint)
                {
                    binding.ForegroundCheckpointQueued = false;
                    _elapsed = 0f;
                    runToStart = new CommitRun(binding, CommitReason.ForegroundCheckpoint, flushTcs: null);
                    _activeCommit = runToStart;
                }
                else
                {
                    binding.ForegroundCheckpointQueued = false;
                    _elapsed = 0f;
                    return;
                }
            }
        }

        if (dirtyReadFailure is not null)
        {
            ReportCommitFailure(binding, dirtyReadFailure);
            return;
        }

        if (runToStart is not null)
        {
            _ = RunCommitLoopAsync(runToStart);
            return;
        }

        if (!TryReadIsDirty(binding.Session, out var isDirty, out var periodicReadFailure))
        {
            lock (_stateLock)
            {
                if (ReferenceEquals(_activeBinding, binding) && !binding.IsDetached)
                {
                    binding.LastCommitFailed = true;
                    binding.LastCommitException = periodicReadFailure;
                }
            }
            ReportCommitFailure(binding, periodicReadFailure!);
            return;
        }

        if (!isDirty)
        {
            _elapsed = 0f;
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
        HandleApplicationSuspendState(isPauseEvent: true, suspended: pauseStatus);
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        HandleApplicationSuspendState(isPauseEvent: false, suspended: !hasFocus);
    }

    private void HandleApplicationSuspendState(bool isPauseEvent, bool suspended)
    {
        if (Volatile.Read(ref _destroyed) != 0)
            return;

        BindingState? binding;
        var shouldRetryOnResume = false;
        var shouldCommitOnPause = false;
        Exception? dirtyReadFailure = null;

        lock (_stateLock)
        {
            if (isPauseEvent)
                _isPaused = suspended;
            else
                _isFocusLost = suspended;

            binding = _activeBinding;
            if (binding is null || binding.IsDetached)
                return;

            if (suspended)
            {
                if (!_commitOnPause)
                    return;

                var inFlightForBinding = _activeCommit is not null && ReferenceEquals(_activeCommit.Binding, binding);
                if (!TryReadIsDirty(binding.Session, out var isDirty, out dirtyReadFailure))
                {
                    binding.LastCommitFailed = true;
                    binding.LastCommitException = dirtyReadFailure;
                    binding.RetryOnResume = true;
                }
                else if (isDirty || inFlightForBinding)
                {
                    binding.PauseCommitNeedsConfirmation = true;
                    shouldCommitOnPause = isDirty;
                }
            }
            else if (!IsSuspendedLocked)
            {
                if (binding.RetryOnResume || binding.PauseCommitNeedsConfirmation)
                {
                    if (!TryReadIsDirty(binding.Session, out var isDirty, out dirtyReadFailure))
                    {
                        binding.LastCommitFailed = true;
                        binding.LastCommitException = dirtyReadFailure;
                    }
                    else if (isDirty)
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

        if (dirtyReadFailure is not null)
        {
            ReportCommitFailure(binding, dirtyReadFailure);
            return;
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
        lock (_stateLock)
        {
            binding = _activeBinding;
            if (binding is null || binding.IsDetached)
                return;

            binding.LastQuitFlushTimedOut = false;
        }

        var budget = _quitFlushBudgetOverride ?? _quitFlushBudget;
        var stopwatch = Stopwatch.StartNew();

        while (true)
        {
            var remaining = budget - stopwatch.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                RecordQuitTimeout(binding, budget);
                return;
            }

            CommitRun? runToWait = null;
            CommitRun? runToStart = null;
            Exception? dirtyReadFailure = null;

            lock (_stateLock)
            {
                if (
                    Volatile.Read(ref _destroyed) != 0
                    || !ReferenceEquals(_activeBinding, binding)
                    || binding.IsDetached
                )
                {
                    return;
                }

                if (_activeCommit is not null)
                {
                    runToWait = _activeCommit;
                }
                else
                {
                    if (!TryReadIsDirty(binding.Session, out var isDirty, out dirtyReadFailure))
                    {
                        binding.LastCommitFailed = true;
                        binding.LastCommitException = dirtyReadFailure;
                    }
                    else if (!isDirty)
                    {
                        return;
                    }
                    else
                    {
                        runToStart = new CommitRun(binding, CommitReason.Quit, flushTcs: null);
                        _activeCommit = runToStart;
                        runToWait = runToStart;
                    }
                }
            }

            if (dirtyReadFailure is not null)
            {
                ReportCommitFailure(binding, dirtyReadFailure);
                return;
            }

            if (runToStart is not null)
                _ = RunCommitLoopAsync(runToStart);

            if (runToWait is null)
                return;

            remaining = budget - stopwatch.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                if (!runToWait.DoneTask.IsCompleted)
                {
                    RecordQuitTimeout(binding, budget);
                    return;
                }
            }
            else
            {
                var completed = WaitWithinBudget(runToWait.DoneTask, remaining);
                if (!completed)
                {
                    RecordQuitTimeout(binding, budget);
                    return;
                }
            }

            if (
                ReferenceEquals(runToWait.Binding, binding)
                && runToWait.Failure is not null
                && runToWait.Failure is not SaveNotificationException
            )
            {
                return;
            }
        }
    }

    private void OnDirtyChanged(BindingState binding, bool isDirty)
    {
        if (binding.IsDetached || Volatile.Read(ref _destroyed) != 0)
            return;

        if (!isDirty)
            return;

        var triggerSuspendedPauseCommit = false;
        lock (_stateLock)
        {
            if (binding.IsDetached || Volatile.Read(ref _destroyed) != 0 || !ReferenceEquals(_activeBinding, binding))
                return;

            if (IsSuspendedLocked && _commitOnPause)
            {
                binding.PauseCommitNeedsConfirmation = true;
                triggerSuspendedPauseCommit = true;
            }
        }

        if (triggerSuspendedPauseCommit)
            RequestFireAndForgetCommit(binding, CommitReason.Pause, queueIfBusy: true);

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

            if (!TryReadIsDirty(binding.Session, out var isDirty, out _) || !isDirty)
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
        Exception? dirtyReadFailure = null;

        lock (_stateLock)
        {
            if (Volatile.Read(ref _destroyed) != 0 || binding.IsDetached || !ReferenceEquals(_activeBinding, binding))
                return;

            if (!TryReadIsDirty(binding.Session, out var isDirty, out dirtyReadFailure))
            {
                binding.LastCommitFailed = true;
                binding.LastCommitException = dirtyReadFailure;
            }
            else if (!isDirty)
            {
                return;
            }
            else if (_activeCommit is not null)
            {
                if (queueIfBusy)
                    binding.PendingReasons |= reason;
                return;
            }
            else
            {
                runToStart = new CommitRun(binding, reason, flushTcs: null);
                _activeCommit = runToStart;
            }
        }

        if (dirtyReadFailure is not null)
        {
            ReportCommitFailure(binding, dirtyReadFailure);
            return;
        }

        if (runToStart is not null)
            _ = RunCommitLoopAsync(runToStart);
    }

    private async Task RunCommitLoopAsync(CommitRun initialRun)
    {
        var current = initialRun;
        while (true)
        {
            var resolved = false;
            Exception? failure = null;
            CommitRun? nextRun = null;

            try
            {
                var persistedCleanly = false;
                try
                {
                    await current.Binding.Session.CommitAsync().ConfigureAwait(false);
                    persistedCleanly = true;
                }
                catch (SaveNotificationException ex)
                {
                    failure = ex;
                    persistedCleanly = !ex.IsDirty;
                }
                catch (Exception ex)
                {
                    failure = ex;
                }

                var currentDirtyReadOk = TryReadIsDirty(
                    current.Binding.Session,
                    out var sessionStillDirty,
                    out var currentDirtyReadException
                );

                TaskCompletionSource<bool>? redundantFlushToResolve = null;
                Exception? redundantFlushFailure = null;
                BindingState? activeDirtyFailureBinding = null;
                Exception? activeDirtyFailure = null;

                lock (_stateLock)
                {
                    if (ReferenceEquals(_activeCommit, current))
                        _activeCommit = null;

                    var binding = current.Binding;
                    if (failure is null)
                    {
                        binding.LastCommitFailed = false;
                        binding.LastCommitException = null;
                        if (currentDirtyReadOk && !sessionStillDirty)
                        {
                            binding.RetryOnResume = false;
                            binding.PauseCommitNeedsConfirmation = false;
                        }
                        else if (
                            currentDirtyReadOk
                            && sessionStillDirty
                            && !IsSuspendedLocked
                            && binding.PauseCommitNeedsConfirmation
                            && !current.Reasons.HasFlag(CommitReason.ResumeRetry)
                            && ReferenceEquals(_activeBinding, binding)
                            && !binding.IsDetached
                            && Volatile.Read(ref _destroyed) == 0
                        )
                        {
                            binding.RetryOnResume = false;
                            binding.PauseCommitNeedsConfirmation = false;
                            binding.PendingReasons |= CommitReason.ResumeRetry;
                        }
                    }
                    else if (failure is SaveNotificationException)
                    {
                        binding.LastCommitFailed = false;
                        binding.LastCommitException = null;
                        if (persistedCleanly && currentDirtyReadOk && !sessionStillDirty)
                        {
                            binding.RetryOnResume = false;
                            binding.PauseCommitNeedsConfirmation = false;
                        }
                    }
                    else
                    {
                        binding.LastCommitFailed = true;
                        binding.LastCommitException = failure;

                        var isPauseRelated =
                            IsSuspendedLocked
                            || binding.PauseCommitNeedsConfirmation
                            || current.Reasons.HasFlag(CommitReason.Pause)
                            || current.Reasons.HasFlag(CommitReason.ForegroundCheckpoint)
                            || current.Reasons.HasFlag(CommitReason.ResumeRetry);

                        if (isPauseRelated)
                        {
                            if (
                                !IsSuspendedLocked
                                && binding.PauseCommitNeedsConfirmation
                                && !current.Reasons.HasFlag(CommitReason.ResumeRetry)
                                && ReferenceEquals(_activeBinding, binding)
                                && !binding.IsDetached
                                && Volatile.Read(ref _destroyed) == 0
                            )
                            {
                                // Resume arrived before this pause commit finished; retry once immediately.
                                binding.RetryOnResume = false;
                                binding.PauseCommitNeedsConfirmation = false;
                                binding.PendingReasons |= CommitReason.ResumeRetry;
                            }
                            else
                            {
                                binding.RetryOnResume = true;
                            }
                        }
                    }

                    var active = _activeBinding;
                    if (active is not null && !active.IsDetached && Volatile.Read(ref _destroyed) == 0)
                    {
                        var activeDirtyReadOk = TryReadIsDirty(
                            active.Session,
                            out var activeDirty,
                            out var activeDirtyReadException
                        );

                        if (active.PendingReasons != CommitReason.None)
                        {
                            var pendingReasons = active.PendingReasons;
                            var pendingFlushTcs = active.PendingFlushTcs;
                            active.PendingReasons = CommitReason.None;
                            active.PendingFlushTcs = null;

                            if (!activeDirtyReadOk)
                            {
                                active.LastCommitFailed = true;
                                active.LastCommitException = activeDirtyReadException;
                                activeDirtyFailureBinding = active;
                                activeDirtyFailure = activeDirtyReadException;
                                if (pendingFlushTcs is not null)
                                {
                                    redundantFlushToResolve = pendingFlushTcs;
                                    redundantFlushFailure = activeDirtyReadException;
                                }
                            }
                            else if (activeDirty)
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
                        else if (
                            ShouldUseForegroundCheckpoint()
                            && _intervalSeconds > 0f
                            && _commitOnPause
                            && activeDirtyReadOk
                            && activeDirty
                            && (
                                failure is null
                                || failure is SaveNotificationException
                                || !ReferenceEquals(active, binding)
                            )
                        )
                        {
                            active.ForegroundCheckpointQueued = true;
                        }
                    }
                }

                // Notify observers after state fields reflect the outcome so handlers read consistent state.
                if (failure is SaveNotificationException notificationEx)
                    ReportCommitNotificationFailure(current.Binding, notificationEx);
                else if (failure is not null)
                    ReportCommitFailure(current.Binding, failure);

                if (activeDirtyFailureBinding is not null && activeDirtyFailure is not null)
                    ReportCommitFailure(activeDirtyFailureBinding, activeDirtyFailure);

                current.Failure = failure ?? (!currentDirtyReadOk ? currentDirtyReadException : null);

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

                resolved = true;
            }
            catch (Exception unexpected)
            {
                failure = unexpected;
                ReportCommitFailure(current.Binding, unexpected);
            }
            finally
            {
                if (!resolved)
                {
                    TaskCompletionSource<bool>? strandedPendingFlush = null;
                    lock (_stateLock)
                    {
                        if (ReferenceEquals(_activeCommit, current))
                            _activeCommit = null;

                        if (ReferenceEquals(_activeBinding, current.Binding) && !current.Binding.IsDetached)
                        {
                            current.Binding.LastCommitFailed = true;
                            current.Binding.LastCommitException = failure;
                            strandedPendingFlush = current.Binding.PendingFlushTcs;
                            current.Binding.PendingFlushTcs = null;
                            current.Binding.PendingReasons = CommitReason.None;
                        }
                    }

                    var terminalFailure = failure
                        ?? new InvalidOperationException("Auto-save commit loop terminated unexpectedly.");
                    current.Failure = terminalFailure;
                    current.FlushTcs?.TrySetException(terminalFailure);
                    current.DoneTcs.TrySetResult(true);
                    strandedPendingFlush?.TrySetException(terminalFailure);
                }
            }

            if (nextRun is null)
                return;

            current = nextRun;
        }
    }

    private void RecordQuitTimeout(BindingState binding, TimeSpan budget)
    {
        var timeoutEx = new TimeoutException(
            $"PlayerDataAutoSave quit flush did not complete within the {budget.TotalSeconds:0.###}s budget."
        );

        lock (_stateLock)
        {
            if (ReferenceEquals(_activeBinding, binding) && !binding.IsDetached)
            {
                binding.LastQuitFlushTimedOut = true;
                binding.LastCommitFailed = true;
                binding.LastCommitException = timeoutEx;
            }
        }

        SafeLog(binding, _quitCommitTimedOut, timeoutEx, "[SaveData] Auto-save quit flush timed out");
        SafeInvokeCommitFailed(timeoutEx);
    }

    private void ReportCommitFailure(BindingState binding, Exception exception)
    {
        SafeLog(binding, _commitFailed, exception, "[SaveData] Auto-save commit failed");
        SafeInvokeCommitFailed(exception);
    }

    private void ReportCommitNotificationFailure(BindingState binding, SaveNotificationException exception)
    {
        SafeLog(
            binding,
            _commitNotificationFailed,
            exception,
            "[SaveData] Auto-save commit completed, but notification subscribers failed"
        );
        SafeInvokeCommitNotificationFailed(exception);
    }

    private void SafeLog(
        BindingState binding,
        Action<Microsoft.Extensions.Logging.ILogger, Exception?> logAction,
        Exception exception,
        string fallbackPrefix
    )
    {
        if (binding.HasExplicitLogger)
        {
            try
            {
                logAction(binding.Logger, exception);
            }
            catch (Exception) { }
            return;
        }

        try
        {
            Trace.TraceError($"{fallbackPrefix}: {exception}");
        }
        catch (Exception) { }
    }

    private void SafeInvokeCommitFailed(Exception exception)
    {
        var handlers = CommitFailed;
        if (handlers is null)
            return;

        var list = handlers.GetInvocationList();
        for (var i = 0; i < list.Length; i++)
        {
            try
            {
                ((Action<Exception>)list[i]).Invoke(exception);
            }
            catch (Exception) { }
        }
    }

    private void SafeInvokeCommitNotificationFailed(SaveNotificationException exception)
    {
        var handlers = CommitNotificationFailed;
        if (handlers is null)
            return;

        var list = handlers.GetInvocationList();
        for (var i = 0; i < list.Length; i++)
        {
            try
            {
                ((Action<SaveNotificationException>)list[i]).Invoke(exception);
            }
            catch (Exception) { }
        }
    }

    private static bool TryReadIsDirty(ISaveSession session, out bool isDirty, out Exception? exception)
    {
        try
        {
            isDirty = session.IsDirty;
            exception = null;
            return true;
        }
        catch (Exception ex)
        {
            isDirty = false;
            exception = ex;
            return false;
        }
    }

    private static bool WaitWithinBudget(Task task, TimeSpan remaining)
    {
        if (task.IsCompleted)
            return true;
        if (remaining <= TimeSpan.Zero)
            return false;

        try
        {
            return task.Wait(remaining);
        }
        catch (AggregateException)
        {
            return true;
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
