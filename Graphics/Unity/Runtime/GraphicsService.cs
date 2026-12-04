using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using R3;
using UnityEngine;

namespace UnityKits.Graphics
{
    public sealed class GraphicsService : IGraphicsService, IDisposable
    {
        private const int MinQualityLevel = 0;
        private const int UnlimitedFrameRate = -1;

        private readonly IGraphicsApplier _applier;
        private readonly ReadOnlyCollection<Resolution> _availableResolutions;
        private readonly ReadOnlyCollection<string> _qualityLevelNames;

        private readonly ReactiveProperty<int> _resolutionWidth;
        private readonly ReactiveProperty<int> _resolutionHeight;
        private readonly ReactiveProperty<bool> _isFullScreen;
        private readonly ReactiveProperty<int> _qualityLevel;
        private readonly ReactiveProperty<bool> _vSyncEnabled;
        private readonly ReactiveProperty<int> _targetFrameRate;
        private bool _disposed;

        public GraphicsService()
            : this(new UnityGraphicsApplier()) { }

        internal GraphicsService(IGraphicsApplier applier)
            : this(applier, new UnityGraphicsDisplaySource()) { }

        internal GraphicsService(IGraphicsApplier applier, IGraphicsDisplaySource displaySource)
        {
            _applier = applier ?? throw new ArgumentNullException(nameof(applier));
            if (displaySource == null)
            {
                throw new ArgumentNullException(nameof(displaySource));
            }

            // 利用者がキャストで書き換えられないよう、コピーを読み取り専用ラッパーで返す
            _availableResolutions = new ReadOnlyCollection<Resolution>(new List<Resolution>(displaySource.AvailableResolutions));
            _qualityLevelNames = new ReadOnlyCollection<string>(new List<string>(QualitySettings.names));

            _resolutionWidth = new ReactiveProperty<int>(displaySource.CurrentWidth);
            _resolutionHeight = new ReactiveProperty<int>(displaySource.CurrentHeight);
            _isFullScreen = new ReactiveProperty<bool>(displaySource.IsFullScreen);
            _qualityLevel = new ReactiveProperty<int>(QualitySettings.GetQualityLevel());
            _vSyncEnabled = new ReactiveProperty<bool>(QualitySettings.vSyncCount > 0);
            _targetFrameRate = new ReactiveProperty<int>(Application.targetFrameRate);
        }

        public IReadOnlyList<Resolution> AvailableResolutions => _availableResolutions;

        public IReadOnlyList<string> QualityLevelNames => _qualityLevelNames;

        public ReadOnlyReactiveProperty<int> ResolutionWidth => _resolutionWidth;

        public ReadOnlyReactiveProperty<int> ResolutionHeight => _resolutionHeight;

        public ReadOnlyReactiveProperty<bool> IsFullScreen => _isFullScreen;

        public ReadOnlyReactiveProperty<int> QualityLevel => _qualityLevel;

        public ReadOnlyReactiveProperty<bool> VSyncEnabled => _vSyncEnabled;

        public ReadOnlyReactiveProperty<int> TargetFrameRate => _targetFrameRate;

        public void SetResolution(int width, int height)
        {
            ThrowIfDisposed();
            if (width <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(width), width, "Resolution width must be positive.");
            }

            if (height <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(height), height, "Resolution height must be positive.");
            }

            _resolutionWidth.Value = width;
            _resolutionHeight.Value = height;
            _applier.ApplyResolution(width, height, _isFullScreen.Value);
        }

        public void SetFullScreen(bool isFullScreen)
        {
            ThrowIfDisposed();
            _isFullScreen.Value = isFullScreen;
            _applier.ApplyResolution(_resolutionWidth.Value, _resolutionHeight.Value, isFullScreen);
        }

        public void SetQualityLevel(int qualityLevel)
        {
            ThrowIfDisposed();
            var clamped = Mathf.Clamp(qualityLevel, MinQualityLevel, _qualityLevelNames.Count - 1);
            _qualityLevel.Value = clamped;
            _applier.ApplyQualityLevel(clamped);
        }

        public void SetVSyncEnabled(bool enabled)
        {
            ThrowIfDisposed();
            _vSyncEnabled.Value = enabled;
            _applier.ApplyVSync(enabled);
        }

        public void SetTargetFrameRate(int targetFrameRate)
        {
            ThrowIfDisposed();
            var normalized = Mathf.Max(targetFrameRate, UnlimitedFrameRate);
            _targetFrameRate.Value = normalized;
            _applier.ApplyTargetFrameRate(normalized);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            _resolutionWidth.Dispose();
            _resolutionHeight.Dispose();
            _isFullScreen.Dispose();
            _qualityLevel.Dispose();
            _vSyncEnabled.Dispose();
            _targetFrameRate.Dispose();
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(GraphicsService));
            }
        }
    }
}
