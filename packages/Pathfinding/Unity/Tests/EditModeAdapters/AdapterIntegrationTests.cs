using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using R3;
using Unity.Mathematics;
using UnityEngine;
using UnityKits.Debug.Signals;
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
        public void VContainerAdapter_RegisterPathfindingHost_ResolvesInterfaceAndValidatesNulls()
        {
            var hostObj = new GameObject("VContainerTestHost");
            try
            {
                var host = hostObj.AddComponent<PathfindingHost>();
                var builder = new ContainerBuilder();
                builder.RegisterPathfindingHost(host);

                using var container = builder.Build();
                var resolvedHost = container.Resolve<PathfindingHost>();
                var resolvedWorld = container.Resolve<PathfindingWorld>();
                var resolvedInterface = container.Resolve<IPathfindingWorld>();

                Assert.That(resolvedHost, Is.SameAs(host));
                Assert.That(resolvedWorld, Is.SameAs(host.World));
                Assert.That(resolvedInterface, Is.SameAs(host.World));

                Assert.Throws<ArgumentNullException>(() => PathfindingVContainerExtensions.RegisterPathfinding(null));
                Assert.Throws<ArgumentNullException>(() =>
                    PathfindingVContainerExtensions.RegisterPathfindingHost(null, host)
                );
                Assert.Throws<ArgumentNullException>(() => new ContainerBuilder().RegisterPathfindingHost(null));
                Assert.Throws<ArgumentNullException>(() =>
                    PathfindingVContainerExtensions.InjectPathfindingHost(null, host)
                );
                Assert.Throws<ArgumentNullException>(() => container.InjectPathfindingHost(null));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(hostObj);
            }
        }

        [Test]
        public void DebugAdapter_BindsCapturesAllFieldsUnregistersAndHandlesDisposedAndInvalidArgs()
        {
            using var hub = SignalHost.Create().Build();
            using var world = PathfindingWorld
                .Empty(new Bounds(new Vector3(4f, 4f, 4f), new Vector3(8f, 8f, 8f)), 0.5f)
                .Build();

            Assert.Throws<ArgumentNullException>(() => ((IPathfindingWorld)null).BindDebug(hub, "pathfinding"));
            Assert.Throws<ArgumentNullException>(() => world.BindDebug(null, "pathfinding"));
            Assert.Throws<ArgumentException>(() => world.BindDebug(hub, string.Empty));
            Assert.Throws<ArgumentException>(() => world.BindDebug(hub, "   "));

            var air = AgentProfile.Air(radius: 0.2f, preferredWallClearance: 0f);
            world.RequestPath(new float3(1f, 2f, 2f), new float3(6f, 2f, 2f), in air);
            world.MarkRegionDirty(new Bounds(new Vector3(2f, 2f, 2f), Vector3.one));
            world.Avoidance.AddAgent(
                new AvoidanceAgentDescriptor(
                    new NavVec3(1f, 0f, 1f),
                    NavVec3.Zero,
                    NavVec3.Zero,
                    radius: 0.4f,
                    height: 1.8f,
                    maxSpeed: 3f,
                    timeHorizon: 1.2f,
                    neighborDistance: 3.5f,
                    maxNeighbors: 8
                )
            );

            var binding = world.BindDebug(hub, "pathfinding");
            try
            {
                hub.TryGetSection("pathfinding", out var section);
                Assert.That(section, Is.Not.Null);
                Assert.That(section.Data.HasValue, Is.True);

                var data = section.Data.Value;
                Assert.That(data.TryGetProperty("worldVersion", out var worldVersionProp), Is.True);
                Assert.That(worldVersionProp.GetUInt32(), Is.EqualTo(world.WorldVersion));

                Assert.That(data.TryGetProperty("pendingRequestCount", out var pendingProp), Is.True);
                Assert.That(pendingProp.GetInt32(), Is.EqualTo(world.PendingRequestCount));
                Assert.That(pendingProp.GetInt32(), Is.EqualTo(1));

                Assert.That(data.TryGetProperty("activeChunkCount", out var activeChunkProp), Is.True);
                Assert.That(activeChunkProp.GetInt32(), Is.EqualTo(world.ActiveChunkCount));

                Assert.That(data.TryGetProperty("allocatedDynamicChunkCount", out var allocDynProp), Is.True);
                Assert.That(allocDynProp.GetInt32(), Is.EqualTo(world.AllocatedDynamicChunkCount));

                Assert.That(data.TryGetProperty("dirtyChunkCount", out var dirtyChunkProp), Is.True);
                Assert.That(dirtyChunkProp.GetInt32(), Is.EqualTo(world.DirtyChunkCount));
                Assert.That(dirtyChunkProp.GetInt32(), Is.GreaterThanOrEqualTo(1));

                Assert.That(data.TryGetProperty("avoidanceAgentCount", out var avoidanceProp), Is.True);
                Assert.That(avoidanceProp.GetInt32(), Is.EqualTo(world.Avoidance.ActiveAgentCount));
                Assert.That(avoidanceProp.GetInt32(), Is.EqualTo(1));
            }
            finally
            {
                binding.Dispose();
            }

            Assert.That(
                hub.TryGetSection("pathfinding", out var unregisteredSection),
                Is.False,
                "Section should be unregistered after binding.Dispose()"
            );
            Assert.That(unregisteredSection, Is.Null);

            var disposedWorld = PathfindingWorld
                .Empty(new Bounds(new Vector3(4f, 4f, 4f), new Vector3(8f, 8f, 8f)), 0.5f)
                .Build();
            using var disposedBinding = disposedWorld.BindDebug(hub, "pathfinding-disposed");
            disposedWorld.Dispose();

            hub.TryGetSection("pathfinding-disposed", out var disposedSection);
            Assert.That(disposedSection, Is.Not.Null);
            Assert.That(disposedSection.Data.HasValue, Is.True);
            Assert.That(disposedSection.Data.Value.TryGetProperty("disposed", out var disposedProp), Is.True);
            Assert.That(disposedProp.ValueKind, Is.EqualTo(JsonValueKind.True));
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
