using System.Runtime.InteropServices;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace UnityKits.Pathfinding.Crowd.Ground
{
    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    internal struct GroundSpanStatic
    {
        public short Y;
        public ushort ColumnIndex;
        public byte LayerIndex;
        public byte AreaId;
        public byte BaseCost;
        public byte LocalIslandId;
        public byte CardinalMask;
        public byte Pad;
    }

    // Exact 4 B per span per goal slot (2B cost + 2B quantized tangent direction)
    [StructLayout(LayoutKind.Sequential)]
    internal struct GroundFlowSlotCell
    {
        public ushort IntegrationCost;
        public sbyte FlowX;
        public sbyte FlowZ;
    }

    internal struct GroundPortal
    {
        public int PortalId;
        public int2 TileA;
        public int2 TileB;
        public byte LocalIslandA;
        public byte LocalIslandB;
        public short SpanIndexA;
        public short SpanIndexB;
        public float WidthMeters;
        public float CongestionEma;
        public float CostMultiplier;
        public int GlobalIslandId;
        public float3 WorldMidpoint;
        public int AgentCountThisFrame;
        public byte CanCrossAtoB;
        public byte CanCrossBtoA;
    }

    internal struct GroundAgentPortalHold
    {
        public int HeldPortalId;
        public float HoldTimer;
        public float HeldEstimatedCost;
    }

    internal struct GroundTileStaticMeta
    {
        public int2 TileCoord;
        public int SpanOffset;
        public int SpanCount;
        public int ColumnBaseOffset;
        public byte MaxLayers;
        public byte IsClearTile;
        public byte Dirty;
        public byte Pad;
    }

    internal unsafe struct GroundTileSeed
    {
        public int LocalSpanIndex;
        public ushort InitialCost;
        public sbyte OutwardDirX;
        public sbyte OutwardDirZ;

        [NativeDisableUnsafePtrRestriction]
        public GroundFlowSlotCell* NeighborCellPtr;

        public ushort NeighborAddedCost;
        public byte HasDynamicNeighbor;
        public byte IsIslandFallback;
    }
}
