using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;

namespace UnityKits.Destruction.Tests
{
    [TestFixture]
    public sealed class DestructibleGraphBuilderTests
    {
        [Test]
        public void Build_Grid3x3x3_Creates54UniqueSymmetricEdges()
        {
            const int dim = 3;
            const int totalChunks = dim * dim * dim;
            const float spacing = 1f;
            var halfExtents = new float3(0.45f);

            var inputs = new NativeArray<ChunkBuildInput>(totalChunks, Allocator.Temp);
            var coords = new int3[totalChunks];

            try
            {
                var idx = 0;
                for (var y = 0; y < dim; y++)
                {
                    for (var z = 0; z < dim; z++)
                    {
                        for (var x = 0; x < dim; x++)
                        {
                            coords[idx] = new int3(x, y, z);
                            inputs[idx] = new ChunkBuildInput
                            {
                                LocalPosition = new float3(x * spacing, y * spacing, z * spacing),
                                LocalRotation = quaternion.identity,
                                HalfExtents = halfExtents,
                                Mass = 1f,
                                StrainThreshold = 10f,
                                IsAnchor = y == 0,
                            };
                            idx++;
                        }
                    }
                }

                // Face gap is 0.1f, edge diagonal gap is sqrt(0.02) ~= 0.1414f.
                // Tolerance 0.12f connects strictly the 6-neighborhood faces (54 edges).
                var blob = DestructibleGraphBuilder.Build(inputs, 0.12f, 10f, Allocator.Persistent);
                try
                {
                    ref var graph = ref blob.Value;
                    Assert.That(graph.Nodes.Length, Is.EqualTo(27));
                    Assert.That(graph.Edges.Length, Is.EqualTo(54));

                    var uniquePairs = new HashSet<(int, int)>();
                    var adjacency = new List<int>[totalChunks];
                    for (var i = 0; i < totalChunks; i++)
                    {
                        adjacency[i] = new List<int>();
                    }

                    for (var i = 0; i < graph.Edges.Length; i++)
                    {
                        var edge = graph.Edges[i];
                        Assert.That(edge.ChunkA, Is.GreaterThanOrEqualTo(0).And.LessThan(totalChunks));
                        Assert.That(edge.ChunkB, Is.GreaterThanOrEqualTo(0).And.LessThan(totalChunks));
                        Assert.That(edge.ChunkA, Is.LessThan(edge.ChunkB));

                        Assert.That(
                            uniquePairs.Add((edge.ChunkA, edge.ChunkB)),
                            Is.True,
                            $"Duplicate edge detected between {edge.ChunkA} and {edge.ChunkB}."
                        );

                        var manhattan = math.csum(math.abs(coords[edge.ChunkA] - coords[edge.ChunkB]));
                        Assert.That(manhattan, Is.EqualTo(1));

                        adjacency[edge.ChunkA].Add(edge.ChunkB);
                        adjacency[edge.ChunkB].Add(edge.ChunkA);
                    }

                    var degree3Count = 0;
                    var degree4Count = 0;
                    var degree5Count = 0;
                    var degree6Count = 0;

                    for (var i = 0; i < totalChunks; i++)
                    {
                        var neighbors = adjacency[i];
                        for (var j = 0; j < neighbors.Count; j++)
                        {
                            Assert.That(adjacency[neighbors[j]].Contains(i), Is.True);
                        }

                        switch (neighbors.Count)
                        {
                            case 3:
                                degree3Count++;
                                break;
                            case 4:
                                degree4Count++;
                                break;
                            case 5:
                                degree5Count++;
                                break;
                            case 6:
                                degree6Count++;
                                break;
                            default:
                                Assert.Fail($"Unexpected node degree {neighbors.Count} at index {i}.");
                                break;
                        }
                    }

                    Assert.That(degree3Count, Is.EqualTo(8));
                    Assert.That(degree4Count, Is.EqualTo(12));
                    Assert.That(degree5Count, Is.EqualTo(6));
                    Assert.That(degree6Count, Is.EqualTo(1));
                }
                finally
                {
                    if (blob.IsCreated)
                    {
                        blob.Dispose();
                    }
                }
            }
            finally
            {
                inputs.Dispose();
            }
        }

        [Test]
        public void Build_ProximityToleranceBoundary_ConnectsAtOrBelowGapAndDisconnectsAboveGap()
        {
            var inputs = new NativeArray<ChunkBuildInput>(2, Allocator.Temp);
            try
            {
                // HalfExtents = 0.5f => A spans [-0.5, 0.5], B spans [0.75, 1.75] => exact gap = 0.25f.
                inputs[0] = new ChunkBuildInput
                {
                    LocalPosition = float3.zero,
                    LocalRotation = quaternion.identity,
                    HalfExtents = new float3(0.5f),
                    Mass = 1f,
                    StrainThreshold = 10f,
                };
                inputs[1] = new ChunkBuildInput
                {
                    LocalPosition = new float3(1.25f, 0f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = new float3(0.5f),
                    Mass = 1f,
                    StrainThreshold = 10f,
                };

                var connectedBlob = DestructibleGraphBuilder.Build(inputs, 0.25f, 10f, Allocator.Persistent);
                try
                {
                    Assert.That(connectedBlob.Value.Edges.Length, Is.EqualTo(1));
                    Assert.That(connectedBlob.Value.Edges[0].ChunkA, Is.EqualTo(0));
                    Assert.That(connectedBlob.Value.Edges[0].ChunkB, Is.EqualTo(1));
                }
                finally
                {
                    if (connectedBlob.IsCreated)
                    {
                        connectedBlob.Dispose();
                    }
                }

                var disconnectedBlob = DestructibleGraphBuilder.Build(inputs, 0.249f, 10f, Allocator.Persistent);
                try
                {
                    Assert.That(disconnectedBlob.Value.Edges.Length, Is.EqualTo(0));
                }
                finally
                {
                    if (disconnectedBlob.IsCreated)
                    {
                        disconnectedBlob.Dispose();
                    }
                }
            }
            finally
            {
                inputs.Dispose();
            }
        }

        [Test]
        public void Build_Rotated45DegreesChunks_UsesObbProjectionForProximityEdge()
        {
            var unrotatedInputs = new NativeArray<ChunkBuildInput>(2, Allocator.Temp);
            var rotatedInputs = new NativeArray<ChunkBuildInput>(2, Allocator.Temp);

            try
            {
                // Distance between centers = 1.4f, HalfExtents = 0.5f.
                // Unrotated X half-extent = 0.5f => gap = 0.4f (disconnected at tolerance 0).
                // Rotated 45 deg around Z => projected X half-extent = sqrt(2)/2 ~= 0.7071f => overlapping (connected).
                var rot45 = quaternion.RotateZ(math.radians(45f));

                unrotatedInputs[0] = new ChunkBuildInput
                {
                    LocalPosition = new float3(-0.7f, 0f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = new float3(0.5f),
                    Mass = 1f,
                    StrainThreshold = 10f,
                };
                unrotatedInputs[1] = new ChunkBuildInput
                {
                    LocalPosition = new float3(0.7f, 0f, 0f),
                    LocalRotation = quaternion.identity,
                    HalfExtents = new float3(0.5f),
                    Mass = 1f,
                    StrainThreshold = 10f,
                };

                var rotated0 = unrotatedInputs[0];
                rotated0.LocalRotation = rot45;
                rotatedInputs[0] = rotated0;
                var rotated1 = unrotatedInputs[1];
                rotated1.LocalRotation = rot45;
                rotatedInputs[1] = rotated1;

                var unrotatedBlob = DestructibleGraphBuilder.Build(unrotatedInputs, 0f, 10f, Allocator.Persistent);
                try
                {
                    Assert.That(unrotatedBlob.Value.Edges.Length, Is.EqualTo(0));
                }
                finally
                {
                    if (unrotatedBlob.IsCreated)
                    {
                        unrotatedBlob.Dispose();
                    }
                }

                var rotatedBlob = DestructibleGraphBuilder.Build(rotatedInputs, 0f, 10f, Allocator.Persistent);
                try
                {
                    Assert.That(rotatedBlob.Value.Edges.Length, Is.EqualTo(1));
                    Assert.That(rotatedBlob.Value.Edges[0].ChunkA, Is.EqualTo(0));
                    Assert.That(rotatedBlob.Value.Edges[0].ChunkB, Is.EqualTo(1));
                }
                finally
                {
                    if (rotatedBlob.IsCreated)
                    {
                        rotatedBlob.Dispose();
                    }
                }
            }
            finally
            {
                unrotatedInputs.Dispose();
                rotatedInputs.Dispose();
            }
        }

        [Test]
        public void Build_ZeroAndNegativeDimensionsMassStrain_ClampedToMinimumConstants()
        {
            var inputs = new NativeArray<ChunkBuildInput>(2, Allocator.Temp);
            try
            {
                inputs[0] = new ChunkBuildInput
                {
                    LocalPosition = float3.zero,
                    LocalRotation = quaternion.identity,
                    HalfExtents = new float3(-2f, 0f, -0.5f),
                    Mass = -5f,
                    StrainThreshold = -10f,
                };
                inputs[1] = new ChunkBuildInput
                {
                    LocalPosition = float3.zero,
                    LocalRotation = quaternion.identity,
                    HalfExtents = float3.zero,
                    Mass = 0f,
                    StrainThreshold = 0f,
                };

                var blob = DestructibleGraphBuilder.Build(inputs, -1f, -3f, Allocator.Persistent);
                try
                {
                    ref var graph = ref blob.Value;
                    Assert.That(graph.Nodes.Length, Is.EqualTo(2));

                    for (var i = 0; i < graph.Nodes.Length; i++)
                    {
                        ref var node = ref graph.Nodes[i];
                        Assert.That(node.HalfExtents.x, Is.EqualTo(DestructionConstants.MinColliderExtent));
                        Assert.That(node.HalfExtents.y, Is.EqualTo(DestructionConstants.MinColliderExtent));
                        Assert.That(node.HalfExtents.z, Is.EqualTo(DestructionConstants.MinColliderExtent));
                        Assert.That(node.Mass, Is.EqualTo(DestructionConstants.MinMass));
                        Assert.That(node.StrainThreshold, Is.EqualTo(DestructionConstants.MinStrainThreshold));
                    }

                    Assert.That(graph.Edges.Length, Is.EqualTo(1));
                    Assert.That(graph.Edges[0].ConnectionStrength, Is.EqualTo(DestructionConstants.MinStrainThreshold));
                }
                finally
                {
                    if (blob.IsCreated)
                    {
                        blob.Dispose();
                    }
                }
            }
            finally
            {
                inputs.Dispose();
            }
        }
    }
}
