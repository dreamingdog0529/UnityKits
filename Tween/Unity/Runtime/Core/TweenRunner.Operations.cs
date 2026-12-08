using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UnityKits.Tween.Internal;
#if UNITY_5_3_OR_NEWER
using UnityEngine;
#endif

namespace UnityKits.Tween
{
    public sealed partial class TweenRunner
    {
        internal bool IsActive(TweenHandle handle)
        {
            if (_disposed || handle.RunnerId != _runnerId)
            {
                return false;
            }

            return handle.Kind switch
            {
                StorageKind.Delay => _delayStorage.IsValid(handle.Index, handle.Version),
                StorageKind.Float => _floatStorage.IsValid(handle.Index, handle.Version),
                StorageKind.Double => _doubleStorage.IsValid(handle.Index, handle.Version),
                StorageKind.Int => _intStorage.IsValid(handle.Index, handle.Version),
                StorageKind.Sequence => _sequenceStorage.IsValid(handle.Index, handle.Version),
#if UNITY_5_3_OR_NEWER
                StorageKind.Vector2 => _vector2Storage.IsValid(handle.Index, handle.Version),
                StorageKind.Vector3 => _vector3Storage.IsValid(handle.Index, handle.Version),
                StorageKind.Quaternion => _quaternionStorage.IsValid(handle.Index, handle.Version),
                StorageKind.Color => _colorStorage.IsValid(handle.Index, handle.Version),
                StorageKind.Rect => _rectStorage.IsValid(handle.Index, handle.Version),
#endif
                _ => false,
            };
        }

        internal bool IsPaused(TweenHandle handle)
        {
            if (!TryGetCommonRef(handle, out var found))
            {
                return false;
            }

            return found;
        }

        private bool TryGetCommonRef(TweenHandle handle, out bool isPaused)
        {
            if (!IsActive(handle))
            {
                isPaused = false;
                return false;
            }

            isPaused = GetCommonRefUnsafe(handle).IsPaused;
            return true;
        }

        private ref TweenCommonData GetCommonRefUnsafe(TweenHandle handle)
        {
            switch (handle.Kind)
            {
                case StorageKind.Delay:
                    return ref _delayStorage.GetRef(handle.Index).Common;
                case StorageKind.Float:
                    return ref _floatStorage.GetRef(handle.Index).Common;
                case StorageKind.Double:
                    return ref _doubleStorage.GetRef(handle.Index).Common;
                case StorageKind.Int:
                    return ref _intStorage.GetRef(handle.Index).Common;
                case StorageKind.Sequence:
                    return ref _sequenceStorage.GetRef(handle.Index).Common;
#if UNITY_5_3_OR_NEWER
                case StorageKind.Vector2:
                    return ref _vector2Storage.GetRef(handle.Index).Common;
                case StorageKind.Vector3:
                    return ref _vector3Storage.GetRef(handle.Index).Common;
                case StorageKind.Quaternion:
                    return ref _quaternionStorage.GetRef(handle.Index).Common;
                case StorageKind.Color:
                    return ref _colorStorage.GetRef(handle.Index).Common;
                case StorageKind.Rect:
                    return ref _rectStorage.GetRef(handle.Index).Common;
#endif
                default:
                    throw new InvalidOperationException($"Unsupported storage kind: {handle.Kind}");
            }
        }

        internal void SetPaused(TweenHandle handle, bool paused)
        {
            if (!IsActive(handle))
            {
                return;
            }

            GetCommonRefUnsafe(handle).IsPaused = paused;
        }

        internal void SetEase(TweenHandle handle, Ease ease)
        {
            if (!IsActive(handle))
            {
                return;
            }

            ref var common = ref GetCommonRefUnsafe(handle);
            common.Ease = ease;
#if UNITY_5_3_OR_NEWER
            common.CustomCurve = null;
#endif
        }

#if UNITY_5_3_OR_NEWER
        internal void SetEaseCurve(TweenHandle handle, AnimationCurve? curve)
        {
            if (!IsActive(handle))
            {
                return;
            }

            GetCommonRefUnsafe(handle).CustomCurve = curve;
        }
#endif

        internal void SetDelay(TweenHandle handle, float delay)
        {
            if (float.IsNaN(delay) || float.IsInfinity(delay) || delay < 0f)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(delay),
                    delay,
                    "Delay must be a non-negative finite number."
                );
            }

            if (!IsActive(handle))
            {
                return;
            }

            GetCommonRefUnsafe(handle).Delay = delay;
        }

        internal void SetLoops(TweenHandle handle, int loops, LoopType loopType)
        {
            if (loops == 0)
            {
                loops = 1;
            }

            if (!IsActive(handle))
            {
                return;
            }

            ref var common = ref GetCommonRefUnsafe(handle);
            common.Loops = loops;
            common.LoopType = loopType;
        }

        internal void SetTimeMode(TweenHandle handle, TweenTimeMode timeMode)
        {
            if (!IsActive(handle))
            {
                return;
            }

            ref var common = ref GetCommonRefUnsafe(handle);
            common.TimeMode = timeMode;
            if (timeMode == TweenTimeMode.Fixed)
            {
                common.UpdateTiming = TweenUpdateTiming.FixedUpdate;
            }
        }

        internal void SetUpdateTiming(TweenHandle handle, TweenUpdateTiming timing)
        {
            if (!IsActive(handle))
            {
                return;
            }

            GetCommonRefUnsafe(handle).UpdateTiming = timing;
        }

        internal void SetClock(TweenHandle handle, ITweenClock? clock)
        {
            if (!IsActive(handle))
            {
                return;
            }

            GetCommonRefUnsafe(handle).Clock = clock;
        }

        internal void SetLink(TweenHandle handle, object? target)
        {
            if (!IsActive(handle))
            {
                return;
            }

            ref var common = ref GetCommonRefUnsafe(handle);
            if (common.IsSlotRegistered)
            {
                _slotTable.RemoveIfMatches(common.TargetKey, common.Property, handle);
                common.IsSlotRegistered = false;
            }

            common.TargetKey = TargetKey.FromObject(target);
#if UNITY_5_3_OR_NEWER
            common.LinkedUnityObject = target as UnityEngine.Object;
#endif
        }

        internal void SetProperty(TweenHandle handle, TweenProperty property)
        {
            if (!IsActive(handle))
            {
                return;
            }

            ref var common = ref GetCommonRefUnsafe(handle);
            if (common.IsSlotRegistered)
            {
                _slotTable.RemoveIfMatches(common.TargetKey, common.Property, handle);
                common.IsSlotRegistered = false;
            }

            common.Property = property;
        }

        internal void ReplacePrevious(TweenHandle handle, ReplaceBehavior behavior)
        {
            if (!IsActive(handle))
            {
                return;
            }

            if (_reentrancyDepth >= MaxReentrancyDepth)
            {
                return;
            }

            ref var common = ref GetCommonRefUnsafe(handle);
            var targetKey = common.TargetKey;
            var property = common.Property;
            if (!targetKey.IsValid || !property.IsValid)
            {
                return;
            }

            if (_slotTable.TryGet(targetKey, property, out var previous) && previous != handle && IsActive(previous))
            {
                _totalReplacedCount++;
                _slotTable.Set(targetKey, property, handle);
                common.IsSlotRegistered = true;

                _reentrancyDepth++;
                try
                {
                    if (behavior == ReplaceBehavior.Complete)
                    {
                        Complete(previous);
                    }
                    else
                    {
                        Cancel(previous);
                    }
                }
                finally
                {
                    _reentrancyDepth--;
                }

                return;
            }

            _slotTable.Set(targetKey, property, handle);
            common.IsSlotRegistered = true;
        }

        internal void SetOnComplete(TweenHandle handle, Action? callback)
        {
            if (!IsActive(handle))
            {
                return;
            }

            GetCommonRefUnsafe(handle).OnComplete = callback;
        }

        internal void SetOnCancel(TweenHandle handle, Action? callback)
        {
            if (!IsActive(handle))
            {
                return;
            }

            GetCommonRefUnsafe(handle).OnCancel = callback;
        }

        internal void SetFromFloat(TweenHandle handle, float value)
        {
            if (handle.Kind == StorageKind.Float && _floatStorage.IsValid(handle.Index, handle.Version))
            {
                ref var entry = ref _floatStorage.GetRef(handle.Index);
                entry.StartValue = value;
                entry.Common.HasExplicitFrom = true;
            }
        }

        internal void SetFromDouble(TweenHandle handle, double value)
        {
            if (handle.Kind == StorageKind.Double && _doubleStorage.IsValid(handle.Index, handle.Version))
            {
                ref var entry = ref _doubleStorage.GetRef(handle.Index);
                entry.StartValue = value;
                entry.Common.HasExplicitFrom = true;
            }
        }

        internal void SetFromInt(TweenHandle handle, int value)
        {
            if (handle.Kind == StorageKind.Int && _intStorage.IsValid(handle.Index, handle.Version))
            {
                ref var entry = ref _intStorage.GetRef(handle.Index);
                entry.StartValue = value;
                entry.Common.HasExplicitFrom = true;
            }
        }

#if UNITY_5_3_OR_NEWER
        internal void SetFromVector2(TweenHandle handle, Vector2 value)
        {
            if (handle.Kind == StorageKind.Vector2 && _vector2Storage.IsValid(handle.Index, handle.Version))
            {
                ref var entry = ref _vector2Storage.GetRef(handle.Index);
                entry.StartValue = value;
                entry.Common.HasExplicitFrom = true;
            }
        }

        internal void SetFromVector3(TweenHandle handle, Vector3 value)
        {
            if (handle.Kind == StorageKind.Vector3 && _vector3Storage.IsValid(handle.Index, handle.Version))
            {
                ref var entry = ref _vector3Storage.GetRef(handle.Index);
                entry.StartValue = value;
                entry.Common.HasExplicitFrom = true;
            }
        }

        internal void SetFromQuaternion(TweenHandle handle, Quaternion value)
        {
            if (handle.Kind == StorageKind.Quaternion && _quaternionStorage.IsValid(handle.Index, handle.Version))
            {
                ref var entry = ref _quaternionStorage.GetRef(handle.Index);
                entry.StartValue = value;
                entry.Common.HasExplicitFrom = true;
            }
        }

        internal void SetFromColor(TweenHandle handle, Color value)
        {
            if (handle.Kind == StorageKind.Color && _colorStorage.IsValid(handle.Index, handle.Version))
            {
                ref var entry = ref _colorStorage.GetRef(handle.Index);
                entry.StartValue = value;
                entry.Common.HasExplicitFrom = true;
            }
        }

        internal void SetFromRect(TweenHandle handle, Rect value)
        {
            if (handle.Kind == StorageKind.Rect && _rectStorage.IsValid(handle.Index, handle.Version))
            {
                ref var entry = ref _rectStorage.GetRef(handle.Index);
                entry.StartValue = value;
                entry.Common.HasExplicitFrom = true;
            }
        }

        internal void SetCancelOnDetach(TweenHandle handle)
        {
            if (!IsActive(handle))
            {
                return;
            }

            ref var common = ref GetCommonRefUnsafe(handle);
            common.CancelOnDetach = true;
            TweenUnityBindings.InitializeDetachTracking(ref common);
        }
#endif

        internal void MarkManagedBySequence(TweenHandle handle)
        {
            if (!IsActive(handle))
            {
                return;
            }

            GetCommonRefUnsafe(handle).ManagedBySequence = true;
        }

        internal float GetTotalDuration(TweenHandle handle)
        {
            if (!IsActive(handle))
            {
                return 0f;
            }

            ref var common = ref GetCommonRefUnsafe(handle);
            var loops = common.Loops > 0 ? common.Loops : 1;
            return common.Delay + common.Duration * loops;
        }

        internal TweenHandle StartSequence(
            SequenceData data,
            float delay,
            int loops,
            LoopType loopType,
            TweenTimeMode timeMode,
            TweenUpdateTiming timing,
            ITweenClock? clock,
            object? linkTarget,
            Action? onComplete,
            Action? onCancel
        )
        {
            ThrowIfDisposed();

            var index = _sequenceStorage.Allocate(out var version);
            ref var entry = ref _sequenceStorage.GetRef(index);
            entry.Common.Duration = data.TotalDuration;
            entry.Common.Delay = delay;
            entry.Common.Loops = loops == 0 ? 1 : loops;
            entry.Common.LoopType = loopType;
            entry.Common.TimeMode = timeMode;
            entry.Common.UpdateTiming = timeMode == TweenTimeMode.Fixed ? TweenUpdateTiming.FixedUpdate : timing;
            entry.Common.Clock = clock;
            entry.Common.State = data;
            entry.Common.OnComplete = onComplete;
            entry.Common.OnCancel = onCancel;
            if (linkTarget is not null)
            {
                entry.Common.TargetKey = TargetKey.FromObject(linkTarget);
#if UNITY_5_3_OR_NEWER
                entry.Common.LinkedUnityObject = linkTarget as UnityEngine.Object;
#endif
            }

            OnStarted();
            return new TweenHandle(index, version, StorageKind.Sequence, _runnerId);
        }

        internal void Cancel(TweenHandle handle)
        {
            if (!IsActive(handle))
            {
                return;
            }

            switch (handle.Kind)
            {
                case StorageKind.Delay:
                    CancelEntry(_delayStorage, StorageKind.Delay, handle.Index);
                    break;
                case StorageKind.Float:
                    CancelEntry(_floatStorage, StorageKind.Float, handle.Index);
                    break;
                case StorageKind.Double:
                    CancelEntry(_doubleStorage, StorageKind.Double, handle.Index);
                    break;
                case StorageKind.Int:
                    CancelEntry(_intStorage, StorageKind.Int, handle.Index);
                    break;
                case StorageKind.Sequence:
                {
                    var seqData = _sequenceStorage.GetRef(handle.Index).Common.State as SequenceData;
                    CancelEntry(_sequenceStorage, StorageKind.Sequence, handle.Index);
                    CancelSequenceChildren(seqData);
                    break;
                }
#if UNITY_5_3_OR_NEWER
                case StorageKind.Vector2:
                    CancelEntry(_vector2Storage, StorageKind.Vector2, handle.Index);
                    break;
                case StorageKind.Vector3:
                    CancelEntry(_vector3Storage, StorageKind.Vector3, handle.Index);
                    break;
                case StorageKind.Quaternion:
                    CancelEntry(_quaternionStorage, StorageKind.Quaternion, handle.Index);
                    break;
                case StorageKind.Color:
                    CancelEntry(_colorStorage, StorageKind.Color, handle.Index);
                    break;
                case StorageKind.Rect:
                    CancelEntry(_rectStorage, StorageKind.Rect, handle.Index);
                    break;
#endif
            }
        }

        internal void Complete(TweenHandle handle)
        {
            if (!IsActive(handle))
            {
                return;
            }

            switch (handle.Kind)
            {
                case StorageKind.Delay:
                    CompleteEntryWithoutApply(_delayStorage, StorageKind.Delay, handle.Index);
                    break;
                case StorageKind.Float:
                {
                    ref var entry = ref _floatStorage.GetRef(handle.Index);
                    if (!IsLinkedTargetDead(ref entry.Common))
                    {
                        var loopIndex = entry.Common.Loops > 0 ? entry.Common.Loops - 1 : entry.Common.CompletedLoops;
                        var finalT = entry.Common.LoopType == LoopType.Yoyo && (loopIndex & 1) == 1 ? 0f : 1f;
                        var eased = EvaluateEase(in entry.Common, finalT);
                        var val = InterpolateFloat(
                            entry.StartValue,
                            entry.EndValue,
                            eased,
                            loopIndex,
                            entry.Common.LoopType
                        );
                        ApplyFloat(in entry.Common, val);
                    }

                    CompleteEntryWithoutApply(_floatStorage, StorageKind.Float, handle.Index);
                    break;
                }
                case StorageKind.Double:
                {
                    ref var entry = ref _doubleStorage.GetRef(handle.Index);
                    if (!IsLinkedTargetDead(ref entry.Common))
                    {
                        var loopIndex = entry.Common.Loops > 0 ? entry.Common.Loops - 1 : entry.Common.CompletedLoops;
                        var finalT = entry.Common.LoopType == LoopType.Yoyo && (loopIndex & 1) == 1 ? 0f : 1f;
                        var eased = EvaluateEase(in entry.Common, finalT);
                        var val = InterpolateDouble(
                            entry.StartValue,
                            entry.EndValue,
                            eased,
                            loopIndex,
                            entry.Common.LoopType
                        );
                        ApplyDouble(in entry.Common, val);
                    }

                    CompleteEntryWithoutApply(_doubleStorage, StorageKind.Double, handle.Index);
                    break;
                }
                case StorageKind.Int:
                {
                    ref var entry = ref _intStorage.GetRef(handle.Index);
                    if (!IsLinkedTargetDead(ref entry.Common))
                    {
                        var loopIndex = entry.Common.Loops > 0 ? entry.Common.Loops - 1 : entry.Common.CompletedLoops;
                        var finalT = entry.Common.LoopType == LoopType.Yoyo && (loopIndex & 1) == 1 ? 0f : 1f;
                        var eased = EvaluateEase(in entry.Common, finalT);
                        var val = InterpolateInt(
                            entry.StartValue,
                            entry.EndValue,
                            eased,
                            loopIndex,
                            entry.Common.LoopType
                        );
                        ApplyInt(in entry.Common, val);
                    }

                    CompleteEntryWithoutApply(_intStorage, StorageKind.Int, handle.Index);
                    break;
                }
                case StorageKind.Sequence:
                {
                    var seqData = _sequenceStorage.GetRef(handle.Index).Common.State as SequenceData;
                    CompleteSequenceChildren(seqData);
                    if (_sequenceStorage.IsValid(handle.Index, handle.Version))
                    {
                        CompleteEntryWithoutApply(_sequenceStorage, StorageKind.Sequence, handle.Index);
                    }

                    break;
                }
#if UNITY_5_3_OR_NEWER
                case StorageKind.Vector2:
                {
                    ref var entry = ref _vector2Storage.GetRef(handle.Index);
                    if (!IsLinkedTargetDead(ref entry.Common))
                    {
                        var loopIndex = entry.Common.Loops > 0 ? entry.Common.Loops - 1 : entry.Common.CompletedLoops;
                        var finalT = entry.Common.LoopType == LoopType.Yoyo && (loopIndex & 1) == 1 ? 0f : 1f;
                        var eased = EvaluateEase(in entry.Common, finalT);
                        var val = InterpolateVector2(
                            entry.StartValue,
                            entry.EndValue,
                            eased,
                            loopIndex,
                            entry.Common.LoopType
                        );
                        ApplyVector2(in entry.Common, val);
                    }

                    CompleteEntryWithoutApply(_vector2Storage, StorageKind.Vector2, handle.Index);
                    break;
                }
                case StorageKind.Vector3:
                {
                    ref var entry = ref _vector3Storage.GetRef(handle.Index);
                    if (!IsLinkedTargetDead(ref entry.Common))
                    {
                        var loopIndex = entry.Common.Loops > 0 ? entry.Common.Loops - 1 : entry.Common.CompletedLoops;
                        var finalT = entry.Common.LoopType == LoopType.Yoyo && (loopIndex & 1) == 1 ? 0f : 1f;
                        var eased = EvaluateEase(in entry.Common, finalT);
                        var val = InterpolateVector3(
                            entry.StartValue,
                            entry.EndValue,
                            eased,
                            loopIndex,
                            entry.Common.LoopType
                        );
                        ApplyVector3(in entry.Common, val);
                    }

                    CompleteEntryWithoutApply(_vector3Storage, StorageKind.Vector3, handle.Index);
                    break;
                }
                case StorageKind.Quaternion:
                {
                    ref var entry = ref _quaternionStorage.GetRef(handle.Index);
                    if (!IsLinkedTargetDead(ref entry.Common))
                    {
                        var loopIndex = entry.Common.Loops > 0 ? entry.Common.Loops - 1 : entry.Common.CompletedLoops;
                        var finalT = entry.Common.LoopType == LoopType.Yoyo && (loopIndex & 1) == 1 ? 0f : 1f;
                        var eased = EvaluateEase(in entry.Common, finalT);
                        var val = Quaternion.SlerpUnclamped(entry.StartValue, entry.EndValue, eased);
                        ApplyQuaternion(in entry.Common, val);
                    }

                    CompleteEntryWithoutApply(_quaternionStorage, StorageKind.Quaternion, handle.Index);
                    break;
                }
                case StorageKind.Color:
                {
                    ref var entry = ref _colorStorage.GetRef(handle.Index);
                    if (!IsLinkedTargetDead(ref entry.Common))
                    {
                        var loopIndex = entry.Common.Loops > 0 ? entry.Common.Loops - 1 : entry.Common.CompletedLoops;
                        var finalT = entry.Common.LoopType == LoopType.Yoyo && (loopIndex & 1) == 1 ? 0f : 1f;
                        var eased = EvaluateEase(in entry.Common, finalT);
                        var val = InterpolateColor(
                            entry.StartValue,
                            entry.EndValue,
                            eased,
                            loopIndex,
                            entry.Common.LoopType
                        );
                        ApplyColor(in entry.Common, val);
                    }

                    CompleteEntryWithoutApply(_colorStorage, StorageKind.Color, handle.Index);
                    break;
                }
                case StorageKind.Rect:
                {
                    ref var entry = ref _rectStorage.GetRef(handle.Index);
                    if (!IsLinkedTargetDead(ref entry.Common))
                    {
                        var loopIndex = entry.Common.Loops > 0 ? entry.Common.Loops - 1 : entry.Common.CompletedLoops;
                        var finalT = entry.Common.LoopType == LoopType.Yoyo && (loopIndex & 1) == 1 ? 0f : 1f;
                        var eased = EvaluateEase(in entry.Common, finalT);
                        var val = InterpolateRect(
                            entry.StartValue,
                            entry.EndValue,
                            eased,
                            loopIndex,
                            entry.Common.LoopType
                        );
                        ApplyRect(in entry.Common, val);
                    }

                    CompleteEntryWithoutApply(_rectStorage, StorageKind.Rect, handle.Index);
                    break;
                }
#endif
            }
        }

        private void CompleteEntryWithoutApply<TValue>(TweenStorage<TValue> storage, StorageKind kind, int index)
            where TValue : struct
        {
            ref var entry = ref storage.GetRef(index);
            if (!entry.Common.IsActive)
            {
                return;
            }

            var handle = new TweenHandle(index, entry.Common.Version, kind, _runnerId);
            var onComplete = entry.Common.OnComplete;
            var waiterHead = entry.Common.WaiterHead;
            if (entry.Common.IsSlotRegistered)
            {
                _slotTable.RemoveIfMatches(entry.Common.TargetKey, entry.Common.Property, handle);
            }

            storage.Release(index, _isTicking);
            _totalCompletedCount++;

            NotifyWaiters(waiterHead, completed: true);
            onComplete?.Invoke();
        }

        private void CancelEntry<TValue>(TweenStorage<TValue> storage, StorageKind kind, int index)
            where TValue : struct
        {
            ref var entry = ref storage.GetRef(index);
            if (!entry.Common.IsActive)
            {
                return;
            }

            var handle = new TweenHandle(index, entry.Common.Version, kind, _runnerId);
            var onCancel = entry.Common.OnCancel;
            var waiterHead = entry.Common.WaiterHead;
            if (entry.Common.IsSlotRegistered)
            {
                _slotTable.RemoveIfMatches(entry.Common.TargetKey, entry.Common.Property, handle);
            }

            storage.Release(index, _isTicking);
            _totalCanceledCount++;

            NotifyWaiters(waiterHead, completed: false);
            onCancel?.Invoke();
        }

        private void SilentRelease<TValue>(TweenStorage<TValue> storage, StorageKind kind, int index)
            where TValue : struct
        {
            ref var entry = ref storage.GetRef(index);
            if (!entry.Common.IsActive)
            {
                return;
            }

            var handle = new TweenHandle(index, entry.Common.Version, kind, _runnerId);
            var waiterHead = entry.Common.WaiterHead;
            if (entry.Common.IsSlotRegistered)
            {
                _slotTable.RemoveIfMatches(entry.Common.TargetKey, entry.Common.Property, handle);
            }

            storage.Release(index, _isTicking);
            _totalCanceledCount++;

            NotifyWaiters(waiterHead, completed: false);
        }

        internal ValueTask ToValueTask(TweenHandle handle, bool cancelTweenOnToken, CancellationToken cancellationToken)
        {
            if (!IsActive(handle))
            {
                return default;
            }

            var node = TweenValueTaskSource.Rent(handle, cancelTweenOnToken, cancellationToken);
            AttachWaiter(handle, node);
            return new ValueTask(node, node.Version);
        }

        internal bool AttachWaiter(TweenHandle handle, ITweenWaiterNode node)
        {
            if (!IsActive(handle))
            {
                return false;
            }

            ref var common = ref GetCommonRefUnsafe(handle);
            node.Next = common.WaiterHead;
            common.WaiterHead = node;
            return true;
        }

        internal void CancelTargetProperty(TargetKey targetKey, TweenProperty property)
        {
            if (_slotTable.TryGet(targetKey, property, out var slotted) && IsActive(slotted))
            {
                Cancel(slotted);
                return;
            }

            CollectTargetHandles(targetKey, property, _scratchHandles);
            if (_scratchHandles.Count == 0)
            {
                return;
            }

            var snapshot = _scratchHandles.ToArray();
            _scratchHandles.Clear();
            for (var i = 0; i < snapshot.Length; i++)
            {
                Cancel(snapshot[i]);
            }
        }

        internal void CompleteTargetProperty(TargetKey targetKey, TweenProperty property)
        {
            if (_slotTable.TryGet(targetKey, property, out var slotted) && IsActive(slotted))
            {
                Complete(slotted);
                return;
            }

            CollectTargetHandles(targetKey, property, _scratchHandles);
            if (_scratchHandles.Count == 0)
            {
                return;
            }

            var snapshot = _scratchHandles.ToArray();
            _scratchHandles.Clear();
            for (var i = 0; i < snapshot.Length; i++)
            {
                Complete(snapshot[i]);
            }
        }

        internal void CancelTargetAll(TargetKey targetKey)
        {
            CollectTargetHandles(targetKey, TweenProperty.None, _scratchHandles);
            if (_scratchHandles.Count == 0)
            {
                return;
            }

            var snapshot = _scratchHandles.ToArray();
            _scratchHandles.Clear();
            for (var i = 0; i < snapshot.Length; i++)
            {
                Cancel(snapshot[i]);
            }
        }

        internal void CompleteTargetAll(TargetKey targetKey)
        {
            CollectTargetHandles(targetKey, TweenProperty.None, _scratchHandles);
            if (_scratchHandles.Count == 0)
            {
                return;
            }

            var snapshot = _scratchHandles.ToArray();
            _scratchHandles.Clear();
            for (var i = 0; i < snapshot.Length; i++)
            {
                Complete(snapshot[i]);
            }
        }

        internal int CountTargetActive(TargetKey targetKey)
        {
            var count = 0;
            count += CountTargetInStorage(_delayStorage, targetKey);
            count += CountTargetInStorage(_floatStorage, targetKey);
            count += CountTargetInStorage(_doubleStorage, targetKey);
            count += CountTargetInStorage(_intStorage, targetKey);
            count += CountTargetInStorage(_sequenceStorage, targetKey);
#if UNITY_5_3_OR_NEWER
            count += CountTargetInStorage(_vector2Storage, targetKey);
            count += CountTargetInStorage(_vector3Storage, targetKey);
            count += CountTargetInStorage(_quaternionStorage, targetKey);
            count += CountTargetInStorage(_colorStorage, targetKey);
            count += CountTargetInStorage(_rectStorage, targetKey);
#endif
            return count;
        }

        internal async ValueTask WaitTargetAllAsync(TargetKey targetKey, CancellationToken cancellationToken)
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                CollectTargetHandles(targetKey, TweenProperty.None, _scratchHandles);
                if (_scratchHandles.Count == 0)
                {
                    return;
                }

                var first = _scratchHandles[0];
                _scratchHandles.Clear();
                await ToValueTask(first, cancelTweenOnToken: false, cancellationToken).ConfigureAwait(false);
            }
        }

        private void CollectAllActiveHandles(List<TweenHandle> destination)
        {
            destination.Clear();
            CollectStorageHandles(_delayStorage, StorageKind.Delay, destination);
            CollectStorageHandles(_floatStorage, StorageKind.Float, destination);
            CollectStorageHandles(_doubleStorage, StorageKind.Double, destination);
            CollectStorageHandles(_intStorage, StorageKind.Int, destination);
            CollectStorageHandles(_sequenceStorage, StorageKind.Sequence, destination);
#if UNITY_5_3_OR_NEWER
            CollectStorageHandles(_vector2Storage, StorageKind.Vector2, destination);
            CollectStorageHandles(_vector3Storage, StorageKind.Vector3, destination);
            CollectStorageHandles(_quaternionStorage, StorageKind.Quaternion, destination);
            CollectStorageHandles(_colorStorage, StorageKind.Color, destination);
            CollectStorageHandles(_rectStorage, StorageKind.Rect, destination);
#endif
        }

        private void CollectStorageHandles<TValue>(
            TweenStorage<TValue> storage,
            StorageKind kind,
            List<TweenHandle> destination
        )
            where TValue : struct
        {
            var count = storage.ActiveIndexCount;
            for (var i = 0; i < count; i++)
            {
                var idx = storage.GetActiveIndexAt(i);
                ref var entry = ref storage.GetRef(idx);
                if (entry.Common.IsActive)
                {
                    destination.Add(new TweenHandle(idx, entry.Common.Version, kind, _runnerId));
                }
            }
        }

        private void CollectTargetHandles(TargetKey targetKey, TweenProperty property, List<TweenHandle> destination)
        {
            destination.Clear();
            CollectTargetInStorage(_delayStorage, StorageKind.Delay, targetKey, property, destination);
            CollectTargetInStorage(_floatStorage, StorageKind.Float, targetKey, property, destination);
            CollectTargetInStorage(_doubleStorage, StorageKind.Double, targetKey, property, destination);
            CollectTargetInStorage(_intStorage, StorageKind.Int, targetKey, property, destination);
            CollectTargetInStorage(_sequenceStorage, StorageKind.Sequence, targetKey, property, destination);
#if UNITY_5_3_OR_NEWER
            CollectTargetInStorage(_vector2Storage, StorageKind.Vector2, targetKey, property, destination);
            CollectTargetInStorage(_vector3Storage, StorageKind.Vector3, targetKey, property, destination);
            CollectTargetInStorage(_quaternionStorage, StorageKind.Quaternion, targetKey, property, destination);
            CollectTargetInStorage(_colorStorage, StorageKind.Color, targetKey, property, destination);
            CollectTargetInStorage(_rectStorage, StorageKind.Rect, targetKey, property, destination);
#endif
        }

        private void CollectTargetInStorage<TValue>(
            TweenStorage<TValue> storage,
            StorageKind kind,
            TargetKey targetKey,
            TweenProperty property,
            List<TweenHandle> destination
        )
            where TValue : struct
        {
            var count = storage.ActiveIndexCount;
            for (var i = 0; i < count; i++)
            {
                var idx = storage.GetActiveIndexAt(i);
                ref var entry = ref storage.GetRef(idx);
                if (!entry.Common.IsActive)
                {
                    continue;
                }

                if (entry.Common.TargetKey != targetKey)
                {
                    continue;
                }

                if (property.IsValid && entry.Common.Property != property)
                {
                    continue;
                }

                destination.Add(new TweenHandle(idx, entry.Common.Version, kind, _runnerId));
            }
        }

        private static int CountTargetInStorage<TValue>(TweenStorage<TValue> storage, TargetKey targetKey)
            where TValue : struct
        {
            var matched = 0;
            var count = storage.ActiveIndexCount;
            for (var i = 0; i < count; i++)
            {
                var idx = storage.GetActiveIndexAt(i);
                ref var entry = ref storage.GetRef(idx);
                if (entry.Common.IsActive && entry.Common.TargetKey == targetKey)
                {
                    matched++;
                }
            }

            return matched;
        }
    }

    public readonly struct TweenTargetScope
    {
        private readonly TweenRunner _runner;
        private readonly TargetKey _targetKey;

        internal TweenTargetScope(TweenRunner runner, TargetKey targetKey)
        {
            _runner = runner;
            _targetKey = targetKey;
        }

        public int ActiveCount =>
            _runner is not null && !_runner.IsDisposed ? _runner.CountTargetActive(_targetKey) : 0;

        public TweenTargetScope Cancel(TweenProperty property)
        {
            if (_runner is not null && !_runner.IsDisposed)
            {
                _runner.CancelTargetProperty(_targetKey, property);
            }

            return this;
        }

        public TweenTargetScope CancelAll()
        {
            if (_runner is not null && !_runner.IsDisposed)
            {
                _runner.CancelTargetAll(_targetKey);
            }

            return this;
        }

        public TweenTargetScope Complete(TweenProperty property)
        {
            if (_runner is not null && !_runner.IsDisposed)
            {
                _runner.CompleteTargetProperty(_targetKey, property);
            }

            return this;
        }

        public TweenTargetScope CompleteAll()
        {
            if (_runner is not null && !_runner.IsDisposed)
            {
                _runner.CompleteTargetAll(_targetKey);
            }

            return this;
        }

        public ValueTask WaitAllAsync(CancellationToken cancellationToken = default)
        {
            if (_runner is null || _runner.IsDisposed)
            {
                return default;
            }

            return _runner.WaitTargetAllAsync(_targetKey, cancellationToken);
        }
    }
}
