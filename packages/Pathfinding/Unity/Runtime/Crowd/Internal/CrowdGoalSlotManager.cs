using System;
using Unity.Collections;
using Unity.Mathematics;

namespace UnityKits.Pathfinding.Crowd.Internal
{
    internal struct CrowdGoalRuntime
    {
        public int GoalId;
        public float3 Position;
        public byte Priority;
        public float Radius;
        public byte IsDecoy;
        public byte AssignedSlot;
    }

    // Maps 1..16 active goals onto 5 logical flow-field slots: Slot 0 is multi-source all-goals, Slots 1..4 serve top-4 priority individual goals.
    internal sealed class CrowdGoalSlotManager : IDisposable
    {
        public const int SlotCount = CrowdWorldSettings.LogicalGoalSlotCount;
        public const int AllGoalsSlot = 0;
        public const int MaxIndividualSlots = SlotCount - 1;
        public const float DefaultMoveDirtyThresholdMeters = 0.25f;

        private readonly int _maxGoals;
        private readonly float _moveDirtyThresholdSq;
        private NativeList<CrowdGoalRuntime> _activeGoals;
        private NativeArray<int> _slotPrimaryGoalIndex;
        private NativeArray<uint> _slotVersions;
        private NativeArray<byte> _slotDirtyFlags;
        private bool _disposed;

        public int ActiveGoalCount => _activeGoals.IsCreated ? _activeGoals.Length : 0;

        public CrowdGoalSlotManager(
            int maxGoals = CrowdWorldSettings.DefaultMaxGoals,
            float moveDirtyThresholdMeters = DefaultMoveDirtyThresholdMeters
        )
        {
            _maxGoals = math.clamp(maxGoals, 1, CrowdWorldSettings.DefaultMaxGoals);
            _moveDirtyThresholdSq = moveDirtyThresholdMeters * moveDirtyThresholdMeters;
            _activeGoals = new NativeList<CrowdGoalRuntime>(_maxGoals, Allocator.Persistent);
            _slotPrimaryGoalIndex = new NativeArray<int>(SlotCount, Allocator.Persistent);
            _slotVersions = new NativeArray<uint>(SlotCount, Allocator.Persistent);
            _slotDirtyFlags = new NativeArray<byte>(SlotCount, Allocator.Persistent);
            for (var s = 0; s < SlotCount; s++)
            {
                _slotPrimaryGoalIndex[s] = -1;
                _slotVersions[s] = 1u;
                _slotDirtyFlags[s] = 1;
            }
        }

        public NativeArray<CrowdGoalRuntime> ActiveGoalsArray => _activeGoals.AsArray();

        public uint GetSlotVersion(int slot) => _slotVersions[math.clamp(slot, 0, SlotCount - 1)];

        public bool IsSlotDirty(int slot) => _slotDirtyFlags[math.clamp(slot, 0, SlotCount - 1)] != 0;

        public void ClearSlotDirty(int slot)
        {
            if ((uint)slot < SlotCount)
            {
                _slotDirtyFlags[slot] = 0;
            }
        }

        public void MarkAllSlotsDirty()
        {
            for (var s = 0; s < SlotCount; s++)
            {
                _slotVersions[s] = NextVersion(_slotVersions[s]);
                _slotDirtyFlags[s] = 1;
            }
        }

        public int ResolveSlotForGoalId(int goalId)
        {
            if (goalId < 0 || _activeGoals.Length == 0)
            {
                return AllGoalsSlot;
            }

            for (var i = 0; i < _activeGoals.Length; i++)
            {
                if (_activeGoals[i].GoalId == goalId)
                {
                    return _activeGoals[i].AssignedSlot;
                }
            }

            return AllGoalsSlot;
        }

        public bool TryGetGoalPosition(int goalId, out float3 position, out float radius)
        {
            for (var i = 0; i < _activeGoals.Length; i++)
            {
                if (_activeGoals[i].GoalId == goalId)
                {
                    position = _activeGoals[i].Position;
                    radius = _activeGoals[i].Radius;
                    return true;
                }
            }

            position = float3.zero;
            radius = 0f;
            return false;
        }

        public bool TryGetNearestGoal(float3 worldPos, out int goalId, out float3 position, out float radius)
        {
            if (_activeGoals.Length == 0)
            {
                goalId = -1;
                position = float3.zero;
                radius = 0f;
                return false;
            }

            var bestIdx = 0;
            var bestDistSq = math.distancesq(worldPos, _activeGoals[0].Position);
            for (var i = 1; i < _activeGoals.Length; i++)
            {
                var dSq = math.distancesq(worldPos, _activeGoals[i].Position);
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestIdx = i;
                }
            }

            var best = _activeGoals[bestIdx];
            goalId = best.GoalId;
            position = best.Position;
            radius = best.Radius;
            return true;
        }

        public bool TryGetSlotGoal(int slot, out CrowdGoalRuntime goal)
        {
            if (slot <= AllGoalsSlot || slot >= SlotCount)
            {
                goal = default;
                return false;
            }

            var idx = _slotPrimaryGoalIndex[slot];
            if (idx < 0 || idx >= _activeGoals.Length)
            {
                goal = default;
                return false;
            }

            goal = _activeGoals[idx];
            return true;
        }

        public void ClearGoals()
        {
            if (_activeGoals.Length == 0)
            {
                return;
            }

            _activeGoals.Clear();
            for (var s = 0; s < SlotCount; s++)
            {
                _slotPrimaryGoalIndex[s] = -1;
                _slotVersions[s] = NextVersion(_slotVersions[s]);
                _slotDirtyFlags[s] = 1;
            }
        }

        public void SetGoals(ReadOnlySpan<CrowdGoalDescriptor> descriptors)
        {
            var count = math.min(descriptors.Length, _maxGoals);

            // Snapshot previous goal state to avoid dirtying slots whose goals did not move significantly
            var prevCount = _activeGoals.Length;
            var prevGoals = new FixedList512Bytes<CrowdGoalRuntime>();
            for (var i = 0; i < prevCount; i++)
            {
                prevGoals.Add(_activeGoals[i]);
            }

            var prevSlotIds = new FixedList32Bytes<int>();
            var prevSlotPos = new FixedList128Bytes<float3>();
            for (var s = 0; s < SlotCount; s++)
            {
                var idx = _slotPrimaryGoalIndex[s];
                if (idx >= 0 && idx < prevCount)
                {
                    prevSlotIds.Add(prevGoals[idx].GoalId);
                    prevSlotPos.Add(prevGoals[idx].Position);
                }
                else
                {
                    prevSlotIds.Add(-1);
                    prevSlotPos.Add(float3.zero);
                }
            }

            _activeGoals.Clear();
            for (var i = 0; i < count; i++)
            {
                var d = descriptors[i];
                var duplicate = false;
                for (var j = 0; j < _activeGoals.Length; j++)
                {
                    if (_activeGoals[j].GoalId == d.GoalId)
                    {
                        _activeGoals[j] = new CrowdGoalRuntime
                        {
                            GoalId = d.GoalId,
                            Position = d.Position.ToFloat3(),
                            Priority = d.Priority,
                            Radius = d.Radius,
                            IsDecoy = (byte)(d.IsDecoy ? 1 : 0),
                            AssignedSlot = AllGoalsSlot,
                        };
                        duplicate = true;
                        break;
                    }
                }

                if (!duplicate)
                {
                    _activeGoals.Add(
                        new CrowdGoalRuntime
                        {
                            GoalId = d.GoalId,
                            Position = d.Position.ToFloat3(),
                            Priority = d.Priority,
                            Radius = d.Radius,
                            IsDecoy = (byte)(d.IsDecoy ? 1 : 0),
                            AssignedSlot = AllGoalsSlot,
                        }
                    );
                }
            }

            // Sort indices by descending Priority, then ascending GoalId for deterministic slot assignment
            var sortedIndices = new FixedList128Bytes<int>();
            for (var i = 0; i < _activeGoals.Length; i++)
            {
                sortedIndices.Add(i);
            }

            for (var i = 1; i < sortedIndices.Length; i++)
            {
                var keyIdx = sortedIndices[i];
                var keyGoal = _activeGoals[keyIdx];
                var j = i - 1;
                while (j >= 0 && ComparePriorityThenId(_activeGoals[sortedIndices[j]], keyGoal) > 0)
                {
                    sortedIndices[j + 1] = sortedIndices[j];
                    j--;
                }

                sortedIndices[j + 1] = keyIdx;
            }

            for (var s = 0; s < SlotCount; s++)
            {
                _slotPrimaryGoalIndex[s] = -1;
            }

            var assignCount = math.min(MaxIndividualSlots, sortedIndices.Length);
            for (var k = 0; k < assignCount; k++)
            {
                var gIdx = sortedIndices[k];
                var slot = k + 1;
                var g = _activeGoals[gIdx];
                g.AssignedSlot = (byte)slot;
                _activeGoals[gIdx] = g;
                _slotPrimaryGoalIndex[slot] = gIdx;
            }

            // Detect Slot 0 (all goals) changes
            var slot0Changed = prevCount != _activeGoals.Length;
            if (!slot0Changed)
            {
                for (var i = 0; i < _activeGoals.Length; i++)
                {
                    var cur = _activeGoals[i];
                    var matched = false;
                    for (var j = 0; j < prevCount; j++)
                    {
                        if (prevGoals[j].GoalId == cur.GoalId)
                        {
                            if (math.distancesq(prevGoals[j].Position, cur.Position) > _moveDirtyThresholdSq)
                            {
                                slot0Changed = true;
                            }

                            matched = true;
                            break;
                        }
                    }

                    if (!matched)
                    {
                        slot0Changed = true;
                    }

                    if (slot0Changed)
                    {
                        break;
                    }
                }
            }

            if (slot0Changed)
            {
                _slotVersions[AllGoalsSlot] = NextVersion(_slotVersions[AllGoalsSlot]);
                _slotDirtyFlags[AllGoalsSlot] = 1;
            }

            // Detect individual slots 1..4 changes independently
            for (var s = 1; s < SlotCount; s++)
            {
                var idx = _slotPrimaryGoalIndex[s];
                var curId = idx >= 0 ? _activeGoals[idx].GoalId : -1;
                var curPos = idx >= 0 ? _activeGoals[idx].Position : float3.zero;
                var changed =
                    curId != prevSlotIds[s]
                    || (curId >= 0 && math.distancesq(curPos, prevSlotPos[s]) > _moveDirtyThresholdSq);
                if (changed)
                {
                    _slotVersions[s] = NextVersion(_slotVersions[s]);
                    _slotDirtyFlags[s] = 1;
                }
            }
        }

        public long EstimateNativeMemoryBytes()
        {
            long bytes = 0L;
            if (_activeGoals.IsCreated)
            {
                bytes += (long)_activeGoals.Capacity * 32L;
            }

            bytes += SlotCount * 12L;
            return bytes;
        }

        private static int ComparePriorityThenId(in CrowdGoalRuntime a, in CrowdGoalRuntime b)
        {
            if (a.Priority != b.Priority)
            {
                return b.Priority.CompareTo(a.Priority);
            }

            return a.GoalId.CompareTo(b.GoalId);
        }

        private static uint NextVersion(uint version)
        {
            var next = version + 1u;
            return next == 0u ? 1u : next;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_activeGoals.IsCreated)
            {
                _activeGoals.Dispose();
            }

            if (_slotPrimaryGoalIndex.IsCreated)
            {
                _slotPrimaryGoalIndex.Dispose();
            }

            if (_slotVersions.IsCreated)
            {
                _slotVersions.Dispose();
            }

            if (_slotDirtyFlags.IsCreated)
            {
                _slotDirtyFlags.Dispose();
            }
        }
    }
}
