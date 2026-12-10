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
            var nonConvexCount = 0;
            var massSum = 0f;
            for (var i = 0; i < chunks.Count; i++)
            {
                if (chunks[i].IsAnchor)
                {
                    anchorCount++;
                }

                if (!chunks[i].IsConvex)
                {
                    nonConvexCount++;
                }

                massSum += chunks[i].Mass;
            }

            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(
                $"Method: {asset.FractureMethod} | Baked Chunks: {chunks.Count} | Anchors: {anchorCount} | Non-Convex: {nonConvexCount} | Total Mass: {massSum:F2}",
                MessageType.Info
            );

            var canBake = asset.SourceModel != null && AssetDatabase.Contains(asset);
            using (new EditorGUI.DisabledScope(!canBake))
            {
                if (GUILayout.Button("Regenerate Fragments"))
                {
                    var baked = false;
                    try
                    {
                        VoronoiFractureGenerator.BakeAsset(asset);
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
        }
    }
}
