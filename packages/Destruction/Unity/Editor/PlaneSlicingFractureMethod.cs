using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Destruction.Editor
{
    public readonly struct PlaneSlicingFractureSettings
    {
        public readonly int TargetPieceCount;
        public readonly int Seed;
        public readonly float AngleJitter;

        public PlaneSlicingFractureSettings(
            int targetPieceCount = FractureConstants.DefaultPieceCount,
            int seed = FractureConstants.DefaultSeed,
            float angleJitter = FractureConstants.DefaultPlaneAngleJitter
        )
        {
            TargetPieceCount = Mathf.Clamp(
                targetPieceCount,
                FractureConstants.MinPieceCount,
                FractureConstants.MaxPieceCount
            );
            Seed = seed;
            AngleJitter = Mathf.Clamp(angleJitter, FractureConstants.MinAngleJitter, FractureConstants.MaxAngleJitter);
        }
    }

    public sealed class PlaneSlicingFractureMethod : IMeshFractureMethod
    {
        private const float SplitOffsetRange = 0.16f;
        private const int MaxSplitAttemptsPerNode = 6;

        private sealed class BspNode
        {
            public List<FractureTriangle> Triangles;
            public Bounds Bounds;
            public float Score;
            public bool HasOpenCut;
            public bool Unsplittable;
        }

        private readonly PlaneSlicingFractureSettings _settings;

        public PlaneSlicingFractureMethod(PlaneSlicingFractureSettings settings)
        {
            _settings = settings;
        }

        public FractureMethodKind Kind => FractureMethodKind.PlaneSlicing;

        public IReadOnlyList<FracturePieceResult> Fracture(in FractureInput input)
        {
            var results = new List<FracturePieceResult>();
            if (input.Triangles == null || input.Triangles.Count == 0)
            {
                return results;
            }

            var rng = new System.Random(_settings.Seed);
            var rootTriangles = new List<FractureTriangle>(input.Triangles.Count);
            for (var i = 0; i < input.Triangles.Count; i++)
            {
                rootTriangles.Add(input.Triangles[i]);
            }

            var nodes = new List<BspNode>(_settings.TargetPieceCount) { CreateNode(rootTriangles, hasOpenCut: false) };

            while (nodes.Count < _settings.TargetPieceCount)
            {
                var targetIdx = SelectLargestSplittableNode(nodes);
                if (targetIdx < 0)
                {
                    break;
                }

                var node = nodes[targetIdx];
                var splitSucceeded = false;

                for (var attempt = 0; attempt < MaxSplitAttemptsPerNode; attempt++)
                {
                    var plane = ChooseSplitPlane(node.Bounds, attempt, rng);
                    var negative = new List<FractureTriangle>(node.Triangles.Count);
                    var positive = new List<FractureTriangle>(node.Triangles.Count);
                    MeshPlaneClipper.SplitByPlane(
                        node.Triangles,
                        plane.Point,
                        plane.Normal,
                        input.InteriorCapUv,
                        negative,
                        positive,
                        out var negOpen,
                        out var posOpen
                    );

                    if (negative.Count > 0 && positive.Count > 0)
                    {
                        nodes[targetIdx] = CreateNode(negative, node.HasOpenCut || negOpen);
                        nodes.Add(CreateNode(positive, node.HasOpenCut || posOpen));
                        splitSucceeded = true;
                        break;
                    }
                }

                if (!splitSucceeded)
                {
                    node.Unsplittable = true;
                }
            }

            for (var i = 0; i < nodes.Count; i++)
            {
                var piece = MeshPlaneClipper.BuildPieceResult(nodes[i].Triangles, nodes[i].HasOpenCut, isConvex: true);
                if (piece != null)
                {
                    results.Add(piece);
                }
            }

            return results;
        }

        private static BspNode CreateNode(List<FractureTriangle> triangles, bool hasOpenCut)
        {
            var bounds = MeshPlaneClipper.ComputeTrianglesBounds(triangles);
            var size = bounds.size;
            var boundsVol =
                Mathf.Max(DestructionConstants.MinColliderExtent, size.x)
                * Mathf.Max(DestructionConstants.MinColliderExtent, size.y)
                * Mathf.Max(DestructionConstants.MinColliderExtent, size.z);
            var signedVol = MeshPlaneClipper.ComputeSignedVolume(triangles);
            var score = signedVol > 1e-5f ? signedVol : boundsVol;
            return new BspNode
            {
                Triangles = triangles,
                Bounds = bounds,
                Score = score,
                HasOpenCut = hasOpenCut,
                Unsplittable = false,
            };
        }

        private static int SelectLargestSplittableNode(List<BspNode> nodes)
        {
            var bestIdx = -1;
            var bestScore = -1f;
            for (var i = 0; i < nodes.Count; i++)
            {
                if (nodes[i].Unsplittable)
                {
                    continue;
                }

                if (nodes[i].Score > bestScore)
                {
                    bestScore = nodes[i].Score;
                    bestIdx = i;
                }
            }

            return bestIdx;
        }

        private ClipPlane ChooseSplitPlane(Bounds bounds, int attempt, System.Random rng)
        {
            var size = bounds.size;
            int primaryAxis;
            if (attempt == 0)
            {
                if (size.y >= size.x && size.y >= size.z)
                {
                    primaryAxis = 1;
                }
                else if (size.x >= size.z)
                {
                    primaryAxis = 0;
                }
                else
                {
                    primaryAxis = 2;
                }
            }
            else
            {
                primaryAxis = attempt % 3;
            }

            var normal = primaryAxis switch
            {
                0 => Vector3.right,
                1 => Vector3.up,
                _ => Vector3.forward,
            };

            if (_settings.AngleJitter > 0f && attempt < MaxSplitAttemptsPerNode - 1)
            {
                MeshPlaneClipper.ComputePlaneBasis(normal, out var u, out var v);
                var ju = ((float)rng.NextDouble() * 2f - 1f) * _settings.AngleJitter;
                var jv = ((float)rng.NextDouble() * 2f - 1f) * _settings.AngleJitter;
                normal = (normal + u * ju + v * jv).normalized;
            }

            var offsetFactor =
                attempt < MaxSplitAttemptsPerNode - 1 ? ((float)rng.NextDouble() * 2f - 1f) * SplitOffsetRange : 0f;
            var axisExtent = primaryAxis switch
            {
                0 => size.x,
                1 => size.y,
                _ => size.z,
            };
            var point = bounds.center + normal * (axisExtent * offsetFactor);
            return new ClipPlane(point, normal);
        }
    }
}
