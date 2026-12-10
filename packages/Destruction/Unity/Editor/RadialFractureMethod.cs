using System;
using System.Collections.Generic;
using UnityEngine;

namespace UnityKits.Destruction.Editor
{
    public readonly struct RadialFractureSettings
    {
        public readonly Vector3 ImpactCenterNormalized;
        public readonly int SpokeCount;
        public readonly int RingCount;
        public readonly int DepthSlices;
        public readonly float AngleJitter;
        public readonly int Seed;

        public RadialFractureSettings(
            Vector3 impactCenterNormalized,
            int spokeCount = FractureConstants.DefaultRadialSpokes,
            int ringCount = FractureConstants.DefaultRadialRings,
            int depthSlices = FractureConstants.DefaultRadialDepthSlices,
            float angleJitter = FractureConstants.DefaultRadialAngleJitter,
            int seed = FractureConstants.DefaultSeed
        )
        {
            ImpactCenterNormalized = new Vector3(
                Mathf.Clamp01(float.IsFinite(impactCenterNormalized.x) ? impactCenterNormalized.x : 0.5f),
                Mathf.Clamp01(float.IsFinite(impactCenterNormalized.y) ? impactCenterNormalized.y : 0.5f),
                Mathf.Clamp01(float.IsFinite(impactCenterNormalized.z) ? impactCenterNormalized.z : 0.5f)
            );
            SpokeCount = Mathf.Clamp(spokeCount, FractureConstants.MinRadialSpokes, FractureConstants.MaxRadialSpokes);
            RingCount = Mathf.Clamp(ringCount, FractureConstants.MinRadialRings, FractureConstants.MaxRadialRings);
            DepthSlices = Mathf.Clamp(
                depthSlices,
                FractureConstants.MinRadialDepthSlices,
                FractureConstants.MaxRadialDepthSlices
            );
            AngleJitter = Mathf.Clamp(
                angleJitter,
                FractureConstants.MinAngleJitter,
                FractureConstants.MaxRadialAngleJitter
            );
            Seed = seed;
        }

        public static RadialFractureSettings Default => new RadialFractureSettings(new Vector3(0.5f, 0.5f, 0.5f));
    }

    public sealed class RadialFractureMethod : IMeshFractureMethod
    {
        private const float RingPowerExponent = 1.35f;
        private const float CenterClampMargin = 0.05f;
        private const float MaxSectorSpanRadians = Mathf.PI * 0.92f;

        private readonly RadialFractureSettings _settings;

        public RadialFractureMethod(RadialFractureSettings settings)
        {
            _settings = settings;
        }

        public FractureMethodKind Kind => FractureMethodKind.Radial;

        public IReadOnlyList<FracturePieceResult> Fracture(in FractureInput input)
        {
            var results = new List<FracturePieceResult>();
            if (input.Triangles == null || input.Triangles.Count == 0)
            {
                return results;
            }

            var bounds = input.SourceBounds;
            var min = bounds.min;
            var size = bounds.size;
            var clampedCenterNorm = new Vector3(
                Mathf.Clamp(_settings.ImpactCenterNormalized.x, CenterClampMargin, 1f - CenterClampMargin),
                Mathf.Clamp(_settings.ImpactCenterNormalized.y, CenterClampMargin, 1f - CenterClampMargin),
                Mathf.Clamp(_settings.ImpactCenterNormalized.z, CenterClampMargin, 1f - CenterClampMargin)
            );
            var center = new Vector3(
                min.x + size.x * clampedCenterNorm.x,
                min.y + size.y * clampedCenterNorm.y,
                min.z + size.z * clampedCenterNorm.z
            );

            var spokeAngles = BuildSpokeAngles(_settings.SpokeCount, _settings.AngleJitter, _settings.Seed);
            var maxRadius = ComputeMaxPlanarRadiusXY(bounds, center);
            var ringRadii = BuildRingRadii(_settings.RingCount, maxRadius);
            var depthCount = _settings.DepthSlices;
            var depthStep = Mathf.Max(size.z, DestructionConstants.MinColliderExtent) / depthCount;

            var planes = new List<ClipPlane>(6);

            for (var d = 0; d < depthCount; d++)
            {
                var zMin = min.z + d * depthStep;
                var zMax = min.z + (d + 1) * depthStep;

                for (var s = 0; s < _settings.SpokeCount; s++)
                {
                    var theta0 = spokeAngles[s];
                    var theta1 = s + 1 < _settings.SpokeCount ? spokeAngles[s + 1] : spokeAngles[0] + Mathf.PI * 2f;
                    var midTheta = (theta0 + theta1) * 0.5f;

                    // セクタは常に 180 度未満の凸ウェッジになるよう外向き法線を構築
                    var n0 = new Vector3(Mathf.Sin(theta0), -Mathf.Cos(theta0), 0f);
                    var n1 = new Vector3(-Mathf.Sin(theta1), Mathf.Cos(theta1), 0f);
                    var radialDir = new Vector3(Mathf.Cos(midTheta), Mathf.Sin(midTheta), 0f);

                    for (var r = 0; r < _settings.RingCount; r++)
                    {
                        planes.Clear();
                        planes.Add(new ClipPlane(center, n0));
                        planes.Add(new ClipPlane(center, n1));

                        if (r > 0)
                        {
                            var innerPoint = center + radialDir * ringRadii[r - 1];
                            planes.Add(new ClipPlane(innerPoint, -radialDir));
                        }

                        if (r < _settings.RingCount - 1)
                        {
                            var outerPoint = center + radialDir * ringRadii[r];
                            planes.Add(new ClipPlane(outerPoint, radialDir));
                        }

                        if (depthCount > 1)
                        {
                            if (d > 0)
                            {
                                planes.Add(new ClipPlane(new Vector3(0f, 0f, zMin), Vector3.back));
                            }

                            if (d < depthCount - 1)
                            {
                                planes.Add(new ClipPlane(new Vector3(0f, 0f, zMax), Vector3.forward));
                            }
                        }

                        var piece = MeshPlaneClipper.ClipByConvexPlanes(
                            input.Triangles,
                            bounds,
                            planes,
                            input.InteriorCapUv,
                            isConvex: true
                        );
                        if (piece != null)
                        {
                            results.Add(piece);
                        }
                    }
                }
            }

            return results;
        }

        private static float[] BuildSpokeAngles(int spokeCount, float angleJitter, int seed)
        {
            var rng = new System.Random(seed);
            var step = (Mathf.PI * 2f) / spokeCount;
            var maxJitter = Mathf.Min(angleJitter * step, (MaxSectorSpanRadians - step) * 0.45f);
            maxJitter = Mathf.Max(0f, maxJitter);

            var baseOffset = (float)rng.NextDouble() * step;
            var angles = new float[spokeCount];
            for (var i = 0; i < spokeCount; i++)
            {
                var jitter = maxJitter > 0f ? ((float)rng.NextDouble() * 2f - 1f) * maxJitter : 0f;
                angles[i] = baseOffset + i * step + jitter;
            }

            Array.Sort(angles);
            return angles;
        }

        private static float ComputeMaxPlanarRadiusXY(Bounds bounds, Vector3 center)
        {
            var dx = Mathf.Max(Mathf.Abs(bounds.min.x - center.x), Mathf.Abs(bounds.max.x - center.x));
            var dy = Mathf.Max(Mathf.Abs(bounds.min.y - center.y), Mathf.Abs(bounds.max.y - center.y));
            return Mathf.Max(DestructionConstants.MinColliderExtent, Mathf.Sqrt(dx * dx + dy * dy));
        }

        private static float[] BuildRingRadii(int ringCount, float maxRadius)
        {
            if (ringCount <= 1)
            {
                return Array.Empty<float>();
            }

            var radii = new float[ringCount - 1];
            for (var i = 0; i < radii.Length; i++)
            {
                var t = (float)(i + 1) / ringCount;
                radii[i] = maxRadius * Mathf.Pow(t, RingPowerExponent);
            }

            return radii;
        }
    }
}
