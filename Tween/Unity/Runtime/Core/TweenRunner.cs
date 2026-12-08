using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.Tween.Internal;
#if UNITY_5_3_OR_NEWER
using UnityEngine;
#endif

namespace UnityKits.Tween
{
    public sealed partial class TweenRunner : IDisposable
    {
        private const int MaxReentrancyDepth = 16;

        private static readonly object _registryLock = new object();
        private static TweenRunner?[] _runners = new TweenRunner?[16];
        private static TweenRunner? _defaultRunner;

        private readonly ushort _runnerId;
        private readonly TweenStorage<EmptyValue> _delayStorage = new TweenStorage<EmptyValue>(16);
        private readonly TweenStorage<float> _floatStorage = new TweenStorage<float>(64);
        private readonly TweenStorage<double> _doubleStorage = new TweenStorage<double>(16);
        private readonly TweenStorage<int> _intStorage = new TweenStorage<int>(16);
        private readonly TweenStorage<EmptyValue> _sequenceStorage = new TweenStorage<EmptyValue>(16);
#if UNITY_5_3_OR_NEWER
        private readonly TweenStorage<Vector2> _vector2Storage = new TweenStorage<Vector2>(32);
        private readonly TweenStorage<Vector3> _vector3Storage = new TweenStorage<Vector3>(64);
        private readonly TweenStorage<Quaternion> _quaternionStorage = new TweenStorage<Quaternion>(16);
        private readonly TweenStorage<Color> _colorStorage = new TweenStorage<Color>(32);
        private readonly TweenStorage<Rect> _rectStorage = new TweenStorage<Rect>(8);
#endif

        private readonly SlotTable _slotTable = new SlotTable();
        private readonly List<TweenHandle> _scratchHandles = new List<TweenHandle>(16);

        private bool _disposed;
        private bool _isTicking;
        private int _reentrancyDepth;

        private int _peakActiveCount;
        private long _totalStartedCount;
        private long _totalCompletedCount;
        private long _totalCanceledCount;
        private long _totalReplacedCount;

        public static TweenRunner Default
        {
            get
            {
                var runner = _defaultRunner;
                if (runner is not null && !runner._disposed)
                {
                    return runner;
                }

                lock (_registryLock)
                {
                    if (_defaultRunner is null || _defaultRunner._disposed)
                    {
                        _defaultRunner = new TweenRunner();
                    }

                    runner = _defaultRunner;
                }

#if UNITY_5_3_OR_NEWER
                TweenPlayerLoopDriver.EnsureDefaultRegistered();
#endif
                return runner;
            }
        }

        public TweenRunner()
        {
            _runnerId = RegisterRunner(this);
        }

        public bool IsDisposed => _disposed;

        public int ActiveCount
        {
            get
            {
                var count =
                    _delayStorage.ActiveCount
                    + _floatStorage.ActiveCount
                    + _doubleStorage.ActiveCount
                    + _intStorage.ActiveCount
                    + _sequenceStorage.ActiveCount;
#if UNITY_5_3_OR_NEWER
                count +=
                    _vector2Storage.ActiveCount
                    + _vector3Storage.ActiveCount
                    + _quaternionStorage.ActiveCount
                    + _colorStorage.ActiveCount
                    + _rectStorage.ActiveCount;
#endif
                return count;
            }
        }

        public int PeakActiveCount => _peakActiveCount;

        public int Capacity
        {
            get
            {
                var cap =
                    _delayStorage.Capacity
                    + _floatStorage.Capacity
                    + _doubleStorage.Capacity
                    + _intStorage.Capacity
                    + _sequenceStorage.Capacity;
#if UNITY_5_3_OR_NEWER
                cap +=
                    _vector2Storage.Capacity
                    + _vector3Storage.Capacity
                    + _quaternionStorage.Capacity
                    + _colorStorage.Capacity
                    + _rectStorage.Capacity;
#endif
                return cap;
            }
        }

        public long TotalStartedCount => _totalStartedCount;

        public long TotalCompletedCount => _totalCompletedCount;

        public long TotalCanceledCount => _totalCanceledCount;

        public long TotalReplacedCount => _totalReplacedCount;

        internal int DelayActiveCount => _delayStorage.ActiveCount;

        internal int FloatActiveCount => _floatStorage.ActiveCount;

        internal int DoubleActiveCount => _doubleStorage.ActiveCount;

        internal int IntActiveCount => _intStorage.ActiveCount;

        internal int SequenceActiveCount => _sequenceStorage.ActiveCount;

#if UNITY_5_3_OR_NEWER
        internal int Vector2ActiveCount => _vector2Storage.ActiveCount;

        internal int Vector3ActiveCount => _vector3Storage.ActiveCount;

        internal int QuaternionActiveCount => _quaternionStorage.ActiveCount;

        internal int ColorActiveCount => _colorStorage.ActiveCount;

        internal int RectActiveCount => _rectStorage.ActiveCount;
#endif

        public TweenHandle Delay(float duration, Action? onComplete = null)
        {
            ThrowIfDisposed();
            ValidateDuration(duration);

            var index = _delayStorage.Allocate(out var version);
            ref var entry = ref _delayStorage.GetRef(index);
            entry.Common.Duration = duration;
            entry.Common.HasExplicitFrom = true;
            entry.Common.OnComplete = onComplete;

            OnStarted();
            return new TweenHandle(index, version, StorageKind.Delay, _runnerId);
        }

        public TweenHandle To(float from, float to, float duration, Action<float> setter)
        {
            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return StartCustomValue(
                _floatStorage,
                StorageKind.Float,
                from,
                to,
                duration,
                null,
                setter,
                null,
                TargetBindingKind.CustomDelegate
            );
        }

        public TweenHandle To<TState>(float from, float to, float duration, TState state, Action<TState, float> setter)
            where TState : class
        {
            if (state is null)
            {
                throw new ArgumentNullException(nameof(state));
            }

            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return StartCustomValue(
                _floatStorage,
                StorageKind.Float,
                from,
                to,
                duration,
                state,
                setter,
                StatefulSetterInvoker<TState, float>.Invoke,
                TargetBindingKind.CustomStatefulDelegate
            );
        }

        public TweenHandle To(double from, double to, float duration, Action<double> setter)
        {
            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return StartCustomValue(
                _doubleStorage,
                StorageKind.Double,
                from,
                to,
                duration,
                null,
                setter,
                null,
                TargetBindingKind.CustomDelegate
            );
        }

        public TweenHandle To<TState>(
            double from,
            double to,
            float duration,
            TState state,
            Action<TState, double> setter
        )
            where TState : class
        {
            if (state is null)
            {
                throw new ArgumentNullException(nameof(state));
            }

            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return StartCustomValue(
                _doubleStorage,
                StorageKind.Double,
                from,
                to,
                duration,
                state,
                setter,
                StatefulSetterInvoker<TState, double>.Invoke,
                TargetBindingKind.CustomStatefulDelegate
            );
        }

        public TweenHandle To(int from, int to, float duration, Action<int> setter)
        {
            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return StartCustomValue(
                _intStorage,
                StorageKind.Int,
                from,
                to,
                duration,
                null,
                setter,
                null,
                TargetBindingKind.CustomDelegate
            );
        }

        public TweenHandle To<TState>(int from, int to, float duration, TState state, Action<TState, int> setter)
            where TState : class
        {
            if (state is null)
            {
                throw new ArgumentNullException(nameof(state));
            }

            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return StartCustomValue(
                _intStorage,
                StorageKind.Int,
                from,
                to,
                duration,
                state,
                setter,
                StatefulSetterInvoker<TState, int>.Invoke,
                TargetBindingKind.CustomStatefulDelegate
            );
        }

#if UNITY_5_3_OR_NEWER
        public TweenHandle To(Vector2 from, Vector2 to, float duration, Action<Vector2> setter)
        {
            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return StartCustomValue(
                _vector2Storage,
                StorageKind.Vector2,
                from,
                to,
                duration,
                null,
                setter,
                null,
                TargetBindingKind.CustomDelegate
            );
        }

        public TweenHandle To<TState>(
            Vector2 from,
            Vector2 to,
            float duration,
            TState state,
            Action<TState, Vector2> setter
        )
            where TState : class
        {
            if (state is null)
            {
                throw new ArgumentNullException(nameof(state));
            }

            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return StartCustomValue(
                _vector2Storage,
                StorageKind.Vector2,
                from,
                to,
                duration,
                state,
                setter,
                StatefulSetterInvoker<TState, Vector2>.Invoke,
                TargetBindingKind.CustomStatefulDelegate
            );
        }

        public TweenHandle To(Vector3 from, Vector3 to, float duration, Action<Vector3> setter)
        {
            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return StartCustomValue(
                _vector3Storage,
                StorageKind.Vector3,
                from,
                to,
                duration,
                null,
                setter,
                null,
                TargetBindingKind.CustomDelegate
            );
        }

        public TweenHandle To<TState>(
            Vector3 from,
            Vector3 to,
            float duration,
            TState state,
            Action<TState, Vector3> setter
        )
            where TState : class
        {
            if (state is null)
            {
                throw new ArgumentNullException(nameof(state));
            }

            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return StartCustomValue(
                _vector3Storage,
                StorageKind.Vector3,
                from,
                to,
                duration,
                state,
                setter,
                StatefulSetterInvoker<TState, Vector3>.Invoke,
                TargetBindingKind.CustomStatefulDelegate
            );
        }

        public TweenHandle To(Quaternion from, Quaternion to, float duration, Action<Quaternion> setter)
        {
            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return StartCustomValue(
                _quaternionStorage,
                StorageKind.Quaternion,
                from,
                to,
                duration,
                null,
                setter,
                null,
                TargetBindingKind.CustomDelegate
            );
        }

        public TweenHandle To<TState>(
            Quaternion from,
            Quaternion to,
            float duration,
            TState state,
            Action<TState, Quaternion> setter
        )
            where TState : class
        {
            if (state is null)
            {
                throw new ArgumentNullException(nameof(state));
            }

            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return StartCustomValue(
                _quaternionStorage,
                StorageKind.Quaternion,
                from,
                to,
                duration,
                state,
                setter,
                StatefulSetterInvoker<TState, Quaternion>.Invoke,
                TargetBindingKind.CustomStatefulDelegate
            );
        }

        public TweenHandle To(Color from, Color to, float duration, Action<Color> setter)
        {
            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return StartCustomValue(
                _colorStorage,
                StorageKind.Color,
                from,
                to,
                duration,
                null,
                setter,
                null,
                TargetBindingKind.CustomDelegate
            );
        }

        public TweenHandle To<TState>(Color from, Color to, float duration, TState state, Action<TState, Color> setter)
            where TState : class
        {
            if (state is null)
            {
                throw new ArgumentNullException(nameof(state));
            }

            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return StartCustomValue(
                _colorStorage,
                StorageKind.Color,
                from,
                to,
                duration,
                state,
                setter,
                StatefulSetterInvoker<TState, Color>.Invoke,
                TargetBindingKind.CustomStatefulDelegate
            );
        }

        public TweenHandle To(Rect from, Rect to, float duration, Action<Rect> setter)
        {
            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return StartCustomValue(
                _rectStorage,
                StorageKind.Rect,
                from,
                to,
                duration,
                null,
                setter,
                null,
                TargetBindingKind.CustomDelegate
            );
        }

        public TweenHandle To<TState>(Rect from, Rect to, float duration, TState state, Action<TState, Rect> setter)
            where TState : class
        {
            if (state is null)
            {
                throw new ArgumentNullException(nameof(state));
            }

            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return StartCustomValue(
                _rectStorage,
                StorageKind.Rect,
                from,
                to,
                duration,
                state,
                setter,
                StatefulSetterInvoker<TState, Rect>.Invoke,
                TargetBindingKind.CustomStatefulDelegate
            );
        }
#endif

        public TweenSequenceBuilder Sequence()
        {
            ThrowIfDisposed();
            return new TweenSequenceBuilder(this);
        }

        public TweenTargetScope ForTarget(object target)
        {
            ThrowIfDisposed();
            if (target is null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            return new TweenTargetScope(this, TargetKey.FromObject(target));
        }

        public void Tick(float deltaTime)
        {
            Tick(deltaTime, deltaTime, TweenUpdateTiming.Update);
        }

        public void Tick(float deltaTime, float unscaledDeltaTime, TweenUpdateTiming timing = TweenUpdateTiming.Update)
        {
            if (_disposed)
            {
                return;
            }

            if (float.IsNaN(deltaTime) || deltaTime < 0f)
            {
                deltaTime = 0f;
            }

            if (float.IsNaN(unscaledDeltaTime) || unscaledDeltaTime < 0f)
            {
                unscaledDeltaTime = 0f;
            }

            var wasTicking = _isTicking;
            _isTicking = true;
            try
            {
                TickDelayStorage(deltaTime, unscaledDeltaTime, timing);
                TickFloatStorage(deltaTime, unscaledDeltaTime, timing);
                TickDoubleStorage(deltaTime, unscaledDeltaTime, timing);
                TickIntStorage(deltaTime, unscaledDeltaTime, timing);
#if UNITY_5_3_OR_NEWER
                TickVector2Storage(deltaTime, unscaledDeltaTime, timing);
                TickVector3Storage(deltaTime, unscaledDeltaTime, timing);
                TickQuaternionStorage(deltaTime, unscaledDeltaTime, timing);
                TickColorStorage(deltaTime, unscaledDeltaTime, timing);
                TickRectStorage(deltaTime, unscaledDeltaTime, timing);
#endif
                TickSequenceStorage(deltaTime, unscaledDeltaTime, timing);
            }
            finally
            {
                _isTicking = wasTicking;
                if (!_isTicking)
                {
                    CompactAllStorages();
                }
            }
        }

        public void CancelAll()
        {
            if (_disposed)
            {
                return;
            }

            CollectAllActiveHandles(_scratchHandles);
            var snapshot = _scratchHandles.ToArray();
            _scratchHandles.Clear();

            for (var i = 0; i < snapshot.Length; i++)
            {
                Cancel(snapshot[i]);
            }
        }

        public void CompleteAll()
        {
            if (_disposed)
            {
                return;
            }

            CollectAllActiveHandles(_scratchHandles);
            var snapshot = _scratchHandles.ToArray();
            _scratchHandles.Clear();

            for (var i = 0; i < snapshot.Length; i++)
            {
                Complete(snapshot[i]);
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            ClearWithoutCallbacks();
            _disposed = true;
            UnregisterRunner(_runnerId, this);
        }

        internal void ClearWithoutCallbacks()
        {
            NotifyAllWaitersCanceled();
            _delayStorage.ClearAll();
            _floatStorage.ClearAll();
            _doubleStorage.ClearAll();
            _intStorage.ClearAll();
            _sequenceStorage.ClearAll();
#if UNITY_5_3_OR_NEWER
            _vector2Storage.ClearAll();
            _vector3Storage.ClearAll();
            _quaternionStorage.ClearAll();
            _colorStorage.ClearAll();
            _rectStorage.ClearAll();
#endif
            _slotTable.Clear();
            _scratchHandles.Clear();
        }

        internal static void ResetDefaultStaticState()
        {
            lock (_registryLock)
            {
                if (_defaultRunner is not null)
                {
                    _defaultRunner.ClearWithoutCallbacks();
                    _defaultRunner._disposed = true;
                    UnregisterRunnerUnlocked(_defaultRunner._runnerId, _defaultRunner);
                    _defaultRunner = null;
                }
            }

            TweenValueTaskSource.ClearPool();
        }

        internal static bool TryGetById(ushort runnerId, out TweenRunner runner)
        {
            var runners = _runners;
            if (runnerId > 0 && runnerId < runners.Length)
            {
                var found = runners[runnerId];
                if (found is not null && !found._disposed)
                {
                    runner = found;
                    return true;
                }
            }

            runner = null!;
            return false;
        }

        private static ushort RegisterRunner(TweenRunner runner)
        {
            lock (_registryLock)
            {
                for (var i = 1; i < _runners.Length; i++)
                {
                    if (_runners[i] is null)
                    {
                        _runners[i] = runner;
                        return (ushort)i;
                    }
                }

                var oldLen = _runners.Length;
                if (oldLen >= ushort.MaxValue)
                {
                    throw new InvalidOperationException("Too many active TweenRunner instances.");
                }

                var newLen = Math.Min(oldLen * 2, ushort.MaxValue);
                Array.Resize(ref _runners, newLen);
                _runners[oldLen] = runner;
                return (ushort)oldLen;
            }
        }

        private static void UnregisterRunner(ushort runnerId, TweenRunner runner)
        {
            lock (_registryLock)
            {
                UnregisterRunnerUnlocked(runnerId, runner);
            }
        }

        private static void UnregisterRunnerUnlocked(ushort runnerId, TweenRunner runner)
        {
            if (runnerId > 0 && runnerId < _runners.Length && ReferenceEquals(_runners[runnerId], runner))
            {
                _runners[runnerId] = null;
            }
        }

        private TweenHandle StartCustomValue<TValue>(
            TweenStorage<TValue> storage,
            StorageKind kind,
            TValue from,
            TValue to,
            float duration,
            object? state,
            Delegate setter,
            Delegate? statefulInvoker,
            TargetBindingKind bindingKind
        )
            where TValue : struct
        {
            ThrowIfDisposed();
            ValidateDuration(duration);

            var index = storage.Allocate(out var version);
            ref var entry = ref storage.GetRef(index);
            entry.StartValue = from;
            entry.EndValue = to;
            entry.Common.Duration = duration;
            entry.Common.HasExplicitFrom = true;
            entry.Common.BindingKind = bindingKind;
            entry.Common.State = state;
            entry.Common.Setter = setter;
            entry.Common.StatefulInvoker = statefulInvoker;

            OnStarted();
            return new TweenHandle(index, version, kind, _runnerId);
        }

        private static class StatefulSetterInvoker<TState, TValue>
            where TState : class
        {
            public static readonly Action<Delegate, object, TValue> Invoke = static (del, state, value) =>
                ((Action<TState, TValue>)del).Invoke((TState)state, value);
        }

        private void OnStarted()
        {
            _totalStartedCount++;
            var active = ActiveCount;
            if (active > _peakActiveCount)
            {
                _peakActiveCount = active;
            }
        }

        private void ThrowIfDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException(nameof(TweenRunner));
            }
        }

        private static void ValidateDuration(float duration)
        {
            if (float.IsNaN(duration) || float.IsInfinity(duration) || duration < 0f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(duration),
                    duration,
                    "Duration must be a non-negative finite number."
                );
            }
        }

        private void CompactAllStorages()
        {
            _delayStorage.CompactIfNeeded();
            _floatStorage.CompactIfNeeded();
            _doubleStorage.CompactIfNeeded();
            _intStorage.CompactIfNeeded();
            _sequenceStorage.CompactIfNeeded();
#if UNITY_5_3_OR_NEWER
            _vector2Storage.CompactIfNeeded();
            _vector3Storage.CompactIfNeeded();
            _quaternionStorage.CompactIfNeeded();
            _colorStorage.CompactIfNeeded();
            _rectStorage.CompactIfNeeded();
#endif
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float ResolveDeltaTime(in TweenCommonData common, float deltaTime, float unscaledDeltaTime)
        {
            if (common.Clock is not null)
            {
                var cd = common.Clock.DeltaTime;
                return float.IsNaN(cd) || cd < 0f ? 0f : cd;
            }

            return common.TimeMode == TweenTimeMode.Unscaled ? unscaledDeltaTime : deltaTime;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float EvaluateEase(in TweenCommonData common, float t)
        {
#if UNITY_5_3_OR_NEWER
            if (common.CustomCurve is not null)
            {
                return common.CustomCurve.Evaluate(t);
            }
#endif
            return EaseFunctions.Evaluate(common.Ease, t);
        }

        private static bool AdvanceTiming(
            ref TweenCommonData common,
            float dt,
            out float easedProgress,
            out int loopIndex
        )
        {
            if (common.Delay > 0f)
            {
                if (dt < common.Delay)
                {
                    common.Delay -= dt;
                    easedProgress = 0f;
                    loopIndex = 0;
                    return false;
                }

                dt -= common.Delay;
                common.Delay = 0f;
            }

            if (common.Duration <= 0f)
            {
                loopIndex = common.Loops > 0 ? common.Loops - 1 : common.CompletedLoops;
                var finalT = common.LoopType == LoopType.Yoyo && (loopIndex & 1) == 1 ? 0f : 1f;
                easedProgress = EvaluateEase(in common, finalT);
                return true;
            }

            common.Elapsed += dt;
            while (common.Elapsed >= common.Duration)
            {
                common.CompletedLoops++;
                if (common.Loops > 0 && common.CompletedLoops >= common.Loops)
                {
                    loopIndex = common.Loops - 1;
                    var finalT = common.LoopType == LoopType.Yoyo && (loopIndex & 1) == 1 ? 0f : 1f;
                    easedProgress = EvaluateEase(in common, finalT);
                    return true;
                }

                common.Elapsed -= common.Duration;
            }

            loopIndex = common.CompletedLoops;
            var rawT = common.Elapsed / common.Duration;
            if (common.LoopType == LoopType.Yoyo && (loopIndex & 1) == 1)
            {
                rawT = 1f - rawT;
            }

            easedProgress = EvaluateEase(in common, rawT);
            return false;
        }

        private static void NotifyWaiters(ITweenWaiterNode? head, bool completed)
        {
            var current = head;
            while (current is not null)
            {
                var next = current.Next;
                current.Next = null;
                if (completed)
                {
                    current.NotifyCompleted();
                }
                else
                {
                    current.NotifyCanceled();
                }

                current = next;
            }
        }
    }
}
