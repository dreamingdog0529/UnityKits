using System;
using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace UnityKits.Pathfinding.Crowd.Internal
{
    internal struct CrowdSpatialEntry : IComparable<CrowdSpatialEntry>
    {
        public ulong CellHash;
        public int LocalAgentIndex;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int CompareTo(CrowdSpatialEntry other)
        {
            var cmp = CellHash.CompareTo(other.CellHash);
            return cmp != 0 ? cmp : LocalAgentIndex.CompareTo(other.LocalAgentIndex);
        }
    }

    internal static class CrowdSpatialHashKey
    {
        private const int Offset = 1 << 20;
        private const ulong Mask21 = (1ul << 21) - 1ul;
        private const ulong Mask32 = 0xFFFFFFFFul;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int2 WorldToCell2D(float3 pos, float invCellSize) =>
            new((int)math.floor(pos.x * invCellSize), (int)math.floor(pos.z * invCellSize));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong Pack2D(int2 cell)
        {
            var x = (ulong)(cell.x + Offset) & Mask32;
            var z = (ulong)(cell.y + Offset) & Mask32;
            return x | (z << 32);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int3 WorldToCell3D(float3 pos, float invCellSize) => (int3)math.floor(pos * invCellSize);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong Pack3D(int3 cell)
        {
            var x = (ulong)(cell.x + Offset) & Mask21;
            var y = (ulong)(cell.y + Offset) & Mask21;
            var z = (ulong)(cell.z + Offset) & Mask21;
            return x | (y << 21) | (z << 42);
        }
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct BurstCrowdHash2DJob : IJobParallelFor
    {
        [ReadOnly]
        public NativeArray<float3> Positions;

        [ReadOnly]
        public NativeArray<byte> ActiveFlags;

        public float InvCellSize;

        [WriteOnly]
        public NativeArray<CrowdSpatialEntry> Entries;

        public void Execute(int index)
        {
            if (ActiveFlags[index] == 0)
            {
                Entries[index] = new CrowdSpatialEntry { CellHash = ulong.MaxValue, LocalAgentIndex = index };
                return;
            }

            var cell = CrowdSpatialHashKey.WorldToCell2D(Positions[index], InvCellSize);
            Entries[index] = new CrowdSpatialEntry
            {
                CellHash = CrowdSpatialHashKey.Pack2D(cell),
                LocalAgentIndex = index,
            };
        }
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct BurstCrowdHash3DJob : IJobParallelFor
    {
        [ReadOnly]
        public NativeArray<float3> Positions;

        [ReadOnly]
        public NativeArray<byte> ActiveFlags;

        public float InvCellSize;

        [WriteOnly]
        public NativeArray<CrowdSpatialEntry> Entries;

        public void Execute(int index)
        {
            if (ActiveFlags[index] == 0)
            {
                Entries[index] = new CrowdSpatialEntry { CellHash = ulong.MaxValue, LocalAgentIndex = index };
                return;
            }

            var cell = CrowdSpatialHashKey.WorldToCell3D(Positions[index], InvCellSize);
            Entries[index] = new CrowdSpatialEntry
            {
                CellHash = CrowdSpatialHashKey.Pack3D(cell),
                LocalAgentIndex = index,
            };
        }
    }

    [BurstCompile(FloatPrecision.Standard, FloatMode.Deterministic)]
    internal struct BurstCrowdBuildRangesJob : IJob
    {
        [ReadOnly]
        public NativeArray<CrowdSpatialEntry> SortedEntries;

        public NativeParallelHashMap<ulong, int2> CellRanges;

        public void Execute()
        {
            CellRanges.Clear();
            var count = SortedEntries.Length;
            var i = 0;
            while (i < count)
            {
                var hash = SortedEntries[i].CellHash;
                if (hash == ulong.MaxValue)
                {
                    break;
                }

                var start = i;
                while (i < count && SortedEntries[i].CellHash == hash)
                {
                    i++;
                }

                CellRanges.TryAdd(hash, new int2(start, i - start));
            }
        }
    }

    // Reusable per-mode spatial hash table; instantiated separately for Ground (2D XZ), Surface (3D), and Air (3D).
    internal sealed class CrowdSpatialHashTable : IDisposable
    {
        private readonly bool _is2D;
        private NativeArray<CrowdSpatialEntry> _entries;
        private NativeParallelHashMap<ulong, int2> _cellRanges;
        private int _lastCount;
        private bool _disposed;

        public bool Is2D => _is2D;
        public int LastBuiltCount => _lastCount;
        public NativeArray<CrowdSpatialEntry> SortedEntries => _entries.GetSubArray(0, _lastCount);
        public NativeParallelHashMap<ulong, int2>.ReadOnly CellRangesReadOnly => _cellRanges.AsReadOnly();

        public CrowdSpatialHashTable(bool is2D, int initialCapacity = 256)
        {
            _is2D = is2D;
            var cap = math.max(16, initialCapacity);
            var mapCap = math.ceilpow2(cap * 2);
            _entries = new NativeArray<CrowdSpatialEntry>(cap, Allocator.Persistent);
            _cellRanges = new NativeParallelHashMap<ulong, int2>(mapCap, Allocator.Persistent);
        }

        public void EnsureCapacity(int requiredCount)
        {
            if (requiredCount <= _entries.Length)
            {
                return;
            }

            var newCap = math.max(requiredCount, _entries.Length * 2);
            _entries.Dispose();
            _entries = new NativeArray<CrowdSpatialEntry>(newCap, Allocator.Persistent);

            var neededMapCap = math.ceilpow2(math.max(32, newCap * 2));
            if (_cellRanges.Capacity < neededMapCap)
            {
                _cellRanges.Dispose();
                _cellRanges = new NativeParallelHashMap<ulong, int2>(neededMapCap, Allocator.Persistent);
            }
        }

        public JobHandle ScheduleRebuild(
            NativeArray<float3> positions,
            NativeArray<byte> activeFlags,
            int count,
            float invCellSize,
            JobHandle dependency = default
        )
        {
            _lastCount = count;
            if (count <= 0)
            {
                _cellRanges.Clear();
                return dependency;
            }

            EnsureCapacity(count);
            var entriesSlice = _entries.GetSubArray(0, count);

            // Construct SortJob before scheduling writer so Collections 6.6 safety checks pass
            var sortJob = entriesSlice.SortJob();

            JobHandle hashHandle;
            if (_is2D)
            {
                hashHandle = new BurstCrowdHash2DJob
                {
                    Positions = positions,
                    ActiveFlags = activeFlags,
                    InvCellSize = invCellSize,
                    Entries = entriesSlice,
                }.Schedule(count, 64, dependency);
            }
            else
            {
                hashHandle = new BurstCrowdHash3DJob
                {
                    Positions = positions,
                    ActiveFlags = activeFlags,
                    InvCellSize = invCellSize,
                    Entries = entriesSlice,
                }.Schedule(count, 64, dependency);
            }

            var sortHandle = sortJob.Schedule(hashHandle);
            return new BurstCrowdBuildRangesJob { SortedEntries = entriesSlice, CellRanges = _cellRanges }.Schedule(
                sortHandle
            );
        }

        public long EstimateNativeMemoryBytes()
        {
            long bytes = 0L;
            if (_entries.IsCreated)
            {
                bytes += (long)_entries.Length * 16L;
            }

            if (_cellRanges.IsCreated)
            {
                bytes += (long)_cellRanges.Capacity * 24L;
            }

            return bytes;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_entries.IsCreated)
            {
                _entries.Dispose();
            }

            if (_cellRanges.IsCreated)
            {
                _cellRanges.Dispose();
            }
        }
    }
}
