using System;
using System.Diagnostics;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace UnityKits.Pathfinding.Crowd.Internal
{
    internal enum CrowdMemoryOwner : byte
    {
        None = 0,
        Shared = 1,
        Ground = 2,
        Surface = 3,
        Air = 4,
        Calibration = 5,
        ChildAlias = 6,
    }

    internal enum CrowdNativeEventKind : byte
    {
        Alloc = 1,
        Free = 2,
        AliasAdd = 3,
        AliasRemove = 4,
    }

    internal struct CrowdNativeEventRow
    {
        public ulong Order;
        public ulong PhysicalId;
        public ulong AliasId;
        public long Tick;
        public long Bytes;
        public CrowdMemoryOwner Owner;
        public CrowdNativeEventKind Event;
    }

    internal struct CrowdNativeSnapshotRow
    {
        public ulong Order;
        public long Tick;
        public int ActiveBlockCount;
        public int ActiveAliasCount;
        public long TotalBytes;
        public long SharedBytes;
        public long GroundBytes;
        public long SurfaceBytes;
        public long AirBytes;
        public long CalibrationBytes;
        public ulong[] ActivePhysicalIds;
    }

    // Minimal real physical Native allocator tracker for Stage-1 Native calibration (Design §3.8).
    internal sealed unsafe class CrowdTrackedNativeLedger : IDisposable
    {
        private struct ActiveAllocation
        {
            public IntPtr Pointer;
            public ulong PhysicalId;
            public long Bytes;
            public CrowdMemoryOwner Owner;
        }

        private struct ActiveAlias
        {
            public ulong AliasId;
            public ulong PhysicalId;
            public CrowdMemoryOwner Owner;
        }

        private readonly CrowdNativeEventRow[] _events;
        private readonly ActiveAllocation[] _active;
        private readonly ActiveAlias[] _aliases;
        private readonly CrowdNativeSnapshotRow[] _snapshots;
        private int _eventCount;
        private int _activeCount;
        private int _aliasCount;
        private int _snapshotCount;
        private ulong _nextOrder;
        private ulong _nextPhysicalId;
        private ulong _nextAliasId;
        private long _currentBytes;
        private long _peakBytes;
        private bool _overflowed;
        private bool _disposed;

        public int EventCount => _eventCount;
        public int ActiveCount => _activeCount;
        public int ActiveAliasCount => _aliasCount;
        public int SnapshotCount => _snapshotCount;
        public long CurrentBytes => _currentBytes;
        public long PeakBytes => _peakBytes;
        public long Frequency => Stopwatch.Frequency;
        public bool Overflowed => _overflowed;

        public CrowdTrackedNativeLedger(int maxEvents = 4096, int maxActive = 1024, int maxSnapshots = 256)
        {
            _events = new CrowdNativeEventRow[Math.Max(16, maxEvents)];
            _active = new ActiveAllocation[Math.Max(16, maxActive)];
            _aliases = new ActiveAlias[Math.Max(16, maxActive)];
            _snapshots = new CrowdNativeSnapshotRow[Math.Max(8, maxSnapshots)];
        }

        public ReadOnlySpan<CrowdNativeEventRow> GetEvents() => new(_events, 0, _eventCount);

        public ReadOnlySpan<CrowdNativeSnapshotRow> GetSnapshots() => new(_snapshots, 0, _snapshotCount);

        public IntPtr AllocateRaw(long sizeBytes, int alignment, CrowdMemoryOwner owner, out ulong physicalId)
        {
            if (sizeBytes <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(sizeBytes),
                    sizeBytes,
                    "Allocation size must be positive."
                );
            }

            if (_activeCount >= _active.Length)
            {
                _overflowed = true;
                throw new InvalidOperationException("CrowdTrackedNativeLedger active table overflow.");
            }

            var ptr = (IntPtr)UnsafeUtility.Malloc(sizeBytes, Math.Max(16, alignment), Allocator.Persistent);
            if (ptr == IntPtr.Zero)
            {
                throw new OutOfMemoryException($"UnsafeUtility.Malloc({sizeBytes}) returned null.");
            }

            UnsafeUtility.MemClear(ptr.ToPointer(), sizeBytes);
            physicalId = ++_nextPhysicalId;
            _active[_activeCount++] = new ActiveAllocation
            {
                Pointer = ptr,
                PhysicalId = physicalId,
                Bytes = sizeBytes,
                Owner = owner,
            };

            _currentBytes += sizeBytes;
            if (_currentBytes > _peakBytes)
            {
                _peakBytes = _currentBytes;
            }

            AppendEvent(physicalId, sizeBytes, owner, CrowdNativeEventKind.Alloc);
            return ptr;
        }

        public ulong AddAliasReference(ulong physicalId, CrowdMemoryOwner aliasOwner = CrowdMemoryOwner.ChildAlias)
        {
            var found = false;
            for (var i = 0; i < _activeCount; i++)
            {
                if (_active[i].PhysicalId == physicalId)
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                throw new InvalidOperationException($"Cannot alias inactive physical_id {physicalId}.");
            }

            if (_aliasCount >= _aliases.Length)
            {
                _overflowed = true;
                throw new InvalidOperationException("CrowdTrackedNativeLedger alias table overflow.");
            }

            var aliasId = ++_nextAliasId;
            _aliases[_aliasCount++] = new ActiveAlias
            {
                AliasId = aliasId,
                PhysicalId = physicalId,
                Owner = aliasOwner,
            };
            // Alias adds 0 physical bytes (references existing parent backing).
            AppendEvent(physicalId, 0L, aliasOwner, CrowdNativeEventKind.AliasAdd, aliasId);
            return aliasId;
        }

        public void RemoveAliasReference(ulong aliasId)
        {
            var foundIdx = -1;
            for (var i = 0; i < _aliasCount; i++)
            {
                if (_aliases[i].AliasId == aliasId)
                {
                    foundIdx = i;
                    break;
                }
            }

            if (foundIdx < 0)
            {
                throw new InvalidOperationException($"Attempted to release unknown alias_id {aliasId}.");
            }

            var rec = _aliases[foundIdx];
            _aliases[foundIdx] = _aliases[_aliasCount - 1];
            _aliasCount--;
            AppendEvent(rec.PhysicalId, 0L, rec.Owner, CrowdNativeEventKind.AliasRemove, rec.AliasId);
        }

        public void FreeRaw(IntPtr ptr)
        {
            var foundIdx = -1;
            for (var i = 0; i < _activeCount; i++)
            {
                if (_active[i].Pointer == ptr)
                {
                    foundIdx = i;
                    break;
                }
            }

            if (foundIdx < 0)
            {
                throw new InvalidOperationException("Attempted to free an untracked or already freed native block.");
            }

            var rec = _active[foundIdx];
            for (var i = 0; i < _aliasCount; i++)
            {
                if (_aliases[i].PhysicalId == rec.PhysicalId)
                {
                    throw new InvalidOperationException(
                        $"Attempted to free physical_id {rec.PhysicalId} while alias {_aliases[i].AliasId} is active."
                    );
                }
            }

            UnsafeUtility.Free(ptr.ToPointer(), Allocator.Persistent);
            _active[foundIdx] = _active[_activeCount - 1];
            _activeCount--;
            _currentBytes -= rec.Bytes;
            AppendEvent(rec.PhysicalId, rec.Bytes, rec.Owner, CrowdNativeEventKind.Free);
        }

        // Grows by allocating new backing, copying old payload while both are live, then freeing old.
        public IntPtr GrowRaw(
            IntPtr oldPtr,
            long oldBytes,
            long newBytes,
            int alignment,
            CrowdMemoryOwner owner,
            out ulong newPhysicalId
        )
        {
            var newPtr = AllocateRaw(newBytes, alignment, owner, out newPhysicalId);
            var copyBytes = Math.Min(oldBytes, newBytes);
            if (copyBytes > 0 && oldPtr != IntPtr.Zero)
            {
                UnsafeUtility.MemCpy(newPtr.ToPointer(), oldPtr.ToPointer(), copyBytes);
            }

            if (oldPtr != IntPtr.Zero)
            {
                FreeRaw(oldPtr);
            }

            return newPtr;
        }

        // Independent safepoint snapshot directly scanning live physical backing blocks (not reading cached totals).
        public void CaptureIndependentSnapshot()
        {
            if (_snapshotCount >= _snapshots.Length)
            {
                _overflowed = true;
                return;
            }

            long total = 0L;
            long shared = 0L;
            long ground = 0L;
            long surface = 0L;
            long air = 0L;
            long cal = 0L;
            var ids = new ulong[_activeCount];
            for (var i = 0; i < _activeCount; i++)
            {
                var a = _active[i];
                ids[i] = a.PhysicalId;
                total += a.Bytes;
                switch (a.Owner)
                {
                    case CrowdMemoryOwner.Shared:
                        shared += a.Bytes;
                        break;
                    case CrowdMemoryOwner.Ground:
                        ground += a.Bytes;
                        break;
                    case CrowdMemoryOwner.Surface:
                        surface += a.Bytes;
                        break;
                    case CrowdMemoryOwner.Air:
                        air += a.Bytes;
                        break;
                    case CrowdMemoryOwner.Calibration:
                        cal += a.Bytes;
                        break;
                }
            }

            Array.Sort(ids);
            _snapshots[_snapshotCount++] = new CrowdNativeSnapshotRow
            {
                Order = _nextOrder,
                Tick = Stopwatch.GetTimestamp(),
                ActiveBlockCount = _activeCount,
                ActiveAliasCount = _aliasCount,
                TotalBytes = total,
                SharedBytes = shared,
                GroundBytes = ground,
                SurfaceBytes = surface,
                AirBytes = air,
                CalibrationBytes = cal,
                ActivePhysicalIds = ids,
            };
        }

        private void AppendEvent(
            ulong physicalId,
            long bytes,
            CrowdMemoryOwner owner,
            CrowdNativeEventKind kind,
            ulong aliasId = 0UL
        )
        {
            if (_eventCount >= _events.Length)
            {
                _overflowed = true;
                return;
            }

            _events[_eventCount++] = new CrowdNativeEventRow
            {
                Order = ++_nextOrder,
                PhysicalId = physicalId,
                AliasId = aliasId,
                Tick = Stopwatch.GetTimestamp(),
                Bytes = bytes,
                Owner = owner,
                Event = kind,
            };
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _aliasCount = 0;
            while (_activeCount > 0)
            {
                FreeRaw(_active[_activeCount - 1].Pointer);
            }
        }
    }
}
