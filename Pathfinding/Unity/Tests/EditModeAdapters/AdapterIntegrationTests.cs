using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using R3;
using Unity.Mathematics;
using UnityEngine;
using UnityKits.Debug;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.Debug;
using UnityKits.Pathfinding.R3;
using UnityKits.Pathfinding.VContainer;
using VContainer;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class AdapterIntegrationTests
    {
        [Test]
        public void R3Adapter_ObservesPathCompletedVolumeUpdatedAndWorldVersion()
        {
            using var world = PathfindingWorld
                .Empty(new Bounds(new Vector3(4f, 4f, 4f), new Vector3(8f, 8f, 8f)), 0.5f)
                .Build();

            var completedCount = 0;
            var updatedCount = 0;
            var versions = new List<uint>();
            using var sub1 = world.ObservePathCompleted().Subscribe(_ => completedCount++);
            using var sub2 = world.ObserveVolumeUpdated().Subscribe(_ => updatedCount++);
            using var sub3 = world.ObserveWorldVersion(replayCurrent: true).Subscribe(versions.Add);

            var air = AgentProfile.Air(radius: 0.2f, preferredWallClearance: 0f);
            world.RequestPath(new float3(1f, 2f, 2f), new float3(6f, 2f, 2f), in air);
            world.Tick();
            world.Tick();

            world.MarkRegionDirty(new Bounds(new Vector3(2f, 2f, 2f), Vector3.one));
            world.Tick();

            Assert.That(completedCount, Is.EqualTo(1));
            Assert.That(updatedCount, Is.EqualTo(1));
            Assert.That(versions.Count, Is.EqualTo(2));
            Assert.That(versions[1], Is.GreaterThan(versions[0]));
        }

        [Test]
        public void VContainerAdapter_RegistersAndResolvesPathfindingWorldAndInterface()
        {
            var builder = new ContainerBuilder();
            builder.RegisterPathfinding().ConfigureSettings(s => s.WithMaxQueriesPerFrame(16));
            using var container = builder.Build();
            var world = container.Resolve<PathfindingWorld>();
            var iface = container.Resolve<IPathfindingWorld>();

            Assert.That(world, Is.Not.Null);
            Assert.That(iface, Is.SameAs(world));
            Assert.That(world.WorldVersion, Is.GreaterThanOrEqualTo(1u));
        }

        [Test]
        public void DebugAdapter_BindsAndCapturesSnapshot()
        {
            using var world = PathfindingWorld
                .Empty(new Bounds(new Vector3(4f, 4f, 4f), new Vector3(8f, 8f, 8f)), 0.5f)
                .Build();
            var hub = new DebugHub();
            using var binding = world.BindDebug(hub, "pathfinding");

            var section = hub.CaptureSection("pathfinding");
            Assert.That(section, Is.Not.Null);
            Assert.That(section.Data.HasValue, Is.True);
            Assert.That(section.Data.Value.TryGetProperty("worldVersion", out _), Is.True);
        }

        [Test]
        public async Task PathfindingWorld_FindPathAsyncAndFluentQuery_CompletesOnTick()
        {
            using var world = PathfindingWorld
                .Empty(new Bounds(new Vector3(4f, 4f, 4f), new Vector3(8f, 8f, 8f)), 0.5f)
                .Build();

            var air = AgentProfile.Air(radius: 0.2f, preferredWallClearance: 0f);
            var queryTask = world.Query(new NavVec3(1f, 2f, 2f), new NavVec3(6f, 2f, 2f)).WithProfile(air).FindAsync();

            world.Tick();
            world.Tick();

            var result = await queryTask;
            Assert.That(result.Status, Is.EqualTo(PathStatus.Complete));
            Assert.That(result.Count, Is.GreaterThanOrEqualTo(2));

            using var cts = new CancellationTokenSource();
            var canceled = world.FindPathAsync(new float3(1f, 2f, 2f), new float3(6f, 2f, 2f), in air, cts.Token);
            cts.Cancel();
            world.Tick();
            world.Tick();
            Assert.ThrowsAsync<TaskCanceledException>(async () => await canceled);
        }
    }
}
