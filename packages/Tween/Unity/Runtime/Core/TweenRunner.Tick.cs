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
                try
                {
                    StepDelayEntry(idx, dt);
                }
                catch (Exception ex)
                {
                    ReportException(ex);
                }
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
                try
                {
                    StepFloatEntry(idx, dt);
                }
                catch (Exception ex)
                {
                    ReportException(ex);
                }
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

            var version = entry.Common.Version;
            var wasDelayed = entry.Common.Delay > 0f;
            var completed = AdvanceTiming(ref entry.Common, dt, out var eased, out var loopIndex);
            if (wasDelayed && entry.Common.Delay > 0f)
            {
                return;
            }

            try
            {
                if (!entry.Common.IsInitialized)
                {
                    if (!entry.Common.HasExplicitFrom)
                    {
                        entry.StartValue = ReadStartFloat(in entry.Common);
                    }

                    entry.Common.IsInitialized = true;
                }

                var value = InterpolateFloat(entry.StartValue, entry.EndValue, eased, loopIndex, entry.Common.LoopType);
                ApplyFloat(in entry.Common, value);
            }
            catch (Exception ex)
            {
                ReportException(ex);
            }

            if (completed && _floatStorage.IsValid(idx, version))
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
                try
                {
                    StepDoubleEntry(idx, dt);
                }
                catch (Exception ex)
                {
                    ReportException(ex);
                }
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

            var version = entry.Common.Version;
            var wasDelayed = entry.Common.Delay > 0f;
            var completed = AdvanceTiming(ref entry.Common, dt, out var eased, out var loopIndex);
            if (wasDelayed && entry.Common.Delay > 0f)
            {
                return;
            }

            try
            {
                if (!entry.Common.IsInitialized)
                {
                    if (!entry.Common.HasExplicitFrom)
                    {
                        entry.StartValue = ReadStartDouble(in entry.Common);
                    }

                    entry.Common.IsInitialized = true;
                }

                var value = InterpolateDouble(
                    entry.StartValue,
                    entry.EndValue,
                    eased,
                    loopIndex,
                    entry.Common.LoopType
                );
                ApplyDouble(in entry.Common, value);
            }
            catch (Exception ex)
            {
                ReportException(ex);
            }

            if (completed && _doubleStorage.IsValid(idx, version))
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
                try
                {
                    StepIntEntry(idx, dt);
                }
                catch (Exception ex)
                {
                    ReportException(ex);
                }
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

            var version = entry.Common.Version;
            var wasDelayed = entry.Common.Delay > 0f;
            var completed = AdvanceTiming(ref entry.Common, dt, out var eased, out var loopIndex);
            if (wasDelayed && entry.Common.Delay > 0f)
            {
                return;
            }

            try
            {
                if (!entry.Common.IsInitialized)
                {
                    if (!entry.Common.HasExplicitFrom)
                    {
                        entry.StartValue = ReadStartInt(in entry.Common);
                    }

                    entry.Common.IsInitialized = true;
                }

                var value = InterpolateInt(entry.StartValue, entry.EndValue, eased, loopIndex, entry.Common.LoopType);
                ApplyInt(in entry.Common, value);
            }
            catch (Exception ex)
            {
                ReportException(ex);
            }

            if (completed && _intStorage.IsValid(idx, version))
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
                try
                {
                    StepVector2Entry(idx, dt);
                }
                catch (Exception ex)
                {
                    ReportException(ex);
                }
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

            var version = entry.Common.Version;
            var wasDelayed = entry.Common.Delay > 0f;
            var completed = AdvanceTiming(ref entry.Common, dt, out var eased, out var loopIndex);
            if (wasDelayed && entry.Common.Delay > 0f)
            {
                return;
            }

            try
            {
                if (!entry.Common.IsInitialized)
                {
                    if (!entry.Common.HasExplicitFrom)
                    {
                        entry.StartValue = ReadStartVector2(in entry.Common);
                    }

                    entry.Common.IsInitialized = true;
                }

                var value = InterpolateVector2(
                    entry.StartValue,
                    entry.EndValue,
                    eased,
                    loopIndex,
                    entry.Common.LoopType
                );
                ApplyVector2(in entry.Common, value);
            }
            catch (Exception ex)
            {
                ReportException(ex);
            }

            if (completed && _vector2Storage.IsValid(idx, version))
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
                try
                {
                    StepVector3Entry(idx, dt);
                }
                catch (Exception ex)
                {
                    ReportException(ex);
                }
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

            var version = entry.Common.Version;
            var wasDelayed = entry.Common.Delay > 0f;
            var completed = AdvanceTiming(ref entry.Common, dt, out var eased, out var loopIndex);
            if (wasDelayed && entry.Common.Delay > 0f)
            {
                return;
            }

            try
            {
                if (!entry.Common.IsInitialized)
                {
                    if (!entry.Common.HasExplicitFrom)
                    {
                        entry.StartValue = ReadStartVector3(in entry.Common);
                    }

                    entry.Common.IsInitialized = true;
                }

                var value = InterpolateVector3(
                    entry.StartValue,
                    entry.EndValue,
                    eased,
                    loopIndex,
                    entry.Common.LoopType
                );
                ApplyVector3(in entry.Common, value);
            }
            catch (Exception ex)
            {
                ReportException(ex);
            }

            if (completed && _vector3Storage.IsValid(idx, version))
            {
                CompleteEntryWithoutApply(_vector3Storage, StorageKind.Vector3, idx);
            }
        }

        private void TickVector4Storage(float deltaTime, float unscaledDeltaTime, TweenUpdateTiming timing)
        {
            var count = _vector4Storage.ActiveIndexCount;
            for (var i = 0; i < count; i++)
            {
                var idx = _vector4Storage.GetActiveIndexAt(i);
                ref var entry = ref _vector4Storage.GetRef(idx);
                if (!entry.Common.IsActive || entry.Common.IsPaused || entry.Common.ManagedBySequence)
                {
                    continue;
                }

                if (entry.Common.UpdateTiming != timing)
                {
                    continue;
                }

                var dt = ResolveDeltaTime(in entry.Common, deltaTime, unscaledDeltaTime);
                try
                {
                    StepVector4Entry(idx, dt);
                }
                catch (Exception ex)
                {
                    ReportException(ex);
                }
            }
        }

        private void StepVector4Entry(int idx, float dt)
        {
            ref var entry = ref _vector4Storage.GetRef(idx);
            if (!entry.Common.IsActive)
            {
                return;
            }

            if (IsLinkedTargetDead(ref entry.Common))
            {
                SilentRelease(_vector4Storage, StorageKind.Vector4, idx);
                return;
            }

            var version = entry.Common.Version;
            var wasDelayed = entry.Common.Delay > 0f;
            var completed = AdvanceTiming(ref entry.Common, dt, out var eased, out var loopIndex);
            if (wasDelayed && entry.Common.Delay > 0f)
            {
                return;
            }

            try
            {
                if (!entry.Common.IsInitialized)
                {
                    if (!entry.Common.HasExplicitFrom)
                    {
                        entry.StartValue = ReadStartVector4(in entry.Common);
                    }

                    entry.Common.IsInitialized = true;
                }

                var value = InterpolateVector4(
                    entry.StartValue,
                    entry.EndValue,
                    eased,
                    loopIndex,
                    entry.Common.LoopType
                );
                ApplyVector4(in entry.Common, value);
            }
            catch (Exception ex)
            {
                ReportException(ex);
            }

            if (completed && _vector4Storage.IsValid(idx, version))
            {
                CompleteEntryWithoutApply(_vector4Storage, StorageKind.Vector4, idx);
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
                try
                {
                    StepQuaternionEntry(idx, dt);
                }
                catch (Exception ex)
                {
                    ReportException(ex);
                }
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

            var version = entry.Common.Version;
            var wasDelayed = entry.Common.Delay > 0f;
            var completed = AdvanceTiming(ref entry.Common, dt, out var eased, out _);
            if (wasDelayed && entry.Common.Delay > 0f)
            {
                return;
            }

            try
            {
                if (!entry.Common.IsInitialized)
                {
                    if (!entry.Common.HasExplicitFrom)
                    {
                        entry.StartValue = ReadStartQuaternion(in entry.Common);
                    }

                    entry.Common.IsInitialized = true;
                }

                var value = Quaternion.SlerpUnclamped(entry.StartValue, entry.EndValue, eased);
                ApplyQuaternion(in entry.Common, value);
            }
            catch (Exception ex)
            {
                ReportException(ex);
            }

            if (completed && _quaternionStorage.IsValid(idx, version))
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
                try
                {
                    StepColorEntry(idx, dt);
                }
                catch (Exception ex)
                {
                    ReportException(ex);
                }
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

            var version = entry.Common.Version;
            var wasDelayed = entry.Common.Delay > 0f;
            var completed = AdvanceTiming(ref entry.Common, dt, out var eased, out var loopIndex);
            if (wasDelayed && entry.Common.Delay > 0f)
            {
                return;
            }

            try
            {
                if (!entry.Common.IsInitialized)
                {
                    if (!entry.Common.HasExplicitFrom)
                    {
                        entry.StartValue = ReadStartColor(in entry.Common);
                    }

                    entry.Common.IsInitialized = true;
                }

                var value = InterpolateColor(entry.StartValue, entry.EndValue, eased, loopIndex, entry.Common.LoopType);
                ApplyColor(in entry.Common, value);
            }
            catch (Exception ex)
            {
                ReportException(ex);
            }

            if (completed && _colorStorage.IsValid(idx, version))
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
                try
                {
                    StepRectEntry(idx, dt);
                }
                catch (Exception ex)
                {
                    ReportException(ex);
                }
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

            var version = entry.Common.Version;
            var wasDelayed = entry.Common.Delay > 0f;
            var completed = AdvanceTiming(ref entry.Common, dt, out var eased, out var loopIndex);
            if (wasDelayed && entry.Common.Delay > 0f)
            {
                return;
            }

            try
            {
                if (!entry.Common.IsInitialized)
                {
                    if (!entry.Common.HasExplicitFrom)
                    {
                        entry.StartValue = ReadStartRect(in entry.Common);
                    }

                    entry.Common.IsInitialized = true;
                }

                var value = InterpolateRect(entry.StartValue, entry.EndValue, eased, loopIndex, entry.Common.LoopType);
                ApplyRect(in entry.Common, value);
            }
            catch (Exception ex)
            {
                ReportException(ex);
            }

            if (completed && _rectStorage.IsValid(idx, version))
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
                try
                {
                    StepSequenceEntry(idx, dt);
                }
                catch (Exception ex)
                {
                    ReportException(ex);
                }
            }
        }

        private void StepSequenceEntry(int idx, float dt)
        {
            ref var entry = ref _sequenceStorage.GetRef(idx);
            if (!entry.Common.IsActive)
            {
                return;
            }

            var version = entry.Common.Version;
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

            // Do not use `entry` after this point: user callbacks or child steps may resize _sequenceStorage.
            var items = seqData.Items;
            for (var i = 0; i < items.Length; i++)
            {
                if (!_sequenceStorage.IsValid(idx, version))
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
                        try
                        {
                            item.Callback!.Invoke();
                        }
                        catch (Exception ex)
                        {
                            ReportException(ex);
                        }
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
                try
                {
                    StepManagedChild(item.ChildHandle, stepDt);
                }
                catch (Exception ex)
                {
                    ReportException(ex);
                }
            }

            if (!_sequenceStorage.IsValid(idx, version))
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
                case StorageKind.Vector4:
                    if (_vector4Storage.IsValid(handle.Index, handle.Version))
                    {
                        StepVector4Entry(handle.Index, dt);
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
                        try
                        {
                            item.Callback!.Invoke();
                        }
                        catch (Exception ex)
                        {
                            ReportException(ex);
                        }
                    }
                }
                else if (IsActive(item.ChildHandle))
                {
                    Complete(item.ChildHandle);
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static float ReadStartFloat(in TweenCommonData common)
        {
            if (common.Getter is not null)
            {
                return ((Func<Delegate, object, float>)common.StatefulGetterInvoker!).Invoke(
                    common.Getter,
                    common.State!
                );
            }

#if UNITY_5_3_OR_NEWER
            return TweenUnityBindings.ReadFloat(in common);
#else
            return 0f;
#endif
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static double ReadStartDouble(in TweenCommonData common)
        {
            if (common.Getter is not null)
            {
                return ((Func<Delegate, object, double>)common.StatefulGetterInvoker!).Invoke(
                    common.Getter,
                    common.State!
                );
            }

            return 0.0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int ReadStartInt(in TweenCommonData common)
        {
            if (common.Getter is not null)
            {
                return ((Func<Delegate, object, int>)common.StatefulGetterInvoker!).Invoke(
                    common.Getter,
                    common.State!
                );
            }

            return 0;
        }

#if UNITY_5_3_OR_NEWER
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector2 ReadStartVector2(in TweenCommonData common)
        {
            if (common.Getter is not null)
            {
                return ((Func<Delegate, object, Vector2>)common.StatefulGetterInvoker!).Invoke(
                    common.Getter,
                    common.State!
                );
            }

            return TweenUnityBindings.ReadVector2(in common);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector3 ReadStartVector3(in TweenCommonData common)
        {
            if (common.Getter is not null)
            {
                return ((Func<Delegate, object, Vector3>)common.StatefulGetterInvoker!).Invoke(
                    common.Getter,
                    common.State!
                );
            }

            return TweenUnityBindings.ReadVector3(in common);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Vector4 ReadStartVector4(in TweenCommonData common)
        {
            if (common.Getter is not null)
            {
                return ((Func<Delegate, object, Vector4>)common.StatefulGetterInvoker!).Invoke(
                    common.Getter,
                    common.State!
                );
            }

            return TweenUnityBindings.ReadVector4(in common);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Quaternion ReadStartQuaternion(in TweenCommonData common)
        {
            if (common.Getter is not null)
            {
                return ((Func<Delegate, object, Quaternion>)common.StatefulGetterInvoker!).Invoke(
                    common.Getter,
                    common.State!
                );
            }

            return TweenUnityBindings.ReadQuaternion(in common);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Color ReadStartColor(in TweenCommonData common)
        {
            if (common.Getter is not null)
            {
                return ((Func<Delegate, object, Color>)common.StatefulGetterInvoker!).Invoke(
                    common.Getter,
                    common.State!
                );
            }

            return TweenUnityBindings.ReadColor(in common);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static Rect ReadStartRect(in TweenCommonData common)
        {
            if (common.Getter is not null)
            {
                return ((Func<Delegate, object, Rect>)common.StatefulGetterInvoker!).Invoke(
                    common.Getter,
                    common.State!
                );
            }

            return default;
        }
#endif

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool IsLinkedTargetDead(ref TweenCommonData common)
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
#else
            if (TargetAlivePredicate is not null && common.Target is not null && !TargetAlivePredicate(common.Target))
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
            var delta = (double)end - start;
            var raw =
                loopType == LoopType.Incremental && loopIndex > 0
                    ? start + delta * (loopIndex + (double)eased)
                    : start + delta * eased;
            var rounded = Math.Round(raw, MidpointRounding.AwayFromZero);
            if (rounded >= int.MaxValue)
            {
                return int.MaxValue;
            }

            if (rounded <= int.MinValue)
            {
                return int.MinValue;
            }

            return (int)rounded;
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
        private static Vector4 InterpolateVector4(
            Vector4 start,
            Vector4 end,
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
        private static void ApplyVector4(in TweenCommonData common, Vector4 value)
        {
            switch (common.BindingKind)
            {
                case TargetBindingKind.CustomDelegate:
                    ((Action<Vector4>)common.Setter!).Invoke(value);
                    break;
                case TargetBindingKind.CustomStatefulDelegate:
                    ((Action<Delegate, object, Vector4>)common.StatefulInvoker!).Invoke(
                        common.Setter!,
                        common.State!,
                        value
                    );
                    break;
                default:
                    TweenUnityBindings.ApplyVector4(in common, value);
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
            NotifyStorageWaitersCanceled(_vector4Storage);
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
