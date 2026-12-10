using System;
using UnityEditor;
using UnityEngine;

namespace UnityKits.Destruction.Editor
{
    public sealed class MeshFractureBakerWindow : EditorWindow
    {
        private const string WindowTitle = "Mesh Fracture Baker";
        private const float MinWindowWidth = 420f;
        private const float MinWindowHeight = 520f;
        private const float ChunkListMaxHeight = 220f;
        private const float SelectButtonWidth = 60f;

        private FracturedMeshAsset _targetAsset;
        private SerializedObject _serializedAsset;
        private FractureBakeSummary _cachedSummary;
        private int _cachedChunkCount = -1;
        private FractureMethodKind _cachedMethod;
        private FractureBakeOptions _newAssetOptions = FractureBakeOptions.Default;
        private string _newAssetPath = "Assets/FracturedMeshAsset.asset";
        private Vector2 _mainScrollPosition;
        private Vector2 _chunkListScrollPosition;
        private string _statusMessage;
        private MessageType _statusMessageType = MessageType.None;

        [MenuItem("Window/UnityKits/Destruction/Mesh Fracture Baker")]
        public static void Open()
        {
            var window = GetWindow<MeshFractureBakerWindow>(WindowTitle);
            window.minSize = new Vector2(MinWindowWidth, MinWindowHeight);
            window.Show();
        }

        public static void OpenWithAsset(FracturedMeshAsset asset)
        {
            var window = GetWindow<MeshFractureBakerWindow>(WindowTitle);
            window.minSize = new Vector2(MinWindowWidth, MinWindowHeight);
            window.SetTargetAsset(asset);
            window.Show();
        }

        public void SetTargetAsset(FracturedMeshAsset asset)
        {
            DisposeSerializedAsset();
            _targetAsset = asset;
            if (asset != null)
            {
                _serializedAsset = new SerializedObject(asset);
                RefreshSummaryCache(asset);
            }
            else
            {
                _cachedSummary = default;
                _cachedChunkCount = -1;
            }

            _statusMessage = null;
            _statusMessageType = MessageType.None;
            Repaint();
        }

        private void OnDisable()
        {
            DisposeSerializedAsset();
        }

        private void OnDestroy()
        {
            DisposeSerializedAsset();
        }

        private void OnGUI()
        {
            _mainScrollPosition = EditorGUILayout.BeginScrollView(_mainScrollPosition);

            EditorGUILayout.LabelField("Mesh Fracture Baker", EditorStyles.boldLabel);
            DrawTargetAssetBar();

            EditorGUILayout.Space();
            if (_targetAsset != null)
            {
                DrawExistingAssetSection();
            }
            else
            {
                DrawNewAssetSection();
            }

            if (!string.IsNullOrEmpty(_statusMessage))
            {
                EditorGUILayout.Space();
                EditorGUILayout.HelpBox(_statusMessage, _statusMessageType);
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawTargetAssetBar()
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var nextAsset = (FracturedMeshAsset)
                    EditorGUILayout.ObjectField("Target Asset", _targetAsset, typeof(FracturedMeshAsset), false);
                if (nextAsset != _targetAsset)
                {
                    SetTargetAsset(nextAsset);
                }

                if (_targetAsset != null && GUILayout.Button("Ping", GUILayout.Width(SelectButtonWidth)))
                {
                    EditorGUIUtility.PingObject(_targetAsset);
                }
            }
        }

        private void DrawExistingAssetSection()
        {
            if (_serializedAsset == null || _serializedAsset.targetObject != _targetAsset)
            {
                DisposeSerializedAsset();
                _serializedAsset = new SerializedObject(_targetAsset);
                RefreshSummaryCache(_targetAsset);
            }

            _serializedAsset.Update();
            FracturedMeshAssetEditor.DrawAssetProperties(_serializedAsset);
            _serializedAsset.ApplyModifiedProperties();

            EditorGUILayout.Space();
            var canBake = _targetAsset.SourceModel != null && AssetDatabase.Contains(_targetAsset);
            using (new EditorGUI.DisabledScope(!canBake))
            {
                if (GUILayout.Button("Bake Fragments"))
                {
                    ExecuteBake(_targetAsset);
                }
            }

            if (_cachedChunkCount != _targetAsset.Chunks.Count || _cachedMethod != _targetAsset.FractureMethod)
            {
                RefreshSummaryCache(_targetAsset);
            }

            FracturedMeshAssetEditor.DrawSummaryBox(_cachedSummary);
            DrawBakedChunksList(_targetAsset);
        }

        private void DrawNewAssetSection()
        {
            EditorGUILayout.HelpBox(
                "Assign an existing FracturedMeshAsset above, or configure parameters below to create and bake a new asset.",
                MessageType.Info
            );

            EditorGUILayout.LabelField("New Asset Source", EditorStyles.boldLabel);
            _newAssetOptions.SourceModel = (GameObject)
                EditorGUILayout.ObjectField("Source Model", _newAssetOptions.SourceModel, typeof(GameObject), false);
            _newAssetOptions.ExteriorMaterial = (Material)
                EditorGUILayout.ObjectField(
                    "Exterior Material",
                    _newAssetOptions.ExteriorMaterial,
                    typeof(Material),
                    false
                );

            using (new EditorGUILayout.HorizontalScope())
            {
                _newAssetPath = EditorGUILayout.TextField("Save Path", _newAssetPath);
                if (GUILayout.Button("Browse", GUILayout.Width(SelectButtonWidth)))
                {
                    var defaultName =
                        _newAssetOptions.SourceModel != null
                            ? $"{_newAssetOptions.SourceModel.name}_{_newAssetOptions.FractureMethod}"
                            : "FracturedMeshAsset";
                    var picked = EditorUtility.SaveFilePanelInProject(
                        "Save Fractured Mesh Asset",
                        defaultName,
                        "asset",
                        "Choose a location for the baked FracturedMeshAsset."
                    );
                    if (!string.IsNullOrEmpty(picked))
                    {
                        _newAssetPath = picked;
                    }

                    GUIUtility.ExitGUI();
                }
            }

            if (!string.IsNullOrWhiteSpace(_newAssetPath))
            {
                var existingAtPath = AssetDatabase.LoadMainAssetAtPath(_newAssetPath.Trim().Replace('\\', '/'));
                if (existingAtPath is FracturedMeshAsset)
                {
                    EditorGUILayout.HelpBox(
                        $"An existing FracturedMeshAsset at '{_newAssetPath}' will be overwritten.",
                        MessageType.Warning
                    );
                }
                else if (existingAtPath != null)
                {
                    EditorGUILayout.HelpBox(
                        $"Path '{_newAssetPath}' already contains a '{existingAtPath.GetType().Name}' asset. Choose a different path.",
                        MessageType.Error
                    );
                }
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Fracture Method", EditorStyles.boldLabel);
            _newAssetOptions.FractureMethod = (FractureMethodKind)
                EditorGUILayout.EnumPopup("Method", _newAssetOptions.FractureMethod);
            DrawNewAssetMethodParameters();

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Bake Settings", EditorStyles.boldLabel);
            _newAssetOptions.UniformScale = SanitizeMinFloat(
                EditorGUILayout.FloatField("Uniform Scale", _newAssetOptions.UniformScale),
                FracturedMeshAsset.MinUniformScale,
                FracturedMeshAsset.DefaultUniformScale
            );
            _newAssetOptions.TotalMass = SanitizeMinFloat(
                EditorGUILayout.FloatField("Total Mass", _newAssetOptions.TotalMass),
                FracturedMeshAsset.MinTotalMass,
                FracturedMeshAsset.DefaultTotalMass
            );
            _newAssetOptions.DefaultStrainThreshold = SanitizeMinFloat(
                EditorGUILayout.FloatField("Default Strain Threshold", _newAssetOptions.DefaultStrainThreshold),
                FracturedMeshAsset.MinStrainThreshold,
                FracturedMeshAsset.DefaultChunkStrainThreshold
            );
            _newAssetOptions.AnchorHeightThreshold = SanitizeMinFloat(
                EditorGUILayout.FloatField("Anchor Height Threshold", _newAssetOptions.AnchorHeightThreshold),
                0f,
                FracturedMeshAsset.DefaultAnchorHeightThreshold
            );
            _newAssetOptions.InteriorCapUv = EditorGUILayout.Vector2Field(
                "Interior Cap UV",
                _newAssetOptions.InteriorCapUv
            );

            EditorGUILayout.Space();
            var canCreate = _newAssetOptions.SourceModel != null && !string.IsNullOrWhiteSpace(_newAssetPath);
            using (new EditorGUI.DisabledScope(!canCreate))
            {
                if (GUILayout.Button("Create & Bake Asset"))
                {
                    ExecuteCreateAndBake();
                }
            }
        }

        private void DrawNewAssetMethodParameters()
        {
            switch (_newAssetOptions.FractureMethod)
            {
                case FractureMethodKind.Voronoi:
                    _newAssetOptions.PieceCount = EditorGUILayout.IntSlider(
                        "Piece Count",
                        _newAssetOptions.PieceCount,
                        FracturedMeshAsset.MinPieceCount,
                        FracturedMeshAsset.MaxPieceCount
                    );
                    _newAssetOptions.RandomSeed = EditorGUILayout.IntField("Random Seed", _newAssetOptions.RandomSeed);
                    break;
                case FractureMethodKind.PlaneSlicing:
                    _newAssetOptions.PieceCount = EditorGUILayout.IntSlider(
                        "Piece Count",
                        _newAssetOptions.PieceCount,
                        FracturedMeshAsset.MinPieceCount,
                        FracturedMeshAsset.MaxPieceCount
                    );
                    _newAssetOptions.PlaneAngleJitter = EditorGUILayout.Slider(
                        "Angle Jitter",
                        _newAssetOptions.PlaneAngleJitter,
                        0f,
                        FracturedMeshAsset.MaxPlaneAngleJitter
                    );
                    _newAssetOptions.RandomSeed = EditorGUILayout.IntField("Random Seed", _newAssetOptions.RandomSeed);
                    break;
                case FractureMethodKind.Radial:
                    _newAssetOptions.RadialCenterNormalized = EditorGUILayout.Vector3Field(
                        "Impact Center (Normalized)",
                        _newAssetOptions.RadialCenterNormalized
                    );
                    _newAssetOptions.RadialSpokeCount = EditorGUILayout.IntSlider(
                        "Spoke Count",
                        _newAssetOptions.RadialSpokeCount,
                        FracturedMeshAsset.MinRadialSpokeCount,
                        FracturedMeshAsset.MaxRadialSpokeCount
                    );
                    _newAssetOptions.RadialRingCount = EditorGUILayout.IntSlider(
                        "Ring Count",
                        _newAssetOptions.RadialRingCount,
                        FracturedMeshAsset.MinRadialRingCount,
                        FracturedMeshAsset.MaxRadialRingCount
                    );
                    _newAssetOptions.RadialDepthSlices = EditorGUILayout.IntSlider(
                        "Depth Slices",
                        _newAssetOptions.RadialDepthSlices,
                        FracturedMeshAsset.MinRadialDepthSlices,
                        FracturedMeshAsset.MaxRadialDepthSlices
                    );
                    _newAssetOptions.RadialAngleJitter = EditorGUILayout.Slider(
                        "Angle Jitter",
                        _newAssetOptions.RadialAngleJitter,
                        0f,
                        FracturedMeshAsset.MaxRadialAngleJitter
                    );
                    _newAssetOptions.RandomSeed = EditorGUILayout.IntField("Random Seed", _newAssetOptions.RandomSeed);
                    break;
                case FractureMethodKind.BrickGrid:
                    var divisions = EditorGUILayout.Vector3IntField(
                        "Grid Divisions",
                        _newAssetOptions.BrickGridDivisions
                    );
                    _newAssetOptions.BrickGridDivisions = new Vector3Int(
                        Mathf.Clamp(
                            divisions.x,
                            FracturedMeshAsset.MinGridDivision,
                            FracturedMeshAsset.MaxGridDivision
                        ),
                        Mathf.Clamp(
                            divisions.y,
                            FracturedMeshAsset.MinGridDivision,
                            FracturedMeshAsset.MaxGridDivision
                        ),
                        Mathf.Clamp(divisions.z, FracturedMeshAsset.MinGridDivision, FracturedMeshAsset.MaxGridDivision)
                    );
                    _newAssetOptions.RunningBondOffset = EditorGUILayout.Slider(
                        "Running Bond Offset",
                        _newAssetOptions.RunningBondOffset,
                        0f,
                        FracturedMeshAsset.MaxRunningBondOffset
                    );
                    break;
                case FractureMethodKind.Splinter:
                    _newAssetOptions.PieceCount = EditorGUILayout.IntSlider(
                        "Piece Count",
                        _newAssetOptions.PieceCount,
                        FracturedMeshAsset.MinPieceCount,
                        FracturedMeshAsset.MaxPieceCount
                    );
                    _newAssetOptions.FiberDirection = EditorGUILayout.Vector3Field(
                        "Fiber Direction",
                        _newAssetOptions.FiberDirection
                    );
                    _newAssetOptions.FiberElongation = EditorGUILayout.Slider(
                        "Fiber Elongation",
                        _newAssetOptions.FiberElongation,
                        FracturedMeshAsset.MinFiberElongation,
                        FracturedMeshAsset.MaxFiberElongation
                    );
                    _newAssetOptions.RandomSeed = EditorGUILayout.IntField("Random Seed", _newAssetOptions.RandomSeed);
                    break;
                case FractureMethodKind.NoiseCutter:
                    _newAssetOptions.PieceCount = EditorGUILayout.IntSlider(
                        "Piece Count",
                        Mathf.Clamp(
                            _newAssetOptions.PieceCount,
                            FracturedMeshAsset.MinPieceCount,
                            FracturedMeshAsset.MaxNoiseCutterPieces
                        ),
                        FracturedMeshAsset.MinPieceCount,
                        FracturedMeshAsset.MaxNoiseCutterPieces
                    );
                    _newAssetOptions.NoiseIrregularity = EditorGUILayout.Slider(
                        "Irregularity",
                        _newAssetOptions.NoiseIrregularity,
                        0f,
                        1f
                    );
                    _newAssetOptions.NoiseSurfaceSubdivisions = EditorGUILayout.IntSlider(
                        "Surface Subdivisions",
                        _newAssetOptions.NoiseSurfaceSubdivisions,
                        FracturedMeshAsset.MinNoiseSurfaceSubdivisions,
                        FracturedMeshAsset.MaxNoiseSurfaceSubdivisions
                    );
                    _newAssetOptions.RandomSeed = EditorGUILayout.IntField("Random Seed", _newAssetOptions.RandomSeed);
                    break;
            }
        }

        private void DrawBakedChunksList(FracturedMeshAsset asset)
        {
            var chunks = asset.Chunks;
            if (chunks.Count == 0)
            {
                return;
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField($"Baked Chunks ({chunks.Count})", EditorStyles.boldLabel);
            _chunkListScrollPosition = EditorGUILayout.BeginScrollView(
                _chunkListScrollPosition,
                GUILayout.MaxHeight(ChunkListMaxHeight)
            );

            for (var i = 0; i < chunks.Count; i++)
            {
                var chunk = chunks[i];
                var mesh = chunk.Mesh;
                var vertexCount = mesh != null ? mesh.vertexCount : 0;
                var anchorLabel = chunk.IsAnchor ? "Anchor" : "Dynamic";
                var convexLabel = chunk.IsConvex ? "Convex" : "Non-Convex";

                using (new EditorGUILayout.HorizontalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField(
                        $"#{i:D3} | V:{vertexCount} | M:{chunk.Mass:F2} | {anchorLabel} | {convexLabel}",
                        EditorStyles.miniLabel
                    );
                    using (new EditorGUI.DisabledScope(mesh == null))
                    {
                        if (GUILayout.Button("Select", GUILayout.Width(SelectButtonWidth)))
                        {
                            Selection.activeObject = mesh;
                            EditorGUIUtility.PingObject(mesh);
                        }
                    }
                }
            }

            EditorGUILayout.EndScrollView();
        }

        private void ExecuteBake(FracturedMeshAsset asset)
        {
            var completed = false;
            try
            {
                _cachedSummary = MeshFractureBaker.BakeAsset(asset);
                _cachedChunkCount = asset.Chunks.Count;
                _cachedMethod = asset.FractureMethod;
                _serializedAsset?.Update();
                _statusMessage =
                    $"Baked {_cachedSummary.ChunkCount} chunks ({_cachedSummary.Method}), Anchors: {_cachedSummary.AnchorCount}, Vertices: {_cachedSummary.TotalVertexCount}.";
                _statusMessageType = MessageType.Info;
                Selection.activeObject = asset;
                EditorGUIUtility.PingObject(asset);
                completed = true;
            }
            catch (ExitGUIException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _statusMessage = ex.Message;
                _statusMessageType = MessageType.Error;
                Debug.LogException(ex, asset);
            }

            if (completed)
            {
                GUIUtility.ExitGUI();
            }
        }

        private void ExecuteCreateAndBake()
        {
            var completed = false;
            try
            {
                var asset = MeshFractureBaker.CreateAndBakeAsset(_newAssetPath, _newAssetOptions);
                SetTargetAsset(asset);
                _statusMessage =
                    $"Created and baked '{_newAssetPath}': {_cachedSummary.ChunkCount} chunks ({_cachedSummary.Method}), Anchors: {_cachedSummary.AnchorCount}.";
                _statusMessageType = MessageType.Info;
                Selection.activeObject = asset;
                EditorGUIUtility.PingObject(asset);
                completed = true;
            }
            catch (ExitGUIException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _statusMessage = ex.Message;
                _statusMessageType = MessageType.Error;
                Debug.LogException(ex);
            }

            if (completed)
            {
                GUIUtility.ExitGUI();
            }
        }

        private void RefreshSummaryCache(FracturedMeshAsset asset)
        {
            _cachedSummary = MeshFractureBaker.Summarize(asset);
            _cachedChunkCount = asset.Chunks.Count;
            _cachedMethod = asset.FractureMethod;
        }

        private void DisposeSerializedAsset()
        {
            if (_serializedAsset != null)
            {
                _serializedAsset.Dispose();
                _serializedAsset = null;
            }
        }

        private static float SanitizeMinFloat(float value, float min, float fallback)
        {
            return float.IsFinite(value) ? Mathf.Max(min, value) : fallback;
        }
    }
}
