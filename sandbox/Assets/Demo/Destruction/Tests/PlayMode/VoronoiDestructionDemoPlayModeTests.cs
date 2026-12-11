using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Rendering;
using Unity.Transforms;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityKits.Destruction;
using UnityKits.Sandbox.DemoCommon;
using UnityKits.Sandbox.DestructionDemo;
#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace UnityKits.Sandbox.DestructionDemo.Tests.PlayMode
{
    public sealed class VoronoiDestructionDemoPlayModeTests
    {
        private const string DemoScenePath = DemoSceneCatalog.VoronoiDestructionScenePath;
        private const int MaxWaitFramesAfterBlast = 90;
        private const float MinimumFallDisplacement = 0.05f;
        private const float BoundsTolerance = 0.05f;
        private const float RotationDotThreshold = 0.9999f;
        private const float SubThresholdStrain = 5f;
        private const float AccumulatedHitStrain = 10f;
        private const float AccumulatedHitRadius = 2.0f;
        private const float AccumulatedHitImpulse = 8f;
        private const float InvalidInputStrain = 100f;
        private const float MethodBlastRadius = 2.2f;
        private const float MethodBlastStrain = 45f;
        private const float MethodBlastImpulse = 10f;
        private static readonly float3 _upperBlastTarget = new float3(0f, 3.0f, 0f);
        private static readonly float3 _outsideBlastTarget = new float3(15f, 0f, 15f);

        [UnityTest]
        public IEnumerator DemoScene_IntactSwap_DetachesDropsFragmentsAndResetsToIntact()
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

            var world = World.DefaultGameObjectInjectionWorld;
            Assert.That(world, Is.Not.Null);
            var entityManager = world.EntityManager;

            Assert.That(demo.IsIntact, Is.True, "Demo must start in intact state.");
            Assert.That(demo.IntactModelRoot, Is.Not.Null);
            Assert.That(demo.IntactModelRoot.activeSelf, Is.True, "Intact model must be visible at start.");
            Assert.That(demo.IntactProxyEntity, Is.Not.EqualTo(Entity.Null));
            Assert.That(entityManager.Exists(demo.IntactProxyEntity), Is.True);
            Assert.That(demo.ClusterEntity, Is.EqualTo(Entity.Null), "Fractured cluster must not exist while intact.");
            Assert.That(demo.ActiveClusterCount, Is.EqualTo(0));
            Assert.That(demo.ActiveChunkCount, Is.EqualTo(0));
            Assert.That(demo.SpawnedChunkEntities.Count, Is.EqualTo(0));

            var intactBounds = ComputeCombinedWorldBounds(demo.IntactModelRoot);
            Assert.That(demo.FractureAsset, Is.Not.Null);
            Assert.That(
                Vector3.Distance(intactBounds.center, demo.FractureAsset.SourceBoundsCenter),
                Is.LessThanOrEqualTo(BoundsTolerance),
                "Intact model center must match baked Voronoi bounds center."
            );
            Assert.That(
                Vector3.Distance(intactBounds.size, demo.FractureAsset.SourceBoundsSize),
                Is.LessThanOrEqualTo(BoundsTolerance),
                "Intact model size must match baked Voronoi bounds size."
            );
            AssertIntactRenderSettingsMatchFragments(demo.IntactModelRoot, demo.FractureAsset.ExteriorMaterial);

            demo.SpawnSphereRequest(_outsideBlastTarget);
            demo.SpawnSphereRequest(
                _upperBlastTarget,
                AccumulatedHitRadius,
                InvalidInputStrain,
                AccumulatedHitImpulse,
                float.NaN
            );
            demo.SpawnSphereRequest(
                new float3(float.NaN, 1f, 0f),
                AccumulatedHitRadius,
                InvalidInputStrain,
                AccumulatedHitImpulse
            );
            yield return new WaitForFixedUpdate();
            demo.UpdateStats();
            Assert.That(demo.IsIntact, Is.True, "Outside or non-finite blast must not swap intact building.");
            Assert.That(demo.ClusterEntity, Is.EqualTo(Entity.Null));

            demo.SpawnSphereRequest(_upperBlastTarget, AccumulatedHitRadius, SubThresholdStrain, AccumulatedHitImpulse);
            yield return new WaitForFixedUpdate();
            demo.UpdateStats();
            Assert.That(demo.IsIntact, Is.True, "Sub-threshold damage must keep building intact.");
            Assert.That(demo.ClusterEntity, Is.EqualTo(Entity.Null));

            demo.SpawnSphereRequest(_upperBlastTarget);

            Assert.That(demo.IsIntact, Is.False, "Threshold-exceeding damage must swap to fractured cluster.");
            Assert.That(demo.IntactModelRoot.activeSelf, Is.False, "Intact model must be hidden after swap.");
            Assert.That(demo.IntactProxyEntity, Is.EqualTo(Entity.Null));
            Assert.That(demo.ClusterEntity, Is.Not.EqualTo(Entity.Null));

            var clusterTransform = entityManager.GetComponentData<LocalTransform>(demo.ClusterEntity);
            Assert.That(
                math.distance(clusterTransform.Position, (float3)demo.transform.position),
                Is.LessThanOrEqualTo(BoundsTolerance)
            );
            Assert.That(
                math.abs(math.dot(clusterTransform.Rotation.value, ((quaternion)demo.transform.rotation).value)),
                Is.GreaterThan(RotationDotThreshold)
            );

            var initialChunkCount = demo.ActiveChunkCount;
            Assert.That(initialChunkCount, Is.GreaterThanOrEqualTo(FracturedMeshAsset.MinPieceCount));
            Assert.That(demo.ActiveClusterCount, Is.EqualTo(1));
            Assert.That(demo.SubClusterCount, Is.EqualTo(0));

            var initialPositions = new Dictionary<Entity, float3>(demo.SpawnedChunkEntities.Count);
            for (var i = 0; i < demo.SpawnedChunkEntities.Count; i++)
            {
                var chunkEntity = demo.SpawnedChunkEntities[i];
                Assert.That(entityManager.Exists(chunkEntity), Is.True);
                Assert.That(entityManager.HasComponent<MaterialMeshInfo>(chunkEntity), Is.True);
                Assert.That(entityManager.HasComponent<LocalToWorld>(chunkEntity), Is.True);
                initialPositions[chunkEntity] = entityManager.GetComponentData<LocalToWorld>(chunkEntity).Position;
            }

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

            Assert.That(detachedObserved, Is.True, "Trigger blast must detach at least one Voronoi fragment.");
            Assert.That(fallObserved, Is.True, "Detached fragments must fall under gravity.");
            Assert.That(
                demo.DetachedChunkCount,
                Is.LessThan(initialChunkCount),
                "Bottom anchor fragments should remain attached after upper blast."
            );

            demo.SpawnCenterBlast();
            yield return new WaitForFixedUpdate();

            demo.ResetToIntact();
            yield return new WaitForFixedUpdate();
            demo.UpdateStats();

            Assert.That(demo.IsIntact, Is.True, "Reset must restore intact state.");
            Assert.That(demo.IntactModelRoot.activeSelf, Is.True, "Reset must show intact model.");
            Assert.That(demo.IntactProxyEntity, Is.Not.EqualTo(Entity.Null));
            Assert.That(entityManager.Exists(demo.IntactProxyEntity), Is.True);
            Assert.That(demo.ClusterEntity, Is.EqualTo(Entity.Null));
            Assert.That(demo.ActiveClusterCount, Is.EqualTo(0));
            Assert.That(demo.SubClusterCount, Is.EqualTo(0));
            Assert.That(demo.ActiveChunkCount, Is.EqualTo(0));
            Assert.That(demo.DetachedChunkCount, Is.EqualTo(0));

            var cumulativeTarget = FindHighestNonAnchorChunkWorldPosition(demo);
            demo.SpawnSphereRequest(
                cumulativeTarget,
                AccumulatedHitRadius,
                AccumulatedHitStrain,
                AccumulatedHitImpulse
            );
            yield return new WaitForFixedUpdate();
            Assert.That(demo.IsIntact, Is.True, "Pre-reset sub-threshold hit must keep building intact.");

            demo.ResetToIntact();
            demo.ResetToIntact();
            yield return new WaitForFixedUpdate();
            Assert.That(demo.IsIntact, Is.True, "Repeated intact reset must keep building intact.");

            demo.SpawnSphereRequest(
                cumulativeTarget,
                AccumulatedHitRadius,
                AccumulatedHitStrain,
                AccumulatedHitImpulse
            );
            yield return new WaitForFixedUpdate();
            Assert.That(demo.IsIntact, Is.True, "First sub-threshold hit after reset must keep building intact.");

            demo.SpawnSphereRequest(
                cumulativeTarget,
                AccumulatedHitRadius,
                AccumulatedHitStrain,
                AccumulatedHitImpulse
            );
            Assert.That(demo.IsIntact, Is.False, "Second hit exceeding cumulative threshold must trigger swap.");

            var cumulativeDetached = false;
            for (var frame = 0; frame < MaxWaitFramesAfterBlast; frame++)
            {
                yield return new WaitForFixedUpdate();
                demo.UpdateStats();
                if (demo.DetachedChunkCount > 0)
                {
                    cumulativeDetached = true;
                    break;
                }
            }

            Assert.That(cumulativeDetached, Is.True, "Cumulative strain transfer must detach fragments after swap.");
            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator DemoScene_AllSixFractureMethods_SwitchSwapDetachFallAndResetCleanly()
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
            Assert.That(demo, Is.Not.Null);
            Assert.That(demo.FractureAssets.Count, Is.EqualTo(6), "Demo scene must contain all 6 fracture methods.");

            var world = World.DefaultGameObjectInjectionWorld;
            Assert.That(world, Is.Not.Null);
            var entityManager = world.EntityManager;

            FractureMethodKind[] expectedMethods =
            {
                FractureMethodKind.Voronoi,
                FractureMethodKind.PlaneSlicing,
                FractureMethodKind.Radial,
                FractureMethodKind.BrickGrid,
                FractureMethodKind.Splinter,
                FractureMethodKind.NoiseCutter,
            };

            for (var m = 0; m < expectedMethods.Length; m++)
            {
                var method = expectedMethods[m];
                Assert.That(demo.SelectFractureMethod(method), Is.True, $"Failed to select method {method}.");
                yield return new WaitForFixedUpdate();
                demo.UpdateStats();

                Assert.That(demo.FractureAsset, Is.Not.Null, $"{method} asset must not be null.");
                Assert.That(demo.FractureAsset.FractureMethod, Is.EqualTo(method));
                Assert.That(demo.IsIntact, Is.True, $"{method} must start intact after switching.");
                Assert.That(demo.IntactModelRoot.activeSelf, Is.True, $"{method} intact model must be visible.");
                Assert.That(demo.ClusterEntity, Is.EqualTo(Entity.Null));

                var blastTarget = FindHighestNonAnchorChunkWorldPosition(demo);
                demo.SpawnSphereRequest(
                    blastTarget,
                    radius: MethodBlastRadius,
                    strainAmount: MethodBlastStrain,
                    impulseStrength: MethodBlastImpulse
                );

                Assert.That(demo.IsIntact, Is.False, $"{method} must swap to fractured cluster on damage.");
                Assert.That(demo.ClusterEntity, Is.Not.EqualTo(Entity.Null));
                Assert.That(demo.ActiveChunkCount, Is.GreaterThanOrEqualTo(FracturedMeshAsset.MinPieceCount));

                var initialPositions = new Dictionary<Entity, float3>(demo.SpawnedChunkEntities.Count);
                for (var i = 0; i < demo.SpawnedChunkEntities.Count; i++)
                {
                    var chunkEntity = demo.SpawnedChunkEntities[i];
                    initialPositions[chunkEntity] = entityManager.GetComponentData<LocalToWorld>(chunkEntity).Position;
                }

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
                            if (
                                math.distance(currentPos, startPos) >= MinimumFallDisplacement
                                && currentPos.y < startPos.y
                            )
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

                Assert.That(detachedObserved, Is.True, $"{method} must detach at least one fragment.");
                Assert.That(fallObserved, Is.True, $"{method} detached fragments must fall under gravity.");

                demo.ResetToIntact();
                yield return new WaitForFixedUpdate();
                demo.UpdateStats();
                Assert.That(demo.IsIntact, Is.True, $"{method} must reset back to intact.");
            }

            LogAssert.NoUnexpectedReceived();
        }

        [UnityTest]
        public IEnumerator DemoScene_BlastCenterResetBlastCenter_RebuildsRenderMeshArrayWithoutErrors()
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
            Assert.That(demo, Is.Not.Null);

            var world = World.DefaultGameObjectInjectionWorld;
            Assert.That(world, Is.Not.Null);
            var entityManager = world.EntityManager;

            for (var cycle = 0; cycle < 2; cycle++)
            {
                demo.SpawnCenterBlast();
                Assert.That(demo.IsIntact, Is.False, $"Cycle {cycle}: BlastCenter must swap to fractured cluster.");
                Assert.That(demo.SpawnedChunkEntities.Count, Is.GreaterThan(0));

                yield return null;
                yield return new WaitForFixedUpdate();
                yield return null;

                var checkedChunk = demo.SpawnedChunkEntities[0];
                Assert.That(entityManager.Exists(checkedChunk), Is.True);
                var renderMeshArray = entityManager.GetSharedComponent<RenderMeshArray>(checkedChunk);
                var materialMeshInfo = entityManager.GetComponentData<MaterialMeshInfo>(checkedChunk);
                var materials = renderMeshArray.GetMaterials(materialMeshInfo);
                Assert.That(materials, Is.Not.Null, $"Cycle {cycle}: RenderMeshArray.GetMaterials must not fail.");
                Assert.That(materials.Count, Is.GreaterThan(0));
                Assert.That(materials[0], Is.Not.Null);

                demo.ResetToIntact();
                yield return null;
                yield return new WaitForFixedUpdate();
                yield return new WaitForFixedUpdate();
                yield return null;
                demo.UpdateStats();

                Assert.That(demo.IsIntact, Is.True, $"Cycle {cycle}: Reset must restore intact state.");
                Assert.That(demo.ActiveChunkCount, Is.EqualTo(0));
            }

            LogAssert.NoUnexpectedReceived();
        }

        private static Bounds ComputeCombinedWorldBounds(GameObject root)
        {
            var renderers = root.GetComponentsInChildren<MeshRenderer>(includeInactive: false);
            Assert.That(renderers.Length, Is.GreaterThan(0), "Intact model must contain at least one MeshRenderer.");

            var combined = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++)
            {
                combined.Encapsulate(renderers[i].bounds);
            }

            return combined;
        }

        private static void AssertIntactRenderSettingsMatchFragments(GameObject root, Material expectedMaterial)
        {
            var renderers = root.GetComponentsInChildren<MeshRenderer>(includeInactive: false);
            Assert.That(renderers.Length, Is.GreaterThan(0));
            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                Assert.That(renderer.shadowCastingMode, Is.EqualTo(ShadowCastingMode.On));
                Assert.That(renderer.receiveShadows, Is.True);
                for (var m = 0; m < renderer.sharedMaterials.Length; m++)
                {
                    Assert.That(renderer.sharedMaterials[m], Is.EqualTo(expectedMaterial));
                }
            }
        }

        private static float3 FindHighestNonAnchorChunkWorldPosition(VoronoiBuildingDestructionDemo demo)
        {
            var chunks = demo.FractureAsset.Chunks;
            var bestY = float.MinValue;
            var bestLocal = (float3)demo.FractureAsset.SourceBoundsCenter;
            for (var i = 0; i < chunks.Count; i++)
            {
                if (chunks[i].Mesh == null || chunks[i].IsAnchor)
                {
                    continue;
                }

                if (chunks[i].LocalPosition.y > bestY)
                {
                    bestY = chunks[i].LocalPosition.y;
                    bestLocal = chunks[i].LocalPosition;
                }
            }

            var buildingTransform = LocalTransform.FromPositionRotation(
                (float3)demo.transform.position,
                (quaternion)demo.transform.rotation
            );
            return buildingTransform.TransformPoint(bestLocal);
        }
    }
}
