using System;
using System.Collections.Generic;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityKits.Pathfinding;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.FlowField;
using UnityKits.Sandbox.DemoCommon;

namespace UnityKits.Sandbox.PathfindingDemo
{
    public sealed class PathfindingDemoController : MonoBehaviour
    {
        private const int SpawnColumns = 4;
        private const float SpawnHorizontalSpacing = 0.85f;
        private const float SpawnVerticalSpacing = 0.85f;
        private const float MinVelocityLengthSq = 1e-4f;
        private const float RotationLerpSpeed = 12f;
        private const float RaycastMaxDistance = 200f;
        private const float MinCameraAspect = 0.01f;
        private const float AspectChangeThreshold = 0.001f;
        private const float ParallelUpDotThreshold = 0.99f;
        private const int PreferredVerticalSnapCells = 1;

        [SerializeField]
        private NavigationVolumeAsset _volumeAsset;

        [SerializeField]
        private Transform _groundStartAnchor;

        [SerializeField]
        private Transform _surfaceStartAnchor;

        [SerializeField]
        private Transform _airStartAnchor;

        [SerializeField]
        private Transform _defaultGoalAnchor;

        [SerializeField]
        private Transform _goalMarker;

        [SerializeField]
        private GameObject _groundAgentPrefab;

        [SerializeField]
        private GameObject _surfaceAgentPrefab;

        [SerializeField]
        private GameObject _airAgentPrefab;

        [SerializeField]
        private LineRenderer _groundPathLine;

        [SerializeField]
        private LineRenderer _surfacePathLine;

        [SerializeField]
        private LineRenderer _airPathLine;

        [SerializeField]
        private LineRenderer[] _candidatePathLines;

        [SerializeField]
        private PathfindingFieldVisualizer _fieldVisualizer;

        [SerializeField]
        private LayerMask _terrainLayerMask = ~0;

        private readonly List<PathWaypoint> _waypointScratch = new List<PathWaypoint>(128);
        private readonly List<Vector3> _groundPath = new List<Vector3>(64);
        private readonly List<Vector3> _surfacePath = new List<Vector3>(64);
        private readonly List<Vector3> _airPath = new List<Vector3>(64);
        private readonly PathfindingDemoCameraRig _cameraRig = new PathfindingDemoCameraRig();
        private readonly PathfindingDemoRouteComparison _routeComparison = new PathfindingDemoRouteComparison();

        private AgentProfile _groundProfile;
        private AgentProfile _surfaceProfile;
        private AgentProfile _airProfile;

        private FlowFieldWorld _groundField;
        private FlowFieldWorld _surfaceField;
        private FlowFieldWorld _airField;

        private FlowFieldCrowdSimulation _groundCrowd;
        private FlowFieldCrowdSimulation _surfaceCrowd;
        private FlowFieldCrowdSimulation _airCrowd;

        private PathfindingWorld _astarWorld;

        private Transform[] _groundVisuals = Array.Empty<Transform>();
        private Transform[] _surfaceVisuals = Array.Empty<Transform>();
        private Transform[] _airVisuals = Array.Empty<Transform>();
        private Transform _agentsRoot;

        private Vector3 _currentGoal;
        private Vector3 _groundResolvedGoal;
        private Vector3 _surfaceResolvedGoal;
        private Vector3 _airResolvedGoal;

        private string _groundNote = string.Empty;
        private string _surfaceNote = string.Empty;
        private string _airNote = string.Empty;
        private int _groundArrived;
        private int _surfaceArrived;
        private int _airArrived;

        private PathfindingDemoRouteDisplayModel _routeDisplayModel;
        private FieldVisualizationMode _fieldMode = FieldVisualizationMode.Off;
        private bool _showCandidateRoutes = true;
        private bool _isGuiCollapsed;
        private float _lastAppliedAspect = -1f;
        private Camera _cachedMainCamera;
        private Func<Vector2, bool> _isPointInsideGuiDelegate;
        private bool _isInitialized;

        public NavigationVolumeAsset VolumeAsset => _volumeAsset;
        public FlowFieldWorld GroundField => _groundField;
        public FlowFieldWorld SurfaceField => _surfaceField;
        public FlowFieldWorld AirField => _airField;
        public FlowFieldCrowdSimulation GroundCrowd => _groundCrowd;
        public FlowFieldCrowdSimulation SurfaceCrowd => _surfaceCrowd;
        public FlowFieldCrowdSimulation AirCrowd => _airCrowd;
        public IReadOnlyList<Vector3> GroundPath => _groundPath;
        public IReadOnlyList<Vector3> SurfacePath => _surfacePath;
        public IReadOnlyList<Vector3> AirPath => _airPath;
        public IReadOnlyList<IReadOnlyList<Vector3>> CandidatePaths => _routeComparison.CandidatePaths;
        public PathfindingDemoCameraRig CameraRig => _cameraRig;
        public PathfindingDemoRouteDisplayModel RouteDisplayModel => _routeDisplayModel;
        public bool ShowCandidateRoutes => _showCandidateRoutes;
        public bool IsGuiCollapsed => _isGuiCollapsed;
        public Vector3 CurrentGoal => _currentGoal;
        public Vector3 GroundResolvedGoal => _groundResolvedGoal;
        public Vector3 SurfaceResolvedGoal => _surfaceResolvedGoal;
        public Vector3 AirResolvedGoal => _airResolvedGoal;
        public string GroundNote => _groundNote;
        public string SurfaceNote => _surfaceNote;
        public string AirNote => _airNote;
        public FieldVisualizationMode FieldMode => _fieldMode;
        public PathfindingFieldVisualizer FieldVisualizer => _fieldVisualizer;
        public bool IsInitialized => _isInitialized;

        public void ConfigureSceneReferences(
            NavigationVolumeAsset volumeAsset,
            Transform groundStartAnchor,
            Transform surfaceStartAnchor,
            Transform airStartAnchor,
            Transform defaultGoalAnchor,
            Transform goalMarker,
            GameObject groundAgentPrefab,
            GameObject surfaceAgentPrefab,
            GameObject airAgentPrefab,
            LineRenderer groundPathLine,
            LineRenderer surfacePathLine,
            LineRenderer airPathLine,
            PathfindingFieldVisualizer fieldVisualizer,
            LineRenderer[] candidatePathLines = null
        )
        {
            _volumeAsset = volumeAsset;
            _groundStartAnchor = groundStartAnchor;
            _surfaceStartAnchor = surfaceStartAnchor;
            _airStartAnchor = airStartAnchor;
            _defaultGoalAnchor = defaultGoalAnchor;
            _goalMarker = goalMarker;
            _groundAgentPrefab = groundAgentPrefab;
            _surfaceAgentPrefab = surfaceAgentPrefab;
            _airAgentPrefab = airAgentPrefab;
            _groundPathLine = groundPathLine;
            _surfacePathLine = surfacePathLine;
            _airPathLine = airPathLine;
            _fieldVisualizer = fieldVisualizer;
            _candidatePathLines = candidatePathLines;
        }

        private void Start()
        {
            InitializeIfNeeded();
            var mainCamera = ResolveMainCamera();
            _cameraRig.ApplyToCamera(mainCamera);
            ApplyCameraFraming(mainCamera);
        }

        private void Update()
        {
            if (!_isInitialized)
            {
                return;
            }

            var mainCamera = ResolveMainCamera();
            ApplyCameraFraming(mainCamera);
            HandleKeyboardInput();
            HandlePointerInput(mainCamera);

            var dt = Mathf.Min(Time.deltaTime, PathfindingDemoConstants.MaxStepDeltaTime);
            if (dt > 0f)
            {
                StepSimulation(dt);
            }
        }

        private void OnGUI()
        {
            if (!_isInitialized)
            {
                return;
            }

            var state = new PathfindingDemoGuiState(
                _currentGoal,
                _fieldMode,
                _groundArrived,
                _surfaceArrived,
                _airArrived,
                PathfindingDemoConstants.AgentsPerMode,
                _groundNote,
                _surfaceNote,
                _airNote,
                _routeDisplayModel,
                _isGuiCollapsed
            );

            var command = PathfindingDemoGui.Draw(in state);
            switch (command)
            {
                case PathfindingDemoGuiCommand.RestartAll:
                    RestartAll();
                    break;
                case PathfindingDemoGuiCommand.RestartGround:
                    RestartMode(LocomotionMode.Ground);
                    break;
                case PathfindingDemoGuiCommand.RestartSurface:
                    RestartMode(LocomotionMode.Surface);
                    break;
                case PathfindingDemoGuiCommand.RestartAir:
                    RestartMode(LocomotionMode.Air);
                    break;
                case PathfindingDemoGuiCommand.CycleFieldVisualization:
                    CycleFieldVisualization();
                    break;
                case PathfindingDemoGuiCommand.ResetGoal:
                    ResetGoal();
                    break;
                case PathfindingDemoGuiCommand.ResetView:
                    ResetCameraView();
                    break;
                case PathfindingDemoGuiCommand.ToggleCandidateRoutes:
                    SetCandidateRoutesVisible(!_showCandidateRoutes);
                    break;
                case PathfindingDemoGuiCommand.ToggleCollapsed:
                    SetGuiCollapsed(!_isGuiCollapsed);
                    break;
            }
        }

        private void OnDestroy()
        {
            DisposeResources();
        }

        public void ApplyCameraFraming(Camera targetCamera, float? explicitAspect = null)
        {
            if (targetCamera == null)
            {
                return;
            }

            var aspect = explicitAspect ?? targetCamera.aspect;
            if (aspect <= MinCameraAspect || Mathf.Abs(aspect - _lastAppliedAspect) < AspectChangeThreshold)
            {
                return;
            }

            _lastAppliedAspect = aspect;
            var requiredVerticalFov = Camera.HorizontalToVerticalFieldOfView(
                PathfindingDemoConstants.CameraMinHorizontalFov,
                aspect
            );
            targetCamera.fieldOfView = Mathf.Clamp(
                Mathf.Max(PathfindingDemoConstants.CameraMinVerticalFov, requiredVerticalFov),
                PathfindingDemoConstants.CameraMinVerticalFov,
                PathfindingDemoConstants.CameraMaxVerticalFov
            );
        }

        public void InitializeIfNeeded()
        {
            if (_isInitialized)
            {
                return;
            }

            if (_volumeAsset == null || !_volumeAsset.HasBakedData)
            {
                Debug.LogError("[PathfindingDemo] Baked NavigationVolumeAsset is missing.");
                return;
            }

            _isPointInsideGuiDelegate ??= IsScreenPointInsideActiveGui;

            try
            {
                _groundProfile = PathfindingDemoConstants.CreateGroundProfile();
                _surfaceProfile = PathfindingDemoConstants.CreateSurfaceProfile();
                _airProfile = PathfindingDemoConstants.CreateAirProfile();

                var settings = new FlowFieldSettings(
                    useInterpolation: true,
                    separationCellSize: PathfindingDemoConstants.SeparationCellSize,
                    separationRadius: PathfindingDemoConstants.SeparationRadius,
                    separationWeight: PathfindingDemoConstants.SeparationWeight,
                    flowWeight: PathfindingDemoConstants.FlowWeight,
                    initialAgentCapacity: PathfindingDemoConstants.AgentsPerMode * 2,
                    trackGoalOwners: false
                );

                _groundField = new FlowFieldWorld(_volumeAsset, in _groundProfile, settings);
                _surfaceField = new FlowFieldWorld(_volumeAsset, in _surfaceProfile, settings);
                _airField = new FlowFieldWorld(_volumeAsset, in _airProfile, settings);

                _groundCrowd = new FlowFieldCrowdSimulation(settings);
                _surfaceCrowd = new FlowFieldCrowdSimulation(settings);
                _airCrowd = new FlowFieldCrowdSimulation(settings);

                _astarWorld = new PathfindingWorld(_volumeAsset);

                _agentsRoot = new GameObject("SpawnedAgents").transform;
                _agentsRoot.SetParent(transform, false);

                _groundVisuals = SpawnVisualPool(
                    "GroundAgent",
                    _groundAgentPrefab,
                    PathfindingDemoConstants.AgentsPerMode
                );
                _surfaceVisuals = SpawnVisualPool(
                    "SurfaceAgent",
                    _surfaceAgentPrefab,
                    PathfindingDemoConstants.AgentsPerMode
                );
                _airVisuals = SpawnVisualPool("AirAgent", _airAgentPrefab, PathfindingDemoConstants.AgentsPerMode);

                var initialGoal =
                    _defaultGoalAnchor != null
                        ? _defaultGoalAnchor.position
                        : PathfindingDemoConstants.DefaultGoalPosition;

                _currentGoal = initialGoal;
                _groundResolvedGoal = initialGoal;
                _surfaceResolvedGoal = initialGoal;
                _airResolvedGoal = initialGoal;

                PopulateCrowd(LocomotionMode.Ground);
                PopulateCrowd(LocomotionMode.Surface);
                PopulateCrowd(LocomotionMode.Air);

                ApplyGoalInternal(initialGoal);
                SyncAllVisuals(0f);
                _isInitialized = true;
            }
            catch
            {
                DisposeResources();
                throw;
            }
        }

        public void StepSimulation(float deltaTime)
        {
            if (!_isInitialized || deltaTime <= 0f)
            {
                return;
            }

            var groundHandle = _groundCrowd.ScheduleStep(_groundField, deltaTime);
            var surfaceHandle = _surfaceCrowd.ScheduleStep(_surfaceField, deltaTime);
            var airHandle = _airCrowd.ScheduleStep(_airField, deltaTime);
            JobHandle.CompleteAll(ref groundHandle, ref surfaceHandle, ref airHandle);
            _groundCrowd.CompletePending();
            _surfaceCrowd.CompletePending();
            _airCrowd.CompletePending();

            SyncAllVisuals(deltaTime);
        }

        public void RestartAll()
        {
            if (!_isInitialized)
            {
                return;
            }

            PopulateCrowd(LocomotionMode.Ground);
            PopulateCrowd(LocomotionMode.Surface);
            PopulateCrowd(LocomotionMode.Air);
            SyncAllVisuals(0f);
        }

        public void RestartMode(LocomotionMode mode)
        {
            if (!_isInitialized)
            {
                return;
            }

            PopulateCrowd(mode);
            SyncAllVisuals(0f);
        }

        public void ResetGoal()
        {
            if (!_isInitialized)
            {
                return;
            }

            var initialGoal =
                _defaultGoalAnchor != null ? _defaultGoalAnchor.position : PathfindingDemoConstants.DefaultGoalPosition;
            ApplyGoalInternal(initialGoal);
        }

        public void CycleFieldVisualization()
        {
            var next = ((int)_fieldMode + 1) % PathfindingDemoConstants.FieldVisualizationModeCount;
            SetFieldVisualization((FieldVisualizationMode)next);
        }

        public void SetFieldVisualization(FieldVisualizationMode mode)
        {
            _fieldMode = mode;
            if (_isInitialized)
            {
                RefreshFieldVisualizer();
            }
        }

        public void SetCandidateRoutesVisible(bool visible)
        {
            _showCandidateRoutes = visible;
            _routeComparison.SyncLineRenderers(_candidatePathLines, _showCandidateRoutes);
            RebuildRouteDisplayModel();
        }

        public void SetGuiCollapsed(bool collapsed)
        {
            _isGuiCollapsed = collapsed;
        }

        public void ResetCameraView()
        {
            _cameraRig.ResetView();
            _cameraRig.ApplyToCamera(ResolveMainCamera());
        }

        public void SetCameraPose(Vector3 target, float yawDegrees, float pitchDegrees, float distance)
        {
            _cameraRig.SetPose(target, yawDegrees, pitchDegrees, distance);
            _cameraRig.ApplyToCamera(ResolveMainCamera());
        }

        public bool IsScreenPointInsideActiveGui(Vector2 screenPos)
        {
            var panelHeight = _isGuiCollapsed
                ? PathfindingDemoConstants.GuiPanelCollapsedHeight
                : PathfindingDemoConstants.GuiPanelExpandedHeight;
            var layout = DemoGuiLayout.ComputeCurrentPanelLayout(
                PathfindingDemoConstants.GuiPanelWidth,
                panelHeight,
                PathfindingDemoConstants.GuiPanelMargin
            );
            return DemoGuiLayout.IsScreenPointInsidePanel(
                screenPos,
                Screen.height,
                layout,
                PathfindingDemoConstants.GuiHitPadding
            );
        }

        public bool TryTapScreenPoint(Vector2 screenPos, Camera cameraOverride = null)
        {
            if (!_isInitialized || IsScreenPointInsideActiveGui(screenPos))
            {
                return false;
            }

            var targetCamera = cameraOverride != null ? cameraOverride : ResolveMainCamera();
            if (targetCamera == null)
            {
                return false;
            }

            var ray = targetCamera.ScreenPointToRay(screenPos);
            if (
                Physics.Raycast(ray, out var hit, RaycastMaxDistance, _terrainLayerMask, QueryTriggerInteraction.Ignore)
            )
            {
                var target = hit.point + hit.normal * PathfindingDemoConstants.RaycastGoalOffset;
                return SetGoalWorld(target);
            }

            return false;
        }

        public PathStatus TryFindPathImmediate(
            Vector3 start,
            Vector3 goal,
            in AgentProfile profile,
            List<Vector3> destination
        )
        {
            if (destination == null)
            {
                throw new ArgumentNullException(nameof(destination));
            }

            destination.Clear();
            if (!_isInitialized || _astarWorld == null)
            {
                return PathStatus.Unreachable;
            }

            _waypointScratch.Clear();
            var status = _astarWorld.FindPathImmediate((float3)start, (float3)goal, in profile, _waypointScratch);
            if (status == PathStatus.Complete || status == PathStatus.Partial)
            {
                for (var i = 0; i < _waypointScratch.Count; i++)
                {
                    destination.Add(_waypointScratch[i].Position.ToVector3());
                }
            }

            return status;
        }

        public bool SetGoalWorld(Vector3 worldGoal)
        {
            if (!_isInitialized)
            {
                return false;
            }

            return ApplyGoalInternal(worldGoal);
        }

        public int CountArrived(LocomotionMode mode)
        {
            return mode switch
            {
                LocomotionMode.Ground => CountArrived(_groundCrowd, _groundResolvedGoal),
                LocomotionMode.Surface => CountArrived(_surfaceCrowd, _surfaceResolvedGoal),
                LocomotionMode.Air => CountArrived(_airCrowd, _airResolvedGoal),
                _ => 0,
            };
        }

        private void DisposeResources()
        {
            _groundCrowd?.Dispose();
            _surfaceCrowd?.Dispose();
            _airCrowd?.Dispose();
            _groundField?.Dispose();
            _surfaceField?.Dispose();
            _airField?.Dispose();
            _astarWorld?.Dispose();

            _groundCrowd = null;
            _surfaceCrowd = null;
            _airCrowd = null;
            _groundField = null;
            _surfaceField = null;
            _airField = null;
            _astarWorld = null;
            if (_agentsRoot != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(_agentsRoot.gameObject);
                }
                else
                {
                    DestroyImmediate(_agentsRoot.gameObject);
                }

                _agentsRoot = null;
            }

            _groundVisuals = Array.Empty<Transform>();
            _surfaceVisuals = Array.Empty<Transform>();
            _airVisuals = Array.Empty<Transform>();
            _isInitialized = false;
        }

        private Camera ResolveMainCamera()
        {
            if (_cachedMainCamera == null)
            {
                _cachedMainCamera = Camera.main;
            }

            return _cachedMainCamera;
        }

        private bool ApplyGoalInternal(Vector3 worldGoal)
        {
            var groundStart = GetStartCenter(LocomotionMode.Ground);
            var surfaceStart = GetStartCenter(LocomotionMode.Surface);
            var airStart = GetStartCenter(LocomotionMode.Air);

            var groundFound = TryFindNearestPassable(
                _groundField,
                LocomotionMode.Ground,
                worldGoal,
                out var groundCandidate
            );
            var surfaceFound = TryFindNearestPassable(
                _surfaceField,
                LocomotionMode.Surface,
                worldGoal,
                out var surfaceCandidate
            );
            var airFound = TryFindNearestPassable(_airField, LocomotionMode.Air, worldGoal, out var airCandidate);

            var groundHandle = ScheduleFieldRebuild(_groundField, groundFound ? groundCandidate : _groundResolvedGoal);
            var surfaceHandle = ScheduleFieldRebuild(
                _surfaceField,
                surfaceFound ? surfaceCandidate : _surfaceResolvedGoal
            );
            var airHandle = ScheduleFieldRebuild(_airField, airFound ? airCandidate : _airResolvedGoal);
            JobHandle.CompleteAll(ref groundHandle, ref surfaceHandle, ref airHandle);
            _groundField.CompletePending();
            _surfaceField.CompletePending();
            _airField.CompletePending();

            var groundOk = FinalizeModeGoal(
                _groundField,
                groundStart,
                worldGoal,
                groundFound,
                groundCandidate,
                ref _groundResolvedGoal,
                out _groundNote,
                out var groundNeedsRollback
            );
            var surfaceOk = FinalizeModeGoal(
                _surfaceField,
                surfaceStart,
                worldGoal,
                surfaceFound,
                surfaceCandidate,
                ref _surfaceResolvedGoal,
                out _surfaceNote,
                out var surfaceNeedsRollback
            );
            var airOk = FinalizeModeGoal(
                _airField,
                airStart,
                worldGoal,
                airFound,
                airCandidate,
                ref _airResolvedGoal,
                out _airNote,
                out var airNeedsRollback
            );

            if (groundNeedsRollback || surfaceNeedsRollback || airNeedsRollback)
            {
                var rbGround = groundNeedsRollback ? ScheduleFieldRebuild(_groundField, _groundResolvedGoal) : default;
                var rbSurface = surfaceNeedsRollback
                    ? ScheduleFieldRebuild(_surfaceField, _surfaceResolvedGoal)
                    : default;
                var rbAir = airNeedsRollback ? ScheduleFieldRebuild(_airField, _airResolvedGoal) : default;
                JobHandle.CompleteAll(ref rbGround, ref rbSurface, ref rbAir);
                if (groundNeedsRollback)
                {
                    _groundField.CompletePending();
                }

                if (surfaceNeedsRollback)
                {
                    _surfaceField.CompletePending();
                }

                if (airNeedsRollback)
                {
                    _airField.CompletePending();
                }
            }

            if (groundOk || surfaceOk || airOk)
            {
                _currentGoal = worldGoal;
                if (_goalMarker != null)
                {
                    _goalMarker.position = worldGoal;
                }
            }

            RebuildPreviewPath(groundStart, _groundResolvedGoal, in _groundProfile, _groundPath, _groundPathLine);
            RebuildPreviewPath(surfaceStart, _surfaceResolvedGoal, in _surfaceProfile, _surfacePath, _surfacePathLine);
            RebuildPreviewPath(airStart, _airResolvedGoal, in _airProfile, _airPath, _airPathLine);

            _routeComparison.Evaluate(_astarWorld, groundStart, _groundResolvedGoal, in _groundProfile);
            _routeComparison.SyncLineRenderers(_candidatePathLines, _showCandidateRoutes);
            RebuildRouteDisplayModel();
            RefreshArrivedCounts();

            RefreshFieldVisualizer();
            return groundOk && surfaceOk && airOk;
        }

        private void RebuildRouteDisplayModel()
        {
            _routeDisplayModel = new PathfindingDemoRouteDisplayModel(
                PathfindingDemoRouteComparison.ComputePathLength(_groundPath),
                PathfindingDemoRouteComparison.ComputePathLength(_surfacePath),
                PathfindingDemoRouteComparison.ComputePathLength(_airPath),
                _routeComparison.Summaries,
                _routeComparison.ShortestCandidateIndex,
                _showCandidateRoutes
            );
        }

        private static JobHandle ScheduleFieldRebuild(FlowFieldWorld field, Vector3 goal)
        {
            field.SetGoal((float3)goal);
            return field.ScheduleRebuild();
        }

        private static bool FinalizeModeGoal(
            FlowFieldWorld field,
            Vector3 referenceStart,
            Vector3 requestedGoal,
            bool foundCandidate,
            Vector3 candidateGoal,
            ref Vector3 currentValidGoal,
            out string statusNote,
            out bool needsRollback
        )
        {
            needsRollback = false;
            if (!foundCandidate)
            {
                statusNote = "(blocked: kept)";
                return false;
            }

            if (
                !field.TrySampleCost((float3)referenceStart, out var cost)
                || cost == FlowFieldConstants.UnreachableCost
            )
            {
                statusNote = "(unreachable: kept)";
                needsRollback = true;
                return false;
            }

            currentValidGoal = candidateGoal;
            statusNote =
                Vector3.Distance(requestedGoal, candidateGoal)
                > PathfindingDemoConstants.VoxelSize * PathfindingDemoConstants.SnapNoteThresholdMultiplier
                    ? "(snapped)"
                    : string.Empty;
            return true;
        }

        private void HandleKeyboardInput()
        {
            var keyboard = Keyboard.current;
            if (keyboard == null)
            {
                return;
            }

            if (keyboard.rKey.wasPressedThisFrame)
            {
                RestartAll();
            }

            if (keyboard.fKey.wasPressedThisFrame)
            {
                CycleFieldVisualization();
            }

            if (keyboard.cKey.wasPressedThisFrame)
            {
                SetCandidateRoutesVisible(!_showCandidateRoutes);
            }

            if (keyboard.vKey.wasPressedThisFrame)
            {
                ResetCameraView();
            }
        }

        private void HandlePointerInput(Camera mainCamera)
        {
            if (
                _cameraRig.UpdateFromInputSystem(
                    mainCamera,
                    _isPointInsideGuiDelegate,
                    Time.unscaledTime,
                    out var tappedScreenPos
                )
            )
            {
                TryTapScreenPoint(tappedScreenPos, mainCamera);
            }
        }

        private static bool TryFindNearestPassable(
            FlowFieldWorld field,
            LocomotionMode mode,
            Vector3 worldPos,
            out Vector3 passablePos
        )
        {
            var maxHorizontalRadius = PathfindingDemoConstants.GoalSnapSearchRadiusCells;

            if (mode == LocomotionMode.Ground)
            {
                return TryFindNearestPassableWithinVerticalLimit(
                    field,
                    worldPos,
                    maxHorizontalRadius,
                    PathfindingDemoConstants.GroundGoalSnapMaxVerticalCells,
                    out passablePos
                );
            }

            if (
                TryFindNearestPassableWithinVerticalLimit(
                    field,
                    worldPos,
                    maxHorizontalRadius,
                    PreferredVerticalSnapCells,
                    out passablePos
                )
            )
            {
                return true;
            }

            var fallbackVerticalLimit =
                mode == LocomotionMode.Surface
                    ? PathfindingDemoConstants.SurfaceGoalSnapMaxVerticalCells
                    : PathfindingDemoConstants.AirGoalSnapMaxVerticalCells;

            if (fallbackVerticalLimit <= PreferredVerticalSnapCells)
            {
                return false;
            }

            return TryFindNearestPassableWithinVerticalLimit(
                field,
                worldPos,
                maxHorizontalRadius,
                fallbackVerticalLimit,
                out passablePos
            );
        }

        private static bool TryFindNearestPassableWithinVerticalLimit(
            FlowFieldWorld field,
            Vector3 worldPos,
            int maxHorizontalRadius,
            int maxVerticalCells,
            out Vector3 passablePos
        )
        {
            field.CompletePending();
            var view = field.AsReadOnly();
            var bounds = view.Bounds;
            var centerCell = bounds.WorldToCell((float3)worldPos);

            var found = false;
            var bestDistSq = float.MaxValue;
            var bestPos = float3.zero;
            var maxRadius = math.max(maxHorizontalRadius, maxVerticalCells);

            for (var r = 0; r <= maxRadius && !found; r++)
            {
                var dyLimit = math.min(r, maxVerticalCells);
                var horizontalLimit = math.min(r, maxHorizontalRadius);

                for (var dy = -dyLimit; dy <= dyLimit; dy++)
                {
                    for (var dz = -horizontalLimit; dz <= horizontalLimit; dz++)
                    {
                        for (var dx = -horizontalLimit; dx <= horizontalLimit; dx++)
                        {
                            if (math.max(math.abs(dx), math.max(math.abs(dy), math.abs(dz))) != r)
                            {
                                continue;
                            }

                            var cell = centerCell + new int3(dx, dy, dz);
                            if (!bounds.IsInBounds(cell))
                            {
                                continue;
                            }

                            // 初回 Rebuild 前でも通行可能セルを拾えるよう CostField で判定する
                            if (view.CostField[bounds.CellToIndex(cell)] == FlowFieldConstants.ImpassableCost)
                            {
                                continue;
                            }

                            var cellWorld = bounds.CellToWorldCenter(cell);
                            var distSq = math.distancesq(cellWorld, (float3)worldPos);
                            if (distSq < bestDistSq)
                            {
                                bestDistSq = distSq;
                                bestPos = cellWorld;
                                found = true;
                            }
                        }
                    }
                }
            }

            passablePos = new Vector3(bestPos.x, bestPos.y, bestPos.z);
            return found;
        }

        private void RebuildPreviewPath(
            Vector3 start,
            Vector3 goal,
            in AgentProfile profile,
            List<Vector3> targetPoints,
            LineRenderer lineRenderer
        )
        {
            targetPoints.Clear();
            _waypointScratch.Clear();

            var status = _astarWorld.FindPathImmediate((float3)start, (float3)goal, in profile, _waypointScratch);

            if (status == PathStatus.Complete || status == PathStatus.Partial)
            {
                for (var i = 0; i < _waypointScratch.Count; i++)
                {
                    var wp = _waypointScratch[i];
                    var pos = wp.Position.ToVector3();
                    var lift =
                        profile.Mode == LocomotionMode.Surface
                            ? wp.SurfaceNormal.ToVector3().normalized * PathfindingDemoConstants.PathLineLiftOffset
                        : profile.Mode == LocomotionMode.Ground
                            ? Vector3.up * PathfindingDemoConstants.PathLineLiftOffset
                        : Vector3.zero;
                    targetPoints.Add(pos + lift);
                }
            }

            if (lineRenderer != null)
            {
                lineRenderer.positionCount = targetPoints.Count;
                for (var i = 0; i < targetPoints.Count; i++)
                {
                    lineRenderer.SetPosition(i, targetPoints[i]);
                }
            }
        }

        private void RefreshFieldVisualizer()
        {
            if (_fieldVisualizer == null)
            {
                return;
            }

            switch (_fieldMode)
            {
                case FieldVisualizationMode.Ground:
                    _fieldVisualizer.RebuildFromField(_groundField, PathfindingDemoConstants.GroundColor);
                    break;
                case FieldVisualizationMode.Surface:
                    _fieldVisualizer.RebuildFromField(_surfaceField, PathfindingDemoConstants.SurfaceColor);
                    break;
                case FieldVisualizationMode.Air:
                    _fieldVisualizer.RebuildFromField(_airField, PathfindingDemoConstants.AirColor);
                    break;
                default:
                    _fieldVisualizer.Clear();
                    break;
            }
        }

        private void PopulateCrowd(LocomotionMode mode)
        {
            var center = GetStartCenter(mode);
            var (crowd, speed) = mode switch
            {
                LocomotionMode.Ground => (_groundCrowd, PathfindingDemoConstants.GroundSpeed),
                LocomotionMode.Surface => (_surfaceCrowd, PathfindingDemoConstants.SurfaceSpeed),
                LocomotionMode.Air => (_airCrowd, PathfindingDemoConstants.AirSpeed),
                _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
            };

            crowd.Clear();
            var rows = (PathfindingDemoConstants.AgentsPerMode + SpawnColumns - 1) / SpawnColumns;
            for (var i = 0; i < PathfindingDemoConstants.AgentsPerMode; i++)
            {
                var col = i % SpawnColumns;
                var row = i / SpawnColumns;
                var offsetX = (col - (SpawnColumns - 1) * 0.5f) * SpawnHorizontalSpacing;
                var offsetZ = (row - (rows - 1) * 0.5f) * SpawnVerticalSpacing;
                var offsetY =
                    mode == LocomotionMode.Air ? (row % 2) * PathfindingDemoConstants.AirSpawnLayerOffsetY : 0f;
                var spawnPos = new float3(center.x + offsetX, center.y + offsetY, center.z + offsetZ);

                crowd.AddAgent(
                    spawnPos,
                    maxSpeed: speed,
                    radius: PathfindingDemoConstants.CrowdAgentRadius,
                    stoppingDistance: PathfindingDemoConstants.StoppingDistance,
                    flankWeight: 0f,
                    surfaceNormal: new float3(0f, 1f, 0f)
                );
            }
        }

        private Vector3 GetStartCenter(LocomotionMode mode)
        {
            return mode switch
            {
                LocomotionMode.Ground => _groundStartAnchor != null
                    ? _groundStartAnchor.position
                    : PathfindingDemoConstants.GroundStartCenter,
                LocomotionMode.Surface => _surfaceStartAnchor != null
                    ? _surfaceStartAnchor.position
                    : PathfindingDemoConstants.SurfaceStartCenter,
                LocomotionMode.Air => _airStartAnchor != null
                    ? _airStartAnchor.position
                    : PathfindingDemoConstants.AirStartCenter,
                _ => Vector3.zero,
            };
        }

        private Transform[] SpawnVisualPool(string prefix, GameObject prefab, int count)
        {
            var pool = new Transform[count];
            for (var i = 0; i < count; i++)
            {
                GameObject instance;
                if (prefab != null)
                {
                    instance = Instantiate(prefab, _agentsRoot);
                }
                else
                {
                    instance = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    instance.transform.SetParent(_agentsRoot, false);
                    if (instance.TryGetComponent<Collider>(out var col))
                    {
                        if (Application.isPlaying)
                        {
                            Destroy(col);
                        }
                        else
                        {
                            DestroyImmediate(col);
                        }
                    }
                }

                instance.name = $"{prefix}_{i:00}";
                pool[i] = instance.transform;
            }

            return pool;
        }

        private void SyncAllVisuals(float deltaTime)
        {
            SyncCrowdVisuals(_groundCrowd, _groundVisuals, useSurfaceNormal: false, deltaTime);
            SyncCrowdVisuals(_surfaceCrowd, _surfaceVisuals, useSurfaceNormal: true, deltaTime);
            SyncCrowdVisuals(_airCrowd, _airVisuals, useSurfaceNormal: false, deltaTime);
            RefreshArrivedCounts();
        }

        private void RefreshArrivedCounts()
        {
            _groundArrived = CountArrived(_groundCrowd, _groundResolvedGoal);
            _surfaceArrived = CountArrived(_surfaceCrowd, _surfaceResolvedGoal);
            _airArrived = CountArrived(_airCrowd, _airResolvedGoal);
        }

        private static void SyncCrowdVisuals(
            FlowFieldCrowdSimulation crowd,
            Transform[] visuals,
            bool useSurfaceNormal,
            float deltaTime
        )
        {
            if (crowd == null || visuals.Length == 0)
            {
                return;
            }

            var positions = crowd.Positions;
            var velocities = crowd.Velocities;
            var normals = crowd.SurfaceNormals;
            var count = Mathf.Min(positions.Length, visuals.Length);

            for (var i = 0; i < count; i++)
            {
                var tr = visuals[i];
                if (tr == null)
                {
                    continue;
                }

                var p = positions[i];
                var worldPos = new Vector3(p.x, p.y, p.z);

                var v = velocities[i];
                if (math.lengthsq(v) <= MinVelocityLengthSq)
                {
                    tr.position = worldPos;
                    continue;
                }

                var forward = new Vector3(v.x, v.y, v.z).normalized;
                var up = Vector3.up;
                if (useSurfaceNormal)
                {
                    var n = normals[i];
                    if (math.lengthsq(n) > MinVelocityLengthSq)
                    {
                        up = new Vector3(n.x, n.y, n.z).normalized;
                    }
                }

                if (Mathf.Abs(Vector3.Dot(forward, up)) > ParallelUpDotThreshold)
                {
                    up = Vector3.Cross(forward, Vector3.right).normalized;
                    if (up.sqrMagnitude < MinVelocityLengthSq)
                    {
                        up = Vector3.forward;
                    }
                }

                var targetRot = Quaternion.LookRotation(forward, up);
                var nextRot =
                    deltaTime > 0f
                        ? Quaternion.Slerp(tr.rotation, targetRot, Mathf.Clamp01(deltaTime * RotationLerpSpeed))
                        : targetRot;
                tr.SetPositionAndRotation(worldPos, nextRot);
            }
        }

        private static int CountArrived(FlowFieldCrowdSimulation crowd, Vector3 goal)
        {
            if (crowd == null)
            {
                return 0;
            }

            var positions = crowd.Positions;
            var goalF3 = (float3)goal;
            var arrivalSq = PathfindingDemoConstants.ArrivalDistance * PathfindingDemoConstants.ArrivalDistance;
            var arrived = 0;
            for (var i = 0; i < positions.Length; i++)
            {
                if (math.distancesq(positions[i], goalF3) <= arrivalSq)
                {
                    arrived++;
                }
            }

            return arrived;
        }
    }
}
