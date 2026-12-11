using UnityEngine;
using UnityKits.Sandbox.DemoCommon;

namespace UnityKits.Sandbox.DestructionDemo
{
    internal enum DestructionDemoGuiCommand
    {
        None,
        RebuildGrid,
        BlastCenter,
        Reset,
    }

    internal static class DestructionDemoGui
    {
        internal const float PanelWidth = 300f;
        internal const float PanelHeight = 356f;

        private const float SectionSpacing = 6f;
        private const float MinFieldRadius = 0.5f;
        private const float MaxFieldRadius = 4.0f;
        private const float MinFieldStrain = 5f;
        private const float MaxFieldStrain = 80f;
        private const float MinFieldImpulse = 0f;
        private const float MaxFieldImpulse = 30f;

        internal static DestructionDemoGuiCommand Draw(
            int gridSize,
            int activeClusterCount,
            int subClusterCount,
            int activeChunkCount,
            ref float fieldRadius,
            ref float fieldStrain,
            ref float fieldImpulse,
            out int requestedGridSize
        )
        {
            var command = DestructionDemoGuiCommand.None;
            requestedGridSize = gridSize;

            var previousMatrix = DemoGuiLayout.BeginScaledGui(
                PanelWidth,
                PanelHeight,
                DestructionDemoConstants.GuiPanelMargin,
                out var layout
            );
            GUILayout.BeginArea(layout.PanelRect, "UnityKits.Destruction Demo (Entities Graphics)", GUI.skin.window);

            GUILayout.Label($"Grid: {gridSize}x{gridSize}x{gridSize}");
            GUILayout.Label($"Clusters: {activeClusterCount} (SubClusters: {subClusterCount})");
            GUILayout.Label($"Active Chunks: {activeChunkCount}");
            GUILayout.Space(SectionSpacing);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("3x3x3 [1]"))
            {
                command = DestructionDemoGuiCommand.RebuildGrid;
                requestedGridSize = DestructionDemo.SmallGridPreset;
            }

            if (GUILayout.Button("4x4x4 [2]"))
            {
                command = DestructionDemoGuiCommand.RebuildGrid;
                requestedGridSize = DestructionDemo.MediumGridPreset;
            }

            if (GUILayout.Button("5x5x5 [3]"))
            {
                command = DestructionDemoGuiCommand.RebuildGrid;
                requestedGridSize = DestructionDemo.LargeGridPreset;
            }

            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Blast Center [Space]"))
            {
                command = DestructionDemoGuiCommand.BlastCenter;
            }

            if (GUILayout.Button("Reset [R]"))
            {
                command = DestructionDemoGuiCommand.Reset;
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
            GUILayout.Label("Click / Tap: Sphere Destruction Field");
            GUILayout.Label("Blue: Parent | Orange: SubCluster | Red: Debris");
            GUILayout.Space(SectionSpacing);
            DemoGuiLayout.DrawBackToMenuButton();

            GUILayout.EndArea();
            DemoGuiLayout.EndScaledGui(previousMatrix);

            return command;
        }
    }
}
