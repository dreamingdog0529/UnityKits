using System;
#if UNITY_5_3_OR_NEWER
using UnityEngine;
#endif

namespace UnityKits.Tween.Internal
{
    internal enum StorageKind : byte
    {
        None = 0,
        Delay = 1,
        Float = 2,
        Double = 3,
        Int = 4,
        Sequence = 5,
#if UNITY_5_3_OR_NEWER
        Vector2 = 10,
        Vector3 = 11,
        Vector4 = 12,
        Quaternion = 13,
        Color = 14,
        Rect = 15,
#endif
    }

    internal enum TargetBindingKind : byte
    {
        None = 0,
        CustomDelegate = 1,
        CustomStatefulDelegate = 2,
#if UNITY_5_3_OR_NEWER
        TransformPosition = 10,
        TransformLocalPosition = 11,
        TransformLocalPositionX = 12,
        TransformLocalPositionY = 13,
        TransformPositionX = 14,
        TransformPositionY = 15,
        TransformRotation = 16,
        TransformLocalRotation = 17,
        TransformLocalEulerAngles = 18,
        TransformLocalScale = 19,
        TransformLocalScaleX = 20,
        TransformLocalScaleY = 21,
        TransformPositionZ = 22,
        TransformLocalPositionZ = 23,
        TransformLocalScaleZ = 24,
        RectTransformAnchoredPosition = 30,
        RectTransformAnchoredPositionX = 31,
        RectTransformAnchoredPositionY = 32,
        RectTransformSizeDelta = 33,
        CanvasGroupAlpha = 40,
        MaterialFloat = 41,
        MaterialColor = 42,
        MaterialVector = 43,
        SpriteRendererColor = 44,
        SpriteRendererAlpha = 45,
        CameraFieldOfView = 46,
        CameraOrthographicSize = 47,
        CameraBackgroundColor = 48,
        LightIntensity = 49,
        LightColor = 50,
        AudioSourceVolume = 51,
        AudioSourcePitch = 52,
        VisualElementOpacity = 60,
        VisualElementTranslatePx = 61,
        VisualElementTranslateX = 62,
        VisualElementTranslateY = 63,
        VisualElementScale = 64,
        VisualElementRotateDeg = 65,
        VisualElementColor = 66,
        VisualElementBackgroundColor = 67,
        VisualElementScaleX = 68,
        VisualElementScaleY = 69,
        VisualElementWidth = 70,
        VisualElementHeight = 71,
        VisualElementSize = 72,
        VisualElementLeft = 73,
        VisualElementTop = 74,
        VisualElementRight = 75,
        VisualElementBottom = 76,
        VisualElementMarginTop = 77,
        VisualElementMarginBottom = 78,
        VisualElementMarginLeft = 79,
        VisualElementMarginRight = 80,
        VisualElementPaddingTop = 81,
        VisualElementPaddingBottom = 82,
        VisualElementPaddingLeft = 83,
        VisualElementPaddingRight = 84,
        VisualElementBorderColor = 85,
        VisualElementBorderRadius = 86,
        VisualElementBorderWidth = 87,
        VisualElementFontSize = 88,
#endif
    }

    internal struct TweenCommonData
    {
        public int Version;
        public bool IsActive;
        public bool IsPaused;
        public bool IsInitialized;
        public bool HasExplicitFrom;
        public bool ManagedBySequence;
        public bool IsSlotRegistered;
        public bool CancelOnDetach;
        public bool WasAttachedToPanel;

        public float Elapsed;
        public float Duration;
        public float Delay;
        public int Loops; // 1 = 1回再生, -1 = 無限ループ
        public int CompletedLoops;

        public Ease Ease;
        public LoopType LoopType;
        public TweenTimeMode TimeMode;
        public TweenUpdateTiming UpdateTiming;
        public TargetBindingKind BindingKind;

        public ITweenClock? Clock;
        public object? Target;
        public object? State;
        public Delegate? Setter;
        public Delegate? StatefulInvoker;
        public Delegate? Getter;
        public Delegate? StatefulGetterInvoker;
        public Action? OnComplete;
        public Action? OnCancel;
        public ITweenWaiterNode? WaiterHead;

        public TargetKey TargetKey;
        public TweenProperty Property;
        public int AuxInt;

#if UNITY_5_3_OR_NEWER
        public UnityEngine.Object? LinkedUnityObject;
        public AnimationCurve? CustomCurve;
#endif

        public void ResetForAllocation(int version)
        {
            Version = version;
            IsActive = true;
            IsPaused = false;
            IsInitialized = false;
            HasExplicitFrom = false;
            ManagedBySequence = false;
            IsSlotRegistered = false;
            CancelOnDetach = false;
            WasAttachedToPanel = false;
            Elapsed = 0f;
            Duration = 0f;
            Delay = 0f;
            Loops = 1;
            CompletedLoops = 0;
            Ease = Ease.Linear;
            LoopType = LoopType.Restart;
            TimeMode = TweenTimeMode.Scaled;
            UpdateTiming = TweenUpdateTiming.Update;
            BindingKind = TargetBindingKind.None;
            Clock = null;
            Target = null;
            State = null;
            Setter = null;
            StatefulInvoker = null;
            Getter = null;
            StatefulGetterInvoker = null;
            OnComplete = null;
            OnCancel = null;
            WaiterHead = null;
            TargetKey = default;
            Property = TweenProperty.None;
            AuxInt = 0;
#if UNITY_5_3_OR_NEWER
            LinkedUnityObject = null;
            CustomCurve = null;
#endif
        }

        public void ClearReferences()
        {
            IsActive = false;
            IsPaused = false;
            IsInitialized = false;
            ManagedBySequence = false;
            IsSlotRegistered = false;
            CancelOnDetach = false;
            WasAttachedToPanel = false;
            Clock = null;
            Target = null;
            State = null;
            Setter = null;
            StatefulInvoker = null;
            Getter = null;
            StatefulGetterInvoker = null;
            OnComplete = null;
            OnCancel = null;
            WaiterHead = null;
            TargetKey = default;
            Property = TweenProperty.None;
            AuxInt = 0;
#if UNITY_5_3_OR_NEWER
            LinkedUnityObject = null;
            CustomCurve = null;
#endif
        }
    }

    internal struct TweenEntry<TValue>
        where TValue : struct
    {
        public TweenCommonData Common;
        public TValue StartValue;
        public TValue EndValue;
    }

    internal sealed class TweenStorage<TValue>
        where TValue : struct
    {
        private const int DefaultCapacity = 32;

        private TweenEntry<TValue>[] _entries;
        private int[] _freeStack;
        private int _freeCount;
        private int _allocatedHighWater;

        private int[] _activeIndices;
        private int[] _activePositions;
        private int _activeCount;
        private int _liveCount;
        private bool _needsCompaction;

        public TweenStorage(int initialCapacity = DefaultCapacity)
        {
            var cap = initialCapacity > 0 ? initialCapacity : DefaultCapacity;
            _entries = new TweenEntry<TValue>[cap];
            _freeStack = new int[cap];
            _activeIndices = new int[cap];
            _activePositions = new int[cap];
            Array.Fill(_activePositions, -1);
        }

        public int ActiveCount => _liveCount;

        public int Capacity => _entries.Length;

        public int ActiveIndexCount => _activeCount;

        public int GetActiveIndexAt(int position) => _activeIndices[position];

        public ref TweenEntry<TValue> GetRef(int index) => ref _entries[index];

        public bool IsValid(int index, int version)
        {
            return (uint)index < (uint)_allocatedHighWater
                && _entries[index].Common.IsActive
                && _entries[index].Common.Version == version;
        }

        public int Allocate(out int version)
        {
            int index;
            if (_freeCount > 0)
            {
                index = _freeStack[--_freeCount];
            }
            else
            {
                if (_allocatedHighWater == _entries.Length)
                {
                    GrowEntries(_entries.Length * 2);
                }

                index = _allocatedHighWater++;
            }

            ref var entry = ref _entries[index];
            version = entry.Common.Version + 1;
            if (version <= 0)
            {
                version = 1;
            }

            entry.Common.ResetForAllocation(version);
            entry.StartValue = default;
            entry.EndValue = default;

            if (_activeCount == _activeIndices.Length)
            {
                Array.Resize(ref _activeIndices, _activeIndices.Length * 2);
            }

            _activePositions[index] = _activeCount;
            _activeIndices[_activeCount++] = index;
            _liveCount++;
            return index;
        }

        public void Release(int index, bool deferCompaction)
        {
            ref var entry = ref _entries[index];
            if (!entry.Common.IsActive)
            {
                return;
            }

            entry.Common.Version++;
            if (entry.Common.Version <= 0)
            {
                entry.Common.Version = 1;
            }

            entry.Common.ClearReferences();
            entry.StartValue = default;
            entry.EndValue = default;
            _liveCount--;

            if (deferCompaction)
            {
                _needsCompaction = true;
            }
            else
            {
                PushFreeIndex(index);
                RemoveActiveIndex(index);
            }
        }

        public void CompactIfNeeded()
        {
            if (!_needsCompaction)
            {
                return;
            }

            _needsCompaction = false;
            var write = 0;
            for (var read = 0; read < _activeCount; read++)
            {
                var idx = _activeIndices[read];
                if (_entries[idx].Common.IsActive)
                {
                    _activeIndices[write] = idx;
                    _activePositions[idx] = write;
                    write++;
                }
                else
                {
                    _activePositions[idx] = -1;
                    PushFreeIndex(idx);
                }
            }

            _activeCount = write;
        }

        private void PushFreeIndex(int index)
        {
            if (_freeCount == _freeStack.Length)
            {
                Array.Resize(ref _freeStack, _freeStack.Length * 2);
            }

            _freeStack[_freeCount++] = index;
        }

        public void ClearAll()
        {
            for (var i = 0; i < _allocatedHighWater; i++)
            {
                if (_entries[i].Common.IsActive)
                {
                    _entries[i].Common.Version++;
                    if (_entries[i].Common.Version <= 0)
                    {
                        _entries[i].Common.Version = 1;
                    }

                    _entries[i].Common.ClearReferences();
                    _entries[i].StartValue = default;
                    _entries[i].EndValue = default;
                }

                _activePositions[i] = -1;
            }

            _freeCount = 0;
            for (var i = _allocatedHighWater - 1; i >= 0; i--)
            {
                if (_freeCount == _freeStack.Length)
                {
                    Array.Resize(ref _freeStack, _freeStack.Length * 2);
                }

                _freeStack[_freeCount++] = i;
            }

            _activeCount = 0;
            _liveCount = 0;
            _needsCompaction = false;
        }

        private void RemoveActiveIndex(int index)
        {
            var pos = _activePositions[index];
            if (pos < 0 || pos >= _activeCount)
            {
                return;
            }

            var lastPos = --_activeCount;
            if (pos != lastPos)
            {
                var movedIndex = _activeIndices[lastPos];
                _activeIndices[pos] = movedIndex;
                _activePositions[movedIndex] = pos;
            }

            _activePositions[index] = -1;
        }

        private void GrowEntries(int newCapacity)
        {
            var oldCapacity = _entries.Length;
            Array.Resize(ref _entries, newCapacity);
            Array.Resize(ref _activePositions, newCapacity);
            Array.Fill(_activePositions, -1, oldCapacity, newCapacity - oldCapacity);
            if (_freeStack.Length < newCapacity)
            {
                Array.Resize(ref _freeStack, newCapacity);
            }
        }
    }

    internal struct EmptyValue { }
}
