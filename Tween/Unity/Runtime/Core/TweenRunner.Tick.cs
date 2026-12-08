using System;
using System.Runtime.CompilerServices;
using UnityKits.Tween.Internal;
#if UNITY_5_3_OR_NEWER
using UnityEngine;
#endif

namespace UnityKits.Tween
{
    public sealed partial class TweenRunner
    {
        private void TickDelayStorage(float deltaTime, float unscaledDeltaTime, TweenUpdateTiming timing)
        {
            var count = _delayStorage.ActiveIndexCount;
            for (var i = 0; i < count; i++)
            {
                var idx = _delayStorage.GetActiveIndexAt(i);
                ref var entry = ref _delayStorage.GetRef(idx);
                if (!entry.Common.IsActive || entry.Common.IsPaused || entry.Common.ManagedBySequence)
                {
                    continue;
                }

                if (entry.Common.UpdateTiming != timing)
                {
                    continue;
                }

                var dt = ResolveDeltaTime(in entry.Common, deltaTime, unscaledDeltaTime);
                StepDelayEntry(idx, dt);
            }
        }

        private void StepDelayEntry(int idx, float dt)
        {
            ref var entry = ref _delayStorage.GetRef(idx);
            if (!entry.Common.IsActive)
            {
                return;
            }

            if (IsLinkedTargetDead(ref entry.Common))
            {
                SilentRelease(_delayStorage, StorageKind.Delay, idx);
                return;
            }

            entry.Common.IsInitialized = true;
            if (AdvanceTiming(ref entry.Common, dt, out _, out _))
            {
                CompleteEntryWithoutApply(_delayStorage, StorageKind.Delay, idx);
            }
        }

        private void TickFloatStorage(float deltaTime, float unscaledDeltaTime, TweenUpdateTiming timing)
        {
            var count = _floatStorage.ActiveIndexCount;
            for (var i = 0; i < count; i++)
            {
                var idx = _floatStorage.GetActiveIndexAt(i);
                ref var entry = ref _floatStorage.GetRef(idx);
                if (!entry.Common.IsActive || entry.Common.IsPaused || entry.Common.ManagedBySequence)
                {
                    continue;
                }

                if (entry.Common.UpdateTiming != timing)
                {
                    continue;
                }

                var dt = ResolveDeltaTime(in entry.Common, deltaTime, unscaledDeltaTime);
                StepFloatEntry(idx, dt);
            }
        }

        private void StepFloatEntry(int idx, float dt)
        {
            ref var entry = ref _floatStorage.GetRef(idx);
            if (!entry.Common.IsActive)
            {
                return;
            }

            if (IsLinkedTargetDead(ref entry.Common))
            {
                SilentRelease(_floatStorage, StorageKind.Float, idx);
                return;
            }

            if (!entry.Common.IsInitialized)
            {
                if (!entry.Common.HasExplicitFrom)
                {
#if UNITY_5_3_OR_NEWER
                    entry.StartValue = TweenUnityBindings.ReadFloat(in entry.Common);
#endif
                }

                entry.Common.IsInitialized = true;
            }

            var wasDelayed = entry.Common.Delay > 0f;
            var completed = AdvanceTiming(ref entry.Common, dt, out var eased, out var loopIndex);
            if (wasDelayed && entry.Common.Delay > 0f)
            {
                return;
            }

            var value = InterpolateFloat(entry.StartValue, entry.EndValue, eased, loopIndex, entry.Common.LoopType);
            ApplyFloat(in entry.Common, value);

            if (completed && entry.Common.IsActive)
            {
                CompleteEntryWithoutApply(_floatStorage, StorageKind.Float, idx);
            }
        }

        private void TickDoubleStorage(float deltaTime, float unscaledDeltaTime, TweenUpdateTiming timing)
        {
            var count = _doubleStorage.ActiveIndexCount;
            for (var i = 0; i < count; i++)
            {
                var idx = _doubleStorage.GetActiveIndexAt(i);
                ref var entry = ref _doubleStorage.GetRef(idx);
                if (!entry.Common.IsActive || entry.Common.IsPaused || entry.Common.ManagedBySequence)
                {
                    continue;
                }

                if (entry.Common.UpdateTiming != timing)
                {
                    continue;
                }

                var dt = ResolveDeltaTime(in entry.Common, deltaTime, unscaledDeltaTime);
                StepDoubleEntry(idx, dt);
            }
        }

        private void StepDoubleEntry(int idx, float dt)
        {
            ref var entry = ref _doubleStorage.GetRef(idx);
            if (!entry.Common.IsActive)
            {
                return;
            }

            if (IsLinkedTargetDead(ref entry.Common))
            {
                SilentRelease(_doubleStorage, StorageKind.Double, idx);
                return;
            }

            entry.Common.IsInitialized = true;
            var wasDelayed = entry.Common.Delay > 0f;
            var completed = AdvanceTiming(ref entry.Common, dt, out var eased, out var loopIndex);
            if (wasDelayed && entry.Common.Delay > 0f)
            {
                return;
            }

            var value = InterpolateDouble(entry.StartValue, entry.EndValue, eased, loopIndex, entry.Common.LoopType);
            ApplyDouble(in entry.Common, value);

            if (completed && entry.Common.IsActive)
            {
                CompleteEntryWithoutApply(_doubleStorage, StorageKind.Double, idx);
            }
        }

        private void TickIntStorage(float deltaTime, float unscaledDeltaTime, TweenUpdateTiming timing)
        {
            var count = _intStorage.ActiveIndexCount;
            for (var i = 0; i < count; i++)
            {
                var idx = _intStorage.GetActiveIndexAt(i);
                ref var entry = ref _intStorage.GetRef(idx);
                if (!entry.Common.IsActive || entry.Common.IsPaused || entry.Common.ManagedBySequence)
                {
                    continue;
                }

                if (entry.Common.UpdateTiming != timing)
                {
                    continue;
                }

                var dt = ResolveDeltaTime(in entry.Common, deltaTime, unscaledDeltaTime);
                StepIntEntry(idx, dt);
            }
        }

        private void StepIntEntry(int idx, float dt)
        {
            ref var entry = ref _intStorage.GetRef(idx);
            if (!entry.Common.IsActive)
            {
                return;
            }

            if (IsLinkedTargetDead(ref entry.Common))
            {
                SilentRelease(_intStorage, StorageKind.Int, idx);
                return;
            }

            entry.Common.IsInitialized = true;
            var wasDelayed = entry.Common.Delay > 0f;
            var completed = AdvanceTiming(ref entry.Common, dt, out var eased, out var loopIndex);
            if (wasDelayed && entry.Common.Delay > 0f)
            {
                return;
            }

            var value = InterpolateInt(entry.StartValue, entry.EndValue, eased, loopIndex, entry.Common.LoopType);
            ApplyInt(in entry.Common, value);

            if (completed && entry.Common.IsActive)
            {
                CompleteEntryWithoutApply(_intStorage, StorageKind.Int, idx);
            }
        }

#if UNITY_5_3_OR_NEWER
        private void TickVector2Storage(float deltaTime, float unscaledDeltaTime, TweenUpdateTiming timing)
        {
            var count = _vector2Storage.ActiveIndexCount;
            for (var i = 0; i < count; i++)
            {
                var idx = _vector2Storage.GetActiveIndexAt(i);
                ref var entry = ref _vector2Storage.GetRef(idx);
                if (!entry.Common.IsActive || entry.Common.IsPaused || entry.Common.ManagedBySequence)
                {
                    continue;
                }

                if (entry.Common.UpdateTiming != timing)
                {
                    continue;
                }

                var dt = ResolveDeltaTime(in entry.Common, deltaTime, unscaledDeltaTime);
                StepVector2Entry(idx, dt);
            }
        }

        private void StepVector2Entry(int idx, float dt)
        {
            ref var entry = ref _vector2Storage.GetRef(idx);
            if (!entry.Common.IsActive)
            {
                return;
            }

            if (IsLinkedTargetDead(ref entry.Common))
            {
                SilentRelease(_vector2Storage, StorageKind.Vector2, idx);
                return;
            }

            if (!entry.Common.IsInitialized)
            {
                if (!entry.Common.HasExplicitFrom)
                {
                    entry.StartValue = TweenUnityBindings.ReadVector2(in entry.Common);
                }

                entry.Common.IsInitialized = true;
            }

            var wasDelayed = entry.Common.Delay > 0f;
            var completed = AdvanceTiming(ref entry.Common, dt, out var eased, out var loopIndex);
            if (wasDelayed && entry.Common.Delay > 0f)
            {
                return;
            }

            var value = InterpolateVector2(entry.StartValue, entry.EndValue, eased, loopIndex, entry.Common.LoopType);
            ApplyVector2(in entry.Common, value);

            if (completed && entry.Common.IsActive)
            {
                CompleteEntryWithoutApply(_vector2Storage, StorageKind.Vector2, idx);
            }
        }

        private void TickVector3Storage(float deltaTime, float unscaledDeltaTime, TweenUpdateTiming timing)
        {
            var count = _vector3Storage.ActiveIndexCount;
            for (var i = 0; i < count; i++)
            {
                var idx = _vector3Storage.GetActiveIndexAt(i);
                ref var entry = ref _vector3Storage.GetRef(idx);
                if (!entry.Common.IsActive || entry.Common.IsPaused || entry.Common.ManagedBySequence)
                {
                    continue;
                }

                if (entry.Common.UpdateTiming != timing)
                {
                    continue;
                }

                var dt = ResolveDeltaTime(in entry.Common, deltaTime, unscaledDeltaTime);
                StepVector3Entry(idx, dt);
            }
        }

        private void StepVector3Entry(int idx, float dt)
        {
            ref var entry = ref _vector3Storage.GetRef(idx);
            if (!entry.Common.IsActive)
            {
                return;
            }

            if (IsLinkedTargetDead(ref entry.Common))
            {
                SilentRelease(_vector3Storage, StorageKind.Vector3, idx);
                return;
            }

            if (!entry.Common.IsInitialized)
            {
                if (!entry.Common.HasExplicitFrom)
                {
                    entry.StartValue = TweenUnityBindings.ReadVector3(in entry.Common);
                }

                entry.Common.IsInitialized = true;
            }

            var wasDelayed = entry.Common.Delay > 0f;
            var completed = AdvanceTiming(ref entry.Common, dt, out var eased, out var loopIndex);
            if (wasDelayed && entry.Common.Delay > 0f)
            {
                return;
            }

            var value = InterpolateVector3(entry.StartValue, entry.EndValue, eased, loopIndex, entry.Common.LoopType);
            ApplyVector3(in entry.Common, value);

            if (completed && entry.Common.IsActive)
            {
                CompleteEntryWithoutApply(_vector3Storage, StorageKind.Vector3, idx);
            }
        }

        private void TickQuaternionStorage(float deltaTime, float unscaledDeltaTime, TweenUpdateTiming timing)
        {
            var count = _quaternionStorage.ActiveIndexCount;
            for (var i = 0; i < count; i++)
            {
                var idx = _quaternionStorage.GetActiveIndexAt(i);
                ref var entry = ref _quaternionStorage.GetRef(idx);
                if (!entry.Common.IsActive || entry.Common.IsPaused || entry.Common.ManagedBySequence)
                {
                    continue;
                }

                if (entry.Common.UpdateTiming != timing)
                {
                    continue;
                }

                var dt = ResolveDeltaTime(in entry.Common, deltaTime, unscaledDeltaTime);
                StepQuaternionEntry(idx, dt);
            }
        }

        private void StepQuaternionEntry(int idx, float dt)
        {
            ref var entry = ref _quaternionStorage.GetRef(idx);
            if (!entry.Common.IsActive)
            {
                return;
            }

            if (IsLinkedTargetDead(ref entry.Common))
            {
                SilentRelease(_quaternionStorage, StorageKind.Quaternion, idx);
                return;
            }

            if (!entry.Common.IsInitialized)
            {
                if (!entry.Common.HasExplicitFrom)
                {
                    entry.StartValue = TweenUnityBindings.ReadQuaternion(in entry.Common);
                }

                entry.Common.IsInitialized = true;
            }

            var wasDelayed = entry.Common.Delay > 0f;
            var completed = AdvanceTiming(ref entry.Common, dt, out var eased, out _);
            if (wasDelayed && entry.Common.Delay > 0f)
            {
                return;
            }

            var value = Quaternion.SlerpUnclamped(entry.StartValue, entry.EndValue, eased);
            ApplyQuaternion(in entry.Common, value);

            if (completed && entry.Common.IsActive)
            {
                CompleteEntryWithoutApply(_quaternionStorage, StorageKind.Quaternion, idx);
            }
        }

        private void TickColorStorage(float deltaTime, float unscaledDeltaTime, TweenUpdateTiming timing)
        {
            var count = _colorStorage.ActiveIndexCount;
            for (var i = 0; i < count; i++)
            {
                var idx = _colorStorage.GetActiveIndexAt(i);
                ref var entry = ref _colorStorage.GetRef(idx);
                if (!entry.Common.IsActive || entry.Common.IsPaused || entry.Common.ManagedBySequence)
                {
                    continue;
                }

                if (entry.Common.UpdateTiming != timing)
                {
                    continue;
                }

                var dt = ResolveDeltaTime(in entry.Common, deltaTime, unscaledDeltaTime);
                StepColorEntry(idx, dt);
            }
        }

        private void StepColorEntry(int idx, float dt)
        {
            ref var entry = ref _colorStorage.GetRef(idx);
            if (!entry.Common.IsActive)
            {
                return;
            }

            if (IsLinkedTargetDead(ref entry.Common))
            {
                SilentRelease(_colorStorage, StorageKind.Color, idx);
                return;
            }

            if (!entry.Common.IsInitialized)
            {
                if (!entry.Common.HasExplicitFrom)
                {
                    entry.StartValue = TweenUnityBindings.ReadColor(in entry.Common);
                }

                entry.Common.IsInitialized = true;
            }

            var wasDelayed = entry.Common.Delay > 0f;
            var completed = AdvanceTiming(ref entry.Common, dt, out var eased, out var loopIndex);
            if (wasDelayed && entry.Common.Delay > 0f)
            {
                return;
            }

            var value = InterpolateColor(entry.StartValue, entry.EndValue, eased, loopIndex, entry.Common.LoopType);
            ApplyColor(in entry.Common, value);

            if (completed && entry.Common.IsActive)
            {
                CompleteEntryWithoutApply(_colorStorage, StorageKind.Color, idx);
            }
        }

        private void TickRectStorage(float deltaTime, float unscaledDeltaTime, TweenUpdateTiming timing)
        {
            var count = _rectStorage.ActiveIndexCount;
            for (var i = 0; i < count; i++)
            {
                var idx = _rectStorage.GetActiveIndexAt(i);
                ref var entry = ref _rectStorage.GetRef(idx);
                if (!entry.Common.IsActive || entry.Common.IsPaused || entry.Common.ManagedBySequence)
                {
                    continue;
                }

                if (entry.Common.UpdateTiming != timing)
                {
                    continue;
                }

                var dt = ResolveDeltaTime(in entry.Common, deltaTime, unscaledDeltaTime);
                StepRectEntry(idx, dt);
            }
        }

        private void StepRectEntry(int idx, float dt)
        {
            ref var entry = ref _rectStorage.GetRef(idx);
            if (!entry.Common.IsActive)
            {
                return;
            }

            if (IsLinkedTargetDead(ref entry.Common))
            {
                SilentRelease(_rectStorage, StorageKind.Rect, idx);
                return;
            }

            entry.Common.IsInitialized = true;
            var wasDelayed = entry.Common.Delay > 0f;
            var completed = AdvanceTiming(ref entry.Common, dt, out var eased, out var loopIndex);
            if (wasDelayed && entry.Common.Delay > 0f)
            {
                return;
            }

            var value = InterpolateRect(entry.StartValue, entry.EndValue, eased, loopIndex, entry.Common.LoopType);
            ApplyRect(in entry.Common, value);

            if (completed && entry.Common.IsActive)
            {
                CompleteEntryWithoutApply(_rectStorage, StorageKind.Rect, idx);
            }
        }
#endif

        private void TickSequenceStorage(float deltaTime, float unscaledDeltaTime, TweenUpdateTiming timing)
        {
            var count = _sequenceStorage.ActiveIndexCount;
            for (var i = 0; i < count; i++)
            {
                var idx = _sequenceStorage.GetActiveIndexAt(i);
                ref var entry = ref _sequenceStorage.GetRef(idx);
                if (!entry.Common.IsActive || entry.Common.IsPaused)
                {
                    continue;
                }

                if (entry.Common.UpdateTiming != timing)
                {
                    continue;
                }

                if (IsLinkedTargetDead(ref entry.Common))
                {
                    CancelSequenceChildren(entry.Common.State as SequenceData);
                    SilentRelease(_sequenceStorage, StorageKind.Sequence, idx);
                    continue;
                }

                var dt = ResolveDeltaTime(in entry.Common, deltaTime, unscaledDeltaTime);
                StepSequenceEntry(idx, dt);
            }
        }

        private void StepSequenceEntry(int idx, float dt)
        {
            ref var entry = ref _sequenceStorage.GetRef(idx);
            if (!entry.Common.IsActive)
            {
                return;
            }

            var seqData = entry.Common.State as SequenceData;
            if (seqData is null)
            {
                CompleteEntryWithoutApply(_sequenceStorage, StorageKind.Sequence, idx);
                return;
            }

            entry.Common.IsInitialized = true;

            if (entry.Common.Delay > 0f)
            {
                if (dt < entry.Common.Delay)
                {
                    entry.Common.Delay -= dt;
                    return;
                }

                dt -= entry.Common.Delay;
                entry.Common.Delay = 0f;
            }

            var prevTime = entry.Common.Elapsed;
            var nextTime = prevTime + dt;
            entry.Common.Elapsed = nextTime;

            var items = seqData.Items;
            for (var i = 0; i < items.Length; i++)
            {
                if (!entry.Common.IsActive)
                {
                    return;
                }

                ref var item = ref items[i];
                if (nextTime < item.StartTime)
                {
                    continue;
                }

                if (item.IsCallback)
                {
                    if (!item.Triggered)
                    {
                        item.Triggered = true;
                        item.Callback!.Invoke();
                    }

                    continue;
                }

                if (!IsActive(item.ChildHandle))
                {
                    item.Triggered = true;
                    continue;
                }

                var stepDt = item.Triggered ? dt : MathF.Max(0f, nextTime - item.StartTime);
                item.Triggered = true;
                StepManagedChild(item.ChildHandle, stepDt);
            }

            if (!entry.Common.IsActive)
            {
                return;
            }

            if (nextTime >= seqData.TotalDuration && !HasActiveSequenceChildren(seqData))
            {
                CompleteEntryWithoutApply(_sequenceStorage, StorageKind.Sequence, idx);
            }
        }

        private void StepManagedChild(TweenHandle handle, float dt)
        {
            switch (handle.Kind)
            {
                case StorageKind.Delay:
                    if (_delayStorage.IsValid(handle.Index, handle.Version))
                    {
                        StepDelayEntry(handle.Index, dt);
                    }
                    break;
                case StorageKind.Float:
                    if (_floatStorage.IsValid(handle.Index, handle.Version))
                    {
                        StepFloatEntry(handle.Index, dt);
                    }
                    break;
                case StorageKind.Double:
                    if (_doubleStorage.IsValid(handle.Index, handle.Version))
                    {
                        StepDoubleEntry(handle.Index, dt);
                    }
                    break;
                case StorageKind.Int:
                    if (_intStorage.IsValid(handle.Index, handle.Version))
                    {
                        StepIntEntry(handle.Index, dt);
                    }
                    break;
#if UNITY_5_3_OR_NEWER
                case StorageKind.Vector2:
                    if (_vector2Storage.IsValid(handle.Index, handle.Version))
                    {
                        StepVector2Entry(handle.Index, dt);
                    }
                    break;
                case StorageKind.Vector3:
                    if (_vector3Storage.IsValid(handle.Index, handle.Version))
                    {
                        StepVector3Entry(handle.Index, dt);
                    }
                    break;
                case StorageKind.Quaternion:
                    if (_quaternionStorage.IsValid(handle.Index, handle.Version))
                    {
                        StepQuaternionEntry(handle.Index, dt);
                    }
                    break;
                case StorageKind.Color:
                    if (_colorStorage.IsValid(handle.Index, handle.Version))
                    {
                        StepColorEntry(handle.Index, dt);
                    }
                    break;
                case StorageKind.Rect:
                    if (_rectStorage.IsValid(handle.Index, handle.Version))
                    {
                        StepRectEntry(handle.Index, dt);
                    }
                    break;
#endif
            }
        }

        private bool HasActiveSequenceChildren(SequenceData data)
        {
            var items = data.Items;
            for (var i = 0; i < items.Length; i++)
            {
                if (!items[i].IsCallback && IsActive(items[i].ChildHandle))
                {
                    return true;
                }
            }

            return false;
        }

        private void CancelSequenceChildren(SequenceData? data)
        {
            if (data is null)
            {
                return;
            }

            var items = data.Items;
            for (var i = 0; i < items.Length; i++)
            {
                if (!items[i].IsCallback && IsActive(items[i].ChildHandle))
                {
                    Cancel(items[i].ChildHandle);
                }
            }
        }

        private void CompleteSequenceChildren(SequenceData? data)
        {
            if (data is null)
            {
                return;
            }

            var items = data.Items;
            for (var i = 0; i < items.Length; i++)
            {
                ref var item = ref items[i];
                if (item.IsCallback)
                {
                    if (!item.Triggered)
                    {
                        item.Triggered = true;
                        item.Callback!.Invoke();
                    }
                }
                else if (IsActive(item.ChildHandle))
                {
                    Complete(item.ChildHandle);
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsLinkedTargetDead(ref TweenCommonData common)
        {
#if UNITY_5_3_OR_NEWER
            if (!ReferenceEquals(common.LinkedUnityObject, null) && !common.LinkedUnityObject)
            {
                return true;
            }

            if (common.CancelOnDetach && TweenUnityBindings.IsVisualElementDetached(ref common))
            {
                return true;
            }
#endif
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float InterpolateFloat(float start, float end, float eased, int loopIndex, LoopType loopType)
        {
            var delta = end - start;
            if (loopType == LoopType.Incremental && loopIndex > 0)
            {
                return start + delta * (loopIndex + eased);
            }

            return start + delta * eased;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static double InterpolateDouble(double start, double end, float eased, int loopIndex, LoopType loopType)
        {
            var delta = end - start;
            if (loopType == LoopType.Incremental && loopIndex > 0)
            {
                return start + delta * (loopIndex + (double)eased);
            }

            return start + delta * eased;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int InterpolateInt(int start, int end, float eased, int loopIndex, LoopType loopType)
        {
            var delta = (double)(end - start);
            var raw =
                loopType == LoopType.Incremental && loopIndex > 0
                    ? start + delta * (loopIndex + (double)eased)
                    : start + delta * eased;
            return (int)Math.Round(raw, MidpointRounding.AwayFromZero);
        }

#if UNITY_5_3_OR_NEWER
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector2 InterpolateVector2(
            Vector2 start,
            Vector2 end,
            float eased,
            int loopIndex,
            LoopType loopType
        )
        {
            var delta = end - start;
            if (loopType == LoopType.Incremental && loopIndex > 0)
            {
                return start + delta * (loopIndex + eased);
            }

            return start + delta * eased;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector3 InterpolateVector3(
            Vector3 start,
            Vector3 end,
            float eased,
            int loopIndex,
            LoopType loopType
        )
        {
            var delta = end - start;
            if (loopType == LoopType.Incremental && loopIndex > 0)
            {
                return start + delta * (loopIndex + eased);
            }

            return start + delta * eased;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Color InterpolateColor(Color start, Color end, float eased, int loopIndex, LoopType loopType)
        {
            var delta = end - start;
            if (loopType == LoopType.Incremental && loopIndex > 0)
            {
                return start + delta * (loopIndex + eased);
            }

            return start + delta * eased;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Rect InterpolateRect(Rect start, Rect end, float eased, int loopIndex, LoopType loopType)
        {
            var factor = loopType == LoopType.Incremental && loopIndex > 0 ? loopIndex + eased : eased;
            return new Rect(
                start.x + (end.x - start.x) * factor,
                start.y + (end.y - start.y) * factor,
                start.width + (end.width - start.width) * factor,
                start.height + (end.height - start.height) * factor
            );
        }
#endif

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ApplyFloat(in TweenCommonData common, float value)
        {
            switch (common.BindingKind)
            {
                case TargetBindingKind.CustomDelegate:
                    ((Action<float>)common.Setter!).Invoke(value);
                    break;
                case TargetBindingKind.CustomStatefulDelegate:
                    ((Action<Delegate, object, float>)common.StatefulInvoker!).Invoke(
                        common.Setter!,
                        common.State!,
                        value
                    );
                    break;
#if UNITY_5_3_OR_NEWER
                default:
                    TweenUnityBindings.ApplyFloat(in common, value);
                    break;
#endif
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ApplyDouble(in TweenCommonData common, double value)
        {
            switch (common.BindingKind)
            {
                case TargetBindingKind.CustomDelegate:
                    ((Action<double>)common.Setter!).Invoke(value);
                    break;
                case TargetBindingKind.CustomStatefulDelegate:
                    ((Action<Delegate, object, double>)common.StatefulInvoker!).Invoke(
                        common.Setter!,
                        common.State!,
                        value
                    );
                    break;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ApplyInt(in TweenCommonData common, int value)
        {
            switch (common.BindingKind)
            {
                case TargetBindingKind.CustomDelegate:
                    ((Action<int>)common.Setter!).Invoke(value);
                    break;
                case TargetBindingKind.CustomStatefulDelegate:
                    ((Action<Delegate, object, int>)common.StatefulInvoker!).Invoke(
                        common.Setter!,
                        common.State!,
                        value
                    );
                    break;
            }
        }

#if UNITY_5_3_OR_NEWER
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ApplyVector2(in TweenCommonData common, Vector2 value)
        {
            switch (common.BindingKind)
            {
                case TargetBindingKind.CustomDelegate:
                    ((Action<Vector2>)common.Setter!).Invoke(value);
                    break;
                case TargetBindingKind.CustomStatefulDelegate:
                    ((Action<Delegate, object, Vector2>)common.StatefulInvoker!).Invoke(
                        common.Setter!,
                        common.State!,
                        value
                    );
                    break;
                default:
                    TweenUnityBindings.ApplyVector2(in common, value);
                    break;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ApplyVector3(in TweenCommonData common, Vector3 value)
        {
            switch (common.BindingKind)
            {
                case TargetBindingKind.CustomDelegate:
                    ((Action<Vector3>)common.Setter!).Invoke(value);
                    break;
                case TargetBindingKind.CustomStatefulDelegate:
                    ((Action<Delegate, object, Vector3>)common.StatefulInvoker!).Invoke(
                        common.Setter!,
                        common.State!,
                        value
                    );
                    break;
                default:
                    TweenUnityBindings.ApplyVector3(in common, value);
                    break;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ApplyQuaternion(in TweenCommonData common, Quaternion value)
        {
            switch (common.BindingKind)
            {
                case TargetBindingKind.CustomDelegate:
                    ((Action<Quaternion>)common.Setter!).Invoke(value);
                    break;
                case TargetBindingKind.CustomStatefulDelegate:
                    ((Action<Delegate, object, Quaternion>)common.StatefulInvoker!).Invoke(
                        common.Setter!,
                        common.State!,
                        value
                    );
                    break;
                default:
                    TweenUnityBindings.ApplyQuaternion(in common, value);
                    break;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ApplyColor(in TweenCommonData common, Color value)
        {
            switch (common.BindingKind)
            {
                case TargetBindingKind.CustomDelegate:
                    ((Action<Color>)common.Setter!).Invoke(value);
                    break;
                case TargetBindingKind.CustomStatefulDelegate:
                    ((Action<Delegate, object, Color>)common.StatefulInvoker!).Invoke(
                        common.Setter!,
                        common.State!,
                        value
                    );
                    break;
                default:
                    TweenUnityBindings.ApplyColor(in common, value);
                    break;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void ApplyRect(in TweenCommonData common, Rect value)
        {
            switch (common.BindingKind)
            {
                case TargetBindingKind.CustomDelegate:
                    ((Action<Rect>)common.Setter!).Invoke(value);
                    break;
                case TargetBindingKind.CustomStatefulDelegate:
                    ((Action<Delegate, object, Rect>)common.StatefulInvoker!).Invoke(
                        common.Setter!,
                        common.State!,
                        value
                    );
                    break;
            }
        }
#endif

        private void NotifyAllWaitersCanceled()
        {
            NotifyStorageWaitersCanceled(_delayStorage);
            NotifyStorageWaitersCanceled(_floatStorage);
            NotifyStorageWaitersCanceled(_doubleStorage);
            NotifyStorageWaitersCanceled(_intStorage);
            NotifyStorageWaitersCanceled(_sequenceStorage);
#if UNITY_5_3_OR_NEWER
            NotifyStorageWaitersCanceled(_vector2Storage);
            NotifyStorageWaitersCanceled(_vector3Storage);
            NotifyStorageWaitersCanceled(_quaternionStorage);
            NotifyStorageWaitersCanceled(_colorStorage);
            NotifyStorageWaitersCanceled(_rectStorage);
#endif
        }

        private static void NotifyStorageWaitersCanceled<TValue>(TweenStorage<TValue> storage)
            where TValue : struct
        {
            var count = storage.ActiveIndexCount;
            for (var i = 0; i < count; i++)
            {
                var idx = storage.GetActiveIndexAt(i);
                ref var entry = ref storage.GetRef(idx);
                if (entry.Common.IsActive && entry.Common.WaiterHead is not null)
                {
                    var head = entry.Common.WaiterHead;
                    entry.Common.WaiterHead = null;
                    NotifyWaiters(head, completed: false);
                }
            }
        }
    }
}
