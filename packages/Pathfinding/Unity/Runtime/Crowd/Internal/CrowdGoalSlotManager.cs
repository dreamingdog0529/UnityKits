using System;
using System.Collections.Generic;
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
        public uint PresenceGeneration;
        public uint PositionRevision;
    }

    // Maps 1..16 active goals onto 5 logical flow-field slots: Slot 0 is multi-source all-goals, Slots 1..4 serve top-4
    // deterministic priority order (Priority desc -> IsDecoy desc -> GoalId asc).
    // Tracks per-goal presence generation and cumulative move anchor so repeated small moves always dirty slots.
    internal sealed class CrowdGoalSlotManager : IDisposable
    {
        public const int SlotCount = CrowdWorldSettings.LogicalGoalSlotCount;
        public const int AllGoalsSlot = 0;
        public const int MaxIndividualSlots = SlotCount - 1;
        public const float DefaultMoveDirtyThresholdMeters = 0.25f;

        private readonly int _maxGoals;
        private readonly float _moveDirtyThresholdSq;
        private readonly Dictionary<int, float3> _dirtyAnchorByGoalId = new Dictionary<int, float3>(16);
        private readonly Dictionary<int, uint> _presenceGenByGoalId = new Dictionary<int, uint>(16);
        private readonly Dictionary<int, uint> _positionRevByGoalId = new Dictionary<int, uint>(16);
        private readonly HashSet<int> _prevPresentIds = new HashSet<int>();
        private readonly HashSet<int> _curPresentIds = new HashSet<int>();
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

        public uint GetGoalPresenceGeneration(int goalId) =>
            _presenceGenByGoalId.TryGetValue(goalId, out var gen) ? gen : 0u;

        public uint GetGoalPositionRevision(int goalId) =>
            _positionRevByGoalId.TryGetValue(goalId, out var rev) ? rev : 0u;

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
            _prevPresentIds.Clear();
            _dirtyAnchorByGoalId.Clear();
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

            var prevCount = _activeGoals.Length;
            var prevSlotIds = new FixedList32Bytes<int>();
            var prevSlotPresence = new FixedList32Bytes<uint>();
            var prevSlotPosRev = new FixedList32Bytes<uint>();
            for (var s = 0; s < SlotCount; s++)
            {
                var idx = _slotPrimaryGoalIndex[s];
                if (idx >= 0 && idx < prevCount)
                {
                    var g = _activeGoals[idx];
                    prevSlotIds.Add(g.GoalId);
                    prevSlotPresence.Add(g.PresenceGeneration);
                    prevSlotPosRev.Add(g.PositionRevision);
                }
                else
                {
                    prevSlotIds.Add(-1);
                    prevSlotPresence.Add(0u);
                    prevSlotPosRev.Add(0u);
                }
            }

            _activeGoals.Clear();
            _curPresentIds.Clear();
            var anyGoalPresenceOrPositionChanged = false;

            for (var i = 0; i < count; i++)
            {
                var d = descriptors[i];
                var pos = d.Position.ToFloat3();
                var wasPresent = _prevPresentIds.Contains(d.GoalId);
                uint presenceGen;
                uint posRev;

                if (!wasPresent)
                {
                    presenceGen = NextVersion(_presenceGenByGoalId.TryGetValue(d.GoalId, out var pg) ? pg : 0u);
                    posRev = NextVersion(_positionRevByGoalId.TryGetValue(d.GoalId, out var pr) ? pr : 0u);
                    _presenceGenByGoalId[d.GoalId] = presenceGen;
                    _positionRevByGoalId[d.GoalId] = posRev;
                    _dirtyAnchorByGoalId[d.GoalId] = pos;
                    anyGoalPresenceOrPositionChanged = true;
                }
                else
                {
                    presenceGen = _presenceGenByGoalId[d.GoalId];
                    posRev = _positionRevByGoalId[d.GoalId];
                    var anchor = _dirtyAnchorByGoalId[d.GoalId];
                    if (math.distancesq(anchor, pos) > _moveDirtyThresholdSq)
                    {
                        posRev = NextVersion(posRev);
                        _positionRevByGoalId[d.GoalId] = posRev;
                        _dirtyAnchorByGoalId[d.GoalId] = pos;
                        anyGoalPresenceOrPositionChanged = true;
                    }
                }

                _curPresentIds.Add(d.GoalId);
                var duplicate = false;
                for (var j = 0; j < _activeGoals.Length; j++)
                {
                    if (_activeGoals[j].GoalId == d.GoalId)
                    {
                        _activeGoals[j] = new CrowdGoalRuntime
                        {
                            GoalId = d.GoalId,
                            Position = pos,
                            Priority = d.Priority,
                            Radius = d.Radius,
                            IsDecoy = (byte)(d.IsDecoy ? 1 : 0),
                            AssignedSlot = AllGoalsSlot,
                            PresenceGeneration = presenceGen,
                            PositionRevision = posRev,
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
                            Position = pos,
                            Priority = d.Priority,
                            Radius = d.Radius,
                            IsDecoy = (byte)(d.IsDecoy ? 1 : 0),
                            AssignedSlot = AllGoalsSlot,
                            PresenceGeneration = presenceGen,
                            PositionRevision = posRev,
                        }
                    );
                }
            }

            // Detect removals so removed goals clear their dirty anchor and bump Slot 0
            if (_prevPresentIds.Count != _curPresentIds.Count)
            {
                anyGoalPresenceOrPositionChanged = true;
            }
            else
            {
                foreach (var oldId in _prevPresentIds)
                {
                    if (!_curPresentIds.Contains(oldId))
                    {
                        anyGoalPresenceOrPositionChanged = true;
                        break;
                    }
                }
            }

            foreach (var oldId in _prevPresentIds)
            {
                if (!_curPresentIds.Contains(oldId))
                {
                    _dirtyAnchorByGoalId.Remove(oldId);
                }
            }

            _prevPresentIds.Clear();
            foreach (var curId in _curPresentIds)
            {
                _prevPresentIds.Add(curId);
            }

            // Deterministic sort: Priority desc -> IsDecoy desc -> GoalId asc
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
                while (j >= 0 && ComparePriorityThenDecoyThenId(_activeGoals[sortedIndices[j]], keyGoal) > 0)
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

            if (anyGoalPresenceOrPositionChanged)
            {
                _slotVersions[AllGoalsSlot] = NextVersion(_slotVersions[AllGoalsSlot]);
                _slotDirtyFlags[AllGoalsSlot] = 1;
            }

            // Individual slots 1..4 update independently based on assigned GoalId, PresenceGeneration, and PositionRevision
            for (var s = 1; s < SlotCount; s++)
            {
                var idx = _slotPrimaryGoalIndex[s];
                var curId = idx >= 0 ? _activeGoals[idx].GoalId : -1;
                var curPresence = idx >= 0 ? _activeGoals[idx].PresenceGeneration : 0u;
                var curPosRev = idx >= 0 ? _activeGoals[idx].PositionRevision : 0u;
                var changed =
                    curId != prevSlotIds[s] || curPresence != prevSlotPresence[s] || curPosRev != prevSlotPosRev[s];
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
                bytes += (long)_activeGoals.Capacity * 40L;
            }

            bytes += SlotCount * 12L;
            return bytes;
        }

        private static int ComparePriorityThenDecoyThenId(in CrowdGoalRuntime a, in CrowdGoalRuntime b)
        {
            if (a.Priority != b.Priority)
            {
                return b.Priority.CompareTo(a.Priority);
            }

            if (a.IsDecoy != b.IsDecoy)
            {
                return b.IsDecoy.CompareTo(a.IsDecoy);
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
