using UnityEngine;
using UnityKits.Sandbox.DemoCommon;

namespace UnityKits.Sandbox.DestructionDemo
{
    internal enum VoronoiDemoGuiCommand
    {
        None,
        SelectMethod,
        BlastCenter,
        Reset,
    }

    internal static class VoronoiDemoGui
    {
        internal const float PanelWidth = 320f;
        internal const float PanelHeight = 468f;

        private const int MethodGridColumns = 2;
        private const float MethodGridSpacing = 4f;
        private const float SectionSpacing = 6f;
        private const float MinFieldRadius = 0.5f;
        private const float MaxFieldRadius = 5.0f;
        private const float MinFieldStrain = 5f;
        private const float MaxFieldStrain = 100f;
        private const float MinFieldImpulse = 0f;
        private const float MaxFieldImpulse = 35f;

        internal static VoronoiDemoGuiCommand Draw(
            string methodName,
            int bakedCount,
            bool isIntact,
            int activeClusterCount,
            int subClusterCount,
            int activeChunkCount,
            int detachedChunkCount,
            string[] methodLabels,
            int selectedMethodIndex,
            ref float fieldRadius,
            ref float fieldStrain,
            ref float fieldImpulse,
            out int requestedMethodIndex
        )
        {
            var command = VoronoiDemoGuiCommand.None;
            requestedMethodIndex = selectedMethodIndex;

            var previousMatrix = DemoGuiLayout.BeginScaledGui(
                PanelWidth,
                PanelHeight,
                DestructionDemoConstants.GuiPanelMargin,
                out var layout
            );
            GUILayout.BeginArea(layout.PanelRect, "Building Destruction Fracture Demo", GUI.skin.window);

            var stateLabel = isIntact ? "Intact" : "Fractured";
            GUILayout.Label($"Method: {methodName} | State: {stateLabel}");
            GUILayout.Label($"Baked Pieces: {bakedCount}");
            GUILayout.Label($"Clusters: {activeClusterCount} (SubClusters: {subClusterCount})");
            GUILayout.Label($"Chunks: {activeChunkCount} (Detached: {detachedChunkCount})");

            if (methodLabels.Length > 0)
            {
                GUILayout.Space(MethodGridSpacing);
                var nextMethod = GUILayout.SelectionGrid(selectedMethodIndex, methodLabels, MethodGridColumns);
                if (nextMethod != selectedMethodIndex)
                {
                    command = VoronoiDemoGuiCommand.SelectMethod;
                    requestedMethodIndex = nextMethod;
                }
            }

            GUILayout.Space(SectionSpacing);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Blast Center [Space]"))
            {
                command = VoronoiDemoGuiCommand.BlastCenter;
            }

            if (GUILayout.Button("Reset [R]"))
            {
                command = VoronoiDemoGuiCommand.Reset;
            }

            GUILayout.EndHorizontal();

            GUILayout.Space(SectionSpacing);
            GUILayout.Label($"Radius: {fieldRadius:F2}");
            fieldRadius = GUILayout.HorizontalSlider(fieldRadius, MinFieldRadius, MaxFieldRadius);

            GUILayout.Label($"Strain: {fieldStrain:F1}");
            fieldStrain = GUILayout.HorizontalSlider(fieldStrain, MinFieldStrain, MaxFieldStrain);

            GUILayout.Label($"Impulse: {fieldImpulse:F1}");
            fieldImpulse = GUILayout.HorizontalSlider(fieldImpulse, MinFieldImpulse, MaxFieldImpulse);

            GUILayout.Space(SectionSpacing);
            GUILayout.Label("1-6: Switch Method | Click / Tap: Blast");
            GUILayout.Label("Space: Center Blast | R: Reset Building");
            GUILayout.Space(SectionSpacing);
            DemoGuiLayout.DrawBackToMenuButton();

            GUILayout.EndArea();
            DemoGuiLayout.EndScaledGui(previousMatrix);

            return command;
        }
    }
}
