using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Crowd.Internal
{
    // Enforces the 2-stage destruction contract: Frame-0 immediate Occupancy overwrite + budgeted 4-chunk/frame derived/solver rebuild queue.
    internal sealed class CrowdDestructionQueue : IDisposable
    {
        private readonly Queue<int3> _pendingQueue;
        private readonly HashSet<int3> _pendingSet;
        private NativeList<int3> _touchedScratch;
        private NativeList<int3> _batchScratch;
        private NativeList<int3> _surfaceOneRingScratch;
        private bool _physicsDirty;
        private bool _disposed;

        public int PendingChunkCount => _pendingQueue.Count;
        public bool HasPendingDestruction => _pendingQueue.Count > 0;

        public bool ConsumePhysicsSyncNeeded()
        {
            var needed = _physicsDirty;
            _physicsDirty = false;
            return needed;
        }

        public CrowdDestructionQueue(int initialCapacity = 32)
        {
            _pendingQueue = new Queue<int3>(initialCapacity);
            _pendingSet = new HashSet<int3>();
            _touchedScratch = new NativeList<int3>(initialCapacity, Allocator.Persistent);
            _batchScratch = new NativeList<int3>(16, Allocator.Persistent);
            _surfaceOneRingScratch = new NativeList<int3>(64, Allocator.Persistent);
        }

        // Stage 1: Immediate Occupancy write across all touched chunks in frame 0 and enqueue for budgeted Stage 2 rebuild.
        public void EnqueueBoxDestruction(
            VoxelVolumeData volume,
            int3 minVoxel,
            int3 maxVoxelInclusive,
            VoxelOccupancy occupancy,
            byte areaId = 0,
            byte flags = 0
        )
        {
            _touchedScratch.Clear();
            volume.ApplyOccupancyBoxImmediate(minVoxel, maxVoxelInclusive, occupancy, areaId, _touchedScratch, flags);
            for (var i = 0; i < _touchedScratch.Length; i++)
            {
                EnqueueChunkInternal(_touchedScratch[i]);
            }

            if (_touchedScratch.Length > 0)
            {
                _physicsDirty = true;
            }
        }

        // Marks world bounds dirty when voxels were edited externally (e.g. obstacle or user edit).
        public void EnqueueWorldBounds(VoxelVolumeData volume, NavBounds worldBounds)
        {
            var minV = volume.AsReadOnly().WorldToVoxel(worldBounds.Min.ToFloat3());
            var maxV = volume.AsReadOnly().WorldToVoxel(worldBounds.Max.ToFloat3());
            var minC = math.max(volume.MinChunk, VoxelMathUnity.VoxelToChunk(minV));
            var maxC = math.min(volume.MaxChunk, VoxelMathUnity.VoxelToChunk(maxV));
            var added = false;
            for (var cz = minC.z; cz <= maxC.z; cz++)
            {
                for (var cy = minC.y; cy <= maxC.y; cy++)
                {
                    for (var cx = minC.x; cx <= maxC.x; cx++)
                    {
                        EnqueueChunkInternal(new int3(cx, cy, cz));
                        added = true;
                    }
                }
            }

            if (added)
            {
                _physicsDirty = true;
            }
        }

        // Stage 2: Pops up to maxChunksPerFrame (default 4) chunks for Burst Chamfer + Ground/Surface/Air rebuilds.
        public NativeArray<int3> DequeueRebuildBatch(int maxChunksPerFrame)
        {
            _batchScratch.Clear();
            var limit = math.max(1, maxChunksPerFrame);
            while (_pendingQueue.Count > 0 && _batchScratch.Length < limit)
            {
                var c = _pendingQueue.Dequeue();
                _pendingSet.Remove(c);
                _batchScratch.Add(c);
            }

            return _batchScratch.AsArray();
        }

        // Expands rebuilt chunks by 6 face neighbors for Surface 1-ring boundary edge re-extraction.
        public NativeArray<int3> CollectSurfaceOneRing(VoxelVolumeData volume, NativeArray<int3> rebuiltChunks)
        {
            _surfaceOneRingScratch.Clear();
            for (var i = 0; i < rebuiltChunks.Length; i++)
            {
                var c = rebuiltChunks[i];
                AddUniqueInBounds(volume, c);
                AddUniqueInBounds(volume, c + new int3(1, 0, 0));
                AddUniqueInBounds(volume, c + new int3(-1, 0, 0));
                AddUniqueInBounds(volume, c + new int3(0, 1, 0));
                AddUniqueInBounds(volume, c + new int3(0, -1, 0));
                AddUniqueInBounds(volume, c + new int3(0, 0, 1));
                AddUniqueInBounds(volume, c + new int3(0, 0, -1));
            }

            return _surfaceOneRingScratch.AsArray();
        }

        public long EstimateNativeMemoryBytes()
        {
            long bytes = 0L;
            if (_touchedScratch.IsCreated)
            {
                bytes += (long)_touchedScratch.Capacity * 12L;
            }

            if (_batchScratch.IsCreated)
            {
                bytes += (long)_batchScratch.Capacity * 12L;
            }

            if (_surfaceOneRingScratch.IsCreated)
            {
                bytes += (long)_surfaceOneRingScratch.Capacity * 12L;
            }

            return bytes;
        }

        private void EnqueueChunkInternal(int3 chunkCoord)
        {
            if (_pendingSet.Add(chunkCoord))
            {
                _pendingQueue.Enqueue(chunkCoord);
            }
        }

        private void AddUniqueInBounds(VoxelVolumeData volume, int3 coord)
        {
            if (!volume.IsChunkInBounds(coord))
            {
                return;
            }

            for (var i = 0; i < _surfaceOneRingScratch.Length; i++)
            {
                if (math.all(_surfaceOneRingScratch[i] == coord))
                {
                    return;
                }
            }

            _surfaceOneRingScratch.Add(coord);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_touchedScratch.IsCreated)
            {
                _touchedScratch.Dispose();
            }

            if (_batchScratch.IsCreated)
            {
                _batchScratch.Dispose();
            }

            if (_surfaceOneRingScratch.IsCreated)
            {
                _surfaceOneRingScratch.Dispose();
            }
        }
    }
}
