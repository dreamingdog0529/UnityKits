using Unity.Mathematics;
using UnityEditor;
using UnityEditorInternal;
using UnityEngine;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.Internal;

namespace UnityKits.Pathfinding.Editor
{
    public sealed class NavigationVolumeBakerWindow : EditorWindow
    {
        private NavigationVolumeAsset _targetAsset;
        private Bounds _bakeBounds = new(Vector3.zero, new Vector3(16f, 8f, 16f));
        private float _voxelSize = 0.5f;
        private LayerMask _layerMask = ~0;

        [MenuItem("Window/UnityKits/Pathfinding/Volume Baker")]
        public static void Open() => GetWindow<NavigationVolumeBakerWindow>("Pathfinding Baker");

        private void OnGUI()
        {
            EditorGUILayout.LabelField("Navigation Volume Baker", EditorStyles.boldLabel);
            _targetAsset = (NavigationVolumeAsset)
                EditorGUILayout.ObjectField("Target Asset", _targetAsset, typeof(NavigationVolumeAsset), false);
            _bakeBounds = EditorGUILayout.BoundsField("Bake Bounds", _bakeBounds);
            _voxelSize = EditorGUILayout.Slider("Voxel Size", _voxelSize, 0.1f, 2.0f);
            _layerMask = LayerMaskField("Layer Mask", _layerMask);

            using (new EditorGUI.DisabledScope(_targetAsset == null))
            {
                if (GUILayout.Button("Bake Active Scene"))
                {
                    BakeIntoAsset(_targetAsset, _bakeBounds, _voxelSize, _layerMask.value);
                }
            }
        }

        private static LayerMask LayerMaskField(string label, LayerMask layerMask)
        {
            var layers = InternalEditorUtility.layers;
            var maskWithoutEmpty = 0;
            for (var i = 0; i < layers.Length; i++)
            {
                var layerIndex = LayerMask.NameToLayer(layers[i]);
                if (layerIndex >= 0 && (layerMask.value & (1 << layerIndex)) != 0)
                {
                    maskWithoutEmpty |= 1 << i;
                }
            }

            maskWithoutEmpty = EditorGUILayout.MaskField(label, maskWithoutEmpty, layers);
            if (maskWithoutEmpty == -1)
            {
                return ~0;
            }

            var resultMask = 0;
            for (var i = 0; i < layers.Length; i++)
            {
                if ((maskWithoutEmpty & (1 << i)) != 0)
                {
                    var layerIndex = LayerMask.NameToLayer(layers[i]);
                    if (layerIndex >= 0)
                    {
                        resultMask |= 1 << layerIndex;
                    }
                }
            }

            return resultMask;
        }

        public static void BakeIntoAsset(
            NavigationVolumeAsset asset,
            Bounds worldBounds,
            float voxelSize,
            int layerMask = ~0
        )
        {
            using var volume = VolumeBaker.BakeFromPhysicsScene(worldBounds, voxelSize, layerMask);
            asset.SaveFrom(volume);
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
        }
    }

    [CustomEditor(typeof(PathfindingHost))]
    internal sealed class PathfindingHostEditor : UnityEditor.Editor
    {
        private bool _showGroundGizmos;
        private bool _showSurfaceGizmos;
        private bool _showAirGizmos;

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Scene Gizmo Layers", EditorStyles.boldLabel);
            _showGroundGizmos = EditorGUILayout.Toggle("Ground Layer", _showGroundGizmos);
            _showSurfaceGizmos = EditorGUILayout.Toggle("Surface Layer", _showSurfaceGizmos);
            _showAirGizmos = EditorGUILayout.Toggle("Air Layer", _showAirGizmos);

            var host = (PathfindingHost)target;
            if (host.VolumeAsset != null && GUILayout.Button("Open Volume Baker"))
            {
                NavigationVolumeBakerWindow.Open();
            }
        }

        private void OnSceneGUI()
        {
            if (!_showGroundGizmos && !_showSurfaceGizmos && !_showAirGizmos)
            {
                return;
            }

            var host = (PathfindingHost)target;
            if (!host.HasWorld)
            {
                return;
            }

            var vol = host.World.Volume;
            var minV = vol.MinChunk * VoxelGridCoord.ChunkSize;
            var maxV = (vol.MaxChunk + new int3(1)) * VoxelGridCoord.ChunkSize - new int3(1);
            var drawn = 0;
            const int maxDraw = 2048;

            for (var z = minV.z; z <= maxV.z && drawn < maxDraw; z++)
            {
                for (var y = minV.y; y <= maxV.y && drawn < maxDraw; y++)
                {
                    for (var x = minV.x; x <= maxV.x && drawn < maxDraw; x++)
                    {
                        var v = new int3(x, y, z);
                        var cell = vol.GetDynamicCell(v);
                        if (!cell.IsEmpty)
                        {
                            continue;
                        }

                        var pos = (Vector3)VoxelMathUnity.VoxelCenterToWorld(v, vol.Origin, vol.VoxelSize);
                        if (_showGroundGizmos && (cell.SurfaceMask & VoxelCell.SurfaceNegY) != 0)
                        {
                            Handles.color = new Color(0.2f, 0.9f, 0.3f, 0.5f);
                            Handles.DrawWireCube(pos, Vector3.one * (vol.VoxelSize * 0.4f));
                            drawn++;
                        }
                        else if (_showSurfaceGizmos && cell.SurfaceMask != 0)
                        {
                            Handles.color = new Color(1.0f, 0.6f, 0.1f, 0.5f);
                            Handles.DrawWireCube(pos, Vector3.one * (vol.VoxelSize * 0.35f));
                            drawn++;
                        }
                        else if (_showAirGizmos && cell.SurfaceMask == 0 && cell.Clearance >= 2)
                        {
                            Handles.color = new Color(0.2f, 0.7f, 1.0f, 0.25f);
                            Handles.DrawWireCube(pos, Vector3.one * (vol.VoxelSize * 0.25f));
                            drawn++;
                        }
                    }
                }
            }
        }
    }
}
