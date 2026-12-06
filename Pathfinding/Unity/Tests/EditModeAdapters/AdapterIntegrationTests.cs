using NUnit.Framework;
using R3;
using Unity.Mathematics;
using UnityEngine;
using UnityKits.Debug;
using UnityKits.Pathfinding.Debug;
using UnityKits.Pathfinding.R3;
using UnityKits.Pathfinding.VContainer;
using VContainer;

namespace UnityKits.Pathfinding.Tests
{
    public sealed class AdapterIntegrationTests
    {
        [Test]
        public void R3Adapter_ObservesPathCompletedAndVolumeUpdated()
        {
            using var world = new PathfindingWorld(new Bounds(new Vector3(4f, 4f, 4f), new Vector3(8f, 8f, 8f)), 0.5f);

            var completedCount = 0;
            var updatedCount = 0;
            using var sub1 = world.ObservePathCompleted().Subscribe(_ => completedCount++);
            using var sub2 = world.ObserveVolumeUpdated().Subscribe(_ => updatedCount++);

            var air = AgentProfile.CreateAir(radius: 0.2f, preferredWallClearance: 0f);
            world.RequestPath(new float3(1f, 2f, 2f), new float3(6f, 2f, 2f), in air);
            world.Tick();
            world.Tick();

            world.MarkRegionDirty(new Bounds(new Vector3(2f, 2f, 2f), Vector3.one));
            world.Tick();

            Assert.That(completedCount, Is.EqualTo(1));
            Assert.That(updatedCount, Is.EqualTo(1));
        }

        [Test]
        public void VContainerAdapter_RegistersAndResolvesPathfindingWorld()
        {
            var builder = new ContainerBuilder();
            builder.RegisterPathfindingWorld(null);
            using var container = builder.Build();
            var world = container.Resolve<PathfindingWorld>();
            Assert.That(world, Is.Not.Null);
            Assert.That(world.WorldVersion, Is.GreaterThanOrEqualTo(1u));
        }

        [Test]
        public void DebugAdapter_BindsAndCapturesSnapshot()
        {
            using var world = new PathfindingWorld(new Bounds(new Vector3(4f, 4f, 4f), new Vector3(8f, 8f, 8f)), 0.5f);
            var hub = new DebugHub();
            using var binding = world.BindDebug(hub, "pathfinding");

            var section = hub.CaptureSection("pathfinding");
            Assert.That(section, Is.Not.Null);
            Assert.That(section.Data.HasValue, Is.True);
            Assert.That(section.Data.Value.TryGetProperty("worldVersion", out _), Is.True);
        }
    }
}
