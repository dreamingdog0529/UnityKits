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
    }

    internal enum CrowdNativeEventKind : byte
    {
        Alloc = 1,
        Free = 2,
    }

    internal struct CrowdNativeEventRow
    {
        public ulong Order;
        public ulong PhysicalId;
        public long Tick;
        public long Bytes;
        public CrowdMemoryOwner Owner;
        public CrowdNativeEventKind Event;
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

        private readonly CrowdNativeEventRow[] _events;
        private readonly ActiveAllocation[] _active;
        private int _eventCount;
        private int _activeCount;
        private ulong _nextOrder;
        private ulong _nextPhysicalId;
        private long _currentBytes;
        private long _peakBytes;
        private bool _overflowed;
        private bool _disposed;

        public int EventCount => _eventCount;
        public int ActiveCount => _activeCount;
        public long CurrentBytes => _currentBytes;
        public long PeakBytes => _peakBytes;
        public bool Overflowed => _overflowed;

        public CrowdTrackedNativeLedger(int maxEvents = 4096, int maxActive = 1024)
        {
            _events = new CrowdNativeEventRow[Math.Max(16, maxEvents)];
            _active = new ActiveAllocation[Math.Max(16, maxActive)];
        }

        public ReadOnlySpan<CrowdNativeEventRow> GetEvents() => new(_events, 0, _eventCount);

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

        private void AppendEvent(ulong physicalId, long bytes, CrowdMemoryOwner owner, CrowdNativeEventKind kind)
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
            while (_activeCount > 0)
            {
                FreeRaw(_active[_activeCount - 1].Pointer);
            }
        }
    }
}
