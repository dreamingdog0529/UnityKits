using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Rendering;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace UnityKits.Destruction.Sandbox.Tests.PlayMode
{
    public sealed class VoronoiDestructionDemoPlayModeTests
    {
        private const string DemoScenePath = "Assets/Demo/VoronoiDestructionDemoScene.unity";
        private const int MaxWaitFramesAfterBlast = 90;
        private const float MinimumFallDisplacement = 0.05f;
        private static readonly float3 _upperBlastTarget = new float3(0f, 3.0f, 0f);

        [UnityTest]
        public IEnumerator DemoScene_Blast_DetachesDropsFragmentsAndResetsCleanly()
        {
#if UNITY_EDITOR
            var loadOp = EditorSceneManager.LoadSceneAsyncInPlayMode(
                DemoScenePath,
                new LoadSceneParameters(LoadSceneMode.Single)
            );
            Assert.That(loadOp, Is.Not.Null, $"Failed to start loading '{DemoScenePath}'.");
            while (!loadOp.isDone)
            {
                yield return null;
            }
#else
            Assert.Ignore("PlayMode scene load test requires Unity Editor.");
            yield break;
#endif

            yield return null;
            yield return new WaitForFixedUpdate();

            var demo = Object.FindAnyObjectByType<VoronoiBuildingDestructionDemo>();
            Assert.That(demo, Is.Not.Null, "VoronoiBuildingDestructionDemo component must exist in demo scene.");
            Assert.That(demo.ClusterEntity, Is.Not.EqualTo(Entity.Null), "Cluster entity must be created.");

            var initialChunkCount = demo.ActiveChunkCount;
            Assert.That(initialChunkCount, Is.GreaterThanOrEqualTo(VoronoiFractureAsset.MinCellCount));
            Assert.That(demo.ActiveClusterCount, Is.EqualTo(1));
            Assert.That(demo.SubClusterCount, Is.EqualTo(0));
            Assert.That(demo.DetachedChunkCount, Is.EqualTo(0), "All fragments must start attached.");

            var world = World.DefaultGameObjectInjectionWorld;
            Assert.That(world, Is.Not.Null);
            var entityManager = world.EntityManager;

            var initialPositions = new Dictionary<Entity, float3>(demo.SpawnedChunkEntities.Count);
            for (var i = 0; i < demo.SpawnedChunkEntities.Count; i++)
            {
                var chunkEntity = demo.SpawnedChunkEntities[i];
                Assert.That(entityManager.Exists(chunkEntity), Is.True);
                Assert.That(entityManager.HasComponent<MaterialMeshInfo>(chunkEntity), Is.True);
                Assert.That(entityManager.HasComponent<LocalToWorld>(chunkEntity), Is.True);
                initialPositions[chunkEntity] = entityManager.GetComponentData<LocalToWorld>(chunkEntity).Position;
            }

            // 上部への球形破壊リクエストで局所破壊し、底面アンカーが残存しつつ上部破片が分離落下することを検証
            demo.SpawnSphereRequest(_upperBlastTarget);

            var detachedObserved = false;
            var fallObserved = false;
            for (var frame = 0; frame < MaxWaitFramesAfterBlast; frame++)
            {
                yield return new WaitForFixedUpdate();
                demo.UpdateStats();

                if (demo.DetachedChunkCount > 0)
                {
                    detachedObserved = true;
                }

                if (detachedObserved)
                {
                    for (var i = 0; i < demo.SpawnedChunkEntities.Count; i++)
                    {
                        var chunkEntity = demo.SpawnedChunkEntities[i];
                        if (
                            !entityManager.Exists(chunkEntity)
                            || !initialPositions.TryGetValue(chunkEntity, out var startPos)
                        )
                        {
                            continue;
                        }

                        var currentPos = entityManager.GetComponentData<LocalToWorld>(chunkEntity).Position;
                        if (math.distance(currentPos, startPos) >= MinimumFallDisplacement && currentPos.y < startPos.y)
                        {
                            fallObserved = true;
                            break;
                        }
                    }

                    if (fallObserved)
                    {
                        break;
                    }
                }
            }

            Assert.That(detachedObserved, Is.True, "Blast must detach at least one Voronoi fragment.");
            Assert.That(fallObserved, Is.True, "Detached fragments must fall under gravity.");
            Assert.That(
                demo.DetachedChunkCount,
                Is.LessThan(initialChunkCount),
                "Bottom anchor fragments should remain attached after upper blast."
            );

            // 中央爆破とリセットで初期状態へ完全復旧することを検証
            demo.SpawnCenterBlast();
            yield return new WaitForFixedUpdate();

            demo.RebuildCluster();
            yield return new WaitForFixedUpdate();
            demo.UpdateStats();

            Assert.That(demo.ActiveClusterCount, Is.EqualTo(1));
            Assert.That(demo.SubClusterCount, Is.EqualTo(0));
            Assert.That(demo.ActiveChunkCount, Is.EqualTo(initialChunkCount));
            Assert.That(demo.DetachedChunkCount, Is.EqualTo(0), "Reset must restore all fragments to attached state.");
            LogAssert.NoUnexpectedReceived();
        }
    }
}
