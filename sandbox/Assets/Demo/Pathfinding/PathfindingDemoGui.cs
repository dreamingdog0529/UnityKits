using UnityEngine;
using UnityKits.Sandbox.DemoCommon;

namespace UnityKits.Sandbox.PathfindingDemo
{
    internal enum PathfindingDemoGuiCommand
    {
        None,
        RestartAll,
        RestartGround,
        RestartSurface,
        RestartAir,
        CycleFieldVisualization,
        ResetGoal,
    }

    internal readonly struct PathfindingDemoGuiState
    {
        public Vector3 GoalPosition { get; }
        public FieldVisualizationMode FieldMode { get; }
        public int GroundArrived { get; }
        public int SurfaceArrived { get; }
        public int AirArrived { get; }
        public int AgentsPerMode { get; }
        public string GroundNote { get; }
        public string SurfaceNote { get; }
        public string AirNote { get; }

        public PathfindingDemoGuiState(
            Vector3 goalPosition,
            FieldVisualizationMode fieldMode,
            int groundArrived,
            int surfaceArrived,
            int airArrived,
            int agentsPerMode,
            string groundNote,
            string surfaceNote,
            string airNote
        )
        {
            GoalPosition = goalPosition;
            FieldMode = fieldMode;
            GroundArrived = groundArrived;
            SurfaceArrived = surfaceArrived;
            AirArrived = airArrived;
            AgentsPerMode = agentsPerMode;
            GroundNote = groundNote;
            SurfaceNote = surfaceNote;
            AirNote = airNote;
        }
    }

    internal static class PathfindingDemoGui
    {
        private const float SectionSpacing = 6f;

        private static readonly string _groundHex = ColorUtility.ToHtmlStringRGB(PathfindingDemoConstants.GroundColor);
        private static readonly string _surfaceHex = ColorUtility.ToHtmlStringRGB(
            PathfindingDemoConstants.SurfaceColor
        );
        private static readonly string _airHex = ColorUtility.ToHtmlStringRGB(PathfindingDemoConstants.AirColor);

        private static GUIStyle _legendStyle;
        private static bool _hasCachedLabels;
        private static Vector3 _cachedGoal;
        private static FieldVisualizationMode _cachedFieldMode;
        private static int _cachedGroundArrived;
        private static int _cachedSurfaceArrived;
        private static int _cachedAirArrived;
        private static int _cachedAgentsPerMode;
        private static string _cachedGroundNote;
        private static string _cachedSurfaceNote;
        private static string _cachedAirNote;

        private static string _groundLabel = string.Empty;
        private static string _surfaceLabel = string.Empty;
        private static string _airLabel = string.Empty;
        private static string _goalLabel = string.Empty;
        private static string _fieldButtonLabel = string.Empty;

        internal static PathfindingDemoGuiCommand Draw(in PathfindingDemoGuiState state)
        {
            var command = PathfindingDemoGuiCommand.None;
            RefreshCachedLabelsIfNeeded(in state);

            var previousMatrix = DemoGuiLayout.BeginScaledGui(
                PathfindingDemoConstants.GuiPanelWidth,
                PathfindingDemoConstants.GuiPanelHeight,
                PathfindingDemoConstants.GuiPanelMargin,
                out var layout
            );
            GUILayout.BeginArea(layout.PanelRect, "Pathfinding Demo", GUI.skin.window);

            EnsureLegendStyle();
            GUILayout.Label(_groundLabel, _legendStyle);
            GUILayout.Label(_surfaceLabel, _legendStyle);
            GUILayout.Label(_airLabel, _legendStyle);

            GUILayout.Space(SectionSpacing);
            GUILayout.Label(_goalLabel);
            GUILayout.Label("Tap / Click terrain to move goal");

            GUILayout.Space(SectionSpacing);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Restart All [R]"))
            {
                command = PathfindingDemoGuiCommand.RestartAll;
            }

            if (GUILayout.Button("Reset Goal"))
            {
                command = PathfindingDemoGuiCommand.ResetGoal;
            }

            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Ground"))
            {
                command = PathfindingDemoGuiCommand.RestartGround;
            }

            if (GUILayout.Button("Surface"))
            {
                command = PathfindingDemoGuiCommand.RestartSurface;
            }

            if (GUILayout.Button("Air"))
            {
                command = PathfindingDemoGuiCommand.RestartAir;
            }

            GUILayout.EndHorizontal();

            GUILayout.Space(SectionSpacing);
            if (GUILayout.Button(_fieldButtonLabel))
            {
                command = PathfindingDemoGuiCommand.CycleFieldVisualization;
            }

            GUILayout.Space(SectionSpacing);
            DemoGuiLayout.DrawBackToMenuButton();

            GUILayout.EndArea();
            DemoGuiLayout.EndScaledGui(previousMatrix);

            return command;
        }

        private static void RefreshCachedLabelsIfNeeded(in PathfindingDemoGuiState state)
        {
            if (
                _hasCachedLabels
                && _cachedGoal == state.GoalPosition
                && _cachedFieldMode == state.FieldMode
                && _cachedGroundArrived == state.GroundArrived
                && _cachedSurfaceArrived == state.SurfaceArrived
                && _cachedAirArrived == state.AirArrived
                && _cachedAgentsPerMode == state.AgentsPerMode
                && _cachedGroundNote == state.GroundNote
                && _cachedSurfaceNote == state.SurfaceNote
                && _cachedAirNote == state.AirNote
            )
            {
                return;
            }

            _hasCachedLabels = true;
            _cachedGoal = state.GoalPosition;
            _cachedFieldMode = state.FieldMode;
            _cachedGroundArrived = state.GroundArrived;
            _cachedSurfaceArrived = state.SurfaceArrived;
            _cachedAirArrived = state.AirArrived;
            _cachedAgentsPerMode = state.AgentsPerMode;
            _cachedGroundNote = state.GroundNote;
            _cachedSurfaceNote = state.SurfaceNote;
            _cachedAirNote = state.AirNote;

            _groundLabel =
                $"<color=#{_groundHex}>\u25A0</color> Ground (Detour): {state.GroundArrived}/{state.AgentsPerMode} {state.GroundNote}";
            _surfaceLabel =
                $"<color=#{_surfaceHex}>\u25A0</color> Surface (Wall): {state.SurfaceArrived}/{state.AgentsPerMode} {state.SurfaceNote}";
            _airLabel =
                $"<color=#{_airHex}>\u25A0</color> Air (Flight): {state.AirArrived}/{state.AgentsPerMode} {state.AirNote}";
            _goalLabel = $"Goal: ({state.GoalPosition.x:F1}, {state.GoalPosition.y:F1}, {state.GoalPosition.z:F1})";
            _fieldButtonLabel = $"Field Overlay: {state.FieldMode} [F]";
        }

        private static void EnsureLegendStyle()
        {
            if (_legendStyle != null)
            {
                return;
            }

            _legendStyle = new GUIStyle(GUI.skin.label) { richText = true, wordWrap = true };
        }
    }
}
