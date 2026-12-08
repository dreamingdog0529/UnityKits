using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;

namespace UnityKits.Graphics
{
    public sealed class GraphicsService : IGraphicsService
    {
        public const int MinVSyncCount = 0;
        public const int MaxVSyncCount = 4;
        public const int UnlimitedFrameRate = -1;

        private const int MinQualityLevel = 0;
        private const int VSyncEnabledCount = 1;
        private const int MinFiniteFrameRate = 1;
        private const int FallbackResolutionCapacity = 1;

        private static readonly ReadOnlyCollection<string> _emptyQualityLevelNames = new ReadOnlyCollection<string>(
            Array.Empty<string>()
        );

        private readonly IGraphicsApplier _applier;
        private readonly IGraphicsDisplaySource _displaySource;
        private readonly DisplayFullScreenMode _preferredFullScreenMode;

        private ReadOnlyCollection<DisplayResolution> _availableResolutions;
        private ReadOnlyCollection<string> _qualityLevelNames;

        private DisplayResolution _resolution;
        private DisplayFullScreenMode _fullScreenMode;
        private int _qualityLevel;
        private int _vSyncCount;
        private int _targetFrameRate;

        private int _batchDepth;
        private GraphicsSettingsSnapshot _batchBaseline;
        private bool _dirtyResolution;
        private bool _dirtyQuality;
        private bool _dirtyQualityExpensive;
        private bool _dirtyVSync;
        private bool _dirtyTargetFrameRate;

        private bool _isDispatchingEvents;
        private Queue<PendingNotification>? _pendingNotifications;

        public GraphicsService(
            IGraphicsApplier applier,
            IGraphicsDisplaySource displaySource,
            DisplayFullScreenMode preferredFullScreenMode = DisplayFullScreenMode.FullScreenWindow
        )
        {
            _applier = applier ?? throw new ArgumentNullException(nameof(applier));
            _displaySource = displaySource ?? throw new ArgumentNullException(nameof(displaySource));
            _preferredFullScreenMode = ValidatePreferredFullScreenMode(
                preferredFullScreenMode,
                nameof(preferredFullScreenMode)
            );

            var currentResolution = ValidateResolution(displaySource.CurrentResolution, nameof(displaySource));
            _availableResolutions = BuildAvailableResolutions(displaySource.AvailableResolutions, currentResolution);
            _qualityLevelNames = BuildQualityLevelNames(displaySource.QualityLevelNames);

            _resolution = currentResolution;
            _fullScreenMode = ValidateFullScreenMode(displaySource.CurrentFullScreenMode, nameof(displaySource));
            _qualityLevel = ClampQualityLevel(displaySource.CurrentQualityLevel, _qualityLevelNames.Count);
            _vSyncCount = ClampVSyncCount(displaySource.CurrentVSyncCount);
            _targetFrameRate = NormalizeTargetFrameRate(displaySource.CurrentTargetFrameRate);
        }

#if UNITY_5_3_OR_NEWER
        public GraphicsService(DisplayFullScreenMode preferredFullScreenMode = DisplayFullScreenMode.FullScreenWindow)
            : this(new UnityGraphicsApplier(), new UnityGraphicsDisplaySource(), preferredFullScreenMode) { }

        public static GraphicsServiceBuilder Create() =>
            new GraphicsServiceBuilder(new UnityGraphicsApplier(), new UnityGraphicsDisplaySource());
#endif

        public static GraphicsServiceBuilder Create(IGraphicsApplier applier, IGraphicsDisplaySource displaySource) =>
            new GraphicsServiceBuilder(applier, displaySource);

        public IReadOnlyList<DisplayResolution> AvailableResolutions => _availableResolutions;

        public IReadOnlyList<string> QualityLevelNames => _qualityLevelNames;

        public DisplayResolution Resolution => _resolution;

        public int ResolutionWidth => _resolution.Width;

        public int ResolutionHeight => _resolution.Height;

        public DisplayFullScreenMode FullScreenMode => _fullScreenMode;

        public bool IsFullScreen => _fullScreenMode != DisplayFullScreenMode.Windowed;

        public int QualityLevel => _qualityLevel;

        public string? QualityLevelName =>
            _qualityLevel >= 0 && _qualityLevel < _qualityLevelNames.Count ? _qualityLevelNames[_qualityLevel] : null;

        public int VSyncCount => _vSyncCount;

        public bool VSyncEnabled => _vSyncCount > 0;

        public int TargetFrameRate => _targetFrameRate;

        public DisplayFullScreenMode PreferredFullScreenMode => _preferredFullScreenMode;

        public event Action<DisplayResolution>? ResolutionChanged;

        public event Action<DisplayFullScreenMode>? FullScreenModeChanged;

        public event Action<bool>? IsFullScreenChanged;

        public event Action<int>? QualityLevelChanged;

        public event Action<int>? VSyncCountChanged;

        public event Action<bool>? VSyncEnabledChanged;

        public event Action<int>? TargetFrameRateChanged;

        public event Action<GraphicsSettingsSnapshot>? SettingsChanged;

        public void SetResolution(int width, int height) => SetResolution(new DisplayResolution(width, height));

        public void SetResolution(DisplayResolution resolution)
        {
            ValidateResolution(resolution, nameof(resolution));

            if (_batchDepth > 0)
            {
                _resolution = resolution;
                _dirtyResolution = true;
                return;
            }

            if (_resolution.Equals(resolution))
            {
                return;
            }

            var previous = CaptureSnapshot();
            _applier.ApplyResolution(resolution, _fullScreenMode);
            _resolution = resolution;

            DispatchDiffEvents(previous, CaptureSnapshot());
        }

        public void SetResolution(int width, int height, DisplayFullScreenMode fullScreenMode) =>
            SetResolution(new DisplayResolution(width, height), fullScreenMode);

        public void SetResolution(DisplayResolution resolution, DisplayFullScreenMode fullScreenMode)
        {
            ValidateResolution(resolution, nameof(resolution));
            ValidateFullScreenMode(fullScreenMode, nameof(fullScreenMode));

            if (_batchDepth > 0)
            {
                _resolution = resolution;
                _fullScreenMode = fullScreenMode;
                _dirtyResolution = true;
                return;
            }

            if (_resolution.Equals(resolution) && _fullScreenMode == fullScreenMode)
            {
                return;
            }

            var previous = CaptureSnapshot();
            _applier.ApplyResolution(resolution, fullScreenMode);
            _resolution = resolution;
            _fullScreenMode = fullScreenMode;

            DispatchDiffEvents(previous, CaptureSnapshot());
        }

        public void SetFullScreenMode(DisplayFullScreenMode fullScreenMode)
        {
            ValidateFullScreenMode(fullScreenMode, nameof(fullScreenMode));

            if (_batchDepth > 0)
            {
                _fullScreenMode = fullScreenMode;
                _dirtyResolution = true;
                return;
            }

            if (_fullScreenMode == fullScreenMode)
            {
                return;
            }

            var previous = CaptureSnapshot();
            _applier.ApplyResolution(_resolution, fullScreenMode);
            _fullScreenMode = fullScreenMode;

            DispatchDiffEvents(previous, CaptureSnapshot());
        }

        public void SetFullScreen(bool isFullScreen) =>
            SetFullScreenMode(isFullScreen ? _preferredFullScreenMode : DisplayFullScreenMode.Windowed);

        public void SetQualityLevel(int qualityLevel, bool applyExpensiveChanges = true)
        {
            if (_qualityLevelNames.Count == 0)
            {
                return;
            }

            var clamped = ClampQualityLevel(qualityLevel, _qualityLevelNames.Count);

            if (_batchDepth > 0)
            {
                _qualityLevel = clamped;
                _dirtyQuality = true;
                _dirtyQualityExpensive |= applyExpensiveChanges;
                return;
            }

            if (_qualityLevel == clamped)
            {
                return;
            }

            var previous = CaptureSnapshot();
            _applier.ApplyQualityLevel(clamped, applyExpensiveChanges);
            _qualityLevel = clamped;

            DispatchDiffEvents(previous, CaptureSnapshot());
        }

        public void SetQualityLevel(string qualityLevelName, bool applyExpensiveChanges = true)
        {
            if (qualityLevelName is null)
            {
                throw new ArgumentNullException(nameof(qualityLevelName));
            }

            if (!TrySetQualityLevel(qualityLevelName, applyExpensiveChanges))
            {
                throw new ArgumentException(
                    $"Unknown quality level name '{qualityLevelName}'.",
                    nameof(qualityLevelName)
                );
            }
        }

        public bool TrySetQualityLevel(string? qualityLevelName, bool applyExpensiveChanges = true)
        {
            if (qualityLevelName is null)
            {
                return false;
            }

            for (var i = 0; i < _qualityLevelNames.Count; i++)
            {
                if (string.Equals(_qualityLevelNames[i], qualityLevelName, StringComparison.Ordinal))
                {
                    SetQualityLevel(i, applyExpensiveChanges);
                    return true;
                }
            }

            return false;
        }

        public void SetVSyncCount(int vSyncCount)
        {
            var clamped = ClampVSyncCount(vSyncCount);

            if (_batchDepth > 0)
            {
                _vSyncCount = clamped;
                _dirtyVSync = true;
                return;
            }

            if (_vSyncCount == clamped)
            {
                return;
            }

            var previous = CaptureSnapshot();
            _applier.ApplyVSyncCount(clamped);
            _vSyncCount = clamped;

            DispatchDiffEvents(previous, CaptureSnapshot());
        }

        public void SetVSyncEnabled(bool enabled) => SetVSyncCount(enabled ? VSyncEnabledCount : MinVSyncCount);

        public void SetTargetFrameRate(int targetFrameRate)
        {
            var normalized = NormalizeTargetFrameRate(targetFrameRate);

            if (_batchDepth > 0)
            {
                _targetFrameRate = normalized;
                _dirtyTargetFrameRate = true;
                return;
            }

            if (_targetFrameRate == normalized)
            {
                return;
            }

            var previous = CaptureSnapshot();
            _applier.ApplyTargetFrameRate(normalized);
            _targetFrameRate = normalized;

            DispatchDiffEvents(previous, CaptureSnapshot());
        }

        public GraphicsSettingsSnapshot CaptureSnapshot() =>
            new GraphicsSettingsSnapshot(_resolution, _fullScreenMode, _qualityLevel, _vSyncCount, _targetFrameRate);

        public void ApplySnapshot(GraphicsSettingsSnapshot snapshot, bool applyExpensiveChanges = true)
        {
            ValidateResolution(snapshot.Resolution, nameof(snapshot));
            ValidateFullScreenMode(snapshot.FullScreenMode, nameof(snapshot));

            BeginBatchCore();
            try
            {
                SetResolution(snapshot.Resolution);
                SetFullScreenMode(snapshot.FullScreenMode);
                SetQualityLevel(snapshot.QualityLevel, applyExpensiveChanges);
                SetVSyncCount(snapshot.VSyncCount);
                SetTargetFrameRate(snapshot.TargetFrameRate);
            }
            finally
            {
                EndBatch();
            }
        }

        public void Refresh()
        {
            if (_batchDepth > 0)
            {
                throw new InvalidOperationException("Cannot call Refresh while a batch is in progress.");
            }

            var previous = CaptureSnapshot();

            var nextResolution = _displaySource.CurrentResolution;
            if (nextResolution.Width <= 0 || nextResolution.Height <= 0)
            {
                throw new InvalidOperationException(
                    $"Display source returned an invalid resolution: {nextResolution}."
                );
            }

            var nextFullScreenMode = _displaySource.CurrentFullScreenMode;
            if (!IsValidFullScreenMode(nextFullScreenMode))
            {
                throw new InvalidOperationException(
                    $"Display source returned an invalid full-screen mode: {nextFullScreenMode}."
                );
            }

            _availableResolutions = BuildAvailableResolutions(_displaySource.AvailableResolutions, nextResolution);
            _qualityLevelNames = BuildQualityLevelNames(_displaySource.QualityLevelNames);

            _resolution = nextResolution;
            _fullScreenMode = nextFullScreenMode;
            _qualityLevel = ClampQualityLevel(_displaySource.CurrentQualityLevel, _qualityLevelNames.Count);
            _vSyncCount = ClampVSyncCount(_displaySource.CurrentVSyncCount);
            _targetFrameRate = NormalizeTargetFrameRate(_displaySource.CurrentTargetFrameRate);

            DispatchDiffEvents(previous, CaptureSnapshot());
        }

        public IDisposable BeginBatch()
        {
            BeginBatchCore();
            return new BatchScope(this);
        }

        internal void BeginBatchCore()
        {
            if (_batchDepth == 0)
            {
                _batchBaseline = CaptureSnapshot();
                ResetDirtyFlags();
            }

            _batchDepth++;
        }

        internal void EndBatch()
        {
            if (_batchDepth <= 0)
            {
                return;
            }

            if (_batchDepth > 1)
            {
                _batchDepth--;
                return;
            }

            var baseline = _batchBaseline;
            var targetResolution = _resolution;
            var targetFullScreenMode = _fullScreenMode;
            var targetQualityLevel = _qualityLevel;
            var targetVSyncCount = _vSyncCount;
            var targetFrameRate = _targetFrameRate;

            var applyResolution =
                _dirtyResolution
                && (!baseline.Resolution.Equals(targetResolution) || baseline.FullScreenMode != targetFullScreenMode);
            var applyQuality =
                _dirtyQuality && _qualityLevelNames.Count > 0 && baseline.QualityLevel != targetQualityLevel;
            var applyQualityExpensive = _dirtyQualityExpensive;
            var applyVSync = _dirtyVSync && baseline.VSyncCount != targetVSyncCount;
            var applyTargetFrameRate = _dirtyTargetFrameRate && baseline.TargetFrameRate != targetFrameRate;

            var appliedResolution = false;
            var appliedQuality = false;
            var appliedVSync = false;
            var appliedTargetFrameRate = false;

            try
            {
                if (applyResolution)
                {
                    _applier.ApplyResolution(targetResolution, targetFullScreenMode);
                    appliedResolution = true;
                }

                if (applyQuality)
                {
                    _applier.ApplyQualityLevel(targetQualityLevel, applyQualityExpensive);
                    appliedQuality = true;
                }

                if (applyVSync)
                {
                    _applier.ApplyVSyncCount(targetVSyncCount);
                    appliedVSync = true;
                }

                if (applyTargetFrameRate)
                {
                    _applier.ApplyTargetFrameRate(targetFrameRate);
                    appliedTargetFrameRate = true;
                }
            }
            finally
            {
                _batchDepth = 0;
                ResetDirtyFlags();

                if (!appliedResolution)
                {
                    _resolution = baseline.Resolution;
                    _fullScreenMode = baseline.FullScreenMode;
                }

                if (!appliedQuality)
                {
                    _qualityLevel = baseline.QualityLevel;
                }

                if (!appliedVSync)
                {
                    _vSyncCount = baseline.VSyncCount;
                }

                if (!appliedTargetFrameRate)
                {
                    _targetFrameRate = baseline.TargetFrameRate;
                }

                DispatchDiffEvents(baseline, CaptureSnapshot());
            }
        }

        internal void DiscardBatch()
        {
            if (_batchDepth <= 0)
            {
                return;
            }

            _batchDepth--;
            if (_batchDepth > 0)
            {
                return;
            }

            _resolution = _batchBaseline.Resolution;
            _fullScreenMode = _batchBaseline.FullScreenMode;
            _qualityLevel = _batchBaseline.QualityLevel;
            _vSyncCount = _batchBaseline.VSyncCount;
            _targetFrameRate = _batchBaseline.TargetFrameRate;
            ResetDirtyFlags();
        }

        internal static DisplayResolution ValidateResolution(DisplayResolution resolution, string paramName)
        {
            if (resolution.Width <= 0 || resolution.Height <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    resolution,
                    "Resolution width and height must be positive."
                );
            }

            return resolution;
        }

        internal static DisplayFullScreenMode ValidateFullScreenMode(DisplayFullScreenMode mode, string paramName)
        {
            if (!IsValidFullScreenMode(mode))
            {
                throw new ArgumentOutOfRangeException(paramName, mode, "Invalid full-screen mode.");
            }

            return mode;
        }

        internal static DisplayFullScreenMode ValidatePreferredFullScreenMode(
            DisplayFullScreenMode mode,
            string paramName
        )
        {
            ValidateFullScreenMode(mode, paramName);
            if (mode == DisplayFullScreenMode.Windowed)
            {
                throw new ArgumentOutOfRangeException(
                    paramName,
                    mode,
                    "Preferred full-screen mode must not be Windowed."
                );
            }

            return mode;
        }

        private void ResetDirtyFlags()
        {
            _dirtyResolution = false;
            _dirtyQuality = false;
            _dirtyQualityExpensive = false;
            _dirtyVSync = false;
            _dirtyTargetFrameRate = false;
        }

        private void DispatchDiffEvents(GraphicsSettingsSnapshot previous, GraphicsSettingsSnapshot current)
        {
            if (previous.Equals(current))
            {
                return;
            }

            if (_isDispatchingEvents)
            {
                _pendingNotifications ??= new Queue<PendingNotification>();
                _pendingNotifications.Enqueue(new PendingNotification(previous, current));
                return;
            }

            _isDispatchingEvents = true;
            try
            {
                RaiseDiffEvents(previous, current);

                while (_pendingNotifications is not null && _pendingNotifications.Count > 0)
                {
                    var next = _pendingNotifications.Dequeue();
                    RaiseDiffEvents(next.Previous, next.Current);
                }
            }
            finally
            {
                _pendingNotifications?.Clear();
                _isDispatchingEvents = false;
            }
        }

        private void RaiseDiffEvents(GraphicsSettingsSnapshot previous, GraphicsSettingsSnapshot current)
        {
            if (!previous.Resolution.Equals(current.Resolution))
            {
                ResolutionChanged?.Invoke(current.Resolution);
            }

            if (previous.FullScreenMode != current.FullScreenMode)
            {
                FullScreenModeChanged?.Invoke(current.FullScreenMode);
            }

            if (previous.IsFullScreen != current.IsFullScreen)
            {
                IsFullScreenChanged?.Invoke(current.IsFullScreen);
            }

            if (previous.QualityLevel != current.QualityLevel)
            {
                QualityLevelChanged?.Invoke(current.QualityLevel);
            }

            if (previous.VSyncCount != current.VSyncCount)
            {
                VSyncCountChanged?.Invoke(current.VSyncCount);
            }

            if (previous.VSyncEnabled != current.VSyncEnabled)
            {
                VSyncEnabledChanged?.Invoke(current.VSyncEnabled);
            }

            if (previous.TargetFrameRate != current.TargetFrameRate)
            {
                TargetFrameRateChanged?.Invoke(current.TargetFrameRate);
            }

            SettingsChanged?.Invoke(current);
        }

        private static bool IsValidFullScreenMode(DisplayFullScreenMode mode) =>
            mode == DisplayFullScreenMode.ExclusiveFullScreen
            || mode == DisplayFullScreenMode.FullScreenWindow
            || mode == DisplayFullScreenMode.MaximizedWindow
            || mode == DisplayFullScreenMode.Windowed;

        private static ReadOnlyCollection<DisplayResolution> BuildAvailableResolutions(
            IReadOnlyList<DisplayResolution>? rawResolutions,
            DisplayResolution fallbackResolution
        )
        {
            var initialCapacity =
                rawResolutions is not null && rawResolutions.Count > 0
                    ? rawResolutions.Count
                    : FallbackResolutionCapacity;
            var bestBySize = new Dictionary<(int Width, int Height), DisplayResolution>(initialCapacity);

            if (rawResolutions is not null)
            {
                for (var i = 0; i < rawResolutions.Count; i++)
                {
                    var resolution = rawResolutions[i];
                    if (resolution.Width <= 0 || resolution.Height <= 0)
                    {
                        continue;
                    }

                    var key = (resolution.Width, resolution.Height);
                    if (!bestBySize.TryGetValue(key, out var existing) || resolution.RefreshRate > existing.RefreshRate)
                    {
                        bestBySize[key] = resolution;
                    }
                }
            }

            if (bestBySize.Count == 0)
            {
                bestBySize[(fallbackResolution.Width, fallbackResolution.Height)] = fallbackResolution;
            }

            var list = new List<DisplayResolution>(bestBySize.Values);
            list.Sort();
            return new ReadOnlyCollection<DisplayResolution>(list);
        }

        private static ReadOnlyCollection<string> BuildQualityLevelNames(IReadOnlyList<string>? rawNames)
        {
            if (rawNames is null || rawNames.Count == 0)
            {
                return _emptyQualityLevelNames;
            }

            var list = new List<string>(rawNames.Count);
            for (var i = 0; i < rawNames.Count; i++)
            {
                list.Add(rawNames[i] ?? string.Empty);
            }

            return new ReadOnlyCollection<string>(list);
        }

        private static int ClampQualityLevel(int qualityLevel, int count)
        {
            if (count <= 0)
            {
                return MinQualityLevel;
            }

            var max = count - 1;
            if (qualityLevel < MinQualityLevel)
            {
                return MinQualityLevel;
            }

            return qualityLevel > max ? max : qualityLevel;
        }

        private static int ClampVSyncCount(int vSyncCount)
        {
            if (vSyncCount < MinVSyncCount)
            {
                return MinVSyncCount;
            }

            return vSyncCount > MaxVSyncCount ? MaxVSyncCount : vSyncCount;
        }

        private static int NormalizeTargetFrameRate(int targetFrameRate) =>
            targetFrameRate < MinFiniteFrameRate ? UnlimitedFrameRate : targetFrameRate;

        private readonly struct PendingNotification
        {
            public PendingNotification(GraphicsSettingsSnapshot previous, GraphicsSettingsSnapshot current)
            {
                Previous = previous;
                Current = current;
            }

            public GraphicsSettingsSnapshot Previous { get; }

            public GraphicsSettingsSnapshot Current { get; }
        }

        private sealed class BatchScope : IDisposable
        {
            private GraphicsService? _owner;

            public BatchScope(GraphicsService owner)
            {
                _owner = owner;
            }

            public void Dispose()
            {
                var owner = Interlocked.Exchange(ref _owner, null);
                owner?.EndBatch();
            }
        }
    }
}
