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

        public GraphicsService(
            IGraphicsApplier applier,
            IGraphicsDisplaySource displaySource,
            DisplayFullScreenMode preferredFullScreenMode = DisplayFullScreenMode.FullScreenWindow
        )
        {
            _applier = applier ?? throw new ArgumentNullException(nameof(applier));
            _displaySource = displaySource ?? throw new ArgumentNullException(nameof(displaySource));
            _preferredFullScreenMode = ValidatePreferredFullScreenMode(preferredFullScreenMode);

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

            var previousResolution = _resolution;
            _resolution = resolution;
            _applier.ApplyResolution(_resolution, _fullScreenMode);

            if (!previousResolution.Equals(_resolution))
            {
                ResolutionChanged?.Invoke(_resolution);
                SettingsChanged?.Invoke(CaptureSnapshot());
            }
        }

        public void SetResolution(int width, int height, DisplayFullScreenMode fullScreenMode)
        {
            var resolution = new DisplayResolution(width, height);
            ValidateFullScreenMode(fullScreenMode, nameof(fullScreenMode));

            if (_batchDepth > 0)
            {
                _resolution = resolution;
                _fullScreenMode = fullScreenMode;
                _dirtyResolution = true;
                return;
            }

            var previousResolution = _resolution;
            var previousMode = _fullScreenMode;
            var previousIsFullScreen = IsFullScreen;

            _resolution = resolution;
            _fullScreenMode = fullScreenMode;
            _applier.ApplyResolution(_resolution, _fullScreenMode);

            var resolutionChanged = !previousResolution.Equals(_resolution);
            var modeChanged = previousMode != _fullScreenMode;
            var isFullScreenChanged = previousIsFullScreen != IsFullScreen;

            if (resolutionChanged)
            {
                ResolutionChanged?.Invoke(_resolution);
            }

            if (modeChanged)
            {
                FullScreenModeChanged?.Invoke(_fullScreenMode);
            }

            if (isFullScreenChanged)
            {
                IsFullScreenChanged?.Invoke(IsFullScreen);
            }

            if (resolutionChanged || modeChanged)
            {
                SettingsChanged?.Invoke(CaptureSnapshot());
            }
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

            var previousMode = _fullScreenMode;
            var previousIsFullScreen = IsFullScreen;

            _fullScreenMode = fullScreenMode;
            _applier.ApplyResolution(_resolution, _fullScreenMode);

            var modeChanged = previousMode != _fullScreenMode;
            var isFullScreenChanged = previousIsFullScreen != IsFullScreen;

            if (modeChanged)
            {
                FullScreenModeChanged?.Invoke(_fullScreenMode);
            }

            if (isFullScreenChanged)
            {
                IsFullScreenChanged?.Invoke(IsFullScreen);
            }

            if (modeChanged)
            {
                SettingsChanged?.Invoke(CaptureSnapshot());
            }
        }

        public void SetFullScreen(bool isFullScreen) =>
            SetFullScreenMode(isFullScreen ? _preferredFullScreenMode : DisplayFullScreenMode.Windowed);

        public void SetQualityLevel(int qualityLevel, bool applyExpensiveChanges = true)
        {
            var clamped = ClampQualityLevel(qualityLevel, _qualityLevelNames.Count);

            if (_batchDepth > 0)
            {
                _qualityLevel = clamped;
                _dirtyQuality = true;
                _dirtyQualityExpensive |= applyExpensiveChanges;
                return;
            }

            var previous = _qualityLevel;
            _qualityLevel = clamped;
            _applier.ApplyQualityLevel(_qualityLevel, applyExpensiveChanges);

            if (previous != _qualityLevel)
            {
                QualityLevelChanged?.Invoke(_qualityLevel);
                SettingsChanged?.Invoke(CaptureSnapshot());
            }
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

        public bool TrySetQualityLevel(string qualityLevelName, bool applyExpensiveChanges = true)
        {
            if (string.IsNullOrEmpty(qualityLevelName))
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

            var previousCount = _vSyncCount;
            var previousEnabled = VSyncEnabled;

            _vSyncCount = clamped;
            _applier.ApplyVSyncCount(_vSyncCount);

            var countChanged = previousCount != _vSyncCount;
            var enabledChanged = previousEnabled != VSyncEnabled;

            if (countChanged)
            {
                VSyncCountChanged?.Invoke(_vSyncCount);
            }

            if (enabledChanged)
            {
                VSyncEnabledChanged?.Invoke(VSyncEnabled);
            }

            if (countChanged)
            {
                SettingsChanged?.Invoke(CaptureSnapshot());
            }
        }

        public void SetVSyncEnabled(bool enabled) => SetVSyncCount(enabled ? 1 : 0);

        public void SetTargetFrameRate(int targetFrameRate)
        {
            var normalized = NormalizeTargetFrameRate(targetFrameRate);

            if (_batchDepth > 0)
            {
                _targetFrameRate = normalized;
                _dirtyTargetFrameRate = true;
                return;
            }

            var previous = _targetFrameRate;
            _targetFrameRate = normalized;
            _applier.ApplyTargetFrameRate(_targetFrameRate);

            if (previous != _targetFrameRate)
            {
                TargetFrameRateChanged?.Invoke(_targetFrameRate);
                SettingsChanged?.Invoke(CaptureSnapshot());
            }
        }

        public GraphicsSettingsSnapshot CaptureSnapshot() =>
            new GraphicsSettingsSnapshot(_resolution, _fullScreenMode, _qualityLevel, _vSyncCount, _targetFrameRate);

        public void ApplySnapshot(GraphicsSettingsSnapshot snapshot, bool applyExpensiveChanges = true)
        {
            ValidateResolution(snapshot.Resolution, nameof(snapshot));
            ValidateFullScreenMode(snapshot.FullScreenMode, nameof(snapshot));

            using (BeginBatch())
            {
                SetResolution(snapshot.Resolution);
                SetFullScreenMode(snapshot.FullScreenMode);
                SetQualityLevel(snapshot.QualityLevel, applyExpensiveChanges);
                SetVSyncCount(snapshot.VSyncCount);
                SetTargetFrameRate(snapshot.TargetFrameRate);
            }
        }

        public void Refresh()
        {
            var previous = CaptureSnapshot();

            var nextResolution = ValidateResolution(_displaySource.CurrentResolution, nameof(_displaySource));
            var nextFullScreenMode = ValidateFullScreenMode(
                _displaySource.CurrentFullScreenMode,
                nameof(_displaySource)
            );

            _availableResolutions = BuildAvailableResolutions(_displaySource.AvailableResolutions, nextResolution);
            _qualityLevelNames = BuildQualityLevelNames(_displaySource.QualityLevelNames);

            _resolution = nextResolution;
            _fullScreenMode = nextFullScreenMode;
            _qualityLevel = ClampQualityLevel(_displaySource.CurrentQualityLevel, _qualityLevelNames.Count);
            _vSyncCount = ClampVSyncCount(_displaySource.CurrentVSyncCount);
            _targetFrameRate = NormalizeTargetFrameRate(_displaySource.CurrentTargetFrameRate);

            if (_batchDepth == 0)
            {
                RaiseDiffEvents(previous);
            }
        }

        public IDisposable BeginBatch()
        {
            if (_batchDepth == 0)
            {
                _batchBaseline = CaptureSnapshot();
                _dirtyResolution = false;
                _dirtyQuality = false;
                _dirtyQualityExpensive = false;
                _dirtyVSync = false;
                _dirtyTargetFrameRate = false;
            }

            _batchDepth++;
            return new BatchScope(this);
        }

        private void EndBatch()
        {
            _batchDepth--;
            if (_batchDepth > 0)
            {
                return;
            }

            var applyResolution = _dirtyResolution;
            var applyQuality = _dirtyQuality;
            var applyQualityExpensive = _dirtyQualityExpensive;
            var applyVSync = _dirtyVSync;
            var applyTargetFrameRate = _dirtyTargetFrameRate;
            var baseline = _batchBaseline;

            _dirtyResolution = false;
            _dirtyQuality = false;
            _dirtyQualityExpensive = false;
            _dirtyVSync = false;
            _dirtyTargetFrameRate = false;

            if (applyResolution)
            {
                _applier.ApplyResolution(_resolution, _fullScreenMode);
            }

            if (applyQuality)
            {
                _applier.ApplyQualityLevel(_qualityLevel, applyQualityExpensive);
            }

            if (applyVSync)
            {
                _applier.ApplyVSyncCount(_vSyncCount);
            }

            if (applyTargetFrameRate)
            {
                _applier.ApplyTargetFrameRate(_targetFrameRate);
            }

            RaiseDiffEvents(baseline);
        }

        private void RaiseDiffEvents(GraphicsSettingsSnapshot previous)
        {
            var anyChanged = false;

            if (!previous.Resolution.Equals(_resolution))
            {
                anyChanged = true;
                ResolutionChanged?.Invoke(_resolution);
            }

            if (previous.FullScreenMode != _fullScreenMode)
            {
                anyChanged = true;
                FullScreenModeChanged?.Invoke(_fullScreenMode);
            }

            if (previous.IsFullScreen != IsFullScreen)
            {
                anyChanged = true;
                IsFullScreenChanged?.Invoke(IsFullScreen);
            }

            if (previous.QualityLevel != _qualityLevel)
            {
                anyChanged = true;
                QualityLevelChanged?.Invoke(_qualityLevel);
            }

            if (previous.VSyncCount != _vSyncCount)
            {
                anyChanged = true;
                VSyncCountChanged?.Invoke(_vSyncCount);
            }

            if (previous.VSyncEnabled != VSyncEnabled)
            {
                anyChanged = true;
                VSyncEnabledChanged?.Invoke(VSyncEnabled);
            }

            if (previous.TargetFrameRate != _targetFrameRate)
            {
                anyChanged = true;
                TargetFrameRateChanged?.Invoke(_targetFrameRate);
            }

            if (anyChanged)
            {
                SettingsChanged?.Invoke(CaptureSnapshot());
            }
        }

        private static ReadOnlyCollection<DisplayResolution> BuildAvailableResolutions(
            IReadOnlyList<DisplayResolution>? rawResolutions,
            DisplayResolution fallbackResolution
        )
        {
            var bestBySize = new Dictionary<(int Width, int Height), DisplayResolution>();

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
                return new ReadOnlyCollection<string>(Array.Empty<string>());
            }

            var list = new List<string>(rawNames.Count);
            for (var i = 0; i < rawNames.Count; i++)
            {
                list.Add(rawNames[i] ?? string.Empty);
            }

            return new ReadOnlyCollection<string>(list);
        }

        private static DisplayResolution ValidateResolution(DisplayResolution resolution, string paramName)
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

        private static DisplayFullScreenMode ValidateFullScreenMode(DisplayFullScreenMode mode, string paramName)
        {
            if (
                mode != DisplayFullScreenMode.ExclusiveFullScreen
                && mode != DisplayFullScreenMode.FullScreenWindow
                && mode != DisplayFullScreenMode.MaximizedWindow
                && mode != DisplayFullScreenMode.Windowed
            )
            {
                throw new ArgumentOutOfRangeException(paramName, mode, "Invalid full-screen mode.");
            }

            return mode;
        }

        private static DisplayFullScreenMode ValidatePreferredFullScreenMode(DisplayFullScreenMode mode)
        {
            ValidateFullScreenMode(mode, nameof(mode));
            if (mode == DisplayFullScreenMode.Windowed)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(mode),
                    mode,
                    "Preferred full-screen mode must not be Windowed."
                );
            }

            return mode;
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
            targetFrameRate < UnlimitedFrameRate ? UnlimitedFrameRate : targetFrameRate;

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
