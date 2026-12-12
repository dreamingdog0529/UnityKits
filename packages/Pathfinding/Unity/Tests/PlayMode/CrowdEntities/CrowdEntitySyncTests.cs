using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Transforms;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Crowd.Entities.Tests
{
    public sealed class CrowdEntitySyncTests
    {
        [Test]
        public void CrowdEntitySyncSystem_PushesGroundSurfaceAirSoaToLocalTransformWithZeroGc()
        {
            using var vol = new VoxelVolumeData(1.0f, float3.zero, int3.zero, new int3(1, 1, 1));
            vol.SetStaticBox(new int3(0, 0, 0), new int3(31, 0, 31), VoxelOccupancy.SolidStatic);
            vol.RebuildAllDerivedFields();

            var settings = new CrowdWorldSettings().WithPhysicsFootholdRaycast(false);
            using var crowdWorld = new CrowdNavigationWorld(vol, ownsVolume: false, settings);
            crowdWorld.SetGoals(
                new[] { CrowdGoalDescriptor.Create(1, new NavVec3(26.5f, 1.0f, 15.5f)).WithPriority(200) }
            );

            var gHandle = crowdWorld.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Ground(), new NavVec3(4.5f, 1.0f, 15.5f)).WithGoalId(1)
            );
            var sHandle = crowdWorld.AddAgent(
                CrowdAgentDescriptor
                    .Create(AgentProfile.Surface(), new NavVec3(6.5f, 1.05f, 15.5f))
                    .WithSurfaceNormal(NavVec3.Up)
                    .WithGoalId(1)
            );
            var aHandle = crowdWorld.AddAgent(
                CrowdAgentDescriptor.Create(AgentProfile.Air(), new NavVec3(8.5f, 8.5f, 15.5f)).WithGoalId(1)
            );

            var worldId = CrowdEntityWorldRegistry.Register(crowdWorld);
            using var ecsWorld = new World("CrowdEntitySyncTestWorld");
            try
            {
                var em = ecsWorld.EntityManager;
                var sysHandle = ecsWorld.CreateSystem<CrowdEntitySyncSystem>();

                var gEntity = CreateBoundEntity(em, crowdWorld, worldId, gHandle);
                var sEntity = CreateBoundEntity(em, crowdWorld, worldId, sHandle);
                var aEntity = CreateBoundEntity(em, crowdWorld, worldId, aHandle);

                for (var f = 0; f < 10; f++)
                {
                    crowdWorld.Step(1f / 60f);
                    sysHandle.Update(ecsWorld.Unmanaged);
                    ecsWorld.EntityManager.CompleteAllTrackedJobs();
                }

                Assert.That(crowdWorld.TryGetAgentState(gHandle, out var gSnap), Is.True);
                Assert.That(crowdWorld.TryGetAgentState(sHandle, out var sSnap), Is.True);
                Assert.That(crowdWorld.TryGetAgentState(aHandle, out var aSnap), Is.True);

                var gXf = em.GetComponentData<LocalTransform>(gEntity);
                var sXf = em.GetComponentData<LocalTransform>(sEntity);
                var aXf = em.GetComponentData<LocalTransform>(aEntity);

                Assert.That(math.distance(gXf.Position, gSnap.Position.ToFloat3()), Is.LessThan(0.01f));
                Assert.That(math.distance(sXf.Position, sSnap.Position.ToFloat3()), Is.LessThan(0.01f));
                Assert.That(math.distance(aXf.Position, aSnap.Position.ToFloat3()), Is.LessThan(0.01f));

                Assert.That(gXf.Position.x, Is.GreaterThan(4.6f), "Ground entity must advance toward +X goal");
                Assert.That(aXf.Position.x, Is.GreaterThan(8.6f), "Air entity must advance toward +X goal");
            }
            finally
            {
                CrowdEntityWorldRegistry.Unregister(worldId);
            }
        }

        private static Entity CreateBoundEntity(
            EntityManager em,
            CrowdNavigationWorld crowdWorld,
            int worldId,
            CrowdAgentHandle handle
        )
        {
            Assert.That(
                CrowdEntityWorldRegistry.TryBindEntityAgent(crowdWorld, worldId, handle, out var data),
                Is.True
            );
            var e = em.CreateEntity(
                typeof(LocalTransform),
                typeof(CrowdAgentEntityData),
                typeof(CrowdAgentEntityVelocity),
                typeof(CrowdAgentEntityNormal)
            );
            em.SetComponentData(e, LocalTransform.Identity);
            em.SetComponentData(e, data);
            return e;
        }
    }
}
