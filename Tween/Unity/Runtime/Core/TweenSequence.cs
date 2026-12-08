using System;
using System.Collections.Generic;
using UnityKits.Tween.Internal;

namespace UnityKits.Tween
{
    public sealed class TweenSequenceBuilder
    {
        private readonly TweenRunner _runner;
        private readonly List<SequenceItem> _items = new List<SequenceItem>(8);
        private float _cursorTime;
        private float _lastAppendStartTime;
        private float _totalDuration;
        private float _delay;
        private int _loops = 1;
        private LoopType _loopType = LoopType.Restart;
        private TweenTimeMode _timeMode = TweenTimeMode.Scaled;
        private TweenUpdateTiming _updateTiming = TweenUpdateTiming.Update;
        private ITweenClock? _clock;
        private object? _linkTarget;
        private Action? _onComplete;
        private Action? _onCancel;
        private bool _played;

        internal TweenSequenceBuilder(TweenRunner runner)
        {
            _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        }

        public TweenSequenceBuilder Append(TweenHandle handle)
        {
            ThrowIfPlayed();
            if (!handle.IsActive)
            {
                return this;
            }

            _runner.MarkManagedBySequence(handle);
            var itemDuration = _runner.GetTotalDuration(handle);
            _lastAppendStartTime = _cursorTime;
            _items.Add(SequenceItem.ForTween(_cursorTime, itemDuration, handle));
            _cursorTime += itemDuration;
            if (_cursorTime > _totalDuration)
            {
                _totalDuration = _cursorTime;
            }

            return this;
        }

        public TweenSequenceBuilder Join(TweenHandle handle)
        {
            ThrowIfPlayed();
            if (!handle.IsActive)
            {
                return this;
            }

            _runner.MarkManagedBySequence(handle);
            var itemDuration = _runner.GetTotalDuration(handle);
            var startTime = _lastAppendStartTime;
            _items.Add(SequenceItem.ForTween(startTime, itemDuration, handle));
            var endTime = startTime + itemDuration;
            if (endTime > _cursorTime)
            {
                _cursorTime = endTime;
            }

            if (endTime > _totalDuration)
            {
                _totalDuration = endTime;
            }

            return this;
        }

        public TweenSequenceBuilder AppendInterval(float duration)
        {
            ThrowIfPlayed();
            if (float.IsNaN(duration) || duration < 0f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(duration),
                    duration,
                    "Interval duration must be non-negative."
                );
            }

            _lastAppendStartTime = _cursorTime;
            _cursorTime += duration;
            if (_cursorTime > _totalDuration)
            {
                _totalDuration = _cursorTime;
            }

            return this;
        }

        public TweenSequenceBuilder AppendCallback(Action callback)
        {
            ThrowIfPlayed();
            if (callback is null)
            {
                throw new ArgumentNullException(nameof(callback));
            }

            _lastAppendStartTime = _cursorTime;
            _items.Add(SequenceItem.ForCallback(_cursorTime, callback));
            return this;
        }

        public TweenSequenceBuilder SetDelay(float delay)
        {
            ThrowIfPlayed();
            if (float.IsNaN(delay) || delay < 0f)
            {
                throw new ArgumentOutOfRangeException(nameof(delay), delay, "Delay must be non-negative.");
            }

            _delay = delay;
            return this;
        }

        public TweenSequenceBuilder SetLoops(int loops, LoopType loopType = LoopType.Restart)
        {
            ThrowIfPlayed();
            _loops = loops;
            _loopType = loopType;
            return this;
        }

        public TweenSequenceBuilder SetTimeMode(TweenTimeMode timeMode)
        {
            ThrowIfPlayed();
            _timeMode = timeMode;
            return this;
        }

        public TweenSequenceBuilder SetUpdateTiming(TweenUpdateTiming timing)
        {
            ThrowIfPlayed();
            _updateTiming = timing;
            return this;
        }

        public TweenSequenceBuilder SetClock(ITweenClock? clock)
        {
            ThrowIfPlayed();
            _clock = clock;
            return this;
        }

        public TweenSequenceBuilder SetLink(object? target)
        {
            ThrowIfPlayed();
            _linkTarget = target;
            return this;
        }

        public TweenSequenceBuilder OnComplete(Action? callback)
        {
            ThrowIfPlayed();
            _onComplete = callback;
            return this;
        }

        public TweenSequenceBuilder OnCancel(Action? callback)
        {
            ThrowIfPlayed();
            _onCancel = callback;
            return this;
        }

        public TweenHandle Play()
        {
            ThrowIfPlayed();
            _played = true;

            var data = new SequenceData(_items.ToArray(), _totalDuration);
            var handle = _runner.StartSequence(
                data,
                _delay,
                _loops,
                _loopType,
                _timeMode,
                _updateTiming,
                _clock,
                _linkTarget,
                _onComplete,
                _onCancel
            );
            return handle;
        }

        private void ThrowIfPlayed()
        {
            if (_played)
            {
                throw new InvalidOperationException("TweenSequenceBuilder has already been played.");
            }
        }
    }

    internal struct SequenceItem
    {
        public float StartTime;
        public float Duration;
        public TweenHandle ChildHandle;
        public Action? Callback;
        public bool Triggered;

        public bool IsCallback => Callback is not null;

        public static SequenceItem ForTween(float startTime, float duration, TweenHandle handle)
        {
            return new SequenceItem
            {
                StartTime = startTime,
                Duration = duration,
                ChildHandle = handle,
                Callback = null,
                Triggered = false,
            };
        }

        public static SequenceItem ForCallback(float startTime, Action callback)
        {
            return new SequenceItem
            {
                StartTime = startTime,
                Duration = 0f,
                ChildHandle = default,
                Callback = callback,
                Triggered = false,
            };
        }
    }

    internal sealed class SequenceData
    {
        public readonly SequenceItem[] Items;
        public readonly float TotalDuration;

        public SequenceData(SequenceItem[] items, float totalDuration)
        {
            Items = items;
            TotalDuration = totalDuration;
        }
    }
}
