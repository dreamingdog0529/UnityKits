using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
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
        public void NavigationVolumeCodec_CompressAndDecompress_RoundTripsAllVoxelsAndRejectsInvalidChunkCount()
        {
            var dense = new uint[VoxelGridCoord.VoxelsPerChunk];
            for (var i = 0; i < dense.Length; i++)
            {
                var occ = (i & 7) == 0 ? VoxelOccupancy.SolidStatic : VoxelOccupancy.Empty;
                var mask = (byte)((i * 3) & 0x3F);
                var normal = (byte)((i * 7) & 0xFF);
                var clearance = (byte)(i & 0x3F);
                var areaId = (byte)((i * 11) & 0xFF);
                var flags = (byte)(i & 0x3);
                dense[i] = VoxelCell.Pack(occ, mask, normal, clearance, areaId, flags).Raw;
            }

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
            Assert.That(restored[2].RawVoxels, Is.Not.Null);
            Assert.That(restored[2].RawVoxels!.Length, Is.EqualTo(dense.Length));
            for (var i = 0; i < dense.Length; i++)
            {
                Assert.That(restored[2].RawVoxels![i], Is.EqualTo(dense[i]), $"Mismatch at voxel index {i}");
            }

            // Invalid negative and excessive chunkCount payloads must throw InvalidDataException
            Assert.Throws<InvalidDataException>(() =>
                NavigationVolumeCodec.DecompressChunks(CreateDeflatedChunkCountPayload(-1))
            );
            Assert.Throws<InvalidDataException>(() =>
                NavigationVolumeCodec.DecompressChunks(
                    CreateDeflatedChunkCountPayload(NavigationVolumeCodec.MaxChunkCount + 1)
                )
            );
        }

        private static byte[] CreateDeflatedChunkCountPayload(int chunkCount)
        {
            using var ms = new MemoryStream();
            using (var deflate = new DeflateStream(ms, CompressionLevel.Fastest, leaveOpen: true))
            using (var writer = new BinaryWriter(deflate))
            {
                writer.Write(chunkCount);
            }

            return ms.ToArray();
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

            // Negative / zero clamping
            var lowClamped = new PathfindingSettings()
                .WithMaxDirtyChunksPerFrame(-10)
                .WithMaxQueriesPerFrame(0)
                .WithMaxNodeExpansions(-1)
                .WithMaxWaypointsPerPath(0)
                .WithHpaStar(true, -5)
                .WithAvoidance(a =>
                    a.WithCellSize(-4f)
                        .WithStaticObstacleTimeHorizon(0f)
                        .WithPriorityWeightScale(-2f)
                        .WithLodDistances(-10f, 0f)
                        .WithTimeSliceIntervalFrames(0)
                        .WithVelocitySmoothing(-0.5f)
                        .WithInitialCapacity(-100)
                )
                .Validate();

            Assert.That(lowClamped.MaxDirtyChunksPerFrame, Is.EqualTo(1));
            Assert.That(lowClamped.MaxQueriesPerFrame, Is.EqualTo(1));
            Assert.That(lowClamped.MaxNodeExpansions, Is.EqualTo(16));
            Assert.That(lowClamped.MaxWaypointsPerPath, Is.EqualTo(16));
            Assert.That(lowClamped.HpaChunkDistanceThreshold, Is.EqualTo(1));
            Assert.That(lowClamped.Avoidance.CellSize, Is.EqualTo(0.25f));
            Assert.That(lowClamped.Avoidance.StaticObstacleTimeHorizon, Is.EqualTo(0.1f));
            Assert.That(lowClamped.Avoidance.PriorityWeightScale, Is.EqualTo(0f));
            Assert.That(lowClamped.Avoidance.LodTimeSliceDistance, Is.EqualTo(1f));
            Assert.That(lowClamped.Avoidance.LodSeparationDistance, Is.EqualTo(1f));
            Assert.That(lowClamped.Avoidance.TimeSliceIntervalFrames, Is.EqualTo(1));
            Assert.That(lowClamped.Avoidance.VelocitySmoothing, Is.EqualTo(0f));
            Assert.That(lowClamped.Avoidance.InitialCapacity, Is.EqualTo(16));

            // Extreme large value clamping
            var highClamped = new PathfindingSettings()
                .WithMaxDirtyChunksPerFrame(int.MaxValue)
                .WithMaxQueriesPerFrame(int.MaxValue)
                .WithMaxNodeExpansions(int.MaxValue)
                .WithMaxWaypointsPerPath(int.MaxValue)
                .WithHpaStar(true, int.MaxValue)
                .WithAvoidance(a =>
                    a.WithCellSize(99999f)
                        .WithStaticObstacleTimeHorizon(999f)
                        .WithPriorityWeightScale(100f)
                        .WithTimeSliceIntervalFrames(999)
                        .WithVelocitySmoothing(50f)
                        .WithInitialCapacity(int.MaxValue)
                )
                .Validate();

            Assert.That(highClamped.MaxDirtyChunksPerFrame, Is.EqualTo(256));
            Assert.That(highClamped.MaxQueriesPerFrame, Is.EqualTo(512));
            Assert.That(highClamped.MaxNodeExpansions, Is.EqualTo(1048576));
            Assert.That(highClamped.MaxWaypointsPerPath, Is.EqualTo(4096));
            Assert.That(highClamped.HpaChunkDistanceThreshold, Is.EqualTo(64));
            Assert.That(highClamped.Avoidance.CellSize, Is.EqualTo(32f));
            Assert.That(highClamped.Avoidance.StaticObstacleTimeHorizon, Is.EqualTo(5f));
            Assert.That(highClamped.Avoidance.PriorityWeightScale, Is.EqualTo(1f));
            Assert.That(highClamped.Avoidance.TimeSliceIntervalFrames, Is.EqualTo(30));
            Assert.That(highClamped.Avoidance.VelocitySmoothing, Is.EqualTo(1f));
            Assert.That(highClamped.Avoidance.InitialCapacity, Is.EqualTo(65536));

            // NaN / Infinity sanitization falls back to safe finite defaults
            var nanSanitized = new PathfindingSettings()
                .WithAvoidance(a =>
                    a.WithCellSize(float.NaN)
                        .WithStaticObstacleTimeHorizon(float.PositiveInfinity)
                        .WithPriorityWeightScale(float.NegativeInfinity)
                        .WithLodDistances(float.NaN, float.PositiveInfinity)
                        .WithVelocitySmoothing(float.NaN)
                )
                .Validate();

            Assert.That(nanSanitized.Avoidance.CellSize, Is.EqualTo(2.0f));
            Assert.That(nanSanitized.Avoidance.StaticObstacleTimeHorizon, Is.EqualTo(0.6f));
            Assert.That(nanSanitized.Avoidance.PriorityWeightScale, Is.EqualTo(0.5f));
            Assert.That(nanSanitized.Avoidance.LodTimeSliceDistance, Is.EqualTo(30.0f));
            Assert.That(nanSanitized.Avoidance.LodSeparationDistance, Is.EqualTo(80.0f));
            Assert.That(nanSanitized.Avoidance.VelocitySmoothing, Is.EqualTo(0.25f));
        }

        [Test]
        public void Descriptors_FluentBoundsAndContainment_WorkForAllShapes()
        {
            var box = ObstacleDescriptor.Box(new NavVec3(1f, 2f, 3f), new NavVec3(1f, 1f, 1f)).WithAreaId(2);
            Assert.That(box.ContainsPoint(new NavVec3(1.5f, 2f, 3f)), Is.True);
            Assert.That(box.ContainsPoint(new NavVec3(5f, 2f, 3f)), Is.False);
            Assert.That(box.AreaId, Is.EqualTo(2));

            // Rotated Box: 90 degrees around Y swaps X (halfExtent=3) and Z (halfExtent=1)
            var rotY90 = new NavQuat(0f, MathF.Sin(MathF.PI * 0.25f), 0f, MathF.Cos(MathF.PI * 0.25f));
            var rotatedBox = ObstacleDescriptor.Box(NavVec3.Zero, new NavVec3(3f, 1f, 1f), rotY90);
            Assert.That(
                rotatedBox.ContainsPoint(new NavVec3(0f, 0f, 2.5f)),
                Is.True,
                "Point along rotated long axis (+Z) must be inside"
            );
            Assert.That(
                rotatedBox.ContainsPoint(new NavVec3(2.5f, 0f, 0f)),
                Is.False,
                "Point along rotated short axis (+X) must be outside"
            );

            // 45-degree rotated Box around Y: diagonal point (2,0,2) lies along local +X (dist=sqrt(8)~2.83 <= 3.0)
            var rotY45 = new NavQuat(0f, MathF.Sin(MathF.PI / 8f), 0f, MathF.Cos(MathF.PI / 8f));
            var diagBox = ObstacleDescriptor.Box(NavVec3.Zero, new NavVec3(3f, 1f, 0.5f), rotY45);
            Assert.That(diagBox.ContainsPoint(new NavVec3(1.5f, 0f, -1.5f)), Is.True);
            Assert.That(diagBox.ContainsPoint(new NavVec3(1.5f, 0f, 1.5f)), Is.False);

            // Vertical Capsule centered at (0, 2, 0), radius=1, height=6 (segment from y=0..4, caps out to y=-1..5)
            var capsule = ObstacleDescriptor.Capsule(new NavVec3(0f, 2f, 0f), radius: 1.0f, height: 6.0f);
            Assert.That(capsule.ContainsPoint(new NavVec3(0f, 2f, 0f)), Is.True, "Capsule center must be inside");
            Assert.That(
                capsule.ContainsPoint(new NavVec3(0f, 4.9f, 0f)),
                Is.True,
                "Top hemispherical cap must be inside"
            );
            Assert.That(capsule.ContainsPoint(new NavVec3(0.9f, 3.5f, 0f)), Is.True, "Cylinder body must be inside");
            Assert.That(
                capsule.ContainsPoint(new NavVec3(0.9f, 4.8f, 0f)),
                Is.False,
                "Corner outside top hemisphere must be outside"
            );
            Assert.That(capsule.ContainsPoint(new NavVec3(0f, 5.2f, 0f)), Is.False, "Above top cap must be outside");
            Assert.That(
                capsule.ContainsPoint(new NavVec3(1.2f, 2f, 0f)),
                Is.False,
                "Outside radial cylinder must be outside"
            );

            // Capsule rotated 90 degrees around Z lies horizontally along X axis
            var rotZ90 = new NavQuat(0f, 0f, MathF.Sin(MathF.PI * 0.25f), MathF.Cos(MathF.PI * 0.25f));
            var horizCapsule = ObstacleDescriptor.Capsule(NavVec3.Zero, radius: 1.0f, height: 6.0f, rotZ90);
            Assert.That(horizCapsule.ContainsPoint(new NavVec3(2.8f, 0f, 0f)), Is.True);
            Assert.That(horizCapsule.ContainsPoint(new NavVec3(0f, 2.8f, 0f)), Is.False);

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

        [Test]
        public void CrowdApiContracts_SettingsValidationAndDescriptors_EnforceBoundsAndInvariants()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new CrowdWorldSettings().WithInitialAgentCapacity(999999));
            Assert.Throws<ArgumentOutOfRangeException>(() => new CrowdWorldSettings().WithVelocitySmoothing(float.NaN));

            var settings = new CrowdWorldSettings()
                .WithMemoryTier(CrowdMemoryTier.Tier3BandABudget128MiB)
                .WithInitialAgentCapacity(CrowdWorldSettings.MaxInitialCapacity)
                .WithLowAltitudeGroundSurfaceAvoidance(true)
                .WithVelocitySmoothing(CrowdWorldSettings.DefaultVelocitySmoothing)
                .WithStaticBoundaryConstraints(false)
                .WithPhysicsFootholdRaycast(false)
                .WithGround32x32TileFallback(true)
                .Validate();

            Assert.That(settings.InitialAgentCapacity, Is.EqualTo(CrowdWorldSettings.MaxInitialCapacity));
            Assert.That(settings.VelocitySmoothing, Is.EqualTo(CrowdWorldSettings.DefaultVelocitySmoothing));
            Assert.That(settings.EnableLowAltitudeGroundSurfaceAvoidance, Is.True);
            Assert.That(settings.EnableStaticBoundaryConstraints, Is.False);
            Assert.That(settings.EnablePhysicsFootholdRaycast, Is.False);
            Assert.That(settings.EnableGround32x32TileFallback, Is.True);

            var clone = settings.Clone();
            Assert.That(clone.MemoryTier, Is.EqualTo(CrowdMemoryTier.Tier3BandABudget128MiB));
            Assert.That(clone.InitialAgentCapacity, Is.EqualTo(settings.InitialAgentCapacity));

            var goal = CrowdGoalDescriptor
                .Create(2, new NavVec3(10f, 1f, 20f))
                .WithPriority(200)
                .WithRadius(2.5f)
                .WithDecoy(true);
            Assert.That(goal.GoalId, Is.EqualTo(2));
            Assert.That(goal.Priority, Is.EqualTo(200));
            Assert.That(goal.Radius, Is.EqualTo(2.5f));
            Assert.That(goal.IsDecoy, Is.True);

            Assert.Throws<ArgumentOutOfRangeException>(() => new CrowdGoalDescriptor(-1, NavVec3.Zero));
            Assert.Throws<ArgumentException>(() => new CrowdGoalDescriptor(0, new NavVec3(float.NaN, 0f, 0f)));

            var profile = AgentProfile.Surface(radius: 0.35f);
            var agent = CrowdAgentDescriptor
                .Create(in profile, new NavVec3(1f, 2f, 3f))
                .WithSurfaceNormal(new NavVec3(0f, 0f, 5f))
                .WithMaxSpeed(8f)
                .WithStoppingDistance(1.5f)
                .WithGoalId(2)
                .WithAvoidance(true, lowAltitudeGroundAvoidance: true)
                .WithPriority(90);

            Assert.That(agent.Mode, Is.EqualTo(LocomotionMode.Surface));
            Assert.That(agent.SurfaceNormal.Z, Is.EqualTo(1f).Within(1e-4f));
            Assert.That(agent.GoalId, Is.EqualTo(2));
            Assert.That(agent.LowAltitudeGroundAvoidance, Is.True);
            Assert.That(CrowdAgentHandle.Invalid.IsValid, Is.False);
        }

        [Test]
        public void CrowdContract_DefaultsAndStrictValidationRejectInvalidInputs()
        {
            var defaults = new CrowdWorldSettings();
            Assert.That(defaults.MaxDestructionChunksPerFrame, Is.EqualTo(4));
            Assert.That(defaults.MaxAirQueriesPerFrame, Is.EqualTo(14));
            Assert.That(defaults.AirMaxExpandedNodes, Is.EqualTo(2048));
            Assert.That(defaults.SurfaceAutoSwitchAgentThreshold, Is.EqualTo(750));
            Assert.That(defaults.SurfaceAutoSwitchRecoveryAgentThreshold, Is.EqualTo(600));

            Assert.Throws<ArgumentOutOfRangeException>(() => defaults.MaxDestructionChunksPerFrame = 0);
            Assert.Throws<ArgumentOutOfRangeException>(() => defaults.AirMaxExpandedNodes = 64);
            Assert.Throws<ArgumentOutOfRangeException>(() => defaults.VelocitySmoothing = float.NaN);
            Assert.Throws<ArgumentOutOfRangeException>(() => defaults.MemoryTier = (CrowdMemoryTier)99);
            Assert.Throws<ArgumentOutOfRangeException>(() =>
            {
                var bad = new CrowdWorldSettings
                {
                    SurfaceAutoSwitchAgentThreshold = 200,
                    SurfaceAutoSwitchRecoveryAgentThreshold = 200,
                };
                bad.Validate();
            });

            Assert.Throws<ArgumentOutOfRangeException>(() => new CrowdGoalDescriptor(0, NavVec3.Zero, radius: 0f));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new CrowdGoalDescriptor(0, NavVec3.Zero, radius: float.NaN)
            );
            CrowdGoalDescriptor uninitGoal = default;
            Assert.Throws<ArgumentException>(() => uninitGoal.WithPriority(10));

            var profile = AgentProfile.Ground(radius: 0.45f);
            var inherited = new CrowdAgentDescriptor(in profile, NavVec3.Zero);
            Assert.That(inherited.HasExplicitAvoidanceRadius, Is.False);
            Assert.That(inherited.Radius, Is.EqualTo(0.45f));

            var explicitRadius = new CrowdAgentDescriptor(in profile, NavVec3.Zero, avoidanceRadius: 0.6f);
            Assert.That(explicitRadius.HasExplicitAvoidanceRadius, Is.True);
            Assert.That(explicitRadius.Radius, Is.EqualTo(0.6f));

            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new CrowdAgentDescriptor(in profile, NavVec3.Zero, avoidanceRadius: 0f)
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new CrowdAgentDescriptor(in profile, NavVec3.Zero, maxSpeed: 0f)
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new CrowdAgentDescriptor(in profile, NavVec3.Zero, stoppingDistance: -0.1f)
            );
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                new CrowdAgentDescriptor(in profile, NavVec3.Zero, goalId: -2)
            );

            var h1 = new CrowdAgentHandle(1, 0, 1u);
            var h2 = new CrowdAgentHandle(2, 0, 1u);
            Assert.That(h1.IsValid, Is.True);
            Assert.That(h1, Is.Not.EqualTo(h2));
        }
    }
}
