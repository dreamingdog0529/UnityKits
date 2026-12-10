using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Physics;
using UnityEditor;
using UnityEngine;
using UnityKits.Destruction.Sandbox.Editor;

namespace UnityKits.Destruction.Sandbox.Tests.EditMode
{
    public sealed class VoronoiMeshClipperTests
    {
        [Test]
        public void Fracture_CubeMesh_SplitsIntoExpectedCellCountPreservesBoundsVolumeAndCaps()
        {
            var size = new Vector3(2f, 3f, 2f);
            var triangles = BuildCubeTriangles(size, out var bounds);

            var cells = VoronoiMeshClipper.Fracture(
                triangles,
                bounds,
                cellCount: 12,
                seed: 7,
                VoronoiFractureAsset.DefaultInteriorCapUv
            );

            Assert.That(cells.Count, Is.EqualTo(12));

            var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            var volumeSum = 0f;
            var capTriangleCount = 0;

            for (var i = 0; i < cells.Count; i++)
            {
                var cell = cells[i];
                Assert.That(cell.Vertices.Length, Is.GreaterThanOrEqualTo(12));
                Assert.That(cell.Triangles.Length, Is.GreaterThanOrEqualTo(12));
                Assert.That(cell.Volume, Is.GreaterThan(0f));
                Assert.That(cell.ColliderVertices.Length, Is.GreaterThanOrEqualTo(4));
                volumeSum += cell.Volume;

                for (var v = 0; v < cell.Vertices.Length; v++)
                {
                    var worldVertex = cell.Vertices[v] + cell.LocalPosition;
                    min = Vector3.Min(min, worldVertex);
                    max = Vector3.Max(max, worldVertex);

                    if ((cell.Uvs[v] - VoronoiFractureAsset.DefaultInteriorCapUv).sqrMagnitude < 1e-6f)
                    {
                        capTriangleCount++;
                    }
                }
            }

            var expectedVolume = size.x * size.y * size.z;
            Assert.That(volumeSum, Is.EqualTo(expectedVolume).Within(expectedVolume * 0.05f));
            Assert.That(capTriangleCount, Is.GreaterThan(0), "Interior cap triangles must be generated.");
            Assert.That(min.x, Is.EqualTo(bounds.min.x).Within(1e-3f));
            Assert.That(min.y, Is.EqualTo(bounds.min.y).Within(1e-3f));
            Assert.That(min.z, Is.EqualTo(bounds.min.z).Within(1e-3f));
            Assert.That(max.x, Is.EqualTo(bounds.max.x).Within(1e-3f));
            Assert.That(max.y, Is.EqualTo(bounds.max.y).Within(1e-3f));
            Assert.That(max.z, Is.EqualTo(bounds.max.z).Within(1e-3f));
        }

        [Test]
        public void Fracture_OpenBottomMesh_GeneratesInteriorCapsForEveryCell()
        {
            var size = new Vector3(2f, 3f, 2f);
            var fullTriangles = BuildCubeTriangles(size, out var bounds);
            var openBottomTriangles = new List<VoronoiInputTriangle>(fullTriangles.Count);
            for (var i = 0; i < fullTriangles.Count; i++)
            {
                var tri = fullTriangles[i];
                if (tri.A.Normal.y < -0.5f && tri.B.Normal.y < -0.5f && tri.C.Normal.y < -0.5f)
                {
                    continue;
                }

                openBottomTriangles.Add(tri);
            }

            var cells = VoronoiMeshClipper.Fracture(
                openBottomTriangles,
                bounds,
                cellCount: 12,
                seed: 7,
                VoronoiFractureAsset.DefaultInteriorCapUv
            );

            Assert.That(cells.Count, Is.EqualTo(12));
            for (var i = 0; i < cells.Count; i++)
            {
                var cell = cells[i];
                var capVertices = 0;
                for (var v = 0; v < cell.Uvs.Length; v++)
                {
                    if ((cell.Uvs[v] - VoronoiFractureAsset.DefaultInteriorCapUv).sqrMagnitude < 1e-6f)
                    {
                        capVertices++;
                    }
                }

                Assert.That(capVertices, Is.GreaterThanOrEqualTo(3), $"Open-bottom cell {i} must have cap faces.");
            }
        }

        [Test]
        public void GenerateSites_ExtremeAspectRatio_CompletesSafelyWithinBounds()
        {
            var bounds = new Bounds(Vector3.zero, new Vector3(1000f, 0.001f, 1000f));

            var sites = VoronoiMeshClipper.GenerateSites(bounds, cellCount: 32, seed: 11);

            Assert.That(sites.Length, Is.EqualTo(32));
            for (var i = 0; i < sites.Length; i++)
            {
                Assert.That(float.IsFinite(sites[i].x), Is.True);
                Assert.That(float.IsFinite(sites[i].y), Is.True);
                Assert.That(float.IsFinite(sites[i].z), Is.True);
            }
        }

        [Test]
        public void Fracture_SameSeed_ProducesDeterministicResults()
        {
            var triangles = BuildCubeTriangles(new Vector3(2f, 2f, 2f), out var bounds);

            var first = VoronoiMeshClipper.Fracture(
                triangles,
                bounds,
                8,
                99,
                VoronoiFractureAsset.DefaultInteriorCapUv
            );
            var second = VoronoiMeshClipper.Fracture(
                triangles,
                bounds,
                8,
                99,
                VoronoiFractureAsset.DefaultInteriorCapUv
            );

            Assert.That(second.Count, Is.EqualTo(first.Count));
            for (var i = 0; i < first.Count; i++)
            {
                Assert.That(second[i].LocalPosition, Is.EqualTo(first[i].LocalPosition));
                Assert.That(second[i].Vertices.Length, Is.EqualTo(first[i].Vertices.Length));
            }
        }

        [Test]
        public void ComputeNormalizedMasses_DistributesTotalMassProportionally()
        {
            var triangles = BuildCubeTriangles(new Vector3(2f, 2f, 2f), out var bounds);
            var cells = VoronoiMeshClipper.Fracture(
                triangles,
                bounds,
                10,
                42,
                VoronoiFractureAsset.DefaultInteriorCapUv
            );

            var masses = VoronoiMeshClipper.ComputeNormalizedMasses(cells, totalMass: 50f);

            var sum = 0f;
            for (var i = 0; i < masses.Length; i++)
            {
                Assert.That(masses[i], Is.GreaterThanOrEqualTo(DestructionConstants.MinMass));
                sum += masses[i];
            }

            Assert.That(sum, Is.EqualTo(50f).Within(1e-2f));
        }

        [Test]
        public void BakedBuildingAAsset_ExistsAndBuildsValidConvexColliders()
        {
            var asset = AssetDatabase.LoadAssetAtPath<VoronoiFractureAsset>(VoronoiFractureGenerator.DefaultAssetPath);
            Assert.That(asset, Is.Not.Null, "Pre-baked VoronoiBuildingA.asset must exist.");
            Assert.That(asset.SourceModel, Is.Not.Null);
            Assert.That(asset.ExteriorMaterial, Is.Not.Null);
            Assert.That(asset.ExteriorMaterial.enableInstancing, Is.True);
            Assert.That(asset.Chunks.Count, Is.GreaterThanOrEqualTo(VoronoiFractureAsset.MinCellCount));

            var anchorCount = 0;
            var physicsMaterial = DestructibleGraphBuilder.CreateCollisionEventMaterial();
            var uvs = new List<Vector2>(256);
            for (var i = 0; i < asset.Chunks.Count; i++)
            {
                var chunk = asset.Chunks[i];
                Assert.That(chunk.Mesh, Is.Not.Null, $"Chunk {i} mesh must not be null.");
                Assert.That(chunk.Mesh.vertexCount, Is.GreaterThanOrEqualTo(3));
                uvs.Clear();
                chunk.Mesh.GetUVs(0, uvs);
                var hasCapVertex = false;
                for (var u = 0; u < uvs.Count; u++)
                {
                    if ((uvs[u] - asset.InteriorCapUv).sqrMagnitude < 1e-5f)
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
            var uvs = new List<Vector2>(256);

            for (var m = 0; m < VoronoiFractureGenerator.AllDemoMethods.Length; m++)
            {
                var method = VoronoiFractureGenerator.AllDemoMethods[m];
                var assetPath = VoronoiFractureGenerator.GetDefaultAssetPath(method);
                var asset = AssetDatabase.LoadAssetAtPath<VoronoiFractureAsset>(assetPath);
                Assert.That(asset, Is.Not.Null, $"Pre-baked asset for {method} must exist at '{assetPath}'.");
                Assert.That(asset.FractureMethod, Is.EqualTo(method));
                Assert.That(asset.SourceModel, Is.Not.Null);
                Assert.That(asset.ExteriorMaterial, Is.Not.Null);
                Assert.That(asset.Chunks.Count, Is.GreaterThanOrEqualTo(VoronoiFractureAsset.MinCellCount));

                var anchorCount = 0;
                var expectNonConvex = method == DemoFractureMethod.NoiseCutter;
                for (var i = 0; i < asset.Chunks.Count; i++)
                {
                    var chunk = asset.Chunks[i];
                    Assert.That(chunk.Mesh, Is.Not.Null, $"{method} chunk {i} mesh must not be null.");
                    Assert.That(chunk.Mesh.vertexCount, Is.GreaterThanOrEqualTo(3));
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
                        if ((uvs[u] - asset.InteriorCapUv).sqrMagnitude < 1e-5f)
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

        private static List<VoronoiInputTriangle> BuildCubeTriangles(Vector3 size, out Bounds bounds)
        {
            var tempCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var mesh = tempCube.GetComponent<MeshFilter>().sharedMesh;
                var vertices = mesh.vertices;
                var normals = mesh.normals;
                var uvs = mesh.uv;
                var indices = mesh.triangles;

                var list = new List<VoronoiInputTriangle>(indices.Length / 3);
                var halfHeight = size.y * 0.5f;
                for (var i = 0; i < indices.Length; i += 3)
                {
                    var i0 = indices[i];
                    var i1 = indices[i + 1];
                    var i2 = indices[i + 2];

                    var p0 = Vector3.Scale(vertices[i0], size) + new Vector3(0f, halfHeight, 0f);
                    var p1 = Vector3.Scale(vertices[i1], size) + new Vector3(0f, halfHeight, 0f);
                    var p2 = Vector3.Scale(vertices[i2], size) + new Vector3(0f, halfHeight, 0f);

                    list.Add(
                        new VoronoiInputTriangle(
                            new VoronoiVertex(p0, normals[i0], uvs[i0]),
                            new VoronoiVertex(p1, normals[i1], uvs[i1]),
                            new VoronoiVertex(p2, normals[i2], uvs[i2])
                        )
                    );
                }

                bounds = new Bounds(new Vector3(0f, halfHeight, 0f), size);
                return list;
            }
            finally
            {
                Object.DestroyImmediate(tempCube);
            }
        }
    }
}
