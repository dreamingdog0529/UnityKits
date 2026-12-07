using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class PathfindingCoreTests
    {
        [Test]
        public void VoxelPrimitives_RoundTrip_MortonNormalCellAndKey()
        {
            for (var z = 0; z < 16; z += 5)
            {
                for (var y = 0; y < 16; y += 5)
                {
                    for (var x = 0; x < 16; x += 5)
                    {
                        var coord = new NavInt3(x, y, z);
                        var code = Morton3D.Encode(coord);
                        Assert.That(Morton3D.DecodeNav(code), Is.EqualTo(coord));
                    }
                }
            }

            var normal = NavVec3.NormalizeSafe(new NavVec3(0.3f, 0.8f, -0.5f));
            var decoded = NormalEncoding.DecodeNav(NormalEncoding.Encode(normal));
            Assert.That(NavVec3.Dot(normal, decoded), Is.GreaterThan(0.95f));

            var cell = VoxelCell.Pack(VoxelOccupancy.Empty, VoxelCell.SurfaceNegY, 123, 12, 7, 2);
            Assert.That(cell.IsEmpty, Is.True);
            Assert.That(cell.SurfaceMask, Is.EqualTo(VoxelCell.SurfaceNegY));
            Assert.That(cell.QuantizedNormal, Is.EqualTo(123));
            Assert.That(cell.Clearance, Is.EqualTo(12));
            Assert.That(cell.AreaId, Is.EqualTo(7));
            Assert.That(cell.Flags, Is.EqualTo(2));

            var neg = new NavInt3(-123, 456, -789);
            Assert.That(VoxelGridCoord.UnpackKeyNav(VoxelGridCoord.PackKey(neg)), Is.EqualTo(neg));
        }

        [Test]
        public void NavigationVolumeCodec_CompressAndDecompress_RoundTrips()
        {
            var dense = new uint[VoxelGridCoord.VoxelsPerChunk];
            dense[0] = VoxelCell.SolidStaticCell.Raw;
            dense[42] = VoxelCell.Pack(VoxelOccupancy.Empty, VoxelCell.SurfaceNegY, 10, 5, 3, 1).Raw;

            var chunks = new[]
            {
                new NavigationVolumeChunkData(new NavInt3(0, 0, 0), NavigationVolumeChunkKind.UniformAir),
                new NavigationVolumeChunkData(new NavInt3(1, 0, 0), NavigationVolumeChunkKind.UniformSolid),
                new NavigationVolumeChunkData(new NavInt3(0, 1, 0), NavigationVolumeChunkKind.DenseVoxels, dense),
            };

            var compressed = NavigationVolumeCodec.CompressChunks(chunks);
            var restored = NavigationVolumeCodec.DecompressChunks(compressed);

            Assert.That(restored.Count, Is.EqualTo(3));
            Assert.That(restored[0].Kind, Is.EqualTo(NavigationVolumeChunkKind.UniformAir));
            Assert.That(restored[1].Kind, Is.EqualTo(NavigationVolumeChunkKind.UniformSolid));
            Assert.That(restored[2].Kind, Is.EqualTo(NavigationVolumeChunkKind.DenseVoxels));
            Assert.That(restored[2].RawVoxels![0], Is.EqualTo(dense[0]));
            Assert.That(restored[2].RawVoxels![42], Is.EqualTo(dense[42]));
        }

        [Test]
        public void AgentProfile_FluentConfiguration_UpdatesFieldsImmutably()
        {
            var profile = AgentProfile
                .Ground()
                .WithRadius(0.6f)
                .WithHeight(2.1f)
                .WithSlope(50f)
                .WithStepHeight(0.5f)
                .WithDropHeight(3.0f)
                .WithSmoothing(PathSmoothingMode.None)
                .WithAreaCost(3, 4.5f)
                .WithAreaAllowed(5, false);

            Assert.That(profile.Mode, Is.EqualTo(LocomotionMode.Ground));
            Assert.That(profile.Radius, Is.EqualTo(0.6f));
            Assert.That(profile.Height, Is.EqualTo(2.1f));
            Assert.That(profile.MaxSlopeAngleDegrees, Is.EqualTo(50f));
            Assert.That(profile.GetAreaCostMultiplier(3), Is.EqualTo(4.5f).Within(0.01f));
            Assert.That(profile.AllowsArea(5), Is.False);
            Assert.That(profile.AllowsArea(3), Is.True);
        }

        [Test]
        public void Settings_FluentConfiguration_ClampsAndClones()
        {
            var settings = new PathfindingSettings()
                .WithMaxDirtyChunksPerFrame(16)
                .WithMaxQueriesPerFrame(64)
                .WithMaxNodeExpansions(8192)
                .WithMaxWaypointsPerPath(256)
                .WithHpaStar(false, 4)
                .WithAvoidance(a => a.WithCellSize(3.0f).WithInitialCapacity(512).WithVelocitySmoothing(0.5f))
                .Validate();

            var clone = settings.Clone();
            Assert.That(clone.MaxDirtyChunksPerFrame, Is.EqualTo(16));
            Assert.That(clone.MaxQueriesPerFrame, Is.EqualTo(64));
            Assert.That(clone.UseHpaStar, Is.False);
            Assert.That(clone.Avoidance.CellSize, Is.EqualTo(3.0f));
            Assert.That(clone.Avoidance.InitialCapacity, Is.EqualTo(512));
        }

        [Test]
        public void Descriptors_FluentBoundsAndContainment_WorkForAllShapes()
        {
            var box = ObstacleDescriptor.Box(new NavVec3(1f, 2f, 3f), new NavVec3(1f, 1f, 1f)).WithAreaId(2);
            Assert.That(box.ContainsPoint(new NavVec3(1.5f, 2f, 3f)), Is.True);
            Assert.That(box.ContainsPoint(new NavVec3(5f, 2f, 3f)), Is.False);
            Assert.That(box.AreaId, Is.EqualTo(2));

            var sphere = AreaVolumeDescriptor.Sphere(NavVec3.Zero, 2f, areaId: 4).WithPriority(10);
            Assert.That(sphere.ContainsPoint(new NavVec3(1f, 0f, 0f)), Is.True);
            Assert.That(sphere.ContainsPoint(new NavVec3(3f, 0f, 0f)), Is.False);
            Assert.That(sphere.Priority, Is.EqualTo(10));
        }

        [Test]
        public async Task InMemoryPathfindingWorld_FindPathAsync_CompletesOnTickAndSupportsCancellation()
        {
            using var world = new InMemoryPathfindingWorld();
            var profile = AgentProfile.Ground();

            var task = world.Query(NavVec3.Zero, new NavVec3(5f, 0f, 0f)).WithProfile(profile).FindAsync();
            Assert.That(task.IsCompleted, Is.False);

            world.Tick();
            var result = await task;
            Assert.That(result.Status, Is.EqualTo(PathStatus.Complete));
            Assert.That(result.Count, Is.EqualTo(2));

            using var cts = new CancellationTokenSource();
            var canceledTask = world.FindPathAsync(NavVec3.Zero, new NavVec3(10f, 0f, 0f), in profile, cts.Token);
            cts.Cancel();
            world.Tick();
            Assert.ThrowsAsync<TaskCanceledException>(async () => await canceledTask);
        }

        [Test]
        public void InMemoryPathfindingWorld_DynamicObstacleAreaAndAvoidance_WorkTogether()
        {
            using var world = new InMemoryPathfindingWorld();
            var areaHandle = world.AddAreaVolume(AreaVolumeDescriptor.Sphere(new NavVec3(5f, 0f, 0f), 2f, areaId: 3));
            world.Tick();

            var blockedProfile = AgentProfile.Ground().WithAreaAllowed(3, false);
            var dest = new List<PathWaypoint>();
            Assert.That(
                world.FindPathImmediate(NavVec3.Zero, new NavVec3(5f, 0f, 0f), in blockedProfile, dest),
                Is.EqualTo(PathStatus.Unreachable)
            );

            world.RemoveAreaVolume(areaHandle);
            world.Tick();
            Assert.That(
                world.FindPathImmediate(NavVec3.Zero, new NavVec3(5f, 0f, 0f), in blockedProfile, dest),
                Is.EqualTo(PathStatus.Complete)
            );

            var agent = world.Avoidance.AddAgent(
                AvoidanceAgentDescriptor.Create(NavVec3.Zero, new NavVec3(10f, 0f, 0f)).WithMaxSpeed(3f)
            );
            world.StepAvoidance(0.02f);
            Assert.That(world.Avoidance.TryGetSafeVelocity(agent, out var safeVel), Is.True);
            Assert.That(safeVel.Length, Is.EqualTo(3f).Within(0.01f));
        }
    }
}
