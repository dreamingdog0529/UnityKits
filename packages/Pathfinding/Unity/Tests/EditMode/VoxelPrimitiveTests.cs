using NUnit.Framework;
using Unity.Mathematics;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.AStar.Internal;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class VoxelPrimitiveTests
    {
        [Test]
        public void VoxelCell_PackAndUnpack_PreservesAllFields()
        {
            var cell = VoxelCell.Pack(
                VoxelOccupancy.SolidDynamic,
                VoxelCell.SurfaceNegY | VoxelCell.SurfacePosX,
                0xAB,
                42,
                199,
                3
            );

            Assert.That(cell.Occupancy, Is.EqualTo(VoxelOccupancy.SolidDynamic));
            Assert.That(cell.IsSolid, Is.True);
            Assert.That(cell.IsEmpty, Is.False);
            Assert.That(cell.SurfaceMask, Is.EqualTo(VoxelCell.SurfaceNegY | VoxelCell.SurfacePosX));
            Assert.That(cell.QuantizedNormal, Is.EqualTo(0xAB));
            Assert.That(cell.Clearance, Is.EqualTo(42));
            Assert.That(cell.AreaId, Is.EqualTo(199));
            Assert.That(cell.Flags, Is.EqualTo(3));
        }

        [Test]
        public void Morton3D_All4096LocalCoords_RoundTripBijectively()
        {
            var seen = new bool[VoxelGridCoord.VoxelsPerChunk];
            for (var z = 0; z < VoxelGridCoord.ChunkSize; z++)
            {
                for (var y = 0; y < VoxelGridCoord.ChunkSize; y++)
                {
                    for (var x = 0; x < VoxelGridCoord.ChunkSize; x++)
                    {
                        var code = Morton3D.Encode(x, y, z);
                        Assert.That(code, Is.InRange(0, VoxelGridCoord.VoxelsPerChunk - 1));
                        Assert.That(seen[code], Is.False);
                        seen[code] = true;

                        var decoded = VoxelMathUnity.DecodeMorton(code);
                        Assert.That(decoded, Is.EqualTo(new int3(x, y, z)));
                    }
                }
            }
        }

        [Test]
        public void NormalEncoding_AxisAndDiagonalNormals_DecodeWithinTolerance()
        {
            var samples = new[]
            {
                new float3(1f, 0f, 0f),
                new float3(-1f, 0f, 0f),
                new float3(0f, 1f, 0f),
                new float3(0f, -1f, 0f),
                new float3(0f, 0f, 1f),
                new float3(0f, 0f, -1f),
                math.normalize(new float3(1f, 1f, 0f)),
                math.normalize(new float3(-1f, 1f, -1f)),
            };

            foreach (var n in samples)
            {
                var encoded = VoxelMathUnity.EncodeNormal(n);
                var decoded = VoxelMathUnity.DecodeNormal(encoded);
                var angleDeg = math.degrees(math.acos(math.clamp(math.dot(n, decoded), -1f, 1f)));
                var maxTol = math.abs(n.x) + math.abs(n.y) + math.abs(n.z) <= 1.01f ? 1.0f : 18.0f;
                Assert.That(angleDeg, Is.LessThan(maxTol), $"Normal {n} decoded to {decoded}");
            }
        }

        [Test]
        public void NormalEncoding_ZeroSentinelAndValidNormalRange_DoNotCollide()
        {
            Assert.That(NormalEncoding.Encode(NavVec3.Zero), Is.EqualTo((byte)0));
            Assert.That(NormalEncoding.DecodeNav(0), Is.EqualTo(NavVec3.Zero));
            Assert.That(NormalEncoding.Encode(new NavVec3(float.NaN, 1f, 0f)), Is.EqualTo((byte)0));
            Assert.That(NormalEncoding.Encode(new NavVec3(0f, float.PositiveInfinity, 0f)), Is.EqualTo((byte)0));

            // Sweep a dense grid of directions over the unit sphere and verify every valid normal maps into 1..255
            for (var z = -2; z <= 2; z++)
            {
                for (var y = -2; y <= 2; y++)
                {
                    for (var x = -2; x <= 2; x++)
                    {
                        if (x == 0 && y == 0 && z == 0)
                        {
                            continue;
                        }

                        var dir = NavVec3.NormalizeSafe(new NavVec3(x, y, z));
                        var code = NormalEncoding.Encode(dir);
                        Assert.That(
                            code,
                            Is.InRange((byte)1, (byte)255),
                            $"Valid normal {dir} must encode to 1..255 and never collide with 0 sentinel"
                        );
                        var decoded = NormalEncoding.DecodeNav(code);
                        Assert.That(decoded.LengthSquared, Is.GreaterThan(0.9f));
                    }
                }
            }
        }

        [Test]
        public void VoxelGridCoord_PackKeyAndUnpack_HandlesNegativeCoordinates()
        {
            var coords = new[] { new int3(0, 0, 0), new int3(-1, -16, -100), new int3(512, -256, 1024) };

            foreach (var c in coords)
            {
                var unpacked = VoxelMathUnity.UnpackKey(VoxelMathUnity.PackKey(c));
                Assert.That(unpacked, Is.EqualTo(c));
            }
        }

        [Test]
        public void VoxelVolumeData_UniformCompressionAndClearance_WorkCorrectly()
        {
            using var volume = new VoxelVolumeData(0.5f, float3.zero, new int3(0, 0, 0), new int3(2, 1, 0));
            // Put a solid floor only in chunk (0,0,0)
            volume.SetStaticBox(new int3(0, 0, 0), new int3(15, 0, 15), VoxelOccupancy.SolidStatic);
            volume.RebuildAllDerivedFields();

            // Chunk (2,1,0) is far from solids and should remain compressed (not allocated as dynamic data)
            Assert.That(volume.AllocatedDynamicChunkCount, Is.LessThan(6));

            // Directly above floor (y=1) has SurfaceNegY and Clearance == 1
            var aboveFloor = volume.GetDynamicCell(new int3(8, 1, 8));
            Assert.That(aboveFloor.IsEmpty, Is.True);
            Assert.That(aboveFloor.SurfaceMask & VoxelCell.SurfaceNegY, Is.Not.EqualTo(0));
            Assert.That(aboveFloor.Clearance, Is.EqualTo(1));

            // At y=4, Clearance should be 4
            var higher = volume.GetDynamicCell(new int3(8, 4, 8));
            Assert.That(higher.Clearance, Is.EqualTo(4));
        }
    }
}
