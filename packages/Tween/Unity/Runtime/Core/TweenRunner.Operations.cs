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
                StorageKind.Vector4 => _vector4Storage.IsValid(handle.Index, handle.Version),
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
                case StorageKind.Vector4:
                    return ref _vector4Storage.GetRef(handle.Index).Common;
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
            if (handle.Kind == StorageKind.Sequence)
            {
                throw new NotSupportedException("SetLoops is not supported on Sequence tweens.");
            }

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
                _slotTable.RemoveIfMatches(common.TargetKey, common.Property, common.AuxInt, handle);
                common.IsSlotRegistered = false;
            }

            common.TargetKey = TargetKey.FromObject(target);
            if (common.Target is null && target is not null)
            {
                common.Target = target;
            }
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
                _slotTable.RemoveIfMatches(common.TargetKey, common.Property, common.AuxInt, handle);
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
            var auxInt = common.AuxInt;
            if (!targetKey.IsValid || !property.IsValid)
            {
                return;
            }

            if (
                _slotTable.TryGet(targetKey, property, auxInt, out var previous)
                && previous != handle
                && IsActive(previous)
            )
            {
                _totalReplacedCount++;
                _slotTable.Set(targetKey, property, auxInt, handle);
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

            _slotTable.Set(targetKey, property, auxInt, handle);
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
            if (!IsActive(handle))
            {
                return;
            }

            if (handle.Kind == StorageKind.Float)
            {
                ref var entry = ref _floatStorage.GetRef(handle.Index);
                entry.StartValue = value;
                entry.Common.HasExplicitFrom = true;
                return;
            }

            if (handle.Kind == StorageKind.Double)
            {
                ref var entry = ref _doubleStorage.GetRef(handle.Index);
                entry.StartValue = value;
                entry.Common.HasExplicitFrom = true;
                return;
            }

            throw new InvalidOperationException($"Cannot apply float From value to a {handle.Kind} tween.");
        }

        internal void SetFromDouble(TweenHandle handle, double value)
        {
            if (!IsActive(handle))
            {
                return;
            }

            if (handle.Kind == StorageKind.Double)
            {
                ref var entry = ref _doubleStorage.GetRef(handle.Index);
                entry.StartValue = value;
                entry.Common.HasExplicitFrom = true;
                return;
            }

            throw new InvalidOperationException($"Cannot apply double From value to a {handle.Kind} tween.");
        }

        internal void SetFromInt(TweenHandle handle, int value)
        {
            if (!IsActive(handle))
            {
                return;
            }

            if (handle.Kind == StorageKind.Int)
            {
                ref var entry = ref _intStorage.GetRef(handle.Index);
                entry.StartValue = value;
                entry.Common.HasExplicitFrom = true;
                return;
            }

            if (handle.Kind == StorageKind.Float)
            {
                ref var entry = ref _floatStorage.GetRef(handle.Index);
                entry.StartValue = value;
                entry.Common.HasExplicitFrom = true;
                return;
            }

            if (handle.Kind == StorageKind.Double)
            {
                ref var entry = ref _doubleStorage.GetRef(handle.Index);
                entry.StartValue = value;
                entry.Common.HasExplicitFrom = true;
                return;
            }

            throw new InvalidOperationException($"Cannot apply int From value to a {handle.Kind} tween.");
        }

#if UNITY_5_3_OR_NEWER
        internal void SetFromVector2(TweenHandle handle, Vector2 value)
        {
            if (!IsActive(handle))
            {
                return;
            }

            if (handle.Kind == StorageKind.Vector2)
            {
                ref var entry = ref _vector2Storage.GetRef(handle.Index);
                entry.StartValue = value;
                entry.Common.HasExplicitFrom = true;
                return;
            }

            throw new InvalidOperationException($"Cannot apply Vector2 From value to a {handle.Kind} tween.");
        }

        internal void SetFromVector3(TweenHandle handle, Vector3 value)
        {
            if (!IsActive(handle))
            {
                return;
            }

            if (handle.Kind == StorageKind.Vector3)
            {
                ref var entry = ref _vector3Storage.GetRef(handle.Index);
                entry.StartValue = value;
                entry.Common.HasExplicitFrom = true;
                return;
            }

            throw new InvalidOperationException($"Cannot apply Vector3 From value to a {handle.Kind} tween.");
        }

        internal void SetFromVector4(TweenHandle handle, Vector4 value)
        {
            if (!IsActive(handle))
            {
                return;
            }

            if (handle.Kind == StorageKind.Vector4)
            {
                ref var entry = ref _vector4Storage.GetRef(handle.Index);
                entry.StartValue = value;
                entry.Common.HasExplicitFrom = true;
                return;
            }

            throw new InvalidOperationException($"Cannot apply Vector4 From value to a {handle.Kind} tween.");
        }

        internal void SetFromQuaternion(TweenHandle handle, Quaternion value)
        {
            if (!IsActive(handle))
            {
                return;
            }

            if (handle.Kind == StorageKind.Quaternion)
            {
                ref var entry = ref _quaternionStorage.GetRef(handle.Index);
                entry.StartValue = value;
                entry.Common.HasExplicitFrom = true;
                return;
            }

            throw new InvalidOperationException($"Cannot apply Quaternion From value to a {handle.Kind} tween.");
        }

        internal void SetFromColor(TweenHandle handle, Color value)
        {
            if (!IsActive(handle))
            {
                return;
            }

            if (handle.Kind == StorageKind.Color)
            {
                ref var entry = ref _colorStorage.GetRef(handle.Index);
                entry.StartValue = value;
                entry.Common.HasExplicitFrom = true;
                return;
            }

            throw new InvalidOperationException($"Cannot apply Color From value to a {handle.Kind} tween.");
        }

        internal void SetFromRect(TweenHandle handle, Rect value)
        {
            if (!IsActive(handle))
            {
                return;
            }

            if (handle.Kind == StorageKind.Rect)
            {
                ref var entry = ref _rectStorage.GetRef(handle.Index);
                entry.StartValue = value;
                entry.Common.HasExplicitFrom = true;
                return;
            }

            throw new InvalidOperationException($"Cannot apply Rect From value to a {handle.Kind} tween.");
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

        internal void ValidateSequenceChild(TweenHandle handle)
        {
            if (handle.RunnerId != _runnerId)
            {
                throw new ArgumentException(
                    "Child tween must belong to the same TweenRunner as the sequence.",
                    nameof(handle)
                );
            }

            if (handle.Kind == StorageKind.Sequence)
            {
                throw new NotSupportedException("Nested sequences are not supported.");
            }

            if (IsActive(handle) && GetCommonRefUnsafe(handle).Loops < 0)
            {
                throw new NotSupportedException("Infinite-loop tweens cannot be added to a sequence.");
            }
        }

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
            entry.Common.Loops = 1;
            entry.Common.LoopType = LoopType.Restart;
            entry.Common.TimeMode = timeMode;
            entry.Common.UpdateTiming = timeMode == TweenTimeMode.Fixed ? TweenUpdateTiming.FixedUpdate : timing;
            entry.Common.Clock = clock;
            entry.Common.State = data;
            entry.Common.OnComplete = onComplete;
            entry.Common.OnCancel = onCancel;
            if (linkTarget is not null)
            {
                entry.Common.TargetKey = TargetKey.FromObject(linkTarget);
                entry.Common.Target = linkTarget;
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
                case StorageKind.Vector4:
                    CancelEntry(_vector4Storage, StorageKind.Vector4, handle.Index);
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
                    try
                    {
                        ref var entry = ref _floatStorage.GetRef(handle.Index);
                        if (!IsLinkedTargetDead(ref entry.Common))
                        {
                            if (!entry.Common.IsInitialized)
                            {
                                if (!entry.Common.HasExplicitFrom)
                                {
                                    entry.StartValue = ReadStartFloat(in entry.Common);
                                }

                                entry.Common.IsInitialized = true;
                            }

                            var loopIndex =
                                entry.Common.Loops > 0 ? entry.Common.Loops - 1 : entry.Common.CompletedLoops;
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
                    }
                    catch (Exception ex)
                    {
                        ReportException(ex);
                    }
                    finally
                    {
                        if (_floatStorage.IsValid(handle.Index, handle.Version))
                        {
                            CompleteEntryWithoutApply(_floatStorage, StorageKind.Float, handle.Index);
                        }
                    }

                    break;
                }
                case StorageKind.Double:
                {
                    try
                    {
                        ref var entry = ref _doubleStorage.GetRef(handle.Index);
                        if (!IsLinkedTargetDead(ref entry.Common))
                        {
                            if (!entry.Common.IsInitialized)
                            {
                                if (!entry.Common.HasExplicitFrom)
                                {
                                    entry.StartValue = ReadStartDouble(in entry.Common);
                                }

                                entry.Common.IsInitialized = true;
                            }

                            var loopIndex =
                                entry.Common.Loops > 0 ? entry.Common.Loops - 1 : entry.Common.CompletedLoops;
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
                    }
                    catch (Exception ex)
                    {
                        ReportException(ex);
                    }
                    finally
                    {
                        if (_doubleStorage.IsValid(handle.Index, handle.Version))
                        {
                            CompleteEntryWithoutApply(_doubleStorage, StorageKind.Double, handle.Index);
                        }
                    }

                    break;
                }
                case StorageKind.Int:
                {
                    try
                    {
                        ref var entry = ref _intStorage.GetRef(handle.Index);
                        if (!IsLinkedTargetDead(ref entry.Common))
                        {
                            if (!entry.Common.IsInitialized)
                            {
                                if (!entry.Common.HasExplicitFrom)
                                {
                                    entry.StartValue = ReadStartInt(in entry.Common);
                                }

                                entry.Common.IsInitialized = true;
                            }

                            var loopIndex =
                                entry.Common.Loops > 0 ? entry.Common.Loops - 1 : entry.Common.CompletedLoops;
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
                    }
                    catch (Exception ex)
                    {
                        ReportException(ex);
                    }
                    finally
                    {
                        if (_intStorage.IsValid(handle.Index, handle.Version))
                        {
                            CompleteEntryWithoutApply(_intStorage, StorageKind.Int, handle.Index);
                        }
                    }

                    break;
                }
                case StorageKind.Sequence:
                {
                    var seqData = _sequenceStorage.GetRef(handle.Index).Common.State as SequenceData;
                    try
                    {
                        CompleteSequenceChildren(seqData);
                    }
                    finally
                    {
                        if (_sequenceStorage.IsValid(handle.Index, handle.Version))
                        {
                            CompleteEntryWithoutApply(_sequenceStorage, StorageKind.Sequence, handle.Index);
                        }
                    }

                    break;
                }
#if UNITY_5_3_OR_NEWER
                case StorageKind.Vector2:
                {
                    try
                    {
                        ref var entry = ref _vector2Storage.GetRef(handle.Index);
                        if (!IsLinkedTargetDead(ref entry.Common))
                        {
                            if (!entry.Common.IsInitialized)
                            {
                                if (!entry.Common.HasExplicitFrom)
                                {
                                    entry.StartValue = ReadStartVector2(in entry.Common);
                                }

                                entry.Common.IsInitialized = true;
                            }

                            var loopIndex =
                                entry.Common.Loops > 0 ? entry.Common.Loops - 1 : entry.Common.CompletedLoops;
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
                    }
                    catch (Exception ex)
                    {
                        ReportException(ex);
                    }
                    finally
                    {
                        if (_vector2Storage.IsValid(handle.Index, handle.Version))
                        {
                            CompleteEntryWithoutApply(_vector2Storage, StorageKind.Vector2, handle.Index);
                        }
                    }

                    break;
                }
                case StorageKind.Vector3:
                {
                    try
                    {
                        ref var entry = ref _vector3Storage.GetRef(handle.Index);
                        if (!IsLinkedTargetDead(ref entry.Common))
                        {
                            if (!entry.Common.IsInitialized)
                            {
                                if (!entry.Common.HasExplicitFrom)
                                {
                                    entry.StartValue = ReadStartVector3(in entry.Common);
                                }

                                entry.Common.IsInitialized = true;
                            }

                            var loopIndex =
                                entry.Common.Loops > 0 ? entry.Common.Loops - 1 : entry.Common.CompletedLoops;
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
                    }
                    catch (Exception ex)
                    {
                        ReportException(ex);
                    }
                    finally
                    {
                        if (_vector3Storage.IsValid(handle.Index, handle.Version))
                        {
                            CompleteEntryWithoutApply(_vector3Storage, StorageKind.Vector3, handle.Index);
                        }
                    }

                    break;
                }
                case StorageKind.Vector4:
                {
                    try
                    {
                        ref var entry = ref _vector4Storage.GetRef(handle.Index);
                        if (!IsLinkedTargetDead(ref entry.Common))
                        {
                            if (!entry.Common.IsInitialized)
                            {
                                if (!entry.Common.HasExplicitFrom)
                                {
                                    entry.StartValue = ReadStartVector4(in entry.Common);
                                }

                                entry.Common.IsInitialized = true;
                            }

                            var loopIndex =
                                entry.Common.Loops > 0 ? entry.Common.Loops - 1 : entry.Common.CompletedLoops;
                            var finalT = entry.Common.LoopType == LoopType.Yoyo && (loopIndex & 1) == 1 ? 0f : 1f;
                            var eased = EvaluateEase(in entry.Common, finalT);
                            var val = InterpolateVector4(
                                entry.StartValue,
                                entry.EndValue,
                                eased,
                                loopIndex,
                                entry.Common.LoopType
                            );
                            ApplyVector4(in entry.Common, val);
                        }
                    }
                    catch (Exception ex)
                    {
                        ReportException(ex);
                    }
                    finally
                    {
                        if (_vector4Storage.IsValid(handle.Index, handle.Version))
                        {
                            CompleteEntryWithoutApply(_vector4Storage, StorageKind.Vector4, handle.Index);
                        }
                    }

                    break;
                }
                case StorageKind.Quaternion:
                {
                    try
                    {
                        ref var entry = ref _quaternionStorage.GetRef(handle.Index);
                        if (!IsLinkedTargetDead(ref entry.Common))
                        {
                            if (!entry.Common.IsInitialized)
                            {
                                if (!entry.Common.HasExplicitFrom)
                                {
                                    entry.StartValue = ReadStartQuaternion(in entry.Common);
                                }

                                entry.Common.IsInitialized = true;
                            }

                            var loopIndex =
                                entry.Common.Loops > 0 ? entry.Common.Loops - 1 : entry.Common.CompletedLoops;
                            var finalT = entry.Common.LoopType == LoopType.Yoyo && (loopIndex & 1) == 1 ? 0f : 1f;
                            var eased = EvaluateEase(in entry.Common, finalT);
                            var val = Quaternion.SlerpUnclamped(entry.StartValue, entry.EndValue, eased);
                            ApplyQuaternion(in entry.Common, val);
                        }
                    }
                    catch (Exception ex)
                    {
                        ReportException(ex);
                    }
                    finally
                    {
                        if (_quaternionStorage.IsValid(handle.Index, handle.Version))
                        {
                            CompleteEntryWithoutApply(_quaternionStorage, StorageKind.Quaternion, handle.Index);
                        }
                    }

                    break;
                }
                case StorageKind.Color:
                {
                    try
                    {
                        ref var entry = ref _colorStorage.GetRef(handle.Index);
                        if (!IsLinkedTargetDead(ref entry.Common))
                        {
                            if (!entry.Common.IsInitialized)
                            {
                                if (!entry.Common.HasExplicitFrom)
                                {
                                    entry.StartValue = ReadStartColor(in entry.Common);
                                }

                                entry.Common.IsInitialized = true;
                            }

                            var loopIndex =
                                entry.Common.Loops > 0 ? entry.Common.Loops - 1 : entry.Common.CompletedLoops;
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
                    }
                    catch (Exception ex)
                    {
                        ReportException(ex);
                    }
                    finally
                    {
                        if (_colorStorage.IsValid(handle.Index, handle.Version))
                        {
                            CompleteEntryWithoutApply(_colorStorage, StorageKind.Color, handle.Index);
                        }
                    }

                    break;
                }
                case StorageKind.Rect:
                {
                    try
                    {
                        ref var entry = ref _rectStorage.GetRef(handle.Index);
                        if (!IsLinkedTargetDead(ref entry.Common))
                        {
                            if (!entry.Common.IsInitialized)
                            {
                                if (!entry.Common.HasExplicitFrom)
                                {
                                    entry.StartValue = ReadStartRect(in entry.Common);
                                }

                                entry.Common.IsInitialized = true;
                            }

                            var loopIndex =
                                entry.Common.Loops > 0 ? entry.Common.Loops - 1 : entry.Common.CompletedLoops;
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
                    }
                    catch (Exception ex)
                    {
                        ReportException(ex);
                    }
                    finally
                    {
                        if (_rectStorage.IsValid(handle.Index, handle.Version))
                        {
                            CompleteEntryWithoutApply(_rectStorage, StorageKind.Rect, handle.Index);
                        }
                    }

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
                _slotTable.RemoveIfMatches(entry.Common.TargetKey, entry.Common.Property, entry.Common.AuxInt, handle);
            }

            storage.Release(index, _isTicking);
            _totalCompletedCount++;

            NotifyWaiters(waiterHead, completed: true);
            if (onComplete is not null)
            {
                try
                {
                    onComplete.Invoke();
                }
                catch (Exception ex)
                {
                    ReportException(ex);
                }
            }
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
                _slotTable.RemoveIfMatches(entry.Common.TargetKey, entry.Common.Property, entry.Common.AuxInt, handle);
            }

            storage.Release(index, _isTicking);
            _totalCanceledCount++;

            NotifyWaiters(waiterHead, completed: false);
            if (onCancel is not null)
            {
                try
                {
                    onCancel.Invoke();
                }
                catch (Exception ex)
                {
                    ReportException(ex);
                }
            }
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
                _slotTable.RemoveIfMatches(entry.Common.TargetKey, entry.Common.Property, entry.Common.AuxInt, handle);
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
            if (!AttachWaiter(handle, node))
            {
                node.NotifyCanceled();
            }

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
            var startIndex = _scratchHandles.Count;
            try
            {
                AppendTargetHandles(targetKey, property, _scratchHandles);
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

        internal void CompleteTargetProperty(TargetKey targetKey, TweenProperty property)
        {
            var startIndex = _scratchHandles.Count;
            try
            {
                AppendTargetHandles(targetKey, property, _scratchHandles);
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

        internal void CancelTargetAll(TargetKey targetKey)
        {
            var startIndex = _scratchHandles.Count;
            try
            {
                AppendTargetHandles(targetKey, TweenProperty.None, _scratchHandles);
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

        internal void CompleteTargetAll(TargetKey targetKey)
        {
            var startIndex = _scratchHandles.Count;
            try
            {
                AppendTargetHandles(targetKey, TweenProperty.None, _scratchHandles);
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
            count += CountTargetInStorage(_vector4Storage, targetKey);
            count += CountTargetInStorage(_quaternionStorage, targetKey);
            count += CountTargetInStorage(_colorStorage, targetKey);
            count += CountTargetInStorage(_rectStorage, targetKey);
#endif
            return count;
        }

        internal ValueTask WaitTargetAllAsync(TargetKey targetKey, CancellationToken cancellationToken)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return new ValueTask(Task.FromCanceled(cancellationToken));
            }

            if (!TryFindFirstTargetHandle(targetKey, out var first))
            {
                return default;
            }

            return WaitTargetAllCoreAsync(targetKey, first, cancellationToken);
        }

        private async ValueTask WaitTargetAllCoreAsync(
            TargetKey targetKey,
            TweenHandle current,
            CancellationToken cancellationToken
        )
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await ToValueTask(current, cancelTweenOnToken: false, cancellationToken);
                if (_disposed || !TryFindFirstTargetHandle(targetKey, out current))
                {
                    return;
                }
            }
        }

        private bool TryFindFirstTargetHandle(TargetKey targetKey, out TweenHandle handle)
        {
            if (TryFindFirstTargetInStorage(_delayStorage, StorageKind.Delay, targetKey, out handle))
            {
                return true;
            }

            if (TryFindFirstTargetInStorage(_floatStorage, StorageKind.Float, targetKey, out handle))
            {
                return true;
            }

            if (TryFindFirstTargetInStorage(_doubleStorage, StorageKind.Double, targetKey, out handle))
            {
                return true;
            }

            if (TryFindFirstTargetInStorage(_intStorage, StorageKind.Int, targetKey, out handle))
            {
                return true;
            }

            if (TryFindFirstTargetInStorage(_sequenceStorage, StorageKind.Sequence, targetKey, out handle))
            {
                return true;
            }

#if UNITY_5_3_OR_NEWER
            if (TryFindFirstTargetInStorage(_vector2Storage, StorageKind.Vector2, targetKey, out handle))
            {
                return true;
            }

            if (TryFindFirstTargetInStorage(_vector3Storage, StorageKind.Vector3, targetKey, out handle))
            {
                return true;
            }

            if (TryFindFirstTargetInStorage(_vector4Storage, StorageKind.Vector4, targetKey, out handle))
            {
                return true;
            }

            if (TryFindFirstTargetInStorage(_quaternionStorage, StorageKind.Quaternion, targetKey, out handle))
            {
                return true;
            }

            if (TryFindFirstTargetInStorage(_colorStorage, StorageKind.Color, targetKey, out handle))
            {
                return true;
            }

            if (TryFindFirstTargetInStorage(_rectStorage, StorageKind.Rect, targetKey, out handle))
            {
                return true;
            }
#endif
            handle = default;
            return false;
        }

        private bool TryFindFirstTargetInStorage<TValue>(
            TweenStorage<TValue> storage,
            StorageKind kind,
            TargetKey targetKey,
            out TweenHandle handle
        )
            where TValue : struct
        {
            var count = storage.ActiveIndexCount;
            for (var i = 0; i < count; i++)
            {
                var idx = storage.GetActiveIndexAt(i);
                ref var entry = ref storage.GetRef(idx);
                if (entry.Common.IsActive && entry.Common.TargetKey == targetKey)
                {
                    handle = new TweenHandle(idx, entry.Common.Version, kind, _runnerId);
                    return true;
                }
            }

            handle = default;
            return false;
        }

        private void AppendAllActiveHandles(List<TweenHandle> destination)
        {
            CollectStorageHandles(_delayStorage, StorageKind.Delay, destination);
            CollectStorageHandles(_floatStorage, StorageKind.Float, destination);
            CollectStorageHandles(_doubleStorage, StorageKind.Double, destination);
            CollectStorageHandles(_intStorage, StorageKind.Int, destination);
            CollectStorageHandles(_sequenceStorage, StorageKind.Sequence, destination);
#if UNITY_5_3_OR_NEWER
            CollectStorageHandles(_vector2Storage, StorageKind.Vector2, destination);
            CollectStorageHandles(_vector3Storage, StorageKind.Vector3, destination);
            CollectStorageHandles(_vector4Storage, StorageKind.Vector4, destination);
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

        private void AppendTargetHandles(TargetKey targetKey, TweenProperty property, List<TweenHandle> destination)
        {
            CollectTargetInStorage(_delayStorage, StorageKind.Delay, targetKey, property, destination);
            CollectTargetInStorage(_floatStorage, StorageKind.Float, targetKey, property, destination);
            CollectTargetInStorage(_doubleStorage, StorageKind.Double, targetKey, property, destination);
            CollectTargetInStorage(_intStorage, StorageKind.Int, targetKey, property, destination);
            CollectTargetInStorage(_sequenceStorage, StorageKind.Sequence, targetKey, property, destination);
#if UNITY_5_3_OR_NEWER
            CollectTargetInStorage(_vector2Storage, StorageKind.Vector2, targetKey, property, destination);
            CollectTargetInStorage(_vector3Storage, StorageKind.Vector3, targetKey, property, destination);
            CollectTargetInStorage(_vector4Storage, StorageKind.Vector4, targetKey, property, destination);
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
