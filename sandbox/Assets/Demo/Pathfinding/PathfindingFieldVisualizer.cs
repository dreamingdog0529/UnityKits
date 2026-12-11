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
        private const int SurfaceStride = 2;
        private const int AirStride = 3;
        private const int MaxArrowCount = 2400;
        private const float ArrowLengthScale = 0.72f;
        private const float SurfaceLiftOffset = 0.12f;
        private const float TailAlpha = 0.25f;
        private const float MinDirectionLengthSq = 1e-4f;

        private readonly List<Vector3> _vertices = new List<Vector3>(MaxArrowCount * 2);
        private readonly List<Color> _colors = new List<Color>(MaxArrowCount * 2);
        private readonly List<int> _indices = new List<int>(MaxArrowCount * 2);

        private MeshFilter _meshFilter;
        private MeshRenderer _meshRenderer;
        private Mesh _mesh;

        public int RenderedSegmentCount => _vertices.Count / 2;

        private void Awake()
        {
            EnsureMesh();
        }

        private void OnDestroy()
        {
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
            _vertices.Clear();
            _colors.Clear();
            _indices.Clear();
            _mesh.Clear();
            if (_meshRenderer != null)
            {
                _meshRenderer.enabled = false;
            }
        }

        public void RebuildFromField(FlowFieldWorld field, Color baseColor)
        {
            EnsureMesh();
            _vertices.Clear();
            _colors.Clear();
            _indices.Clear();

            if (field == null)
            {
                _mesh.Clear();
                _meshRenderer.enabled = false;
                return;
            }

            var view = field.AsReadOnly();
            var bounds = view.Bounds;
            var dims = bounds.Dimensions;
            var stride = view.Mode == LocomotionMode.Air ? AirStride : SurfaceStride;
            var arrowLength = bounds.CellSize * ArrowLengthScale;
            var tailColor = new Color(baseColor.r, baseColor.g, baseColor.b, TailAlpha);
            var headColor = new Color(baseColor.r, baseColor.g, baseColor.b, 1f);

            var arrowCount = 0;
            for (var y = 0; y < dims.y && arrowCount < MaxArrowCount; y += stride)
            {
                for (var z = 0; z < dims.z && arrowCount < MaxArrowCount; z += stride)
                {
                    for (var x = 0; x < dims.x && arrowCount < MaxArrowCount; x += stride)
                    {
                        var cell = new int3(x, y, z);
                        var idx = bounds.CellToIndex(cell);
                        var cost = view.IntegrationField[idx];
                        if (cost == 0u || cost == FlowFieldConstants.UnreachableCost)
                        {
                            continue;
                        }

                        var dir = view.FlowVectors[idx];
                        if (math.lengthsq(dir) < MinDirectionLengthSq)
                        {
                            continue;
                        }

                        var center = bounds.CellToWorldCenter(cell);
                        if (view.Mode == LocomotionMode.Surface)
                        {
                            var normal = view.SurfaceNormals[idx];
                            if (math.lengthsq(normal) > MinDirectionLengthSq)
                            {
                                center += math.normalize(normal) * SurfaceLiftOffset;
                            }
                        }
                        else if (view.Mode == LocomotionMode.Ground)
                        {
                            center.y += SurfaceLiftOffset;
                        }

                        var start = new Vector3(center.x, center.y, center.z);
                        var normDir = math.normalize(dir);
                        var end = start + new Vector3(normDir.x, normDir.y, normDir.z) * arrowLength;

                        var baseVertex = _vertices.Count;
                        _vertices.Add(start);
                        _vertices.Add(end);
                        _colors.Add(tailColor);
                        _colors.Add(headColor);
                        _indices.Add(baseVertex);
                        _indices.Add(baseVertex + 1);
                        arrowCount++;
                    }
                }
            }

            _mesh.Clear();
            if (_vertices.Count == 0)
            {
                _meshRenderer.enabled = false;
                return;
            }

            _mesh.SetVertices(_vertices);
            _mesh.SetColors(_colors);
            _mesh.SetIndices(_indices, MeshTopology.Lines, 0);
            _mesh.RecalculateBounds();
            _meshRenderer.enabled = true;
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
                _meshFilter.sharedMesh = _mesh;
            }
        }
    }
}
