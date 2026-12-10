using System;
using UnityEditor;
using UnityEngine;

namespace UnityKits.Destruction.Sandbox.Editor
{
    [CustomEditor(typeof(VoronoiFractureAsset))]
    public sealed class VoronoiFractureAssetEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();

            var asset = (VoronoiFractureAsset)target;
            var chunks = asset.Chunks;
            var anchorCount = 0;
            var massSum = 0f;
            for (var i = 0; i < chunks.Count; i++)
            {
                if (chunks[i].IsAnchor)
                {
                    anchorCount++;
                }

                massSum += chunks[i].Mass;
            }

            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(
                $"Baked Chunks: {chunks.Count} | Anchors: {anchorCount} | Total Mass: {massSum:F2}",
                MessageType.Info
            );

            var canBake = asset.SourceModel != null && AssetDatabase.Contains(asset);
            using (new EditorGUI.DisabledScope(!canBake))
            {
                if (GUILayout.Button("Regenerate Fragments"))
                {
                    try
                    {
                        VoronoiFractureGenerator.BakeAsset(asset);
                        serializedObject.Update();
                        GUIUtility.ExitGUI();
                    }
                    catch (Exception ex)
                    {
                        Debug.LogException(ex, asset);
                    }
                }
            }
        }
    }
}
