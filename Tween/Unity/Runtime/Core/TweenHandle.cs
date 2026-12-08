using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.Tween.Internal;
#if UNITY_5_3_OR_NEWER
using UnityEngine;
#endif

namespace UnityKits.Tween
{
    public readonly struct TweenHandle : IEquatable<TweenHandle>
    {
        private readonly int _index;
        private readonly int _version;
        private readonly StorageKind _kind;
        private readonly uint _runnerId;

        internal TweenHandle(int index, int version, StorageKind kind, uint runnerId)
        {
            _index = index;
            _version = version;
            _kind = kind;
            _runnerId = runnerId;
        }

        internal int Index => _index;

        internal int Version => _version;

        internal StorageKind Kind => _kind;

        internal uint RunnerId => _runnerId;

        public bool IsValid => _version > 0 && _kind != StorageKind.None && _runnerId > 0;

        public bool IsActive => TryGetRunner(out var runner) && runner.IsActive(this);

        public bool IsPaused => TryGetRunner(out var runner) && runner.IsPaused(this);

        public void Pause()
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetPaused(this, true);
            }
        }

        public void Resume()
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetPaused(this, false);
            }
        }

        public void Cancel()
        {
            if (TryGetRunner(out var runner))
            {
                runner.Cancel(this);
            }
        }

        public void Kill() => Cancel();

        public void Complete()
        {
            if (TryGetRunner(out var runner))
            {
                runner.Complete(this);
            }
        }

        public TweenHandle SetEase(Ease ease)
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetEase(this, ease);
            }

            return this;
        }

#if UNITY_5_3_OR_NEWER
        public TweenHandle SetEase(AnimationCurve? curve)
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetEaseCurve(this, curve);
            }

            return this;
        }
#endif

        public TweenHandle SetDelay(float delay)
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetDelay(this, delay);
            }

            return this;
        }

        public TweenHandle SetLoops(int loops, LoopType loopType = LoopType.Restart)
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetLoops(this, loops, loopType);
            }

            return this;
        }

        public TweenHandle SetTimeMode(TweenTimeMode timeMode)
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetTimeMode(this, timeMode);
            }

            return this;
        }

        public TweenHandle SetUpdateTiming(TweenUpdateTiming timing)
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetUpdateTiming(this, timing);
            }

            return this;
        }

        public TweenHandle SetClock(ITweenClock? clock)
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetClock(this, clock);
            }

            return this;
        }

        public TweenHandle SetLink(object? target)
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetLink(this, target);
            }

            return this;
        }

        public TweenHandle SetProperty(TweenProperty property)
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetProperty(this, property);
            }

            return this;
        }

        public TweenHandle ReplacePrevious(ReplaceBehavior behavior = ReplaceBehavior.Cancel)
        {
            if (TryGetRunner(out var runner))
            {
                runner.ReplacePrevious(this, behavior);
            }

            return this;
        }

        public TweenHandle ReplacePrevious(
            object target,
            TweenProperty property,
            ReplaceBehavior behavior = ReplaceBehavior.Cancel
        )
        {
            if (target is null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            if (TryGetRunner(out var runner))
            {
                runner.SetLink(this, target);
                runner.SetProperty(this, property);
                runner.ReplacePrevious(this, behavior);
            }

            return this;
        }

        public TweenHandle OnComplete(Action? callback)
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetOnComplete(this, callback);
            }

            return this;
        }

        public TweenHandle OnCancel(Action? callback)
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetOnCancel(this, callback);
            }

            return this;
        }

        public TweenHandle From(float startValue)
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetFromFloat(this, startValue);
            }

            return this;
        }

        public TweenHandle From(double startValue)
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetFromDouble(this, startValue);
            }

            return this;
        }

        public TweenHandle From(int startValue)
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetFromInt(this, startValue);
            }

            return this;
        }

#if UNITY_5_3_OR_NEWER
        public TweenHandle From(Vector2 startValue)
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetFromVector2(this, startValue);
            }

            return this;
        }

        public TweenHandle From(Vector3 startValue)
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetFromVector3(this, startValue);
            }

            return this;
        }

        public TweenHandle From(Vector4 startValue)
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetFromVector4(this, startValue);
            }

            return this;
        }

        public TweenHandle From(Quaternion startValue)
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetFromQuaternion(this, startValue);
            }

            return this;
        }

        public TweenHandle From(Color startValue)
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetFromColor(this, startValue);
            }

            return this;
        }

        public TweenHandle From(Rect startValue)
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetFromRect(this, startValue);
            }

            return this;
        }

        public TweenHandle CancelOnDetach()
        {
            if (TryGetRunner(out var runner))
            {
                runner.SetCancelOnDetach(this);
            }

            return this;
        }
#endif

        public ValueTask ToValueTask(CancellationToken cancellationToken = default) =>
            ToValueTask(cancelTweenOnToken: true, cancellationToken);

        public ValueTask ToValueTask(bool cancelTweenOnToken, CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                if (cancelTweenOnToken)
                {
                    Cancel();
                }

                return new ValueTask(Task.FromCanceled(cancellationToken));
            }

            if (!TryGetRunner(out var runner))
            {
                return default;
            }

            return runner.ToValueTask(this, cancelTweenOnToken, cancellationToken);
        }

#pragma warning disable CA2012
        public ValueTaskAwaiter GetAwaiter() => ToValueTask().GetAwaiter();
#pragma warning restore CA2012

        internal bool TryGetRunner(out TweenRunner runner)
        {
            if (!IsValid)
            {
                runner = null!;
                return false;
            }

            return TweenRunner.TryGetById(RunnerId, out runner);
        }

        public bool Equals(TweenHandle other) =>
            Index == other.Index && Version == other.Version && Kind == other.Kind && RunnerId == other.RunnerId;

        public override bool Equals(object? obj) => obj is TweenHandle other && Equals(other);

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = Index;
                hash = (hash * 397) ^ Version;
                hash = (hash * 397) ^ (int)Kind;
                hash = (hash * 397) ^ (int)RunnerId;
                return hash;
            }
        }

        public static bool operator ==(TweenHandle left, TweenHandle right) => left.Equals(right);

        public static bool operator !=(TweenHandle left, TweenHandle right) => !left.Equals(right);
    }
}
