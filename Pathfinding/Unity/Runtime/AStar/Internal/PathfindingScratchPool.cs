using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.AStar.Internal
{
    internal unsafe struct ThreadScratchSlot
    {
        public UnsafeList<AStarHeapNode> OpenHeap;
        public UnsafeHashMap<long, AStarNodeRecord> Records;
        public UnsafeList<int3> RawPath;
        public UnsafeList<int3> SmoothTemp;
        public UnsafeList<PathWaypoint> OutWaypoints;

        public void Initialize(int initialCapacity)
        {
            OpenHeap = new UnsafeList<AStarHeapNode>(initialCapacity, Allocator.Persistent);
            Records = new UnsafeHashMap<long, AStarNodeRecord>(initialCapacity * 2, Allocator.Persistent);
            RawPath = new UnsafeList<int3>(256, Allocator.Persistent);
            SmoothTemp = new UnsafeList<int3>(256, Allocator.Persistent);
            OutWaypoints = new UnsafeList<PathWaypoint>(256, Allocator.Persistent);
        }

        public void Clear()
        {
            OpenHeap.Clear();
            Records.Clear();
            RawPath.Clear();
            SmoothTemp.Clear();
            OutWaypoints.Clear();
        }

        public void Dispose()
        {
            if (OpenHeap.IsCreated)
            {
                OpenHeap.Dispose();
            }

            if (Records.IsCreated)
            {
                Records.Dispose();
            }

            if (RawPath.IsCreated)
            {
                RawPath.Dispose();
            }

            if (SmoothTemp.IsCreated)
            {
                SmoothTemp.Dispose();
            }

            if (OutWaypoints.IsCreated)
            {
                OutWaypoints.Dispose();
            }
        }
    }

    internal sealed class PathfindingScratchPool : IDisposable
    {
        private NativeArray<ThreadScratchSlot> _slots;
        private bool _disposed;

        public NativeArray<ThreadScratchSlot> Slots => _slots;

        public PathfindingScratchPool(int initialCapacity = 512)
        {
            var threadCount = math.max(1, JobsUtility.ThreadIndexCount);
            _slots = new NativeArray<ThreadScratchSlot>(threadCount, Allocator.Persistent);
            for (var i = 0; i < threadCount; i++)
            {
                var slot = default(ThreadScratchSlot);
                slot.Initialize(initialCapacity);
                _slots[i] = slot;
            }
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_slots.IsCreated)
            {
                for (var i = 0; i < _slots.Length; i++)
                {
                    var slot = _slots[i];
                    slot.Dispose();
                    _slots[i] = slot;
                }

                _slots.Dispose();
            }
        }
    }
}
