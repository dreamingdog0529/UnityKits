using System;
using System.Runtime.CompilerServices;
using Unity.Mathematics;

namespace UnityKits.Pathfinding.FlowField
{
    public static class FlowFieldConstants
    {
        public const byte BaseCost = 1;
        public const byte MaxTraversableCost = 254;
        public const byte ImpassableCost = byte.MaxValue;
        public const uint UnreachableCost = uint.MaxValue;

        public const int StraightCostScale = 10;
        public const int Diagonal2DCostScale = 14;
        public const int Diagonal3DCostScale = 17;

        // Max single-step edge weight in 3D: 254 * 17 = 4318; 4352 provides a safe circular ring.
        public const int DialBucketCount = 4352;
    }

    public readonly struct FlowFieldGridBounds : IEquatable<FlowFieldGridBounds>
    {
        public float3 Origin { get; }
        public int3 Dimensions { get; }
        public float CellSize { get; }
        public float InvCellSize { get; }
        public int CellCount { get; }

        public FlowFieldGridBounds(float3 origin, int3 dimensions, float cellSize)
        {
            Origin = origin;
            Dimensions = math.max(new int3(1, 1, 1), dimensions);
            CellSize = math.max(0.05f, cellSize);
            InvCellSize = 1f / CellSize;
            CellCount = Dimensions.x * Dimensions.y * Dimensions.z;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool IsInBounds(int3 cell) =>
            cell.x >= 0
            && cell.x < Dimensions.x
            && cell.y >= 0
            && cell.y < Dimensions.y
            && cell.z >= 0
            && cell.z < Dimensions.z;

        // XZ-major per Y layer so horizontal neighbors are cache-local.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int CellToIndex(int3 cell) => cell.x + Dimensions.x * (cell.z + Dimensions.z * cell.y);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int3 IndexToCell(int index)
        {
            var layerSize = Dimensions.x * Dimensions.z;
            var y = index / layerSize;
            var rem = index - y * layerSize;
            var z = rem / Dimensions.x;
            var x = rem - z * Dimensions.x;
            return new int3(x, y, z);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int3 WorldToCell(float3 worldPos) => (int3)math.floor((worldPos - Origin) * InvCellSize);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public float3 CellToWorldCenter(int3 cell) => Origin + ((float3)cell + new float3(0.5f)) * CellSize;

        public bool Equals(FlowFieldGridBounds other) =>
            Origin.Equals(other.Origin) && Dimensions.Equals(other.Dimensions) && CellSize.Equals(other.CellSize);

        public override bool Equals(object? obj) => obj is FlowFieldGridBounds other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Origin, Dimensions, CellSize);

        public static bool operator ==(FlowFieldGridBounds left, FlowFieldGridBounds right) => left.Equals(right);

        public static bool operator !=(FlowFieldGridBounds left, FlowFieldGridBounds right) => !left.Equals(right);
    }

    public readonly struct FlowFieldSettings
    {
        public bool UseInterpolation { get; }
        public float SeparationCellSize { get; }
        public float SeparationRadius { get; }
        public float SeparationWeight { get; }
        public float FlowWeight { get; }
        public int InitialAgentCapacity { get; }
        public bool TrackGoalOwners { get; }

        public static FlowFieldSettings Default =>
            new(
                useInterpolation: true,
                separationCellSize: 2.0f,
                separationRadius: 0.8f,
                separationWeight: 1.5f,
                flowWeight: 1.0f,
                initialAgentCapacity: 256,
                trackGoalOwners: true
            );

        public FlowFieldSettings(
            bool useInterpolation = true,
            float separationCellSize = 2.0f,
            float separationRadius = 0.8f,
            float separationWeight = 1.5f,
            float flowWeight = 1.0f,
            int initialAgentCapacity = 256,
            bool trackGoalOwners = true
        )
        {
            UseInterpolation = useInterpolation;
            SeparationCellSize = math.max(0.25f, float.IsFinite(separationCellSize) ? separationCellSize : 2.0f);
            SeparationRadius = math.max(0.05f, float.IsFinite(separationRadius) ? separationRadius : 0.8f);
            SeparationWeight = math.max(0f, float.IsFinite(separationWeight) ? separationWeight : 1.5f);
            FlowWeight = math.max(0f, float.IsFinite(flowWeight) ? flowWeight : 1.0f);
            InitialAgentCapacity = math.max(16, initialAgentCapacity);
            TrackGoalOwners = trackGoalOwners;
        }

        public FlowFieldSettings WithInterpolation(bool enabled) =>
            new(
                enabled,
                SeparationCellSize,
                SeparationRadius,
                SeparationWeight,
                FlowWeight,
                InitialAgentCapacity,
                TrackGoalOwners
            );

        public FlowFieldSettings WithSeparation(float cellSize, float radius, float weight) =>
            new(UseInterpolation, cellSize, radius, weight, FlowWeight, InitialAgentCapacity, TrackGoalOwners);

        public FlowFieldSettings WithFlowWeight(float flowWeight) =>
            new(
                UseInterpolation,
                SeparationCellSize,
                SeparationRadius,
                SeparationWeight,
                flowWeight,
                InitialAgentCapacity,
                TrackGoalOwners
            );

        public FlowFieldSettings WithInitialAgentCapacity(int capacity) =>
            new(
                UseInterpolation,
                SeparationCellSize,
                SeparationRadius,
                SeparationWeight,
                FlowWeight,
                capacity,
                TrackGoalOwners
            );
    }
}
