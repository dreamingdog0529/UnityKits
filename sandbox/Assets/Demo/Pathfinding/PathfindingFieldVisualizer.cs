using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityKits.Pathfinding;
using UnityKits.Pathfinding.FlowField;

namespace UnityKits.Sandbox.PathfindingDemo
{
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class PathfindingFieldVisualizer : MonoBehaviour
    {
        public const int MaxArrowCount = 4096;
        public const float SurfaceLiftOffset = 0.18f;
        public const int VerticesPerArrow = 7;

        private const int PlanarStride = 2;
        private const int AirStride = 3;
        private const int AxisX = 0;
        private const int AxisY = 1;
        private const int AxisZ = 2;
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

        private readonly List<Vector3> _vertices = new List<Vector3>(MaxArrowCount * VerticesPerArrow);
        private readonly List<Color> _colors = new List<Color>(MaxArrowCount * VerticesPerArrow);
        private readonly List<int> _indices = new List<int>(MaxArrowCount * IndicesPerArrow);
        private readonly List<int> _candidateCells = new List<int>(MaxArrowCount);

        private int[] _layerStarts = Array.Empty<int>();
        private int[] _layerCounts = Array.Empty<int>();
        private int[] _layerQuotas = Array.Empty<int>();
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

        public void RebuildFromField(FlowFieldWorld field, Color baseColor, int maxArrowCount = MaxArrowCount)
        {
            EnsureMesh();
            ClearBuffersAndMesh();

            if (field == null || maxArrowCount <= 0)
            {
                return;
            }

            field.CompletePending();
            var view = field.AsReadOnly();
            if (!view.IsCreated)
            {
                return;
            }

            if (view.Mode == LocomotionMode.Surface && !view.SurfaceNormals.IsCreated)
            {
                return;
            }

            var bounds = view.Bounds;
            var dims = bounds.Dimensions;
            if (dims.x <= 0 || dims.y <= 0 || dims.z <= 0)
            {
                return;
            }

            EnsureLayerBuffers(dims.y);
            CollectCandidatesByLayer(in view, dims);

            var totalCandidates = _candidateCells.Count;
            if (totalCandidates == 0)
            {
                return;
            }

            var effectiveMaxArrows = math.min(maxArrowCount, MaxArrowCount);
            var arrowLength = bounds.CellSize * ArrowLengthScale;
            var shaftHalfWidth = bounds.CellSize * ArrowShaftWidthScale * 0.5f;
            var headHalfWidth = bounds.CellSize * ArrowHeadWidthScale * 0.5f;
            var headLength = arrowLength * ArrowHeadLengthRatio;
            var tailColor = new Color(baseColor.r, baseColor.g, baseColor.b, TailAlpha);
            var headColor = new Color(baseColor.r, baseColor.g, baseColor.b, HeadAlpha);
            var midColor = Color.Lerp(tailColor, headColor, MidColorLerp);

            if (totalCandidates <= effectiveMaxArrows)
            {
                for (var i = 0; i < totalCandidates; i++)
                {
                    AppendArrow(
                        in view,
                        _candidateCells[i],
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
                AllocateLayerQuotas(dims.y, totalCandidates, effectiveMaxArrows);
                for (var y = 0; y < dims.y; y++)
                {
                    var quota = _layerQuotas[y];
                    if (quota <= 0)
                    {
                        continue;
                    }

                    var layerStart = _layerStarts[y];
                    var layerCount = _layerCounts[y];
                    for (var k = 0; k < quota; k++)
                    {
                        var sampleOffset = (int)((long)k * layerCount / quota);
                        AppendArrow(
                            in view,
                            _candidateCells[layerStart + sampleOffset],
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

        private void ClearBuffersAndMesh()
        {
            _vertices.Clear();
            _colors.Clear();
            _indices.Clear();
            _candidateCells.Clear();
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

        private void EnsureLayerBuffers(int layerCount)
        {
            if (_layerStarts.Length < layerCount)
            {
                _layerStarts = new int[layerCount];
                _layerCounts = new int[layerCount];
                _layerQuotas = new int[layerCount];
            }
        }

        private void CollectCandidatesByLayer(in FlowFieldReadOnly view, int3 dims)
        {
            var bounds = view.Bounds;
            var mode = view.Mode;
            var yStep = mode == LocomotionMode.Air ? AirStride : 1;
            var xzStep = mode == LocomotionMode.Air ? AirStride : 1;

            for (var y = 0; y < dims.y; y++)
            {
                _layerStarts[y] = _candidateCells.Count;
                _layerCounts[y] = 0;
                if ((y % yStep) != 0)
                {
                    continue;
                }

                for (var z = 0; z < dims.z; z += xzStep)
                {
                    for (var x = 0; x < dims.x; x += xzStep)
                    {
                        var idx = bounds.CellToIndex(new int3(x, y, z));
                        if (!IsActiveCellAtIndex(in view, idx))
                        {
                            continue;
                        }

                        if (mode == LocomotionMode.Ground)
                        {
                            // 単純な2刻み間引きは奇数座標の1セル幅通路を全欠落させるため採らない。
                            if (
                                !ShouldSampleAdaptivePlanarCell(
                                    in view,
                                    dims,
                                    x,
                                    y,
                                    z,
                                    AxisX,
                                    AxisZ,
                                    matchNormalAxis: false,
                                    AxisY
                                )
                            )
                            {
                                continue;
                            }
                        }
                        else if (mode == LocomotionMode.Surface)
                        {
                            var normal = view.SurfaceNormals[idx];
                            var dominantAxis = GetDominantNormalAxis(in normal);
                            GetTangentAxes(dominantAxis, out var axisU, out var axisV);
                            if (
                                !ShouldSampleAdaptivePlanarCell(
                                    in view,
                                    dims,
                                    x,
                                    y,
                                    z,
                                    axisU,
                                    axisV,
                                    matchNormalAxis: true,
                                    dominantAxis
                                )
                            )
                            {
                                continue;
                            }
                        }

                        _candidateCells.Add(idx);
                    }
                }

                _layerCounts[y] = _candidateCells.Count - _layerStarts[y];
            }
        }

        private static bool ShouldSampleAdaptivePlanarCell(
            in FlowFieldReadOnly view,
            int3 dims,
            int x,
            int y,
            int z,
            int axisU,
            int axisV,
            bool matchNormalAxis,
            int expectedNormalAxis
        )
        {
            var u = GetAxisValue(x, y, z, axisU);
            var v = GetAxisValue(x, y, z, axisV);
            var uEven = (u % PlanarStride) == 0;
            var vEven = (v % PlanarStride) == 0;

            if (uEven && vEven)
            {
                return true;
            }

            if (!uEven && vEven)
            {
                return !HasActiveNeighbor(
                        in view,
                        dims,
                        x,
                        y,
                        z,
                        axisU,
                        -1,
                        axisV,
                        0,
                        matchNormalAxis,
                        expectedNormalAxis
                    )
                    && !HasActiveNeighbor(
                        in view,
                        dims,
                        x,
                        y,
                        z,
                        axisU,
                        1,
                        axisV,
                        0,
                        matchNormalAxis,
                        expectedNormalAxis
                    );
            }

            if (uEven && !vEven)
            {
                return !HasActiveNeighbor(
                        in view,
                        dims,
                        x,
                        y,
                        z,
                        axisU,
                        0,
                        axisV,
                        -1,
                        matchNormalAxis,
                        expectedNormalAxis
                    )
                    && !HasActiveNeighbor(
                        in view,
                        dims,
                        x,
                        y,
                        z,
                        axisU,
                        0,
                        axisV,
                        1,
                        matchNormalAxis,
                        expectedNormalAxis
                    );
            }

            for (var du = -1; du <= 1; du++)
            {
                for (var dv = -1; dv <= 1; dv++)
                {
                    if (du == 0 && dv == 0)
                    {
                        continue;
                    }

                    if (
                        HasActiveNeighbor(
                            in view,
                            dims,
                            x,
                            y,
                            z,
                            axisU,
                            du,
                            axisV,
                            dv,
                            matchNormalAxis,
                            expectedNormalAxis
                        )
                    )
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static bool HasActiveNeighbor(
            in FlowFieldReadOnly view,
            int3 dims,
            int x,
            int y,
            int z,
            int axisU,
            int deltaU,
            int axisV,
            int deltaV,
            bool matchNormalAxis,
            int expectedNormalAxis
        )
        {
            var nx = x;
            var ny = y;
            var nz = z;
            ApplyAxisDelta(ref nx, ref ny, ref nz, axisU, deltaU);
            ApplyAxisDelta(ref nx, ref ny, ref nz, axisV, deltaV);

            if (nx < 0 || nx >= dims.x || ny < 0 || ny >= dims.y || nz < 0 || nz >= dims.z)
            {
                return false;
            }

            var idx = view.Bounds.CellToIndex(new int3(nx, ny, nz));
            if (!IsActiveCellAtIndex(in view, idx))
            {
                return false;
            }

            if (!matchNormalAxis)
            {
                return true;
            }

            var neighborNormal = view.SurfaceNormals[idx];
            return GetDominantNormalAxis(in neighborNormal) == expectedNormalAxis;
        }

        private static bool IsActiveCellAtIndex(in FlowFieldReadOnly view, int idx)
        {
            var cost = view.IntegrationField[idx];
            if (cost == 0u || cost == FlowFieldConstants.UnreachableCost)
            {
                return false;
            }

            var dir = view.FlowVectors[idx];
            return math.all(math.isfinite(dir)) && math.lengthsq(dir) >= MinDirectionLengthSq;
        }

        private static int GetDominantNormalAxis(in float3 normal)
        {
            if (!math.all(math.isfinite(normal)) || math.lengthsq(normal) < MinDirectionLengthSq)
            {
                return AxisY;
            }

            var absNormal = math.abs(normal);
            if (absNormal.y >= absNormal.x && absNormal.y >= absNormal.z)
            {
                return AxisY;
            }

            if (absNormal.x >= absNormal.y && absNormal.x >= absNormal.z)
            {
                return AxisX;
            }

            return AxisZ;
        }

        private static void GetTangentAxes(int dominantAxis, out int axisU, out int axisV)
        {
            if (dominantAxis == AxisY)
            {
                axisU = AxisX;
                axisV = AxisZ;
            }
            else if (dominantAxis == AxisX)
            {
                axisU = AxisY;
                axisV = AxisZ;
            }
            else
            {
                axisU = AxisX;
                axisV = AxisY;
            }
        }

        private static int GetAxisValue(int x, int y, int z, int axis)
        {
            if (axis == AxisX)
            {
                return x;
            }

            if (axis == AxisY)
            {
                return y;
            }

            return z;
        }

        private static void ApplyAxisDelta(ref int x, ref int y, ref int z, int axis, int delta)
        {
            if (axis == AxisX)
            {
                x += delta;
            }
            else if (axis == AxisY)
            {
                y += delta;
            }
            else
            {
                z += delta;
            }
        }

        private void AllocateLayerQuotas(int layerCount, int totalCandidates, int maxArrows)
        {
            var nonEmptyLayers = 0;
            for (var y = 0; y < layerCount; y++)
            {
                _layerQuotas[y] = 0;
                if (_layerCounts[y] > 0)
                {
                    nonEmptyLayers++;
                }
            }

            if (nonEmptyLayers == 0)
            {
                return;
            }

            if (maxArrows <= nonEmptyLayers)
            {
                var seen = 0;
                var nextPick = 0;
                for (var y = 0; y < layerCount && nextPick < maxArrows; y++)
                {
                    if (_layerCounts[y] <= 0)
                    {
                        continue;
                    }

                    // 先頭からの等間隔抽出は最上層を落とすため、その抽出は採らない。
                    var targetSeen =
                        maxArrows == 1
                            ? 0
                            : (int)(((long)nextPick * (nonEmptyLayers - 1) + (maxArrows - 1) / 2) / (maxArrows - 1));
                    if (seen == targetSeen)
                    {
                        _layerQuotas[y] = 1;
                        nextPick++;
                    }

                    seen++;
                }

                return;
            }

            var assigned = 0;
            for (var y = 0; y < layerCount; y++)
            {
                if (_layerCounts[y] > 0)
                {
                    _layerQuotas[y] = 1;
                    assigned++;
                }
            }

            var remainingBudget = maxArrows - assigned;
            var totalExcess = totalCandidates - nonEmptyLayers;
            if (remainingBudget > 0 && totalExcess > 0)
            {
                for (var y = 0; y < layerCount; y++)
                {
                    var excess = _layerCounts[y] - 1;
                    if (excess <= 0)
                    {
                        continue;
                    }

                    var extra = (int)((long)excess * remainingBudget / totalExcess);
                    if (extra > excess)
                    {
                        extra = excess;
                    }

                    _layerQuotas[y] += extra;
                    assigned += extra;
                }
            }

            var leftover = maxArrows - assigned;
            while (leftover > 0)
            {
                var progressed = false;
                for (var y = 0; y < layerCount && leftover > 0; y++)
                {
                    if (_layerQuotas[y] < _layerCounts[y])
                    {
                        _layerQuotas[y]++;
                        leftover--;
                        progressed = true;
                    }
                }

                if (!progressed)
                {
                    break;
                }
            }
        }

        private void AppendArrow(
            in FlowFieldReadOnly view,
            int cellIndex,
            float arrowLength,
            float shaftHalfWidth,
            float headHalfWidth,
            float headLength,
            Color tailColor,
            Color midColor,
            Color headColor
        )
        {
            var bounds = view.Bounds;
            var cell = bounds.IndexToCell(cellIndex);
            var center = bounds.CellToWorldCenter(cell);
            var dir = math.normalize(view.FlowVectors[cellIndex]);
            var up = new float3(0f, 1f, 0f);

            if (view.Mode == LocomotionMode.Surface)
            {
                var normal = view.SurfaceNormals[cellIndex];
                if (math.all(math.isfinite(normal)) && math.lengthsq(normal) >= MinDirectionLengthSq)
                {
                    up = math.normalize(normal);
                    center += up * SurfaceLiftOffset;
                }
            }
            else if (view.Mode == LocomotionMode.Ground)
            {
                center.y += SurfaceLiftOffset;
            }

            if (math.abs(math.dot(dir, up)) > ParallelAxisThreshold)
            {
                up = math.abs(dir.y) > ParallelAxisThreshold ? new float3(0f, 0f, 1f) : new float3(0f, 1f, 0f);
            }

            var side = math.normalize(math.cross(up, dir));
            var halfLength = arrowLength * 0.5f;
            var tail = center - dir * halfLength;
            var tip = center + dir * halfLength;
            var neck = tip - dir * headLength;

            var shaftSide = side * shaftHalfWidth;
            var headSide = side * headHalfWidth;

            var baseVertex = _vertices.Count;
            _vertices.Add(ToVector3(tail - shaftSide));
            _vertices.Add(ToVector3(tail + shaftSide));
            _vertices.Add(ToVector3(neck + shaftSide));
            _vertices.Add(ToVector3(neck - shaftSide));
            _vertices.Add(ToVector3(neck - headSide));
            _vertices.Add(ToVector3(neck + headSide));
            _vertices.Add(ToVector3(tip));

            _colors.Add(tailColor);
            _colors.Add(tailColor);
            _colors.Add(midColor);
            _colors.Add(midColor);
            _colors.Add(headColor);
            _colors.Add(headColor);
            _colors.Add(headColor);

            _indices.Add(baseVertex);
            _indices.Add(baseVertex + 1);
            _indices.Add(baseVertex + 2);
            _indices.Add(baseVertex);
            _indices.Add(baseVertex + 2);
            _indices.Add(baseVertex + 3);
            _indices.Add(baseVertex + 4);
            _indices.Add(baseVertex + 5);
            _indices.Add(baseVertex + 6);

            _renderedArrowCount++;
        }

        private static Vector3 ToVector3(float3 value)
        {
            return new Vector3(value.x, value.y, value.z);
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
                _mesh = new Mesh { name = "PathfindingFieldOverlay" };
                _mesh.MarkDynamic();
                if (_meshFilter != null)
                {
                    _meshFilter.sharedMesh = _mesh;
                }
            }
        }
    }
}
