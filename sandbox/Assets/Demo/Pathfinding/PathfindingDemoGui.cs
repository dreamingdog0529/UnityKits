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
        ResetView,
        ToggleCandidateRoutes,
        ToggleCollapsed,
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
        public bool IsGroundNearestFallback { get; }
        public Vector3 GroundResolvedGoal { get; }
        public PathfindingDemoRouteDisplayModel RouteDisplayModel { get; }
        public bool IsCollapsed { get; }

        public PathfindingDemoGuiState(
            Vector3 goalPosition,
            FieldVisualizationMode fieldMode,
            int groundArrived,
            int surfaceArrived,
            int airArrived,
            int agentsPerMode,
            string groundNote,
            string surfaceNote,
            string airNote,
            bool isGroundNearestFallback,
            Vector3 groundResolvedGoal,
            PathfindingDemoRouteDisplayModel routeDisplayModel,
            bool isCollapsed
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
            IsGroundNearestFallback = isGroundNearestFallback;
            GroundResolvedGoal = groundResolvedGoal;
            RouteDisplayModel = routeDisplayModel;
            IsCollapsed = isCollapsed;
        }
    }

    internal static class PathfindingDemoGui
    {
        private const float SectionSpacing = 5f;
        private const string ControlsHelpText = "Tap: Goal | Drag: Rotate | R-Drag/2F: Pan | Wheel/Pinch: Zoom";

        private static readonly string _groundHex = ColorUtility.ToHtmlStringRGB(PathfindingDemoConstants.GroundColor);
        private static readonly string _surfaceHex = ColorUtility.ToHtmlStringRGB(
            PathfindingDemoConstants.SurfaceColor
        );
        private static readonly string _airHex = ColorUtility.ToHtmlStringRGB(PathfindingDemoConstants.AirColor);
        private static readonly string[] _candidateHexes =
        {
            ColorUtility.ToHtmlStringRGB(PathfindingDemoConstants.CandidateOverpassOverColor),
            ColorUtility.ToHtmlStringRGB(PathfindingDemoConstants.CandidateOverpassUnderColor),
            ColorUtility.ToHtmlStringRGB(PathfindingDemoConstants.CandidateEastRampColor),
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticState()
        {
            _legendStyle = null;
            _helpStyle = null;
            _hasCachedLabels = false;
            _cachedShortestCandidateIndex = -1;
            _cachedCandidateCount = 0;
        }

        private static readonly float[] _cachedCandidateLengths = new float[
            PathfindingDemoConstants.CandidateRouteCount
        ];
        private static readonly bool[] _cachedCandidateReachable = new bool[
            PathfindingDemoConstants.CandidateRouteCount
        ];
        private static readonly bool[] _cachedCandidateShortest = new bool[
            PathfindingDemoConstants.CandidateRouteCount
        ];
        private static readonly string[] _candidateLabels = new string[PathfindingDemoConstants.CandidateRouteCount];

        private static GUIStyle _legendStyle;
        private static GUIStyle _helpStyle;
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
        private static bool _cachedGroundNearestFallback;
        private static Vector3 _cachedGroundResolvedGoal;
        private static float _cachedGroundLength;
        private static float _cachedSurfaceLength;
        private static float _cachedAirLength;
        private static int _cachedShortestCandidateIndex = -1;
        private static bool _cachedShowCandidateRoutes;
        private static int _cachedCandidateCount;

        private static string _groundLabel = string.Empty;
        private static string _surfaceLabel = string.Empty;
        private static string _airLabel = string.Empty;
        private static string _collapsedLegendLabel = string.Empty;
        private static string _goalLabel = string.Empty;
        private static string _fieldButtonLabel = string.Empty;
        private static string _candidateToggleLabel = string.Empty;

        internal static PathfindingDemoGuiCommand Draw(in PathfindingDemoGuiState state)
        {
            var command = PathfindingDemoGuiCommand.None;
            RefreshCachedLabelsIfNeeded(in state);

            var panelHeight = state.IsCollapsed
                ? PathfindingDemoConstants.GuiPanelCollapsedHeight
                : PathfindingDemoConstants.GuiPanelExpandedHeight;

            var previousMatrix = DemoGuiLayout.BeginScaledGui(
                PathfindingDemoConstants.GuiPanelWidth,
                panelHeight,
                PathfindingDemoConstants.GuiPanelMargin,
                out var layout
            );
            GUILayout.BeginArea(layout.PanelRect, "Pathfinding Demo", GUI.skin.window);

            EnsureStyles();

            if (state.IsCollapsed)
            {
                GUILayout.Label(_collapsedLegendLabel, _legendStyle);
                GUILayout.Space(SectionSpacing);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("[+] Expand"))
                {
                    command = PathfindingDemoGuiCommand.ToggleCollapsed;
                }

                if (GUILayout.Button("Reset View"))
                {
                    command = PathfindingDemoGuiCommand.ResetView;
                }

                GUILayout.EndHorizontal();
            }
            else
            {
                if (GUILayout.Button("[-] Controls"))
                {
                    command = PathfindingDemoGuiCommand.ToggleCollapsed;
                }

                GUILayout.Space(SectionSpacing);
                GUILayout.Label(_groundLabel, _legendStyle);
                GUILayout.Label(_surfaceLabel, _legendStyle);
                GUILayout.Label(_airLabel, _legendStyle);

                GUILayout.Space(SectionSpacing);
                GUILayout.Label("Ground Candidates:");
                for (var i = 0; i < _cachedCandidateCount; i++)
                {
                    GUILayout.Label(_candidateLabels[i], _legendStyle);
                }

                GUILayout.Space(SectionSpacing);
                GUILayout.Label(_goalLabel, _helpStyle);
                GUILayout.Label(ControlsHelpText, _helpStyle);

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

                if (GUILayout.Button("Reset View [V]"))
                {
                    command = PathfindingDemoGuiCommand.ResetView;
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

                if (GUILayout.Button(_candidateToggleLabel))
                {
                    command = PathfindingDemoGuiCommand.ToggleCandidateRoutes;
                }

                GUILayout.Space(SectionSpacing);
                DemoGuiLayout.DrawBackToMenuButton();
            }

            GUILayout.EndArea();
            DemoGuiLayout.EndScaledGui(previousMatrix);

            return command;
        }

        private static void RefreshCachedLabelsIfNeeded(in PathfindingDemoGuiState state)
        {
            var routeModel = state.RouteDisplayModel;
            var candidates = routeModel.CandidateRoutes;
            var candidateCount =
                candidates != null ? Mathf.Min(candidates.Count, PathfindingDemoConstants.CandidateRouteCount) : 0;

            var candidatesChanged = _cachedCandidateCount != candidateCount;
            if (!candidatesChanged && candidates != null)
            {
                for (var i = 0; i < candidateCount; i++)
                {
                    var candidate = candidates[i];
                    if (
                        _cachedCandidateLengths[i] != candidate.LengthMeters
                        || _cachedCandidateReachable[i] != candidate.IsReachable
                        || _cachedCandidateShortest[i] != candidate.IsShortest
                    )
                    {
                        candidatesChanged = true;
                        break;
                    }
                }
            }

            if (
                _hasCachedLabels
                && !candidatesChanged
                && _cachedGoal == state.GoalPosition
                && _cachedFieldMode == state.FieldMode
                && _cachedGroundArrived == state.GroundArrived
                && _cachedSurfaceArrived == state.SurfaceArrived
                && _cachedAirArrived == state.AirArrived
                && _cachedAgentsPerMode == state.AgentsPerMode
                && _cachedGroundNote == state.GroundNote
                && _cachedSurfaceNote == state.SurfaceNote
                && _cachedAirNote == state.AirNote
                && _cachedGroundNearestFallback == state.IsGroundNearestFallback
                && _cachedGroundResolvedGoal == state.GroundResolvedGoal
                && _cachedGroundLength == routeModel.GroundLengthMeters
                && _cachedSurfaceLength == routeModel.SurfaceLengthMeters
                && _cachedAirLength == routeModel.AirLengthMeters
                && _cachedShortestCandidateIndex == routeModel.ShortestCandidateIndex
                && _cachedShowCandidateRoutes == routeModel.ShowCandidateRoutes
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
            _cachedGroundNearestFallback = state.IsGroundNearestFallback;
            _cachedGroundResolvedGoal = state.GroundResolvedGoal;
            _cachedGroundLength = routeModel.GroundLengthMeters;
            _cachedSurfaceLength = routeModel.SurfaceLengthMeters;
            _cachedAirLength = routeModel.AirLengthMeters;
            _cachedShortestCandidateIndex = routeModel.ShortestCandidateIndex;
            _cachedShowCandidateRoutes = routeModel.ShowCandidateRoutes;
            _cachedCandidateCount = candidateCount;

            var groundLenText = FormatLength(routeModel.GroundLengthMeters);
            var surfaceLenText = FormatLength(routeModel.SurfaceLengthMeters);
            var airLenText = FormatLength(routeModel.AirLengthMeters);

            _groundLabel =
                $"<color=#{_groundHex}>\u25A0</color> Ground: {state.GroundArrived}/{state.AgentsPerMode} ({groundLenText}) {state.GroundNote}";
            _surfaceLabel =
                $"<color=#{_surfaceHex}>\u25A0</color> Surface: {state.SurfaceArrived}/{state.AgentsPerMode} ({surfaceLenText}) {state.SurfaceNote}";
            _airLabel =
                $"<color=#{_airHex}>\u25A0</color> Air: {state.AirArrived}/{state.AgentsPerMode} ({airLenText}) {state.AirNote}";

            _collapsedLegendLabel =
                $"<color=#{_groundHex}>\u25A0</color> G:{groundLenText}  <color=#{_surfaceHex}>\u25A0</color> S:{surfaceLenText}  <color=#{_airHex}>\u25A0</color> A:{airLenText}";

            if (candidates != null)
            {
                for (var i = 0; i < candidateCount; i++)
                {
                    var candidate = candidates[i];
                    _cachedCandidateLengths[i] = candidate.LengthMeters;
                    _cachedCandidateReachable[i] = candidate.IsReachable;
                    _cachedCandidateShortest[i] = candidate.IsShortest;

                    var hex =
                        i < _candidateHexes.Length ? _candidateHexes[i] : ColorUtility.ToHtmlStringRGB(candidate.Color);
                    if (candidate.IsReachable)
                    {
                        var shortestSuffix = candidate.IsShortest ? " [SHORTEST]" : string.Empty;
                        _candidateLabels[i] =
                            $"<color=#{hex}>\u25A0</color> {candidate.Name}: {candidate.LengthMeters:F1}m{shortestSuffix}";
                    }
                    else
                    {
                        _candidateLabels[i] = $"<color=#{hex}>\u25A0</color> {candidate.Name}: unreachable";
                    }
                }
            }

            _goalLabel = state.IsGroundNearestFallback
                ? $"Goal: ({state.GoalPosition.x:F1}, {state.GoalPosition.y:F1}, {state.GoalPosition.z:F1}) [Ground Nearest: ({state.GroundResolvedGoal.x:F1}, {state.GroundResolvedGoal.y:F1}, {state.GroundResolvedGoal.z:F1})]"
                : $"Goal: ({state.GoalPosition.x:F1}, {state.GoalPosition.y:F1}, {state.GoalPosition.z:F1})";
            _fieldButtonLabel = $"Field Overlay: {state.FieldMode} [F]";
            _candidateToggleLabel = routeModel.ShowCandidateRoutes ? "Candidates: ON [C]" : "Candidates: OFF [C]";
        }

        private static string FormatLength(float lengthMeters)
        {
            return lengthMeters > 0f ? $"{lengthMeters:F1}m" : "--";
        }

        private static void EnsureStyles()
        {
            if (_legendStyle == null)
            {
                _legendStyle = new GUIStyle(GUI.skin.label) { richText = true, wordWrap = true };
            }

            if (_helpStyle == null)
            {
                _helpStyle = new GUIStyle(GUI.skin.label) { wordWrap = true };
            }
        }
    }
}
