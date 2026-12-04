using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace UnityKits.Time
{
    public abstract class TimeChannel
    {
        private const float DefaultScale = 1f;
        private const float PausedScale = 0f;
        private const float MinScale = 0f;

        private static readonly ReadOnlyCollection<TimeChannel> _emptyChildren = Array.AsReadOnly(Array.Empty<TimeChannel>());

        private readonly string _name;
        private readonly string _path;
        private readonly TimeChannel? _parent;

        private TimeChannel[] _children = Array.Empty<TimeChannel>();
        private ReadOnlyCollection<TimeChannel> _childrenView = _emptyChildren;
        private bool _isAttached;
        private bool _isGloballyPaused;

        private float _scale = DefaultScale;
        private float _unpausedEffectiveScale = DefaultScale;
        private float _effectiveScale = DefaultScale;
        private bool _isPaused;
        private bool _isEffectivelyPaused;
        private float _deltaTime;
        private double _elapsedTime;

        protected TimeChannel(string name, string path, TimeChannel? parent)
        {
            _name = name ?? throw new ArgumentNullException(nameof(name));
            _path = path ?? throw new ArgumentNullException(nameof(path));
            _parent = parent;
        }

        public string Name => _name;

        public string Path => _path;

        public TimeChannel? Parent => _parent;

        public IReadOnlyList<TimeChannel> Children => _childrenView;

        public float Scale
        {
            get => _scale;
            set
            {
                if (!(value >= MinScale && value < float.PositiveInfinity))
                {
                    throw CreateInvalidScaleException(value);
                }

                if (_scale == value)
                {
                    return;
                }

                _scale = value;
                ScaleChanged?.Invoke(value);

                var parentUnpausedScale = _parent is not null ? _parent._unpausedEffectiveScale : DefaultScale;
                PropagateScale(parentUnpausedScale);
            }
        }

        public float EffectiveScale => _effectiveScale;

        public bool IsPaused
        {
            get => _isPaused;
            set
            {
                if (_isPaused == value)
                {
                    return;
                }

                _isPaused = value;
                IsPausedChanged?.Invoke(value);

                var parentEffectivelyPaused = _parent is not null ? _parent._isEffectivelyPaused : _isGloballyPaused;
                PropagatePause(parentEffectivelyPaused);
            }
        }

        public bool IsEffectivelyPaused => _isEffectivelyPaused;

        public float DeltaTime => _deltaTime;

        public double ElapsedTime => _elapsedTime;

        public event Action<float>? ScaleChanged;

        public event Action<float>? EffectiveScaleChanged;

        public event Action<bool>? IsPausedChanged;

        public event Action<bool>? IsEffectivelyPausedChanged;

        internal TimeChannel[] ChildArray => _children;

        public void Pause() => IsPaused = true;

        public void Resume() => IsPaused = false;

        [EditorBrowsable(EditorBrowsableState.Never)]
        protected void InitializeChildren(TimeChannel[] children)
        {
            if (children is null)
            {
                throw new ArgumentNullException(nameof(children));
            }

            if (_isAttached || _children.Length > 0)
            {
                throw new InvalidOperationException($"Children for channel '{_path}' have already been initialized.");
            }

            if (children.Length == 0)
            {
                return;
            }

            _children = children;
            _childrenView = Array.AsReadOnly(children);
        }

        internal void MarkAttached()
        {
            if (_isAttached)
            {
                throw new InvalidOperationException($"Channel '{_path}' is already attached to a tree.");
            }

            _isAttached = true;
        }

        internal void SetGlobalPaused(bool globallyPaused)
        {
            _isGloballyPaused = globallyPaused;
            PropagatePause(globallyPaused);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Advance(float unscaledDeltaTime)
        {
            // 実効ポーズ時は不変条件として _effectiveScale == 0f が保たれるため分岐を持たない。
            var delta = unscaledDeltaTime * _effectiveScale;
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

        // 遅延評価（ダーティフラグ）ではなく変更時の即時トップダウン伝播を採ることで、読み取りを単一ロードに保ちイベント発火も同期化する。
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
                EffectiveScaleChanged?.Invoke(newEffective);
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
                EffectiveScaleChanged?.Invoke(newEffectiveScale);
            }

            IsEffectivelyPausedChanged?.Invoke(newEffectivelyPaused);

            var children = _children;
            for (var i = 0; i < children.Length; i++)
            {
                children[i].PropagatePause(newEffectivelyPaused);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static ArgumentOutOfRangeException CreateInvalidScaleException(float value)
        {
            return new ArgumentOutOfRangeException(nameof(value), value, "Time scale must be a non-negative finite number.");
        }
    }
}
