using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityKits.Pathfinding;
using UnityKits.Pathfinding.Crowd;

namespace UnityKits.Sandbox.PathfindingDemo
{
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class PathfindingFieldVisualizer : MonoBehaviour
    {
        public const int MaxArrowCount = 4096;
        public const float SurfaceLiftOffset = 0.18f;
        public const int VerticesPerArrow = 7;

        private const int IndicesPerArrow = 9;
        private const float ArrowLengthScale = 1.15f;
        private const float ArrowShaftWidthScale = 0.22f;
        private const float ArrowHeadWidthScale = 0.56f;
        private const float ArrowHeadLengthRatio = 0.42f;
        private const float TailAlpha = 0.68f;
        private const float HeadAlpha = 0.96f;
        private const float MidColorLerp = 0.55f;
        private const float MinDirectionLengthSq = 1e-4f;
        private const float ParallelAxisThreshold = 0.95f;
        private const float LayerBinMeters = 0.75f;
        private const int AirOverlayStrideX = 9;
        private const int AirOverlayStrideZ = 9;
        private static readonly float[] _airOverlayLayersY = { 2.25f, 6.0f, 10.5f, 14.25f };

        private readonly List<Vector3> _vertices = new List<Vector3>(MaxArrowCount * VerticesPerArrow);
        private readonly List<Color> _colors = new List<Color>(MaxArrowCount * VerticesPerArrow);
        private readonly List<int> _indices = new List<int>(MaxArrowCount * IndicesPerArrow);

        private readonly List<(Vector3 Position, Vector3 Direction, float Cost)> _groundOverlayScratch = new List<(
            Vector3,
            Vector3,
            float
        )>(1024);
        private readonly List<(
            Vector3 Position,
            Vector3 Direction,
            Vector3 Normal,
            float Cost
        )> _surfaceOverlayScratch = new List<(Vector3, Vector3, Vector3, float)>(1024);
        private readonly List<List<Vector3>> _airPathsScratch = new List<List<Vector3>>(16);
        private readonly List<(Vector3 Position, Vector3 Direction, Vector3 Normal, float Cost)> _unifiedSamples =
            new List<(Vector3, Vector3, Vector3, float)>(2048);

        private readonly Dictionary<int, List<int>> _layerBuckets = new Dictionary<int, List<int>>(32);
        private readonly List<int> _sortedLayerKeys = new List<int>(32);

        private int _renderedArrowCount;
        private MeshFilter _meshFilter;
        private MeshRenderer _meshRenderer;
        private Mesh _mesh;

        public int RenderedArrowCount => _renderedArrowCount;

        private void Awake()
        {
            EnsureMesh();
        }

        private void OnDestroy()
        {
            if (_meshFilter != null && _meshFilter.sharedMesh == _mesh)
            {
                _meshFilter.sharedMesh = null;
            }

            if (_mesh != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(_mesh);
                }
                else
                {
                    DestroyImmediate(_mesh);
                }

                _mesh = null;
            }
        }

        public void Clear()
        {
            EnsureMesh();
            ClearBuffersAndMesh();
        }

        public void RebuildFromCrowdWorld(
            CrowdNavigationWorld crowdWorld,
            LocomotionMode mode,
            Vector3 activeGoalPosition,
            Color baseColor,
            int maxArrowCount = MaxArrowCount
        )
        {
            EnsureMesh();
            ClearBuffersAndMesh();

            if (crowdWorld == null || maxArrowCount <= 0)
            {
                return;
            }

            _unifiedSamples.Clear();
            var cellSize = Mathf.Max(0.25f, crowdWorld.VoxelSize);

            if (mode == LocomotionMode.Ground)
            {
                crowdWorld.WarmOverlayFields(LocomotionMode.Ground);
                crowdWorld.CopyGroundFlowOverlay(goalSlot: 0, _groundOverlayScratch, stride: 1);
                if (_groundOverlayScratch.Count == 0)
                {
                    crowdWorld.CopyGroundFlowOverlay(goalSlot: 1, _groundOverlayScratch, stride: 1);
                }

                for (var i = 0; i < _groundOverlayScratch.Count; i++)
                {
                    var s = _groundOverlayScratch[i];
                    _unifiedSamples.Add((s.Position, s.Direction, Vector3.up, s.Cost));
                }
            }
            else if (mode == LocomotionMode.Surface)
            {
                crowdWorld.WarmOverlayFields(LocomotionMode.Surface);
                crowdWorld.CopySurfaceFlowOverlay(goalSlot: 0, _surfaceOverlayScratch, stride: 1);
                if (_surfaceOverlayScratch.Count == 0)
                {
                    crowdWorld.CopySurfaceFlowOverlay(goalSlot: 1, _surfaceOverlayScratch, stride: 1);
                }

                for (var i = 0; i < _surfaceOverlayScratch.Count; i++)
                {
                    var s = _surfaceOverlayScratch[i];
                    _unifiedSamples.Add((s.Position, s.Direction, s.Normal, s.Cost));
                }
            }
            else
            {
                // Air 3D overlay: cached sector path polylines plus 3D elevation sample vectors toward active goal
                crowdWorld.CopyAirPathsOverlay(_airPathsScratch, maxPaths: 16);
                for (var p = 0; p < _airPathsScratch.Count; p++)
                {
                    var poly = _airPathsScratch[p];
                    for (var i = 0; i < poly.Count - 1; i++)
                    {
                        var a = poly[i];
                        var b = poly[i + 1];
                        var seg = b - a;
                        var segLen = seg.magnitude;
                        if (segLen <= 0.1f)
                        {
                            continue;
                        }

                        var dir = seg / segLen;
                        var steps = Mathf.Clamp(Mathf.CeilToInt(segLen / (cellSize * 2.5f)), 1, 16);
                        for (var s = 0; s < steps; s++)
                        {
                            var pos = Vector3.Lerp(a, b, (s + 0.5f) / steps);
                            _unifiedSamples.Add((pos, dir, Vector3.up, segLen));
                        }
                    }
                }

                AppendAirElevationGridSamples(activeGoalPosition);
            }

            RebuildFromSamples(_unifiedSamples, mode, cellSize, baseColor, maxArrowCount);
        }

        public void RebuildFromSamples(
            IReadOnlyList<(Vector3 Position, Vector3 Direction, Vector3 Normal, float Cost)> samples,
            LocomotionMode mode,
            float cellSize,
            Color baseColor,
            int maxArrowCount = MaxArrowCount
        )
        {
            EnsureMesh();
            ClearBuffersAndMesh();

            if (samples == null || samples.Count == 0 || maxArrowCount <= 0)
            {
                return;
            }

            var effectiveMaxArrows = math.min(maxArrowCount, MaxArrowCount);
            var safeCell = Mathf.Max(0.25f, cellSize);
            var arrowLength = safeCell * ArrowLengthScale;
            var shaftHalfWidth = safeCell * ArrowShaftWidthScale * 0.5f;
            var headHalfWidth = safeCell * ArrowHeadWidthScale * 0.5f;
            var headLength = arrowLength * ArrowHeadLengthRatio;
            var tailColor = new Color(baseColor.r, baseColor.g, baseColor.b, TailAlpha);
            var headColor = new Color(baseColor.r, baseColor.g, baseColor.b, HeadAlpha);
            var midColor = Color.Lerp(tailColor, headColor, MidColorLerp);

            if (samples.Count <= effectiveMaxArrows)
            {
                for (var i = 0; i < samples.Count; i++)
                {
                    var s = samples[i];
                    AppendArrow(
                        s.Position,
                        s.Direction,
                        s.Normal,
                        mode,
                        arrowLength,
                        shaftHalfWidth,
                        headHalfWidth,
                        headLength,
                        tailColor,
                        midColor,
                        headColor
                    );
                }
            }
            else
            {
                // Layer-preserving stratified sampling so upper and lower elevation bands both survive under tight caps
                foreach (var kvp in _layerBuckets)
                {
                    kvp.Value.Clear();
                }

                _sortedLayerKeys.Clear();
                for (var i = 0; i < samples.Count; i++)
                {
                    var bin = Mathf.RoundToInt(samples[i].Position.y / LayerBinMeters);
                    if (!_layerBuckets.TryGetValue(bin, out var list))
                    {
                        list = new List<int>(64);
                        _layerBuckets[bin] = list;
                    }

                    if (list.Count == 0)
                    {
                        _sortedLayerKeys.Add(bin);
                    }

                    list.Add(i);
                }

                _sortedLayerKeys.Sort();
                var layerCount = _sortedLayerKeys.Count;
                var quotas = new int[layerCount];
                var assigned = 0;

                if (effectiveMaxArrows >= layerCount)
                {
                    for (var l = 0; l < layerCount; l++)
                    {
                        quotas[l] = 1;
                        assigned++;
                    }

                    var remaining = effectiveMaxArrows - assigned;
                    var totalSamples = samples.Count;
                    for (var l = 0; l < layerCount && remaining > 0; l++)
                    {
                        var layerSize = _layerBuckets[_sortedLayerKeys[l]].Count;
                        var extra = Mathf.Min(
                            layerSize - 1,
                            Mathf.FloorToInt((float)remaining * layerSize / Mathf.Max(1, totalSamples))
                        );
                        if (extra > 0)
                        {
                            quotas[l] += extra;
                            assigned += extra;
                        }
                    }

                    for (var l = 0; l < layerCount && assigned < effectiveMaxArrows; l++)
                    {
                        var layerSize = _layerBuckets[_sortedLayerKeys[l]].Count;
                        if (quotas[l] < layerSize)
                        {
                            quotas[l]++;
                            assigned++;
                        }
                    }
                }
                else
                {
                    // Even under ultra-tight caps (< layerCount), preserve lowest and highest layers first
                    for (var k = 0; k < effectiveMaxArrows; k++)
                    {
                        var pick =
                            effectiveMaxArrows == 1
                                ? 0
                                : Mathf.RoundToInt(k * (layerCount - 1f) / (effectiveMaxArrows - 1f));
                        quotas[Mathf.Clamp(pick, 0, layerCount - 1)]++;
                    }
                }

                for (var l = 0; l < layerCount; l++)
                {
                    var q = quotas[l];
                    if (q <= 0)
                    {
                        continue;
                    }

                    var bucket = _layerBuckets[_sortedLayerKeys[l]];
                    for (var k = 0; k < q; k++)
                    {
                        var sampleIdx = bucket[(int)((long)k * bucket.Count / q)];
                        var s = samples[sampleIdx];
                        AppendArrow(
                            s.Position,
                            s.Direction,
                            s.Normal,
                            mode,
                            arrowLength,
                            shaftHalfWidth,
                            headHalfWidth,
                            headLength,
                            tailColor,
                            midColor,
                            headColor
                        );
                    }
                }
            }

            if (_vertices.Count == 0)
            {
                return;
            }

            _mesh.SetVertices(_vertices);
            _mesh.SetColors(_colors);
            _mesh.SetTriangles(_indices, 0, calculateBounds: true);
            if (_meshRenderer != null)
            {
                _meshRenderer.enabled = true;
            }
        }

        private void AppendAirElevationGridSamples(Vector3 goalPos)
        {
            var bounds = PathfindingDemoConstants.VolumeBounds;
            var minX = bounds.min.x + 6f;
            var maxX = bounds.max.x - 6f;
            var minZ = bounds.min.z + 6f;
            var maxZ = bounds.max.z - 6f;

            for (var ly = 0; ly < _airOverlayLayersY.Length; ly++)
            {
                var y = _airOverlayLayersY[ly];
                for (var z = minZ; z <= maxZ; z += AirOverlayStrideZ)
                {
                    for (var x = minX; x <= maxX; x += AirOverlayStrideX)
                    {
                        var pos = new Vector3(x, y, z);
                        var delta = goalPos - pos;
                        var dist = delta.magnitude;
                        if (dist < 1.5f)
                        {
                            continue;
                        }

                        _unifiedSamples.Add((pos, delta / dist, Vector3.up, dist));
                    }
                }
            }
        }

        private void AppendArrow(
            Vector3 center,
            Vector3 direction,
            Vector3 surfaceNormal,
            LocomotionMode mode,
            float arrowLength,
            float shaftHalfWidth,
            float headHalfWidth,
            float headLength,
            Color tailColor,
            Color midColor,
            Color headColor
        )
        {
            var dirSq = direction.sqrMagnitude;
            if (dirSq <= MinDirectionLengthSq)
            {
                return;
            }

            var fwd = direction / Mathf.Sqrt(dirSq);
            var up =
                mode == LocomotionMode.Surface && surfaceNormal.sqrMagnitude > MinDirectionLengthSq
                    ? surfaceNormal.normalized
                    : Vector3.up;

            if (Mathf.Abs(Vector3.Dot(fwd, up)) > ParallelAxisThreshold)
            {
                up = Mathf.Abs(fwd.y) < ParallelAxisThreshold ? Vector3.up : Vector3.right;
            }

            var right = Vector3.Cross(up, fwd).normalized;
            if (right.sqrMagnitude <= MinDirectionLengthSq)
            {
                right = Vector3.right;
            }

            var lift = mode == LocomotionMode.Air ? Vector3.zero : up * SurfaceLiftOffset;
            var baseCenter = center + lift;
            var halfLen = arrowLength * 0.5f;
            var tailCenter = baseCenter - fwd * halfLen;
            var tipPos = baseCenter + fwd * halfLen;
            var headBase = tipPos - fwd * headLength;

            var vBase = _vertices.Count;
            _vertices.Add(tailCenter - right * shaftHalfWidth);
            _vertices.Add(tailCenter + right * shaftHalfWidth);
            _vertices.Add(headBase - right * shaftHalfWidth);
            _vertices.Add(headBase + right * shaftHalfWidth);
            _vertices.Add(headBase - right * headHalfWidth);
            _vertices.Add(headBase + right * headHalfWidth);
            _vertices.Add(tipPos);

            _colors.Add(tailColor);
            _colors.Add(tailColor);
            _colors.Add(midColor);
            _colors.Add(midColor);
            _colors.Add(midColor);
            _colors.Add(midColor);
            _colors.Add(headColor);

            _indices.Add(vBase + 0);
            _indices.Add(vBase + 2);
            _indices.Add(vBase + 1);
            _indices.Add(vBase + 1);
            _indices.Add(vBase + 2);
            _indices.Add(vBase + 3);
            _indices.Add(vBase + 4);
            _indices.Add(vBase + 6);
            _indices.Add(vBase + 5);

            _renderedArrowCount++;
        }

        private void ClearBuffersAndMesh()
        {
            _vertices.Clear();
            _colors.Clear();
            _indices.Clear();
            _renderedArrowCount = 0;
            if (_mesh != null)
            {
                _mesh.Clear();
            }

            if (_meshRenderer != null)
            {
                _meshRenderer.enabled = false;
            }
        }

        private void EnsureMesh()
        {
            if (_meshFilter == null)
            {
                _meshFilter = GetComponent<MeshFilter>();
            }

            if (_meshRenderer == null)
            {
                _meshRenderer = GetComponent<MeshRenderer>();
            }

            if (_mesh == null)
            {
                _mesh = new Mesh { name = "PathfindingCrowdFieldOverlayMesh" };
                _mesh.MarkDynamic();
            }

            if (_meshFilter != null && _meshFilter.sharedMesh != _mesh)
            {
                _meshFilter.sharedMesh = _mesh;
            }
        }
    }
}
