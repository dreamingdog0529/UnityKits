using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Sandbox.PathfindingDemo
{
    internal enum PathfindingDemoHudCommand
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
        BackToMenu,
    }

    internal readonly struct PathfindingDemoHudState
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

        public PathfindingDemoHudState(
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

    internal sealed class PathfindingDemoHudPresenter : IDisposable
    {
        private const string HiddenClass = "uk-pf-hidden";
        private const string BlueButtonClass = "uk-pf-btn-blue";
        private const string GreyButtonClass = "uk-pf-btn-grey";
        private const float FallbackPanelWidth = 504f;
        private const float FallbackExpandedHeight = 560f;
        private const float FallbackCollapsedHeight = 132f;
        private const float BaseRootPadding = 18f;
        private const float MinSafeScale = 0.0001f;

        private readonly UIDocument _document;
        private readonly Action<PathfindingDemoHudCommand> _onCommand;

        private VisualElement _boundDocumentRoot;
        private VisualElement _rootElement;
        private VisualElement _panelElement;
        private VisualElement _collapsedSection;
        private VisualElement _expandedSection;

        private Button _toggleCollapsedButton;
        private Button _expandButton;
        private Button _collapsedResetViewButton;
        private Button _restartAllButton;
        private Button _resetGoalButton;
        private Button _resetViewButton;
        private Button _restartGroundButton;
        private Button _restartSurfaceButton;
        private Button _restartAirButton;
        private Button _fieldOverlayButton;
        private Button _candidatesToggleButton;
        private Button _backToMenuButton;

        private Label _collapsedGroundLabel;
        private Label _collapsedSurfaceLabel;
        private Label _collapsedAirLabel;
        private Label _groundStatusLabel;
        private Label _surfaceStatusLabel;
        private Label _airStatusLabel;
        private Label _goalLabel;

        private readonly VisualElement[] _candidateRows = new VisualElement[
            PathfindingDemoConstants.CandidateRouteCount
        ];
        private readonly Label[] _candidateLabels = new Label[PathfindingDemoConstants.CandidateRouteCount];
        private readonly string[] _cachedCandidateNames = new string[PathfindingDemoConstants.CandidateRouteCount];
        private readonly float[] _cachedCandidateLengths = new float[PathfindingDemoConstants.CandidateRouteCount];
        private readonly bool[] _cachedCandidateReachable = new bool[PathfindingDemoConstants.CandidateRouteCount];
        private readonly bool[] _cachedCandidateShortest = new bool[PathfindingDemoConstants.CandidateRouteCount];

        private bool _isDisposed;
        private bool _isBound;
        private bool _hasCachedState;
        private bool _hasAppliedSafeArea;
        private Rect _cachedSafeArea;
        private int _cachedScreenWidth;
        private int _cachedScreenHeight;
        private Vector3 _cachedGoal;
        private FieldVisualizationMode _cachedFieldMode;
        private int _cachedGroundArrived;
        private int _cachedSurfaceArrived;
        private int _cachedAirArrived;
        private int _cachedAgentsPerMode;
        private string _cachedGroundNote;
        private string _cachedSurfaceNote;
        private string _cachedAirNote;
        private bool _cachedGroundNearestFallback;
        private Vector3 _cachedGroundResolvedGoal;
        private float _cachedGroundLength;
        private float _cachedSurfaceLength;
        private float _cachedAirLength;
        private int _cachedShortestCandidateIndex = -1;
        private bool _cachedShowCandidateRoutes;
        private int _cachedCandidateCount;
        private bool _cachedIsCollapsed;

        internal PathfindingDemoHudPresenter(UIDocument document, Action<PathfindingDemoHudCommand> onCommand)
        {
            _document = document;
            _onCommand = onCommand;
            BindIfReady();
        }

        internal void Render(in PathfindingDemoHudState state)
        {
            if (!BindIfReady())
            {
                return;
            }

            ApplySafeAreaPadding();

            if (!HasStateChanged(in state))
            {
                return;
            }

            CacheState(in state);
            ApplyStateToElements(in state);
        }

        internal bool IsScreenPointInsideHud(Vector2 screenPos, bool isCollapsed)
        {
            if (IsOutsideScreen(screenPos))
            {
                return false;
            }

            if (BindIfReady() && _panelElement != null && _panelElement.panel != null)
            {
                var bound = _panelElement.worldBound;
                if (bound.width > 0f && bound.height > 0f)
                {
                    var topLeftScreen = new Vector2(screenPos.x, Screen.height - screenPos.y);
                    var panelPos = RuntimePanelUtils.ScreenToPanel(_panelElement.panel, topLeftScreen);
                    var padding = PathfindingDemoConstants.GuiHitPadding;
                    if (
                        panelPos.x >= bound.xMin - padding
                        && panelPos.x <= bound.xMax + padding
                        && panelPos.y >= bound.yMin - padding
                        && panelPos.y <= bound.yMax + padding
                    )
                    {
                        return true;
                    }

                    var picked = _panelElement.panel.Pick(panelPos);
                    return picked != null && (picked == _panelElement || _panelElement.Contains(picked));
                }
            }

            return IsScreenPointInsideFallbackRect(screenPos, isCollapsed);
        }

        public void Dispose()
        {
            if (_isDisposed)
            {
                return;
            }

            _isDisposed = true;
            Unbind();
        }

        private bool BindIfReady()
        {
            if (_isDisposed || _document == null)
            {
                return false;
            }

            var root = _document.rootVisualElement;
            if (root == null)
            {
                if (_isBound)
                {
                    Unbind();
                }

                return false;
            }

            if (_isBound && root == _boundDocumentRoot && _panelElement != null && _panelElement.panel != null)
            {
                return true;
            }

            if (_isBound)
            {
                Unbind();
            }

            _rootElement = root.Q<VisualElement>("hud-root");
            _panelElement = root.Q<VisualElement>("hud-panel");
            if (_panelElement == null)
            {
                _rootElement = null;
                return false;
            }

            _collapsedSection = _panelElement.Q<VisualElement>("collapsed-section");
            _expandedSection = _panelElement.Q<VisualElement>("expanded-section");

            _toggleCollapsedButton = _panelElement.Q<Button>("toggle-collapsed-button");
            _expandButton = _panelElement.Q<Button>("expand-button");
            _collapsedResetViewButton = _panelElement.Q<Button>("collapsed-reset-view-button");
            _restartAllButton = _panelElement.Q<Button>("restart-all-button");
            _resetGoalButton = _panelElement.Q<Button>("reset-goal-button");
            _resetViewButton = _panelElement.Q<Button>("reset-view-button");
            _restartGroundButton = _panelElement.Q<Button>("restart-ground-button");
            _restartSurfaceButton = _panelElement.Q<Button>("restart-surface-button");
            _restartAirButton = _panelElement.Q<Button>("restart-air-button");
            _fieldOverlayButton = _panelElement.Q<Button>("field-overlay-button");
            _candidatesToggleButton = _panelElement.Q<Button>("candidates-toggle-button");
            _backToMenuButton = _panelElement.Q<Button>("back-to-menu-button");

            _collapsedGroundLabel = _panelElement.Q<Label>("collapsed-ground-label");
            _collapsedSurfaceLabel = _panelElement.Q<Label>("collapsed-surface-label");
            _collapsedAirLabel = _panelElement.Q<Label>("collapsed-air-label");
            _groundStatusLabel = _panelElement.Q<Label>("ground-status-label");
            _surfaceStatusLabel = _panelElement.Q<Label>("surface-status-label");
            _airStatusLabel = _panelElement.Q<Label>("air-status-label");
            _goalLabel = _panelElement.Q<Label>("goal-label");

            for (var i = 0; i < PathfindingDemoConstants.CandidateRouteCount; i++)
            {
                _candidateRows[i] = _panelElement.Q<VisualElement>($"candidate-row-{i}");
                _candidateLabels[i] = _panelElement.Q<Label>($"candidate-label-{i}");
            }

            BindButton(_toggleCollapsedButton, HandleToggleCollapsed);
            BindButton(_expandButton, HandleToggleCollapsed);
            BindButton(_collapsedResetViewButton, HandleResetView);
            BindButton(_restartAllButton, HandleRestartAll);
            BindButton(_resetGoalButton, HandleResetGoal);
            BindButton(_resetViewButton, HandleResetView);
            BindButton(_restartGroundButton, HandleRestartGround);
            BindButton(_restartSurfaceButton, HandleRestartSurface);
            BindButton(_restartAirButton, HandleRestartAir);
            BindButton(_fieldOverlayButton, HandleCycleFieldVisualization);
            BindButton(_candidatesToggleButton, HandleToggleCandidateRoutes);
            BindButton(_backToMenuButton, HandleBackToMenu);

            _boundDocumentRoot = root;
            _isBound = true;
            _hasCachedState = false;
            _hasAppliedSafeArea = false;
            return true;
        }

        private void Unbind()
        {
            UnbindButton(_toggleCollapsedButton, HandleToggleCollapsed);
            UnbindButton(_expandButton, HandleToggleCollapsed);
            UnbindButton(_collapsedResetViewButton, HandleResetView);
            UnbindButton(_restartAllButton, HandleRestartAll);
            UnbindButton(_resetGoalButton, HandleResetGoal);
            UnbindButton(_resetViewButton, HandleResetView);
            UnbindButton(_restartGroundButton, HandleRestartGround);
            UnbindButton(_restartSurfaceButton, HandleRestartSurface);
            UnbindButton(_restartAirButton, HandleRestartAir);
            UnbindButton(_fieldOverlayButton, HandleCycleFieldVisualization);
            UnbindButton(_candidatesToggleButton, HandleToggleCandidateRoutes);
            UnbindButton(_backToMenuButton, HandleBackToMenu);

            _boundDocumentRoot = null;
            _rootElement = null;
            _panelElement = null;
            _collapsedSection = null;
            _expandedSection = null;

            _toggleCollapsedButton = null;
            _expandButton = null;
            _collapsedResetViewButton = null;
            _restartAllButton = null;
            _resetGoalButton = null;
            _resetViewButton = null;
            _restartGroundButton = null;
            _restartSurfaceButton = null;
            _restartAirButton = null;
            _fieldOverlayButton = null;
            _candidatesToggleButton = null;
            _backToMenuButton = null;

            _collapsedGroundLabel = null;
            _collapsedSurfaceLabel = null;
            _collapsedAirLabel = null;
            _groundStatusLabel = null;
            _surfaceStatusLabel = null;
            _airStatusLabel = null;
            _goalLabel = null;

            Array.Clear(_candidateRows, 0, _candidateRows.Length);
            Array.Clear(_candidateLabels, 0, _candidateLabels.Length);

            _isBound = false;
            _hasCachedState = false;
            _hasAppliedSafeArea = false;
        }

        private void ApplySafeAreaPadding()
        {
            if (_rootElement == null)
            {
                return;
            }

            var safeArea = Screen.safeArea;
            var screenWidth = Screen.width;
            var screenHeight = Screen.height;
            if (
                _hasAppliedSafeArea
                && _cachedSafeArea == safeArea
                && _cachedScreenWidth == screenWidth
                && _cachedScreenHeight == screenHeight
            )
            {
                return;
            }

            _hasAppliedSafeArea = true;
            _cachedSafeArea = safeArea;
            _cachedScreenWidth = screenWidth;
            _cachedScreenHeight = screenHeight;

            var insetLeftPx = Mathf.Max(0f, safeArea.xMin);
            var insetTopPx = Mathf.Max(0f, screenHeight - safeArea.yMax);
            if (insetLeftPx <= 0f && insetTopPx <= 0f)
            {
                _rootElement.style.paddingLeft = BaseRootPadding;
                _rootElement.style.paddingTop = BaseRootPadding;
                return;
            }

            var scale = ComputeReferenceScale(screenWidth, screenHeight);
            _rootElement.style.paddingLeft = BaseRootPadding + insetLeftPx / scale;
            _rootElement.style.paddingTop = BaseRootPadding + insetTopPx / scale;
        }

        private bool HasStateChanged(in PathfindingDemoHudState state)
        {
            if (!_hasCachedState)
            {
                return true;
            }

            var routeModel = state.RouteDisplayModel;
            var candidates = routeModel.CandidateRoutes;
            var candidateCount =
                candidates != null ? Mathf.Min(candidates.Count, PathfindingDemoConstants.CandidateRouteCount) : 0;

            if (_cachedCandidateCount != candidateCount)
            {
                return true;
            }

            if (candidates != null)
            {
                for (var i = 0; i < candidateCount; i++)
                {
                    var candidate = candidates[i];
                    if (
                        !string.Equals(_cachedCandidateNames[i], candidate.Name, StringComparison.Ordinal)
                        || _cachedCandidateLengths[i] != candidate.LengthMeters
                        || _cachedCandidateReachable[i] != candidate.IsReachable
                        || _cachedCandidateShortest[i] != candidate.IsShortest
                    )
                    {
                        return true;
                    }
                }
            }

            return _cachedGoal != state.GoalPosition
                || _cachedFieldMode != state.FieldMode
                || _cachedGroundArrived != state.GroundArrived
                || _cachedSurfaceArrived != state.SurfaceArrived
                || _cachedAirArrived != state.AirArrived
                || _cachedAgentsPerMode != state.AgentsPerMode
                || _cachedGroundNote != state.GroundNote
                || _cachedSurfaceNote != state.SurfaceNote
                || _cachedAirNote != state.AirNote
                || _cachedGroundNearestFallback != state.IsGroundNearestFallback
                || _cachedGroundResolvedGoal != state.GroundResolvedGoal
                || _cachedGroundLength != routeModel.GroundLengthMeters
                || _cachedSurfaceLength != routeModel.SurfaceLengthMeters
                || _cachedAirLength != routeModel.AirLengthMeters
                || _cachedShortestCandidateIndex != routeModel.ShortestCandidateIndex
                || _cachedShowCandidateRoutes != routeModel.ShowCandidateRoutes
                || _cachedIsCollapsed != state.IsCollapsed;
        }

        private void CacheState(in PathfindingDemoHudState state)
        {
            var routeModel = state.RouteDisplayModel;
            var candidates = routeModel.CandidateRoutes;
            var candidateCount =
                candidates != null ? Mathf.Min(candidates.Count, PathfindingDemoConstants.CandidateRouteCount) : 0;

            _hasCachedState = true;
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
            _cachedIsCollapsed = state.IsCollapsed;

            if (candidates != null)
            {
                for (var i = 0; i < candidateCount; i++)
                {
                    var candidate = candidates[i];
                    _cachedCandidateNames[i] = candidate.Name;
                    _cachedCandidateLengths[i] = candidate.LengthMeters;
                    _cachedCandidateReachable[i] = candidate.IsReachable;
                    _cachedCandidateShortest[i] = candidate.IsShortest;
                }
            }
        }

        private void ApplyStateToElements(in PathfindingDemoHudState state)
        {
            var routeModel = state.RouteDisplayModel;
            var groundLenText = FormatLength(routeModel.GroundLengthMeters);
            var surfaceLenText = FormatLength(routeModel.SurfaceLengthMeters);
            var airLenText = FormatLength(routeModel.AirLengthMeters);

            _collapsedSection?.EnableInClassList(HiddenClass, !state.IsCollapsed);
            _expandedSection?.EnableInClassList(HiddenClass, state.IsCollapsed);

            if (_toggleCollapsedButton != null)
            {
                _toggleCollapsedButton.text = state.IsCollapsed ? "[+]" : "[-]";
            }

            SetLabelText(_collapsedGroundLabel, $"G:{groundLenText}");
            SetLabelText(_collapsedSurfaceLabel, $"S:{surfaceLenText}");
            SetLabelText(_collapsedAirLabel, $"A:{airLenText}");

            SetLabelText(
                _groundStatusLabel,
                $"Ground: {state.GroundArrived}/{state.AgentsPerMode} ({groundLenText}) {state.GroundNote}".TrimEnd()
            );
            SetLabelText(
                _surfaceStatusLabel,
                $"Surface: {state.SurfaceArrived}/{state.AgentsPerMode} ({surfaceLenText}) {state.SurfaceNote}".TrimEnd()
            );
            SetLabelText(
                _airStatusLabel,
                $"Air: {state.AirArrived}/{state.AgentsPerMode} ({airLenText}) {state.AirNote}".TrimEnd()
            );

            var candidates = routeModel.CandidateRoutes;
            for (var i = 0; i < PathfindingDemoConstants.CandidateRouteCount; i++)
            {
                var visible = candidates != null && i < candidates.Count;
                _candidateRows[i]?.EnableInClassList(HiddenClass, !visible);
                if (!visible)
                {
                    continue;
                }

                var candidate = candidates[i];
                if (candidate.IsReachable)
                {
                    var shortestSuffix = candidate.IsShortest ? " [SHORTEST]" : string.Empty;
                    SetLabelText(
                        _candidateLabels[i],
                        $"{candidate.Name}: {candidate.LengthMeters:F1}m{shortestSuffix}"
                    );
                }
                else
                {
                    SetLabelText(_candidateLabels[i], $"{candidate.Name}: unreachable");
                }
            }

            var goalText = state.IsGroundNearestFallback
                ? $"Goal: ({state.GoalPosition.x:F1}, {state.GoalPosition.y:F1}, {state.GoalPosition.z:F1}) [Ground Nearest: ({state.GroundResolvedGoal.x:F1}, {state.GroundResolvedGoal.y:F1}, {state.GroundResolvedGoal.z:F1})]"
                : $"Goal: ({state.GoalPosition.x:F1}, {state.GoalPosition.y:F1}, {state.GoalPosition.z:F1})";
            SetLabelText(_goalLabel, goalText);

            if (_fieldOverlayButton != null)
            {
                _fieldOverlayButton.text = $"Field Overlay: {state.FieldMode} [F]";
                var fieldActive = state.FieldMode != FieldVisualizationMode.Off;
                _fieldOverlayButton.EnableInClassList(BlueButtonClass, fieldActive);
                _fieldOverlayButton.EnableInClassList(GreyButtonClass, !fieldActive);
            }

            if (_candidatesToggleButton != null)
            {
                _candidatesToggleButton.text = routeModel.ShowCandidateRoutes
                    ? "Candidates: ON [C]"
                    : "Candidates: OFF [C]";
                _candidatesToggleButton.EnableInClassList(BlueButtonClass, routeModel.ShowCandidateRoutes);
                _candidatesToggleButton.EnableInClassList(GreyButtonClass, !routeModel.ShowCandidateRoutes);
            }
        }

        internal static bool IsScreenPointInsideFallbackRect(Vector2 screenPos, bool isCollapsed)
        {
            if (IsOutsideScreen(screenPos))
            {
                return false;
            }

            var height = Mathf.Max(1f, Screen.height);
            var scale = ComputeReferenceScale(Screen.width, height);
            var panelX = screenPos.x / scale;
            var panelY = (height - screenPos.y) / scale;
            var panelHeight = isCollapsed ? FallbackCollapsedHeight : FallbackExpandedHeight;
            var padding = PathfindingDemoConstants.GuiHitPadding;
            return panelX >= BaseRootPadding - padding
                && panelX <= BaseRootPadding + FallbackPanelWidth + padding
                && panelY >= BaseRootPadding - padding
                && panelY <= BaseRootPadding + panelHeight + padding;
        }

        private static bool IsOutsideScreen(Vector2 screenPos)
        {
            return screenPos.x < 0f || screenPos.y < 0f || screenPos.x > Screen.width || screenPos.y > Screen.height;
        }

        private static float ComputeReferenceScale(float screenWidth, float screenHeight)
        {
            var width = Mathf.Max(1f, screenWidth);
            var height = Mathf.Max(1f, screenHeight);
            var match = PathfindingDemoConstants.HudScreenMatch;
            return Mathf.Max(
                MinSafeScale,
                Mathf.Pow(width / PathfindingDemoConstants.HudReferenceWidth, 1f - match)
                    * Mathf.Pow(height / PathfindingDemoConstants.HudReferenceHeight, match)
            );
        }

        private static string FormatLength(float lengthMeters)
        {
            return lengthMeters > 0f ? $"{lengthMeters:F1}m" : "--";
        }

        private static void SetLabelText(Label label, string text)
        {
            if (label != null)
            {
                label.text = text;
            }
        }

        private static void BindButton(Button button, Action handler)
        {
            if (button != null)
            {
                button.clicked += handler;
            }
        }

        private static void UnbindButton(Button button, Action handler)
        {
            if (button != null)
            {
                button.clicked -= handler;
            }
        }

        private void HandleToggleCollapsed() => _onCommand?.Invoke(PathfindingDemoHudCommand.ToggleCollapsed);

        private void HandleRestartAll() => _onCommand?.Invoke(PathfindingDemoHudCommand.RestartAll);

        private void HandleResetGoal() => _onCommand?.Invoke(PathfindingDemoHudCommand.ResetGoal);

        private void HandleResetView() => _onCommand?.Invoke(PathfindingDemoHudCommand.ResetView);

        private void HandleRestartGround() => _onCommand?.Invoke(PathfindingDemoHudCommand.RestartGround);

        private void HandleRestartSurface() => _onCommand?.Invoke(PathfindingDemoHudCommand.RestartSurface);

        private void HandleRestartAir() => _onCommand?.Invoke(PathfindingDemoHudCommand.RestartAir);

        private void HandleCycleFieldVisualization() =>
            _onCommand?.Invoke(PathfindingDemoHudCommand.CycleFieldVisualization);

        private void HandleToggleCandidateRoutes() =>
            _onCommand?.Invoke(PathfindingDemoHudCommand.ToggleCandidateRoutes);

        private void HandleBackToMenu() => _onCommand?.Invoke(PathfindingDemoHudCommand.BackToMenu);
    }
}
