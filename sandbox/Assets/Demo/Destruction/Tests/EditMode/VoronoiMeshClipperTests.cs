using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Physics;
using UnityEditor;
using UnityEngine;
using UnityKits.Destruction;
using UnityKits.Sandbox.DestructionDemo.Editor;

namespace UnityKits.Sandbox.DestructionDemo.Tests.EditMode
{
    public sealed class VoronoiMeshClipperTests
    {
        private const int InitialUvCapacity = 256;
        private const int MinTriangleVertexCount = 3;
        private const float CapUvToleranceSq = 1e-5f;

        [Test]
        public void BakedBuildingAAsset_ExistsAndBuildsValidConvexColliders()
        {
            var asset = AssetDatabase.LoadAssetAtPath<FracturedMeshAsset>(VoronoiFractureGenerator.DefaultAssetPath);
            Assert.That(asset, Is.Not.Null, "Pre-baked VoronoiBuildingA.asset must exist.");
            Assert.That(asset.SourceModel, Is.Not.Null);
            Assert.That(asset.ExteriorMaterial, Is.Not.Null);
            Assert.That(asset.ExteriorMaterial.enableInstancing, Is.True);
            Assert.That(asset.Chunks.Count, Is.GreaterThanOrEqualTo(FracturedMeshAsset.MinPieceCount));

            var anchorCount = 0;
            var physicsMaterial = DestructibleGraphBuilder.CreateCollisionEventMaterial();
            var uvs = new List<Vector2>(InitialUvCapacity);
            for (var i = 0; i < asset.Chunks.Count; i++)
            {
                var chunk = asset.Chunks[i];
                Assert.That(chunk.Mesh, Is.Not.Null, $"Chunk {i} mesh must not be null.");
                Assert.That(chunk.Mesh.vertexCount, Is.GreaterThanOrEqualTo(MinTriangleVertexCount));
                uvs.Clear();
                chunk.Mesh.GetUVs(0, uvs);
                var hasCapVertex = false;
                for (var u = 0; u < uvs.Count; u++)
                {
                    if ((uvs[u] - asset.InteriorCapUv).sqrMagnitude < CapUvToleranceSq)
                    {
                        hasCapVertex = true;
                        break;
                    }
                }

                Assert.That(hasCapVertex, Is.True, $"Chunk {i} must contain interior cap faces.");
                Assert.That(chunk.Mass, Is.GreaterThanOrEqualTo(DestructionConstants.MinMass));
                Assert.That(chunk.ColliderVertices, Is.Not.Null, $"Chunk {i} collider vertices must not be null.");
                Assert.That(
                    chunk.ColliderVertices.Length,
                    Is.GreaterThanOrEqualTo(DestructionConstants.MinConvexHullVertexCount),
                    $"Chunk {i} must have enough vertices for convex hull."
                );

                if (chunk.IsAnchor)
                {
                    anchorCount++;
                }

                var verts = new NativeArray<float3>(chunk.ColliderVertices.Length, Allocator.Temp);
                try
                {
                    for (var v = 0; v < chunk.ColliderVertices.Length; v++)
                    {
                        verts[v] = chunk.ColliderVertices[v];
                    }

                    var collider = DestructibleGraphBuilder.CreateChunkConvexCollider(
                        verts,
                        CollisionFilter.Default,
                        physicsMaterial
                    );
                    Assert.That(collider.IsCreated, Is.True, $"Chunk {i} convex collider must be created.");
                    collider.Dispose();
                }
                finally
                {
                    verts.Dispose();
                }
            }

            Assert.That(anchorCount, Is.GreaterThan(0), "At least one bottom anchor chunk is required.");
        }

        [Test]
        public void AllSixBakedBuildingAAssets_ExistHaveValidConvexCollidersAndExpectedConvexityFlags()
        {
            var physicsMaterial = DestructibleGraphBuilder.CreateCollisionEventMaterial();
            var uvs = new List<Vector2>(InitialUvCapacity);

            for (var m = 0; m < VoronoiFractureGenerator.AllDemoMethods.Length; m++)
            {
                var method = VoronoiFractureGenerator.AllDemoMethods[m];
                var assetPath = VoronoiFractureGenerator.GetDefaultAssetPath(method);
                var asset = AssetDatabase.LoadAssetAtPath<FracturedMeshAsset>(assetPath);
                Assert.That(asset, Is.Not.Null, $"Pre-baked asset for {method} must exist at '{assetPath}'.");
                Assert.That(asset.FractureMethod, Is.EqualTo(method));
                Assert.That(asset.SourceModel, Is.Not.Null);
                Assert.That(asset.ExteriorMaterial, Is.Not.Null);
                Assert.That(asset.Chunks.Count, Is.GreaterThanOrEqualTo(FracturedMeshAsset.MinPieceCount));

                var anchorCount = 0;
                var expectNonConvex = method == FractureMethodKind.NoiseCutter;
                for (var i = 0; i < asset.Chunks.Count; i++)
                {
                    var chunk = asset.Chunks[i];
                    Assert.That(chunk.Mesh, Is.Not.Null, $"{method} chunk {i} mesh must not be null.");
                    Assert.That(chunk.Mesh.vertexCount, Is.GreaterThanOrEqualTo(MinTriangleVertexCount));
                    Assert.That(chunk.Mass, Is.GreaterThanOrEqualTo(DestructionConstants.MinMass));
                    Assert.That(
                        chunk.IsNonConvex,
                        Is.EqualTo(expectNonConvex),
                        $"{method} chunk {i} IsNonConvex mismatch."
                    );
                    Assert.That(chunk.IsConvex, Is.EqualTo(!expectNonConvex));
                    Assert.That(chunk.ColliderVertices, Is.Not.Null);
                    Assert.That(
                        chunk.ColliderVertices.Length,
                        Is.GreaterThanOrEqualTo(DestructionConstants.MinConvexHullVertexCount)
                    );

                    uvs.Clear();
                    chunk.Mesh.GetUVs(0, uvs);
                    var hasCapVertex = false;
                    for (var u = 0; u < uvs.Count; u++)
                    {
                        if ((uvs[u] - asset.InteriorCapUv).sqrMagnitude < CapUvToleranceSq)
                        {
                            hasCapVertex = true;
                            break;
                        }
                    }

                    Assert.That(hasCapVertex, Is.True, $"{method} chunk {i} must contain interior cap faces.");

                    if (chunk.IsAnchor)
                    {
                        anchorCount++;
                    }

                    var verts = new NativeArray<float3>(chunk.ColliderVertices.Length, Allocator.Temp);
                    try
                    {
                        for (var v = 0; v < chunk.ColliderVertices.Length; v++)
                        {
                            verts[v] = chunk.ColliderVertices[v];
                        }

                        var collider = DestructibleGraphBuilder.CreateChunkConvexCollider(
                            verts,
                            CollisionFilter.Default,
                            physicsMaterial
                        );
                        Assert.That(collider.IsCreated, Is.True, $"{method} chunk {i} convex collider failed.");
                        collider.Dispose();
                    }
                    finally
                    {
                        verts.Dispose();
                    }
                }

                Assert.That(anchorCount, Is.GreaterThan(0), $"{method} requires at least one bottom anchor chunk.");
            }
        }
    }
}
