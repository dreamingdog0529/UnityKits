using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Crowd.Surface
{
    internal static class SurfaceFaceMath
    {
        public const byte FacePosX = 0;
        public const byte FaceNegX = 1;
        public const byte FacePosY = 2;
        public const byte FaceNegY = 3;
        public const byte FacePosZ = 4;
        public const byte FaceNegZ = 5;
        public const int FaceDirCount = 6;

        public const ushort InvalidNeighbor = ushort.MaxValue;
        public const ushort CrossChunkNeighborFlag = 0x8000;
        public const ushort CrossChunkIndexMask = 0x7FFF;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int3 FaceNormalInt(int faceDir) =>
            faceDir switch
            {
                FacePosX => new int3(1, 0, 0),
                FaceNegX => new int3(-1, 0, 0),
                FacePosY => new int3(0, 1, 0),
                FaceNegY => new int3(0, -1, 0),
                FacePosZ => new int3(0, 0, 1),
                _ => new int3(0, 0, -1),
            };

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte DirToFaceDir(int3 d)
        {
            if (d.x > 0)
            {
                return FacePosX;
            }

            if (d.x < 0)
            {
                return FaceNegX;
            }

            if (d.y > 0)
            {
                return FacePosY;
            }

            if (d.y < 0)
            {
                return FaceNegY;
            }

            return d.z > 0 ? FacePosZ : FaceNegZ;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void GetFaceTangents(int faceDir, out int3 t0, out int3 t1, out int3 t2, out int3 t3)
        {
            switch (faceDir)
            {
                case FacePosX:
                case FaceNegX:
                    t0 = new int3(0, 1, 0);
                    t1 = new int3(0, -1, 0);
                    t2 = new int3(0, 0, 1);
                    t3 = new int3(0, 0, -1);
                    break;
                case FacePosY:
                case FaceNegY:
                    t0 = new int3(1, 0, 0);
                    t1 = new int3(-1, 0, 0);
                    t2 = new int3(0, 0, 1);
                    t3 = new int3(0, 0, -1);
                    break;
                default:
                    t0 = new int3(1, 0, 0);
                    t1 = new int3(-1, 0, 0);
                    t2 = new int3(0, 1, 0);
                    t3 = new int3(0, -1, 0);
                    break;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort PackLocalCoord(int3 local) =>
            (ushort)((local.x & 15) | ((local.y & 15) << 4) | ((local.z & 15) << 8));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int3 UnpackLocalCoord(ushort packed) => new(packed & 15, (packed >> 4) & 15, (packed >> 8) & 15);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int PackLocalFaceKey(int3 local, byte faceDir) => (PackLocalCoord(local) << 3) | (faceDir & 7);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float3 ComputeFaceWorldCenter(int3 airVoxel, byte faceDir, float3 volumeOrigin, float voxelSize)
        {
            var n = (float3)FaceNormalInt(faceDir);
            return volumeOrigin + ((float3)airVoxel + new float3(0.5f) - n * 0.5f) * voxelSize;
        }
    }

    // Exact 16 bytes per directed surface face node (validated in W0-4a)
    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    internal struct SurfaceFaceNodeStatic
    {
        public ushort PackedLocalCoord;
        public byte FaceDir;
        public byte NonConnectedEdgeMask;
        public byte AreaId;
        public byte BaseCost;
        public ushort Pad;
        public ushort Neighbor0;
        public ushort Neighbor1;
        public ushort Neighbor2;
        public ushort Neighbor3;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly ushort GetNeighbor(int edgeIndex) =>
            edgeIndex switch
            {
                0 => Neighbor0,
                1 => Neighbor1,
                2 => Neighbor2,
                _ => Neighbor3,
            };

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void SetNeighbor(int edgeIndex, ushort value)
        {
            switch (edgeIndex)
            {
                case 0:
                    Neighbor0 = value;
                    break;
                case 1:
                    Neighbor1 = value;
                    break;
                case 2:
                    Neighbor2 = value;
                    break;
                default:
                    Neighbor3 = value;
                    break;
            }
        }
    }

    internal struct SurfaceBorderLink
    {
        public int3 TargetChunk;
        public ushort SourceLocalFace;
        public ushort TargetLocalFace;
        public byte TargetFaceDir;
        public byte IsInnerCorner;
    }

    internal unsafe struct SurfaceChunkSeed
    {
        public int LocalFaceIndex;
        public ushort InitialDistance;

        [NativeDisableUnsafePtrRestriction]
        public ushort* NeighborDistPtr;

        public ushort NeighborNodeCost;
        public byte HasDynamicNeighbor;
        public byte IsBorderSeed;
    }

    internal struct SurfaceFootholdResult
    {
        public float3 Position;
        public float3 Normal;
        public byte HasFoothold;
        public byte IsFalling;
        public byte IsUnreachable;
        public byte NonConnectedEdgeMask;
    }
}
