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
        private const int RunnerSlotBits = 12;
        private const int RunnerSlotMask = (1 << RunnerSlotBits) - 1;
        private const int MaxRunnerSlots = RunnerSlotMask; // 4095 concurrent runners

        private struct RunnerSlot
        {
            public uint RunnerId;
            public uint Generation;
            public WeakReference<TweenRunner>? WeakRef;
        }

        private static readonly object _registryLock = new object();
        private static RunnerSlot[] _runners = new RunnerSlot[16];
        private static TweenRunner? _defaultRunner;

        /// <summary>
        /// ユーザーのトゥイーンセッター、コールバック、またはウェイターの継続処理が例外をスローしたときに呼び出される任意のフック（Unity では未設定の場合、例外は <see cref="UnityEngine.Debug.LogException(Exception)"/> で記録）
        /// </summary>
        public static Action<Exception>? UnhandledException { get; set; }

        private readonly uint _runnerId;
        private readonly int _ownerThreadId;
        private readonly object _pendingCancelLock = new object();
        private readonly Queue<TweenHandle> _pendingCancels = new Queue<TweenHandle>(8);
        private readonly TweenStorage<EmptyValue> _delayStorage = new TweenStorage<EmptyValue>(16);
        private readonly TweenStorage<float> _floatStorage = new TweenStorage<float>(64);
        private readonly TweenStorage<double> _doubleStorage = new TweenStorage<double>(16);
        private readonly TweenStorage<int> _intStorage = new TweenStorage<int>(16);
        private readonly TweenStorage<EmptyValue> _sequenceStorage = new TweenStorage<EmptyValue>(16);
#if UNITY_5_3_OR_NEWER
        private readonly TweenStorage<Vector2> _vector2Storage = new TweenStorage<Vector2>(32);
        private readonly TweenStorage<Vector3> _vector3Storage = new TweenStorage<Vector3>(64);
        private readonly TweenStorage<Vector4> _vector4Storage = new TweenStorage<Vector4>(16);
        private readonly TweenStorage<Quaternion> _quaternionStorage = new TweenStorage<Quaternion>(16);
        private readonly TweenStorage<Color> _colorStorage = new TweenStorage<Color>(32);
        private readonly TweenStorage<Rect> _rectStorage = new TweenStorage<Rect>(8);
#endif

        private readonly SlotTable _slotTable = new SlotTable();
        private readonly List<TweenHandle> _scratchHandles = new List<TweenHandle>(16);

        private bool _disposed;
        private bool _isTicking;
        private int _reentrancyDepth;

        internal event Action? OnTweenStarted;

        internal Func<object, bool>? TargetAlivePredicate { get; set; }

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
            _ownerThreadId = Environment.CurrentManagedThreadId;
            _runnerId = RegisterRunner(this);
        }

        internal static bool TryGetDefault(out TweenRunner runner)
        {
            var found = _defaultRunner;
            if (found is not null && !found._disposed)
            {
                runner = found;
                return true;
            }

            runner = null!;
            return false;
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
                    + _vector4Storage.ActiveCount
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
                    + _vector4Storage.Capacity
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

        internal int Vector4ActiveCount => _vector4Storage.ActiveCount;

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

        public TweenHandle To(Vector4 from, Vector4 to, float duration, Action<Vector4> setter)
        {
            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            return StartCustomValue(
                _vector4Storage,
                StorageKind.Vector4,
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
            Vector4 from,
            Vector4 to,
            float duration,
            TState state,
            Action<TState, Vector4> setter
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
                _vector4Storage,
                StorageKind.Vector4,
                from,
                to,
                duration,
                state,
                setter,
                StatefulSetterInvoker<TState, Vector4>.Invoke,
                TargetBindingKind.CustomStatefulDelegate
            );
        }

        public TweenHandle To<TState>(
            TState state,
            Func<TState, Vector2> getter,
            Vector2 to,
            float duration,
            Action<TState, Vector2> setter
        )
            where TState : class =>
            StartCustomLazyValue(_vector2Storage, StorageKind.Vector2, state, getter, to, duration, setter);

        public TweenHandle To<TState>(
            TState state,
            Func<TState, Vector3> getter,
            Vector3 to,
            float duration,
            Action<TState, Vector3> setter
        )
            where TState : class =>
            StartCustomLazyValue(_vector3Storage, StorageKind.Vector3, state, getter, to, duration, setter);

        public TweenHandle To<TState>(
            TState state,
            Func<TState, Vector4> getter,
            Vector4 to,
            float duration,
            Action<TState, Vector4> setter
        )
            where TState : class =>
            StartCustomLazyValue(_vector4Storage, StorageKind.Vector4, state, getter, to, duration, setter);

        public TweenHandle To<TState>(
            TState state,
            Func<TState, Quaternion> getter,
            Quaternion to,
            float duration,
            Action<TState, Quaternion> setter
        )
            where TState : class =>
            StartCustomLazyValue(_quaternionStorage, StorageKind.Quaternion, state, getter, to, duration, setter);

        public TweenHandle To<TState>(
            TState state,
            Func<TState, Color> getter,
            Color to,
            float duration,
            Action<TState, Color> setter
        )
            where TState : class =>
            StartCustomLazyValue(_colorStorage, StorageKind.Color, state, getter, to, duration, setter);

        public TweenHandle To<TState>(
            TState state,
            Func<TState, Rect> getter,
            Rect to,
            float duration,
            Action<TState, Rect> setter
        )
            where TState : class =>
            StartCustomLazyValue(_rectStorage, StorageKind.Rect, state, getter, to, duration, setter);
#endif

        public TweenHandle To<TState>(
            TState state,
            Func<TState, float> getter,
            float to,
            float duration,
            Action<TState, float> setter
        )
            where TState : class =>
            StartCustomLazyValue(_floatStorage, StorageKind.Float, state, getter, to, duration, setter);

        public TweenHandle To<TState>(
            TState state,
            Func<TState, double> getter,
            double to,
            float duration,
            Action<TState, double> setter
        )
            where TState : class =>
            StartCustomLazyValue(_doubleStorage, StorageKind.Double, state, getter, to, duration, setter);

        public TweenHandle To<TState>(
            TState state,
            Func<TState, int> getter,
            int to,
            float duration,
            Action<TState, int> setter
        )
            where TState : class =>
            StartCustomLazyValue(_intStorage, StorageKind.Int, state, getter, to, duration, setter);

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

            DrainPendingCancels();

            if (IsNonFiniteOrNegative(deltaTime))
            {
                deltaTime = 0f;
            }

            if (IsNonFiniteOrNegative(unscaledDeltaTime))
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
                TickVector4Storage(deltaTime, unscaledDeltaTime, timing);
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

            var startIndex = _scratchHandles.Count;
            try
            {
                AppendAllActiveHandles(_scratchHandles);
                var endIndex = _scratchHandles.Count;
                for (var i = startIndex; i < endIndex; i++)
                {
                    Cancel(_scratchHandles[i]);
                }
            }
            finally
            {
                if (_scratchHandles.Count > startIndex)
                {
                    _scratchHandles.RemoveRange(startIndex, _scratchHandles.Count - startIndex);
                }
            }
        }

        public void CompleteAll()
        {
            if (_disposed)
            {
                return;
            }

            var startIndex = _scratchHandles.Count;
            try
            {
                AppendAllActiveHandles(_scratchHandles);
                var endIndex = _scratchHandles.Count;
                for (var i = startIndex; i < endIndex; i++)
                {
                    Complete(_scratchHandles[i]);
                }
            }
            finally
            {
                if (_scratchHandles.Count > startIndex)
                {
                    _scratchHandles.RemoveRange(startIndex, _scratchHandles.Count - startIndex);
                }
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
#if UNITY_5_3_OR_NEWER
            TweenPlayerLoopDriver.DetachRunner(this);
#endif
        }

        internal void CancelFromAnyThread(TweenHandle handle)
        {
            if (_disposed)
            {
                return;
            }

            if (Environment.CurrentManagedThreadId == _ownerThreadId)
            {
                Cancel(handle);
                return;
            }

            lock (_pendingCancelLock)
            {
                if (!_disposed)
                {
                    _pendingCancels.Enqueue(handle);
                }
            }
        }

        private void DrainPendingCancels()
        {
            while (true)
            {
                TweenHandle handle;
                lock (_pendingCancelLock)
                {
                    if (_pendingCancels.Count == 0)
                    {
                        return;
                    }

                    handle = _pendingCancels.Dequeue();
                }

                Cancel(handle);
            }
        }

        internal void ClearWithoutCallbacks()
        {
            lock (_pendingCancelLock)
            {
                _pendingCancels.Clear();
            }

            NotifyAllWaitersCanceled();
            _delayStorage.ClearAll();
            _floatStorage.ClearAll();
            _doubleStorage.ClearAll();
            _intStorage.ClearAll();
            _sequenceStorage.ClearAll();
#if UNITY_5_3_OR_NEWER
            _vector2Storage.ClearAll();
            _vector3Storage.ClearAll();
            _vector4Storage.ClearAll();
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

                for (var i = 1; i < _runners.Length; i++)
                {
                    if (_runners[i].WeakRef is not null && !_runners[i].WeakRef!.TryGetTarget(out _))
                    {
                        _runners[i].RunnerId = 0;
                        _runners[i].WeakRef = null;
                    }
                }
            }

            TweenValueTaskSource.ClearPool();
        }

        internal static bool TryGetById(uint runnerId, out TweenRunner runner)
        {
            var slotIndex = (int)(runnerId & RunnerSlotMask);
            var runners = _runners;
            if (runnerId != 0 && slotIndex > 0 && slotIndex < runners.Length)
            {
                var slot = runners[slotIndex];
                if (
                    slot.RunnerId == runnerId
                    && slot.WeakRef is not null
                    && slot.WeakRef.TryGetTarget(out var found)
                    && !found._disposed
                )
                {
                    runner = found;
                    return true;
                }
            }

            runner = null!;
            return false;
        }

        private static uint RegisterRunner(TweenRunner runner)
        {
            lock (_registryLock)
            {
                for (var i = 1; i < _runners.Length; i++)
                {
                    if (
                        _runners[i].WeakRef is null
                        || !_runners[i].WeakRef!.TryGetTarget(out var existing)
                        || existing._disposed
                    )
                    {
                        return AssignSlotUnlocked(i, runner);
                    }
                }

                var oldLen = _runners.Length;
                if (oldLen > MaxRunnerSlots)
                {
                    throw new InvalidOperationException("Too many active TweenRunner instances.");
                }

                var newLen = Math.Min(oldLen * 2, MaxRunnerSlots + 1);
                Array.Resize(ref _runners, newLen);
                return AssignSlotUnlocked(oldLen, runner);
            }
        }

        private static uint AssignSlotUnlocked(int slotIndex, TweenRunner runner)
        {
            var gen = _runners[slotIndex].Generation + 1;
            if (gen == 0 || gen >= (1u << (32 - RunnerSlotBits)))
            {
                gen = 1;
            }

            var id = (gen << RunnerSlotBits) | (uint)slotIndex;
            _runners[slotIndex].Generation = gen;
            _runners[slotIndex].RunnerId = id;
            _runners[slotIndex].WeakRef = new WeakReference<TweenRunner>(runner);
            return id;
        }

        private static void UnregisterRunner(uint runnerId, TweenRunner runner)
        {
            lock (_registryLock)
            {
                UnregisterRunnerUnlocked(runnerId, runner);
            }
        }

        private static void UnregisterRunnerUnlocked(uint runnerId, TweenRunner runner)
        {
            var slotIndex = (int)(runnerId & RunnerSlotMask);
            if (slotIndex > 0 && slotIndex < _runners.Length && _runners[slotIndex].RunnerId == runnerId)
            {
                if (
                    _runners[slotIndex].WeakRef is not null
                    && _runners[slotIndex].WeakRef!.TryGetTarget(out var target)
                )
                {
                    if (!ReferenceEquals(target, runner))
                    {
                        return;
                    }
                }

                _runners[slotIndex].RunnerId = 0;
                _runners[slotIndex].WeakRef = null;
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

        private TweenHandle StartCustomLazyValue<TState, TValue>(
            TweenStorage<TValue> storage,
            StorageKind kind,
            TState state,
            Func<TState, TValue> getter,
            TValue to,
            float duration,
            Action<TState, TValue> setter
        )
            where TState : class
            where TValue : struct
        {
            if (state is null)
            {
                throw new ArgumentNullException(nameof(state));
            }

            if (getter is null)
            {
                throw new ArgumentNullException(nameof(getter));
            }

            if (setter is null)
            {
                throw new ArgumentNullException(nameof(setter));
            }

            ThrowIfDisposed();
            ValidateDuration(duration);

            var index = storage.Allocate(out var version);
            ref var entry = ref storage.GetRef(index);
            entry.EndValue = to;
            entry.Common.Duration = duration;
            entry.Common.HasExplicitFrom = false;
            entry.Common.BindingKind = TargetBindingKind.CustomStatefulDelegate;
            entry.Common.State = state;
            entry.Common.Setter = setter;
            entry.Common.StatefulInvoker = StatefulSetterInvoker<TState, TValue>.Invoke;
            entry.Common.Getter = getter;
            entry.Common.StatefulGetterInvoker = StatefulGetterInvoker<TState, TValue>.Invoke;

            OnStarted();
            return new TweenHandle(index, version, kind, _runnerId);
        }

        private static class StatefulSetterInvoker<TState, TValue>
            where TState : class
        {
            public static readonly Action<Delegate, object, TValue> Invoke = static (del, state, value) =>
                ((Action<TState, TValue>)del).Invoke((TState)state, value);
        }

        private static class StatefulGetterInvoker<TState, TValue>
            where TState : class
        {
            public static readonly Func<Delegate, object, TValue> Invoke = static (del, state) =>
                ((Func<TState, TValue>)del).Invoke((TState)state);
        }

        private void OnStarted()
        {
            _totalStartedCount++;
            var active = ActiveCount;
            if (active > _peakActiveCount)
            {
                _peakActiveCount = active;
            }

            OnTweenStarted?.Invoke();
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

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsNonFiniteOrNegative(float value)
        {
            return float.IsNaN(value) || float.IsInfinity(value) || value < 0f;
        }

        private static void ReportException(Exception ex)
        {
            var handler = UnhandledException;
            if (handler is not null)
            {
                try
                {
                    handler.Invoke(ex);
                }
                catch
                {
                    // Swallow secondary exceptions from user handler.
                }

                return;
            }

#if UNITY_5_3_OR_NEWER
            UnityEngine.Debug.LogException(ex);
#endif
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
            _vector4Storage.CompactIfNeeded();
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
                return IsNonFiniteOrNegative(cd) ? 0f : cd;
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
            if (IsNonFiniteOrNegative(dt))
            {
                dt = 0f;
            }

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

            var totalElapsed = (double)common.Elapsed + (double)dt;
            var duration = (double)common.Duration;
            if (totalElapsed >= duration)
            {
                var loopsDouble = Math.Floor(totalElapsed / duration);
                if (common.Loops > 0)
                {
                    var remainingLoops = (long)common.Loops - common.CompletedLoops;
                    if (loopsDouble >= remainingLoops)
                    {
                        common.CompletedLoops = common.Loops;
                        common.Elapsed = common.Duration;
                        loopIndex = common.Loops - 1;
                        var finalT = common.LoopType == LoopType.Yoyo && (loopIndex & 1) == 1 ? 0f : 1f;
                        easedProgress = EvaluateEase(in common, finalT);
                        return true;
                    }
                }

                var completedNow = loopsDouble >= int.MaxValue ? int.MaxValue : (long)loopsDouble;
                var newCompleted = (long)common.CompletedLoops + completedNow;
                common.CompletedLoops = newCompleted > int.MaxValue ? int.MaxValue : (int)newCompleted;
                var remainder = totalElapsed - loopsDouble * duration;
                if (remainder < 0.0 || remainder >= duration)
                {
                    remainder = 0.0;
                }

                common.Elapsed = (float)remainder;
            }
            else
            {
                common.Elapsed = (float)totalElapsed;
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
                try
                {
                    if (completed)
                    {
                        current.NotifyCompleted();
                    }
                    else
                    {
                        current.NotifyCanceled();
                    }
                }
                catch (Exception ex)
                {
                    ReportException(ex);
                }

                current = next;
            }
        }
    }
}
