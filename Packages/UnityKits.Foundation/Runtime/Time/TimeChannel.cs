using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using R3;

namespace UnityKits.Foundation.Time
{
    [SuppressMessage("Design", "CA1001:Types that own disposable fields should be disposable", Justification = "Lifetime is owned by Time<TChannels> and released via internal Dispose so callers cannot dispose individual channels.")]
    public class TimeChannel
    {
        private const float DefaultScale = 1f;
        private const float PausedScale = 0f;
        private const float MinScale = 0f;

        private readonly ReactiveProperty<float> _scaleProperty = new ReactiveProperty<float>(DefaultScale);
        private readonly ReactiveProperty<float> _effectiveScaleProperty = new ReactiveProperty<float>(DefaultScale);
        private readonly ReactiveProperty<bool> _isPausedProperty = new ReactiveProperty<bool>(false);
        private readonly ReactiveProperty<bool> _isEffectivelyPausedProperty = new ReactiveProperty<bool>(false);

        private string _name = string.Empty;
        private string _path = string.Empty;
        private TimeChannel? _parent;
        private TimeChannel[] _children = Array.Empty<TimeChannel>();
        private bool _isAttached;
        private bool _isGloballyPaused;
        private bool _disposed;

        private float _scale = DefaultScale;
        private float _unpausedEffectiveScale = DefaultScale;
        private float _effectiveScale = DefaultScale;
        private bool _isPaused;
        private bool _isEffectivelyPaused;
        private float _deltaTime;
        private double _elapsedTime;

        public TimeChannel() { }

        public string Name => _name;

        public string Path => _path;

        public TimeChannel? Parent => _parent;

        public ReadOnlyReactiveProperty<float> Scale => _scaleProperty;

        public ReadOnlyReactiveProperty<float> EffectiveScale => _effectiveScaleProperty;

        public ReadOnlyReactiveProperty<bool> IsPaused => _isPausedProperty;

        public ReadOnlyReactiveProperty<bool> IsEffectivelyPaused => _isEffectivelyPausedProperty;

        public float DeltaTime => _deltaTime;

        public double ElapsedTime => _elapsedTime;

        internal bool IsAttached => _isAttached;

        public void Pause() => SetPaused(true);

        public void Resume() => SetPaused(false);

        public void SetPaused(bool paused)
        {
            ThrowIfDisposed();

            if (_isPaused == paused)
            {
                return;
            }

            _isPaused = paused;
            _isPausedProperty.Value = paused;

            var parentEffectivelyPaused = _parent is not null ? _parent._isEffectivelyPaused : _isGloballyPaused;
            PropagatePause(parentEffectivelyPaused);
        }

        public void SetScale(float scale)
        {
            ThrowIfDisposed();

            if (float.IsNaN(scale) || float.IsInfinity(scale) || scale < MinScale)
            {
                throw new ArgumentOutOfRangeException(nameof(scale), scale, "Time scale must be a non-negative finite number.");
            }

            if (_scale == scale)
            {
                return;
            }

            _scale = scale;
            _scaleProperty.Value = scale;

            var parentUnpausedScale = _parent is not null ? _parent._unpausedEffectiveScale : DefaultScale;
            PropagateScale(parentUnpausedScale);
        }

        internal void Attach(string name, string path, TimeChannel? parent, TimeChannel[] children, bool initialGlobalPaused)
        {
            _name = name;
            _path = path;
            _parent = parent;
            _children = children;
            _isAttached = true;
            _isGloballyPaused = initialGlobalPaused;

            var parentUnpausedScale = parent is not null ? parent._unpausedEffectiveScale : DefaultScale;
            var parentEffectivelyPaused = parent is not null ? parent._isEffectivelyPaused : initialGlobalPaused;

            _unpausedEffectiveScale = parentUnpausedScale * _scale;
            _isEffectivelyPaused = _isPaused || parentEffectivelyPaused;
            _effectiveScale = _isEffectivelyPaused ? PausedScale : _unpausedEffectiveScale;

            _effectiveScaleProperty.Value = _effectiveScale;
            _isEffectivelyPausedProperty.Value = _isEffectivelyPaused;
        }

        internal void SetGlobalPaused(bool globallyPaused)
        {
            _isGloballyPaused = globallyPaused;
            PropagatePause(globallyPaused);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Advance(float unscaledDeltaTime)
        {
            var delta = _isEffectivelyPaused ? PausedScale : unscaledDeltaTime * _effectiveScale;
            _deltaTime = delta;
            _elapsedTime += delta;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Step(float unscaledDeltaTime)
        {
            var delta = unscaledDeltaTime * _unpausedEffectiveScale;
            _deltaTime = delta;
            _elapsedTime += delta;
        }

        // 破棄は所有者である Time<TChannels> に限定し、利用者が個別チャネルを誤って破棄できないようにする。
        internal void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _scaleProperty.Dispose();
            _effectiveScaleProperty.Dispose();
            _isPausedProperty.Dispose();
            _isEffectivelyPausedProperty.Dispose();
        }

        // 親子間に R3 購読を持たず変更時のみ子配列をトップダウン走査することで、初期化メモリと Tick 負荷を抑える。
        private void PropagateScale(float parentUnpausedEffectiveScale)
        {
            var newUnpaused = parentUnpausedEffectiveScale * _scale;
            if (_unpausedEffectiveScale == newUnpaused)
            {
                return;
            }

            _unpausedEffectiveScale = newUnpaused;
            var newEffective = _isEffectivelyPaused ? PausedScale : newUnpaused;
            if (_effectiveScale != newEffective)
            {
                _effectiveScale = newEffective;
                _effectiveScaleProperty.Value = newEffective;
            }

            var children = _children;
            for (var i = 0; i < children.Length; i++)
            {
                children[i].PropagateScale(newUnpaused);
            }
        }

        private void PropagatePause(bool parentEffectivelyPaused)
        {
            var newEffectivelyPaused = _isPaused || parentEffectivelyPaused;
            if (_isEffectivelyPaused == newEffectivelyPaused)
            {
                return;
            }

            _isEffectivelyPaused = newEffectivelyPaused;
            var newEffectiveScale = newEffectivelyPaused ? PausedScale : _unpausedEffectiveScale;
            if (_effectiveScale != newEffectiveScale)
            {
                _effectiveScale = newEffectiveScale;
                _effectiveScaleProperty.Value = newEffectiveScale;
            }

            _isEffectivelyPausedProperty.Value = newEffectivelyPaused;

            var children = _children;
            for (var i = 0; i < children.Length; i++)
            {
                children[i].PropagatePause(newEffectivelyPaused);
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(TimeChannel));
            }
        }
    }
}
