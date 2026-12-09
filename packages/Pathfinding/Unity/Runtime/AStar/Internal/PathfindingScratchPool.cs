using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs.LowLevel.Unsafe;
using Unity.Mathematics;

namespace UnityKits.Pathfinding.AStar.Internal
{
    internal unsafe struct ThreadScratchSlot
    {
        private const int MaxRetainedHeapCapacity = 4096;
        private const int MaxRetainedRecordsCapacity = 8192;
        private const int MaxRetainedPathCapacity = 1024;
        private const int DefaultPathCapacity = 256;

        public UnsafeList<AStarHeapNode> OpenHeap;
        public UnsafeHashMap<long, AStarNodeRecord> Records;
        public UnsafeList<int3> RawPath;
        public UnsafeList<int3> SmoothTemp;
        public UnsafeList<PathWaypoint> OutWaypoints;
        private int _initialCapacity;

        public void Initialize(int initialCapacity)
        {
            _initialCapacity = math.max(16, initialCapacity);
            OpenHeap = new UnsafeList<AStarHeapNode>(_initialCapacity, Allocator.Persistent);
            Records = new UnsafeHashMap<long, AStarNodeRecord>(_initialCapacity * 2, Allocator.Persistent);
            RawPath = new UnsafeList<int3>(DefaultPathCapacity, Allocator.Persistent);
            SmoothTemp = new UnsafeList<int3>(DefaultPathCapacity, Allocator.Persistent);
            OutWaypoints = new UnsafeList<PathWaypoint>(DefaultPathCapacity, Allocator.Persistent);
        }

        public void Clear()
        {
            OpenHeap.Clear();
            if (OpenHeap.Capacity > MaxRetainedHeapCapacity)
            {
                OpenHeap.SetCapacity(_initialCapacity);
            }

            Records.Clear();
            if (Records.Capacity > MaxRetainedRecordsCapacity)
            {
                Records.Dispose();
                Records = new UnsafeHashMap<long, AStarNodeRecord>(_initialCapacity * 2, Allocator.Persistent);
            }

            RawPath.Clear();
            if (RawPath.Capacity > MaxRetainedPathCapacity)
            {
                RawPath.SetCapacity(DefaultPathCapacity);
            }

            SmoothTemp.Clear();
            if (SmoothTemp.Capacity > MaxRetainedPathCapacity)
            {
                SmoothTemp.SetCapacity(DefaultPathCapacity);
            }

            OutWaypoints.Clear();
            if (OutWaypoints.Capacity > MaxRetainedPathCapacity)
            {
                OutWaypoints.SetCapacity(DefaultPathCapacity);
            }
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
            var threadCount = math.max(JobsUtility.MaxJobThreadCount, math.max(JobsUtility.ThreadIndexCount, 128));
            _slots = new NativeArray<ThreadScratchSlot>(threadCount, Allocator.Persistent);
            try
            {
                unsafe
                {
                    var ptr = (ThreadScratchSlot*)_slots.GetUnsafePtr();
                    for (var i = 0; i < threadCount; i++)
                    {
                        ptr[i].Initialize(initialCapacity);
                    }
                }
            }
            catch
            {
                Dispose();
                throw;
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
                unsafe
                {
                    var ptr = (ThreadScratchSlot*)_slots.GetUnsafePtr();
                    for (var i = 0; i < _slots.Length; i++)
                    {
                        ptr[i].Dispose();
                    }
                }

                _slots.Dispose();
            }
        }
    }
}
