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

        // Power-of-two circular bucket ring for Dial's Algorithm (enables bitmask indexing and accommodates high vertical/area weights).
        public const int DialBucketCount = 8192;
        public const int DialBucketMask = DialBucketCount - 1;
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
            Origin = math.all(math.isfinite(origin)) ? origin : float3.zero;
            Dimensions = math.max(new int3(1, 1, 1), dimensions);
            CellSize = float.IsFinite(cellSize) && cellSize > 0f ? math.max(0.05f, cellSize) : 1.0f;
            InvCellSize = 1f / CellSize;

            var cellCountLong = (long)Dimensions.x * Dimensions.y * Dimensions.z;
            if (cellCountLong <= 0L || cellCountLong > int.MaxValue)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(dimensions),
                    dimensions,
                    $"Grid cell count ({cellCountLong}) exceeds maximum supported capacity ({int.MaxValue})."
                );
            }

            CellCount = (int)cellCountLong;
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
            SeparationCellSize =
                float.IsFinite(separationCellSize) && separationCellSize > 0f
                    ? math.max(0.25f, separationCellSize)
                    : 2.0f;
            SeparationRadius =
                float.IsFinite(separationRadius) && separationRadius > 0f ? math.max(0.05f, separationRadius) : 0.8f;
            SeparationWeight = float.IsFinite(separationWeight) && separationWeight >= 0f ? separationWeight : 1.5f;
            FlowWeight = float.IsFinite(flowWeight) && flowWeight >= 0f ? flowWeight : 1.0f;
            InitialAgentCapacity = initialAgentCapacity > 0 ? math.max(16, initialAgentCapacity) : 256;
            TrackGoalOwners = trackGoalOwners;
        }

        internal FlowFieldSettings Sanitize()
        {
            // Detect uninitialized default(FlowFieldSettings) and substitute full defaults.
            if (
                InitialAgentCapacity <= 0
                && SeparationCellSize <= 0f
                && SeparationRadius <= 0f
                && SeparationWeight <= 0f
                && FlowWeight <= 0f
            )
            {
                return Default;
            }

            return new FlowFieldSettings(
                UseInterpolation,
                SeparationCellSize,
                SeparationRadius,
                SeparationWeight,
                FlowWeight,
                InitialAgentCapacity,
                TrackGoalOwners
            );
        }

        public FlowFieldSettings WithInterpolation(bool enabled)
        {
            var s = Sanitize();
            return new FlowFieldSettings(
                enabled,
                s.SeparationCellSize,
                s.SeparationRadius,
                s.SeparationWeight,
                s.FlowWeight,
                s.InitialAgentCapacity,
                s.TrackGoalOwners
            );
        }

        public FlowFieldSettings WithSeparation(float cellSize, float radius, float weight)
        {
            var s = Sanitize();
            return new FlowFieldSettings(
                s.UseInterpolation,
                float.IsFinite(cellSize) && cellSize > 0f ? cellSize : s.SeparationCellSize,
                float.IsFinite(radius) && radius > 0f ? radius : s.SeparationRadius,
                float.IsFinite(weight) && weight >= 0f ? weight : s.SeparationWeight,
                s.FlowWeight,
                s.InitialAgentCapacity,
                s.TrackGoalOwners
            );
        }

        public FlowFieldSettings WithFlowWeight(float flowWeight)
        {
            var s = Sanitize();
            return new FlowFieldSettings(
                s.UseInterpolation,
                s.SeparationCellSize,
                s.SeparationRadius,
                s.SeparationWeight,
                float.IsFinite(flowWeight) && flowWeight >= 0f ? flowWeight : s.FlowWeight,
                s.InitialAgentCapacity,
                s.TrackGoalOwners
            );
        }

        public FlowFieldSettings WithInitialAgentCapacity(int capacity)
        {
            var s = Sanitize();
            return new FlowFieldSettings(
                s.UseInterpolation,
                s.SeparationCellSize,
                s.SeparationRadius,
                s.SeparationWeight,
                s.FlowWeight,
                capacity,
                s.TrackGoalOwners
            );
        }
    }
}
