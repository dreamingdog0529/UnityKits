using System;
using UnityEditor;
using UnityEngine;

namespace UnityKits.Destruction.Editor
{
    [CustomEditor(typeof(FracturedMeshAsset))]
    internal sealed class FracturedMeshAssetEditor : UnityEditor.Editor
    {
        private FractureBakeSummary _cachedSummary;
        private bool _summaryInitialized;
        private int _cachedChunkCount = -1;
        private FractureMethodKind _cachedMethod;

        private void OnEnable()
        {
            RefreshSummaryCache();
        }

        public override void OnInspectorGUI()
        {
            var asset = target as FracturedMeshAsset;
            if (asset == null)
            {
                return;
            }

            serializedObject.Update();
            DrawAssetProperties(serializedObject);
            serializedObject.ApplyModifiedProperties();

            if (
                !_summaryInitialized
                || _cachedChunkCount != asset.Chunks.Count
                || _cachedMethod != asset.FractureMethod
            )
            {
                RefreshSummaryCache();
            }

            DrawSummaryBox(_cachedSummary);

            EditorGUILayout.Space();
            using (new EditorGUILayout.HorizontalScope())
            {
                var canBake = asset.SourceModel != null && AssetDatabase.Contains(asset);
                using (new EditorGUI.DisabledScope(!canBake))
                {
                    if (GUILayout.Button("Bake Fragments"))
                    {
                        var baked = false;
                        try
                        {
                            _cachedSummary = MeshFractureBaker.BakeAsset(asset);
                            _cachedChunkCount = asset.Chunks.Count;
                            _cachedMethod = asset.FractureMethod;
                            _summaryInitialized = true;
                            serializedObject.Update();
                            baked = true;
                        }
                        catch (ExitGUIException)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            Debug.LogException(ex, asset);
                        }

                        if (baked)
                        {
                            GUIUtility.ExitGUI();
                        }
                    }
                }

                if (GUILayout.Button("Open Mesh Fracture Baker"))
                {
                    MeshFractureBakerWindow.OpenWithAsset(asset);
                }
            }
        }

        internal static void DrawAssetProperties(SerializedObject serializedAsset)
        {
            EditorGUILayout.LabelField("Source", EditorStyles.boldLabel);
            DrawAssetOnlyObjectField(serializedAsset.FindProperty("_sourceModel"), typeof(GameObject));
            DrawAssetOnlyObjectField(serializedAsset.FindProperty("_exteriorMaterial"), typeof(Material));

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Fracture Method", EditorStyles.boldLabel);
            var methodProp = serializedAsset.FindProperty("_fractureMethod");
            EditorGUILayout.PropertyField(methodProp);

            var method = (FractureMethodKind)methodProp.intValue;
            DrawMethodSpecificProperties(serializedAsset, method);

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Bake Settings", EditorStyles.boldLabel);
            EditorGUILayout.PropertyField(serializedAsset.FindProperty("_uniformScale"));
            EditorGUILayout.PropertyField(serializedAsset.FindProperty("_totalMass"));
            EditorGUILayout.PropertyField(serializedAsset.FindProperty("_defaultStrainThreshold"));
            EditorGUILayout.PropertyField(serializedAsset.FindProperty("_anchorHeightThreshold"));
            EditorGUILayout.PropertyField(serializedAsset.FindProperty("_interiorCapUv"));

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Baked Metadata", EditorStyles.boldLabel);
            using (new EditorGUI.DisabledScope(true))
            {
                EditorGUILayout.PropertyField(serializedAsset.FindProperty("_sourceBoundsCenter"));
                EditorGUILayout.PropertyField(serializedAsset.FindProperty("_sourceBoundsSize"));
                EditorGUILayout.PropertyField(serializedAsset.FindProperty("_sourceNormalizationOffset"));
                EditorGUILayout.PropertyField(serializedAsset.FindProperty("_chunks"), includeChildren: false);
            }
        }

        internal static void DrawSummaryBox(in FractureBakeSummary summary)
        {
            EditorGUILayout.Space();
            if (!summary.HasValidBakedData)
            {
                EditorGUILayout.HelpBox(
                    summary.ChunkCount == 0
                        ? "Not baked yet. Assign a Source Model and click 'Bake Fragments'."
                        : $"Baked chunks contain missing meshes ({summary.ValidMeshChunkCount}/{summary.ChunkCount}). Re-bake required.",
                    MessageType.Warning
                );
                return;
            }

            EditorGUILayout.HelpBox(
                $"Method: {summary.Method} | Chunks: {summary.ChunkCount} | Anchors: {summary.AnchorCount} | Non-Convex: {summary.NonConvexCount}\n"
                    + $"Total Mass: {summary.TotalMass:F2} | Vertices: {summary.TotalVertexCount} | Triangles: {summary.TotalTriangleCount}",
                MessageType.Info
            );
        }

        private void RefreshSummaryCache()
        {
            var asset = target as FracturedMeshAsset;
            if (asset == null)
            {
                _cachedSummary = default;
                _cachedChunkCount = -1;
                _summaryInitialized = false;
                return;
            }

            _cachedSummary = MeshFractureBaker.Summarize(asset);
            _cachedChunkCount = asset.Chunks.Count;
            _cachedMethod = asset.FractureMethod;
            _summaryInitialized = true;
        }

        private static void DrawAssetOnlyObjectField(SerializedProperty property, Type objectType)
        {
            var rect = EditorGUILayout.GetControlRect();
            var label = EditorGUI.BeginProperty(rect, new GUIContent(property.displayName), property);
            EditorGUI.BeginChangeCheck();
            var assigned = EditorGUI.ObjectField(rect, label, property.objectReferenceValue, objectType, false);
            if (EditorGUI.EndChangeCheck())
            {
                property.objectReferenceValue = assigned;
            }

            EditorGUI.EndProperty();
        }

        private static void DrawMethodSpecificProperties(SerializedObject serializedAsset, FractureMethodKind method)
        {
            switch (method)
            {
                case FractureMethodKind.Voronoi:
                    EditorGUILayout.PropertyField(serializedAsset.FindProperty("_pieceCount"));
                    EditorGUILayout.PropertyField(serializedAsset.FindProperty("_randomSeed"));
                    break;
                case FractureMethodKind.PlaneSlicing:
                    EditorGUILayout.PropertyField(serializedAsset.FindProperty("_pieceCount"));
                    EditorGUILayout.PropertyField(serializedAsset.FindProperty("_planeAngleJitter"));
                    EditorGUILayout.PropertyField(serializedAsset.FindProperty("_randomSeed"));
                    break;
                case FractureMethodKind.Radial:
                    EditorGUILayout.PropertyField(serializedAsset.FindProperty("_radialCenterNormalized"));
                    EditorGUILayout.PropertyField(serializedAsset.FindProperty("_radialSpokeCount"));
                    EditorGUILayout.PropertyField(serializedAsset.FindProperty("_radialRingCount"));
                    EditorGUILayout.PropertyField(serializedAsset.FindProperty("_radialDepthSlices"));
                    EditorGUILayout.PropertyField(serializedAsset.FindProperty("_radialAngleJitter"));
                    EditorGUILayout.PropertyField(serializedAsset.FindProperty("_randomSeed"));
                    break;
                case FractureMethodKind.BrickGrid:
                    EditorGUILayout.PropertyField(serializedAsset.FindProperty("_brickGridDivisions"));
                    EditorGUILayout.PropertyField(serializedAsset.FindProperty("_runningBondOffset"));
                    break;
                case FractureMethodKind.Splinter:
                    EditorGUILayout.PropertyField(serializedAsset.FindProperty("_pieceCount"));
                    EditorGUILayout.PropertyField(serializedAsset.FindProperty("_fiberDirection"));
                    EditorGUILayout.PropertyField(serializedAsset.FindProperty("_fiberElongation"));
                    EditorGUILayout.PropertyField(serializedAsset.FindProperty("_randomSeed"));
                    break;
                case FractureMethodKind.NoiseCutter:
                    var pieceCountProp = serializedAsset.FindProperty("_pieceCount");
                    var rect = EditorGUILayout.GetControlRect();
                    var label = EditorGUI.BeginProperty(
                        rect,
                        new GUIContent(pieceCountProp.displayName),
                        pieceCountProp
                    );
                    EditorGUI.BeginChangeCheck();
                    var clamped = Mathf.Clamp(
                        pieceCountProp.intValue,
                        FracturedMeshAsset.MinPieceCount,
                        FracturedMeshAsset.MaxNoiseCutterPieces
                    );
                    var nextValue = EditorGUI.IntSlider(
                        rect,
                        label,
                        clamped,
                        FracturedMeshAsset.MinPieceCount,
                        FracturedMeshAsset.MaxNoiseCutterPieces
                    );
                    if (EditorGUI.EndChangeCheck())
                    {
                        pieceCountProp.intValue = nextValue;
                    }

                    EditorGUI.EndProperty();
                    EditorGUILayout.PropertyField(serializedAsset.FindProperty("_noiseIrregularity"));
                    EditorGUILayout.PropertyField(serializedAsset.FindProperty("_noiseSurfaceSubdivisions"));
                    EditorGUILayout.PropertyField(serializedAsset.FindProperty("_randomSeed"));
                    break;
            }
        }
    }
}
