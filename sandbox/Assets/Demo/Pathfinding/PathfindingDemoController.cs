using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Jobs;
using UnityEngine.UIElements;
using UnityKits.Pathfinding;
using UnityKits.Pathfinding.AStar;
using UnityKits.Pathfinding.Crowd;
using UnityKits.Sandbox.DemoCommon;

namespace UnityKits.Sandbox.PathfindingDemo
{
    public sealed class PathfindingDemoController : MonoBehaviour
    {
        private const int SpawnColumnsSmall = 4;
        private const int SpawnColumnsMedium = 12;
        private const int SpawnColumnsLarge = 24;
        private const int SpeedVariationStride = 5;
        private const int SurfaceOverrideGoalId = 11;
        private const int AirOverrideGoalId = 12;
        private const float SingleAgentSpeedLerp = 0.5f;
        private const float RaycastMaxDistance = 200f;
        private const float MinCameraAspect = 0.01f;
        private const float AspectChangeThreshold = 0.001f;
        private const float LargePresetSpawnSpacingScale = 0.65f;
        private const float SpawnBoundsMarginMeters = 2.0f;
        private const float GoalMatchEpsilonSq = 0.04f;
        private const float DecoyPulseFrequencyRadPerSec = 5.5f;
        private const float DecoyPulseAmplitude = 0.18f;
        private const float DecoyMinHaloScale = 0.35f;
        private const float DecoyBaseHaloRadius = 2.4f;
        private const float PatrolMarkerBeamHeight = 3.0f;
        private const float PatrolMarkerBeamWidth = 0.24f;
        private const float PatrolMarkerOrbHeight = 3.2f;
        private const float PatrolMarkerOrbScale = 1.05f;
        private const float DecoyBeaconHeight = 4.6f;
        private const float DecoyBeaconWidth = 0.32f;
        private const float DecoyOrbHeight = 4.8f;
        private const float DecoyOrbScale = 1.45f;
        private const float DecoyHaloHeight = 0.14f;
        private const float DecoyHaloThickness = 0.08f;
        private const float GoalInnerRadiusMeters = 0.45f;
        private const float AgentArrivalStoppingDistanceMeters = 1.05f;
        private const float SmallPresetAvoidanceRadiusScale = 1.08f;
        private const float LargePresetAvoidanceRadiusScale = 1.00f;
        private const float DemoOpenSpacePersonalSpaceScale = 1.42f;
        private const int OverlayWarmupFramesOnStep = 15;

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
        private UIDocument _hudDocument;

        [SerializeField]
        private LayerMask _terrainLayerMask = ~0;

        private readonly List<PathWaypoint> _waypointScratch = new List<PathWaypoint>(128);
        private readonly List<Vector3> _groundPath = new List<Vector3>(64);
        private readonly List<Vector3> _surfacePath = new List<Vector3>(64);
        private readonly List<Vector3> _airPath = new List<Vector3>(64);
        private readonly List<CrowdAgentHandle> _groundHandles = new List<CrowdAgentHandle>(
            PathfindingDemoConstants.PresetLargeGround
        );
        private readonly List<CrowdAgentHandle> _surfaceHandles = new List<CrowdAgentHandle>(
            PathfindingDemoConstants.PresetLargeSurface
        );
        private readonly List<CrowdAgentHandle> _airHandles = new List<CrowdAgentHandle>(
            PathfindingDemoConstants.PresetLargeAir
        );
        private readonly List<Transform> _groundVisualPool = new List<Transform>(
            PathfindingDemoConstants.PresetLargeGround
        );
        private readonly List<Transform> _surfaceVisualPool = new List<Transform>(
            PathfindingDemoConstants.PresetLargeSurface
        );
        private readonly List<Transform> _airVisualPool = new List<Transform>(PathfindingDemoConstants.PresetLargeAir);
        private readonly CrowdGoalDescriptor[] _goalArrayScratch = new CrowdGoalDescriptor[8];
        private readonly List<Vector3> _positionScratch = new List<Vector3>(PathfindingDemoConstants.PresetLargeGround);
        private readonly PathfindingDemoCameraRig _cameraRig = new PathfindingDemoCameraRig();
        private readonly PathfindingDemoRouteComparison _routeComparison = new PathfindingDemoRouteComparison();

        private AgentProfile _groundProfile;
        private AgentProfile _surfaceProfile;
        private AgentProfile _airProfile;

        private PathfindingWorld _astarWorld;
        private CrowdNavigationWorld _crowdWorld;

        private TransformAccessArray _groundTransformAccess;
        private TransformAccessArray _surfaceTransformAccess;
        private TransformAccessArray _airTransformAccess;
        private Transform _agentsRoot;
        private Transform _dynamicMarkersRoot;
        private Transform _patrolMarkerA;
        private Transform _patrolMarkerB;
        private Transform _decoyMarker;
        private Transform _decoyHaloRing;
        private Material _patrolMarkerMaterial;
        private Material _decoyMarkerMaterial;

        private Vector3 _currentGoal;
        private Vector3 _groundResolvedGoal;
        private Vector3 _surfaceResolvedGoal;
        private Vector3 _airResolvedGoal;
        private Vector3 _patrolGoalAPosition;
        private Vector3 _patrolGoalBPosition;
        private Vector3 _activeDecoyPosition;

        private string _groundNote = string.Empty;
        private string _surfaceNote = string.Empty;
        private string _airNote = string.Empty;
        private bool _isGroundUsingNearestGoal;
        private bool _isSurfaceUsingNearestGoal;
        private bool _isAirUsingNearestGoal;

        private int _activePresetTotal = PathfindingDemoConstants.PresetSmallTotal;
        private int _groundTargetCount = PathfindingDemoConstants.AgentsPerMode;
        private int _surfaceTargetCount = PathfindingDemoConstants.AgentsPerMode;
        private int _airTargetCount = PathfindingDemoConstants.AgentsPerMode;
        private int _groundArrived;
        private int _surfaceArrived;
        private int _airArrived;
        private bool _multiGoalEnabled;
        private float _patrolPhaseRadians;
        private bool _decoyActive;
        private float _decoyRemainingSeconds;
        private int _stepCounter;

        private PathfindingDemoRouteDisplayModel _routeDisplayModel;
        private FieldVisualizationMode _fieldMode = FieldVisualizationMode.Off;
        private bool _showCandidateRoutes = true;
        private bool _isGuiCollapsed;
        private float _lastAppliedAspect = -1f;
        private Camera _cachedMainCamera;
        private Func<Vector2, bool> _isPointInsideGuiDelegate;
        private PathfindingDemoHudPresenter _hudPresenter;
        private bool _isInitialized;

        public NavigationVolumeAsset VolumeAsset => _volumeAsset;
        public CrowdNavigationWorld CrowdWorld => _crowdWorld;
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
        public bool IsGroundUsingNearestGoal => _isGroundUsingNearestGoal;
        public bool IsSurfaceUsingNearestGoal => _isSurfaceUsingNearestGoal;
        public bool IsAirUsingNearestGoal => _isAirUsingNearestGoal;
        public FieldVisualizationMode FieldMode => _fieldMode;
        public PathfindingFieldVisualizer FieldVisualizer => _fieldVisualizer;
        public bool IsInitialized => _isInitialized;
        public int ActivePresetTotal => _activePresetTotal;
        public int GroundAgentCount => _groundHandles.Count;
        public int SurfaceAgentCount => _surfaceHandles.Count;
        public int AirAgentCount => _airHandles.Count;
        public bool MultiGoalEnabled => _multiGoalEnabled;
        public bool IsDecoyActive => _decoyActive;
        public float DecoyRemainingSeconds => _decoyRemainingSeconds;
        public Vector3 ActiveDecoyPosition => _activeDecoyPosition;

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
            LineRenderer[] candidatePathLines = null,
            UIDocument hudDocument = null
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
            _hudDocument = hudDocument;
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

            RefreshHud();
        }

        private void OnDestroy()
        {
            DisposeResources();
        }

        private void RefreshHud()
        {
            if (_hudPresenter == null || !_isInitialized || _crowdWorld == null)
            {
                return;
            }

            var metrics = _crowdWorld.LastMetrics;
            var state = new PathfindingDemoHudState(
                _currentGoal,
                _fieldMode,
                _groundArrived,
                _surfaceArrived,
                _airArrived,
                _groundHandles.Count,
                _surfaceHandles.Count,
                _airHandles.Count,
                _activePresetTotal,
                _multiGoalEnabled,
                _crowdWorld.ActiveGoalCount,
                _decoyActive,
                _decoyRemainingSeconds,
                metrics.TotalStepMs,
                metrics.GroundMs,
                metrics.SurfaceMs,
                metrics.AirMs,
                _crowdWorld.ActiveSurfaceAvoidanceTier,
                _groundNote,
                _surfaceNote,
                _airNote,
                _isGroundUsingNearestGoal,
                _groundResolvedGoal,
                _routeDisplayModel,
                _isGuiCollapsed
            );
            _hudPresenter.Render(in state);
        }

        private void HandleHudCommand(PathfindingDemoHudCommand command)
        {
            switch (command)
            {
                case PathfindingDemoHudCommand.SelectPreset36:
                    SetAgentPreset(PathfindingDemoConstants.PresetSmallTotal);
                    break;
                case PathfindingDemoHudCommand.SelectPreset300:
                    SetAgentPreset(PathfindingDemoConstants.PresetMediumTotal);
                    break;
                case PathfindingDemoHudCommand.SelectPreset1000:
                    SetAgentPreset(PathfindingDemoConstants.PresetLargeTotal);
                    break;
                case PathfindingDemoHudCommand.ToggleMultiGoal:
                    SetMultiGoalEnabled(!_multiGoalEnabled);
                    break;
                case PathfindingDemoHudCommand.DropDecoy:
                    DropDecoy();
                    break;
                case PathfindingDemoHudCommand.RestartAll:
                    RestartAll();
                    break;
                case PathfindingDemoHudCommand.RestartGround:
                    RestartMode(LocomotionMode.Ground);
                    break;
                case PathfindingDemoHudCommand.RestartSurface:
                    RestartMode(LocomotionMode.Surface);
                    break;
                case PathfindingDemoHudCommand.RestartAir:
                    RestartMode(LocomotionMode.Air);
                    break;
                case PathfindingDemoHudCommand.CycleFieldVisualization:
                    CycleFieldVisualization();
                    break;
                case PathfindingDemoHudCommand.ResetGoal:
                    ResetGoal();
                    break;
                case PathfindingDemoHudCommand.ResetView:
                    ResetCameraView();
                    break;
                case PathfindingDemoHudCommand.ToggleCandidateRoutes:
                    SetCandidateRoutesVisible(!_showCandidateRoutes);
                    break;
                case PathfindingDemoHudCommand.ToggleCollapsed:
                    SetGuiCollapsed(!_isGuiCollapsed);
                    break;
                case PathfindingDemoHudCommand.BackToMenu:
                    DemoSceneCatalog.LoadMenu();
                    break;
            }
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

                _astarWorld = new PathfindingWorld(_volumeAsset);

                var crowdSettings = new CrowdWorldSettings()
                    .WithMemoryTier(CrowdMemoryTier.Tier1Budget64MiB)
                    .WithInitialAgentCapacity(PathfindingDemoConstants.PresetLargeTotal + 64)
                    .WithPhysicsFootholdRaycast(true, _terrainLayerMask.value)
                    .WithVelocitySmoothing(CrowdWorldSettings.DefaultVelocitySmoothing)
                    .WithStaticBoundaryConstraints(true)
                    .WithOpenSpacePersonalSpaceScale(DemoOpenSpacePersonalSpaceScale);

                _crowdWorld = new CrowdNavigationWorld(
                    _astarWorld,
                    crowdSettings,
                    _groundProfile,
                    _surfaceProfile,
                    _airProfile
                );

                _agentsRoot = new GameObject("SpawnedAgents").transform;
                _agentsRoot.SetParent(transform, false);

                CreateDynamicGoalMarkers();

                var initialGoal =
                    _defaultGoalAnchor != null
                        ? _defaultGoalAnchor.position
                        : PathfindingDemoConstants.DefaultGoalPosition;

                _currentGoal = initialGoal;
                _groundResolvedGoal = initialGoal;
                _surfaceResolvedGoal = initialGoal;
                _airResolvedGoal = initialGoal;
                _patrolGoalAPosition = PathfindingDemoConstants.PatrolCenterA;
                _patrolGoalBPosition = PathfindingDemoConstants.PatrolCenterB;
                _activeDecoyPosition = PathfindingDemoConstants.DefaultDecoyPosition;

                _activePresetTotal = PathfindingDemoConstants.PresetSmallTotal;
                _groundTargetCount = PathfindingDemoConstants.AgentsPerMode;
                _surfaceTargetCount = PathfindingDemoConstants.AgentsPerMode;
                _airTargetCount = PathfindingDemoConstants.AgentsPerMode;

                RebuildModeCrowd(LocomotionMode.Ground);
                RebuildModeCrowd(LocomotionMode.Surface);
                RebuildModeCrowd(LocomotionMode.Air);

                ApplyGoalInternal(initialGoal);
                SyncAllVisuals(0f);
                _isInitialized = true;

                if (_hudDocument == null)
                {
                    _hudDocument = GetComponentInChildren<UIDocument>(includeInactive: true);
                }

                if (_hudDocument != null)
                {
                    _hudPresenter = new PathfindingDemoHudPresenter(_hudDocument, HandleHudCommand);
                    RefreshHud();
                }
            }
            catch
            {
                DisposeResources();
                throw;
            }
        }

        public void SetAgentPreset(int totalAgents)
        {
            if (!_isInitialized)
            {
                return;
            }

            if (totalAgents >= PathfindingDemoConstants.PresetLargeTotal)
            {
                _activePresetTotal = PathfindingDemoConstants.PresetLargeTotal;
                _groundTargetCount = PathfindingDemoConstants.PresetLargeGround;
                _surfaceTargetCount = PathfindingDemoConstants.PresetLargeSurface;
                _airTargetCount = PathfindingDemoConstants.PresetLargeAir;
            }
            else if (totalAgents >= PathfindingDemoConstants.PresetMediumTotal)
            {
                _activePresetTotal = PathfindingDemoConstants.PresetMediumTotal;
                _groundTargetCount = PathfindingDemoConstants.PresetMediumGround;
                _surfaceTargetCount = PathfindingDemoConstants.PresetMediumSurface;
                _airTargetCount = PathfindingDemoConstants.PresetMediumAir;
            }
            else
            {
                _activePresetTotal = PathfindingDemoConstants.PresetSmallTotal;
                _groundTargetCount = PathfindingDemoConstants.AgentsPerMode;
                _surfaceTargetCount = PathfindingDemoConstants.AgentsPerMode;
                _airTargetCount = PathfindingDemoConstants.AgentsPerMode;
            }

            RebuildModeCrowd(LocomotionMode.Ground);
            RebuildModeCrowd(LocomotionMode.Surface);
            RebuildModeCrowd(LocomotionMode.Air);
            ApplyActiveGoalsToCrowdWorld();
            SyncAllVisuals(0f);
            RefreshHud();
        }

        public void SetMultiGoalEnabled(bool enabled)
        {
            if (!_isInitialized)
            {
                return;
            }

            _multiGoalEnabled = enabled;
            UpdateDynamicGoalMarkersVisibility();
            UpdatePatrolGoalPositions(0f);
            ApplyActiveGoalsToCrowdWorld();
            RefreshFieldVisualizer();
            RefreshHud();
        }

        public void DropDecoy(Vector3? worldPosition = null)
        {
            if (!_isInitialized || _crowdWorld == null)
            {
                return;
            }

            var requested = worldPosition ?? PathfindingDemoConstants.DefaultDecoyPosition;
            if (
                _crowdWorld.TryResolveGoalForMode(
                    LocomotionMode.Ground,
                    requested.ToNavVec3(),
                    GetStartCenter(LocomotionMode.Ground).ToNavVec3(),
                    out var resolved,
                    out _,
                    PathfindingDemoConstants.GoalSnapSearchRadiusCells,
                    PathfindingDemoConstants.GroundGoalSnapMaxVerticalCells
                )
            )
            {
                _activeDecoyPosition = resolved.ToVector3();
            }
            else
            {
                _activeDecoyPosition = requested;
            }

            _decoyActive = true;
            _decoyRemainingSeconds = PathfindingDemoConstants.DecoyDurationSeconds;
            UpdateDynamicGoalMarkersVisibility();
            UpdateDecoyMarkerVisuals();
            ApplyActiveGoalsToCrowdWorld();
            RefreshFieldVisualizer();
            RefreshHud();
        }

        public void ClearDecoy()
        {
            if (!_decoyActive)
            {
                return;
            }

            _decoyActive = false;
            _decoyRemainingSeconds = 0f;
            UpdateDynamicGoalMarkersVisibility();
            if (_isInitialized)
            {
                ApplyActiveGoalsToCrowdWorld();
                RefreshFieldVisualizer();
                RefreshHud();
            }
        }

        public void StepSimulation(float deltaTime)
        {
            if (!_isInitialized || _crowdWorld == null || deltaTime <= 0f)
            {
                return;
            }

            var goalsChanged = false;
            if (_multiGoalEnabled)
            {
                UpdatePatrolGoalPositions(deltaTime);
                goalsChanged = true;
            }

            if (_decoyActive)
            {
                _decoyRemainingSeconds -= deltaTime;
                if (_decoyRemainingSeconds <= 0f)
                {
                    _decoyActive = false;
                    _decoyRemainingSeconds = 0f;
                    UpdateDynamicGoalMarkersVisibility();
                    goalsChanged = true;
                }
                else
                {
                    UpdateDecoyMarkerVisuals();
                }
            }

            if (goalsChanged)
            {
                ApplyActiveGoalsToCrowdWorld();
            }

            _crowdWorld.SetFocusPosition(_cameraRig.Target.ToNavVec3());
            _crowdWorld.Step(deltaTime);
            _stepCounter++;

            SyncAllVisuals(deltaTime);

            if (_fieldMode == FieldVisualizationMode.Air && (_stepCounter % OverlayWarmupFramesOnStep) == 0)
            {
                RefreshFieldVisualizer();
            }
        }

        public void RestartAll()
        {
            if (!_isInitialized)
            {
                return;
            }

            RebuildModeCrowd(LocomotionMode.Ground);
            RebuildModeCrowd(LocomotionMode.Surface);
            RebuildModeCrowd(LocomotionMode.Air);
            ApplyActiveGoalsToCrowdWorld();
            SyncAllVisuals(0f);
            RefreshHud();
        }

        public void RestartMode(LocomotionMode mode)
        {
            if (!_isInitialized)
            {
                return;
            }

            RebuildModeCrowd(mode);
            AssignAgentGoalIdsForMode(mode);
            SyncAllVisuals(0f);
            RefreshHud();
        }

        public void ResetGoal()
        {
            if (!_isInitialized)
            {
                return;
            }

            _decoyActive = false;
            _decoyRemainingSeconds = 0f;
            UpdateDynamicGoalMarkersVisibility();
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
                RefreshHud();
            }
        }

        public void SetCandidateRoutesVisible(bool visible)
        {
            _showCandidateRoutes = visible;
            _routeComparison.SyncLineRenderers(_candidatePathLines, _showCandidateRoutes);
            RebuildRouteDisplayModel();
            RefreshHud();
        }

        public void SetGuiCollapsed(bool collapsed)
        {
            _isGuiCollapsed = collapsed;
            RefreshHud();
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
            if (_hudPresenter != null)
            {
                return _hudPresenter.IsScreenPointInsideHud(screenPos, _isGuiCollapsed);
            }

            return PathfindingDemoHudPresenter.IsScreenPointInsideFallbackRect(screenPos, _isGuiCollapsed);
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

        public void CopyAgentPositions(LocomotionMode mode, List<Vector3> destination)
        {
            if (destination == null)
            {
                throw new ArgumentNullException(nameof(destination));
            }

            destination.Clear();
            if (!_isInitialized || _crowdWorld == null)
            {
                return;
            }

            _crowdWorld.CopyModeAgentPositions(mode, destination);
        }

        public void CopyAgentNormals(LocomotionMode mode, List<Vector3> destination)
        {
            if (destination == null)
            {
                throw new ArgumentNullException(nameof(destination));
            }

            destination.Clear();
            if (!_isInitialized || _crowdWorld == null)
            {
                return;
            }

            _crowdWorld.CopyModeAgentNormals(mode, destination);
        }

        public Vector3 GetAgentPosition(LocomotionMode mode, int index)
        {
            if (!_isInitialized || _crowdWorld == null)
            {
                return Vector3.zero;
            }

            var handles = GetHandleList(mode);
            if ((uint)index >= (uint)handles.Count)
            {
                return Vector3.zero;
            }

            return _crowdWorld.TryGetAgentState(handles[index], out var state)
                ? state.Position.ToVector3()
                : Vector3.zero;
        }

        public int CountArrived(LocomotionMode mode)
        {
            if (!_isInitialized || _crowdWorld == null)
            {
                return 0;
            }

            _crowdWorld.CopyModeAgentPositions(mode, _positionScratch);
            var arrivalSq = PathfindingDemoConstants.ArrivalDistance * PathfindingDemoConstants.ArrivalDistance;
            var primary = mode switch
            {
                LocomotionMode.Ground => _groundResolvedGoal,
                LocomotionMode.Surface => _surfaceResolvedGoal,
                LocomotionMode.Air => _airResolvedGoal,
                _ => _currentGoal,
            };

            var arrived = 0;
            for (var i = 0; i < _positionScratch.Count; i++)
            {
                var p = _positionScratch[i];
                if (_decoyActive && (p - _activeDecoyPosition).sqrMagnitude <= arrivalSq)
                {
                    arrived++;
                    continue;
                }

                if ((p - primary).sqrMagnitude <= arrivalSq)
                {
                    arrived++;
                    continue;
                }

                if (
                    _multiGoalEnabled
                    && (
                        (p - _patrolGoalAPosition).sqrMagnitude <= arrivalSq
                        || (p - _patrolGoalBPosition).sqrMagnitude <= arrivalSq
                    )
                )
                {
                    arrived++;
                }
            }

            return arrived;
        }

        private void DisposeResources()
        {
            _hudPresenter?.Dispose();
            _hudPresenter = null;

            DisposeTransformAccess(ref _groundTransformAccess);
            DisposeTransformAccess(ref _surfaceTransformAccess);
            DisposeTransformAccess(ref _airTransformAccess);

            _crowdWorld?.Dispose();
            _astarWorld?.Dispose();
            _crowdWorld = null;
            _astarWorld = null;

            _groundHandles.Clear();
            _surfaceHandles.Clear();
            _airHandles.Clear();
            _groundVisualPool.Clear();
            _surfaceVisualPool.Clear();
            _airVisualPool.Clear();

            DestroyObjectSafe(ref _agentsRoot);
            DestroyObjectSafe(ref _dynamicMarkersRoot);
            _patrolMarkerA = null;
            _patrolMarkerB = null;
            _decoyMarker = null;
            _decoyHaloRing = null;

            DestroyMaterialSafe(ref _patrolMarkerMaterial);
            DestroyMaterialSafe(ref _decoyMarkerMaterial);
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

            var groundRef = _groundHandles.Count > 0 ? GetAgentPosition(LocomotionMode.Ground, 0) : groundStart;
            var surfaceRef = _surfaceHandles.Count > 0 ? GetAgentPosition(LocomotionMode.Surface, 0) : surfaceStart;
            var airRef = _airHandles.Count > 0 ? GetAgentPosition(LocomotionMode.Air, 0) : airStart;

            var groundOk = _crowdWorld.TryResolveGoalForMode(
                LocomotionMode.Ground,
                worldGoal.ToNavVec3(),
                groundRef.ToNavVec3(),
                out var gRes,
                out var gNearest,
                PathfindingDemoConstants.GoalSnapSearchRadiusCells,
                PathfindingDemoConstants.GroundGoalSnapMaxVerticalCells
            );
            var surfaceOk = _crowdWorld.TryResolveGoalForMode(
                LocomotionMode.Surface,
                worldGoal.ToNavVec3(),
                surfaceRef.ToNavVec3(),
                out var sRes,
                out var sNearest,
                PathfindingDemoConstants.GoalSnapSearchRadiusCells,
                PathfindingDemoConstants.SurfaceGoalSnapMaxVerticalCells
            );
            var airOk = _crowdWorld.TryResolveGoalForMode(
                LocomotionMode.Air,
                worldGoal.ToNavVec3(),
                airRef.ToNavVec3(),
                out var aRes,
                out var aNearest,
                PathfindingDemoConstants.GoalSnapSearchRadiusCells,
                PathfindingDemoConstants.AirGoalSnapMaxVerticalCells
            );

            var groundExact = FinalizeModeResolution(
                groundOk,
                gRes.ToVector3(),
                gNearest,
                worldGoal,
                ref _groundResolvedGoal,
                out _isGroundUsingNearestGoal,
                out _groundNote
            );
            var surfaceExact = FinalizeModeResolution(
                surfaceOk,
                sRes.ToVector3(),
                sNearest,
                worldGoal,
                ref _surfaceResolvedGoal,
                out _isSurfaceUsingNearestGoal,
                out _surfaceNote
            );
            var airExact = FinalizeModeResolution(
                airOk,
                aRes.ToVector3(),
                aNearest,
                worldGoal,
                ref _airResolvedGoal,
                out _isAirUsingNearestGoal,
                out _airNote
            );

            if (groundOk || surfaceOk || airOk)
            {
                _currentGoal = worldGoal;
                if (_goalMarker != null)
                {
                    _goalMarker.position = worldGoal;
                }
            }

            ApplyActiveGoalsToCrowdWorld();

            RebuildPreviewPath(groundStart, _groundResolvedGoal, in _groundProfile, _groundPath, _groundPathLine);
            RebuildPreviewPath(surfaceStart, _surfaceResolvedGoal, in _surfaceProfile, _surfacePath, _surfacePathLine);
            RebuildPreviewPath(airStart, _airResolvedGoal, in _airProfile, _airPath, _airPathLine);

            _routeComparison.Evaluate(_astarWorld, groundStart, _groundResolvedGoal, in _groundProfile);
            _routeComparison.SyncLineRenderers(_candidatePathLines, _showCandidateRoutes);
            RebuildRouteDisplayModel();
            RefreshArrivedCounts();

            RefreshFieldVisualizer();
            RefreshHud();
            return groundExact && surfaceExact && airExact;
        }

        private void ApplyActiveGoalsToCrowdWorld()
        {
            if (_crowdWorld == null)
            {
                return;
            }

            var goalCount = 0;

            var surfaceDiffers = (_surfaceResolvedGoal - _groundResolvedGoal).sqrMagnitude > GoalMatchEpsilonSq;
            var airDiffers = (_airResolvedGoal - _groundResolvedGoal).sqrMagnitude > GoalMatchEpsilonSq;

            _goalArrayScratch[goalCount++] = CrowdGoalDescriptor
                .Create(PathfindingDemoConstants.PrimaryGoalId, _groundResolvedGoal.ToNavVec3())
                .WithPriority(PathfindingDemoConstants.PrimaryGoalPriority)
                .WithRadius(GoalInnerRadiusMeters);

            if (_multiGoalEnabled)
            {
                _goalArrayScratch[goalCount++] = CrowdGoalDescriptor
                    .Create(PathfindingDemoConstants.PatrolGoalAId, _patrolGoalAPosition.ToNavVec3())
                    .WithPriority(PathfindingDemoConstants.PatrolGoalPriority)
                    .WithRadius(GoalInnerRadiusMeters);
                _goalArrayScratch[goalCount++] = CrowdGoalDescriptor
                    .Create(PathfindingDemoConstants.PatrolGoalBId, _patrolGoalBPosition.ToNavVec3())
                    .WithPriority(PathfindingDemoConstants.PatrolGoalPriority)
                    .WithRadius(GoalInnerRadiusMeters);
            }
            else
            {
                if (surfaceDiffers)
                {
                    _goalArrayScratch[goalCount++] = CrowdGoalDescriptor
                        .Create(SurfaceOverrideGoalId, _surfaceResolvedGoal.ToNavVec3())
                        .WithPriority((byte)(PathfindingDemoConstants.PrimaryGoalPriority - 5))
                        .WithRadius(GoalInnerRadiusMeters);
                }

                if (airDiffers)
                {
                    _goalArrayScratch[goalCount++] = CrowdGoalDescriptor
                        .Create(AirOverrideGoalId, _airResolvedGoal.ToNavVec3())
                        .WithPriority((byte)(PathfindingDemoConstants.PrimaryGoalPriority - 10))
                        .WithRadius(GoalInnerRadiusMeters);
                }
            }

            if (_decoyActive)
            {
                _goalArrayScratch[goalCount++] = CrowdGoalDescriptor
                    .Create(PathfindingDemoConstants.DecoyGoalId, _activeDecoyPosition.ToNavVec3())
                    .WithPriority(PathfindingDemoConstants.DecoyGoalPriority)
                    .WithRadius(GoalInnerRadiusMeters)
                    .WithDecoy(true);
            }

            _crowdWorld.SetGoals(_goalArrayScratch.AsSpan(0, goalCount));

            AssignAgentGoalIdsForMode(LocomotionMode.Ground);
            AssignAgentGoalIdsForMode(LocomotionMode.Surface);
            AssignAgentGoalIdsForMode(LocomotionMode.Air);
        }

        private void AssignAgentGoalIdsForMode(LocomotionMode mode)
        {
            if (_crowdWorld == null)
            {
                return;
            }

            var handles = GetHandleList(mode);
            var surfaceDiffers = (_surfaceResolvedGoal - _groundResolvedGoal).sqrMagnitude > GoalMatchEpsilonSq;
            var airDiffers = (_airResolvedGoal - _groundResolvedGoal).sqrMagnitude > GoalMatchEpsilonSq;

            for (var i = 0; i < handles.Count; i++)
            {
                int goalId;
                if (_decoyActive)
                {
                    goalId = PathfindingDemoConstants.DecoyGoalId;
                }
                else if (_multiGoalEnabled)
                {
                    goalId = CrowdAgentDescriptor.SharedAllGoalsSlot;
                }
                else if (mode == LocomotionMode.Surface && surfaceDiffers)
                {
                    goalId = SurfaceOverrideGoalId;
                }
                else if (mode == LocomotionMode.Air && airDiffers)
                {
                    goalId = AirOverrideGoalId;
                }
                else
                {
                    goalId = PathfindingDemoConstants.PrimaryGoalId;
                }

                _crowdWorld.SetAgentGoal(handles[i], goalId);
            }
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

        private static bool FinalizeModeResolution(
            bool succeeded,
            Vector3 resolved,
            bool isNearestFallback,
            Vector3 requestedGoal,
            ref Vector3 currentValidGoal,
            out bool usingNearestGoal,
            out string statusNote
        )
        {
            if (!succeeded)
            {
                usingNearestGoal = false;
                statusNote = "(blocked: kept)";
                return false;
            }

            currentValidGoal = resolved;
            if (isNearestFallback)
            {
                usingNearestGoal = true;
                statusNote = "(nearest)";
                return false;
            }

            usingNearestGoal = false;
            statusNote =
                Vector3.Distance(requestedGoal, resolved)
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

            if (keyboard.mKey.wasPressedThisFrame)
            {
                SetMultiGoalEnabled(!_multiGoalEnabled);
            }

            if (keyboard.dKey.wasPressedThisFrame)
            {
                DropDecoy();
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
            if (_fieldVisualizer == null || _crowdWorld == null)
            {
                return;
            }

            switch (_fieldMode)
            {
                case FieldVisualizationMode.Ground:
                    _fieldVisualizer.RebuildFromCrowdWorld(
                        _crowdWorld,
                        LocomotionMode.Ground,
                        _groundResolvedGoal,
                        PathfindingDemoConstants.GroundColor
                    );
                    break;
                case FieldVisualizationMode.Surface:
                    _fieldVisualizer.RebuildFromCrowdWorld(
                        _crowdWorld,
                        LocomotionMode.Surface,
                        _surfaceResolvedGoal,
                        PathfindingDemoConstants.SurfaceColor
                    );
                    break;
                case FieldVisualizationMode.Air:
                    _fieldVisualizer.RebuildFromCrowdWorld(
                        _crowdWorld,
                        LocomotionMode.Air,
                        _airResolvedGoal,
                        PathfindingDemoConstants.AirColor
                    );
                    break;
                default:
                    _fieldVisualizer.Clear();
                    break;
            }
        }

        private void RebuildModeCrowd(LocomotionMode mode)
        {
            var center = GetStartCenter(mode);
            var targetCount = GetTargetCount(mode);
            var profile = GetProfile(mode);
            var baseSpeed = GetBaseSpeed(mode);
            var handles = GetHandleList(mode);

            _crowdWorld.ClearModeAgents(mode);
            handles.Clear();

            var columns =
                targetCount <= PathfindingDemoConstants.AgentsPerMode ? SpawnColumnsSmall
                : targetCount <= PathfindingDemoConstants.PresetMediumGround ? SpawnColumnsMedium
                : SpawnColumnsLarge;
            var spacingScale =
                targetCount <= PathfindingDemoConstants.AgentsPerMode ? 1.0f : LargePresetSpawnSpacingScale;
            var spacingX = PathfindingDemoConstants.SpawnHorizontalSpacing * spacingScale;
            var spacingZ = PathfindingDemoConstants.SpawnVerticalSpacing * spacingScale;
            var rows = (targetCount + columns - 1) / columns;

            var bounds = PathfindingDemoConstants.VolumeBounds;
            var minX = bounds.min.x + SpawnBoundsMarginMeters;
            var maxX = bounds.max.x - SpawnBoundsMarginMeters;
            var minZ = bounds.min.z + SpawnBoundsMarginMeters;
            var maxZ = bounds.max.z - SpawnBoundsMarginMeters;

            for (var i = 0; i < targetCount; i++)
            {
                var col = i % columns;
                var row = i / columns;
                var offsetX = (col - (columns - 1) * 0.5f) * spacingX;
                var offsetZ = (row - (rows - 1) * 0.5f) * spacingZ;
                var offsetY =
                    mode == LocomotionMode.Air ? (row % 3) * PathfindingDemoConstants.AirSpawnLayerOffsetY : 0f;
                var spawnPos = new Vector3(
                    Mathf.Clamp(center.x + offsetX, minX, maxX),
                    center.y + offsetY,
                    Mathf.Clamp(center.z + offsetZ, minZ, maxZ)
                );

                var speedT =
                    targetCount > 1
                        ? ((i * SpeedVariationStride) % targetCount) / (float)(targetCount - 1)
                        : SingleAgentSpeedLerp;
                var individualSpeed =
                    baseSpeed
                    * Mathf.Lerp(
                        PathfindingDemoConstants.AgentSpeedVariationMin,
                        PathfindingDemoConstants.AgentSpeedVariationMax,
                        speedT
                    );

                var avoidanceRadiusScale =
                    targetCount <= PathfindingDemoConstants.AgentsPerMode
                        ? SmallPresetAvoidanceRadiusScale
                        : LargePresetAvoidanceRadiusScale;
                var descriptor = CrowdAgentDescriptor
                    .Create(in profile, spawnPos.ToNavVec3())
                    .WithSurfaceNormal(NavVec3.Up)
                    .WithMaxSpeed(individualSpeed)
                    .WithAvoidanceRadius(PathfindingDemoConstants.CrowdAgentRadius * avoidanceRadiusScale)
                    .WithStoppingDistance(AgentArrivalStoppingDistanceMeters)
                    .WithGoalId(PathfindingDemoConstants.PrimaryGoalId)
                    .WithAvoidance(enabled: true);

                var handle = _crowdWorld.AddAgent(in descriptor);
                handles.Add(handle);
            }

            EnsureVisualPoolAndTransformAccess(mode, targetCount);
        }

        private void EnsureVisualPoolAndTransformAccess(LocomotionMode mode, int activeCount)
        {
            var pool = mode switch
            {
                LocomotionMode.Ground => _groundVisualPool,
                LocomotionMode.Surface => _surfaceVisualPool,
                LocomotionMode.Air => _airVisualPool,
                _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
            };
            var prefab = mode switch
            {
                LocomotionMode.Ground => _groundAgentPrefab,
                LocomotionMode.Surface => _surfaceAgentPrefab,
                LocomotionMode.Air => _airAgentPrefab,
                _ => null,
            };
            var prefix = mode switch
            {
                LocomotionMode.Ground => "GroundAgent",
                LocomotionMode.Surface => "SurfaceAgent",
                LocomotionMode.Air => "AirAgent",
                _ => "Agent",
            };

            while (pool.Count < activeCount)
            {
                pool.Add(SpawnSingleVisual(prefix, prefab, pool.Count));
            }

            for (var i = 0; i < pool.Count; i++)
            {
                if (pool[i] != null)
                {
                    pool[i].gameObject.SetActive(i < activeCount);
                }
            }

            var activeTransforms = new Transform[activeCount];
            for (var i = 0; i < activeCount; i++)
            {
                activeTransforms[i] = pool[i];
            }

            if (mode == LocomotionMode.Ground)
            {
                DisposeTransformAccess(ref _groundTransformAccess);
                _groundTransformAccess = new TransformAccessArray(activeTransforms);
            }
            else if (mode == LocomotionMode.Surface)
            {
                DisposeTransformAccess(ref _surfaceTransformAccess);
                _surfaceTransformAccess = new TransformAccessArray(activeTransforms);
            }
            else
            {
                DisposeTransformAccess(ref _airTransformAccess);
                _airTransformAccess = new TransformAccessArray(activeTransforms);
            }
        }

        private Transform SpawnSingleVisual(string prefix, GameObject prefab, int index)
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

            instance.name = $"{prefix}_{index:000}";
            return instance.transform;
        }

        private void CreateDynamicGoalMarkers()
        {
            _dynamicMarkersRoot = new GameObject("DynamicGoalMarkers").transform;
            _dynamicMarkersRoot.SetParent(transform, false);

            _patrolMarkerMaterial = CreateRuntimeMarkerMaterial(PathfindingDemoConstants.PatrolGoalColor);
            _decoyMarkerMaterial = CreateRuntimeMarkerMaterial(PathfindingDemoConstants.DecoyGoalColor);

            _patrolMarkerA = CreateRuntimeBeacon(
                "PatrolGoalMarkerA",
                _dynamicMarkersRoot,
                _patrolMarkerMaterial,
                PatrolMarkerBeamWidth,
                PatrolMarkerBeamHeight,
                PatrolMarkerOrbHeight,
                PatrolMarkerOrbScale,
                withHalo: false,
                out _
            );
            _patrolMarkerB = CreateRuntimeBeacon(
                "PatrolGoalMarkerB",
                _dynamicMarkersRoot,
                _patrolMarkerMaterial,
                PatrolMarkerBeamWidth,
                PatrolMarkerBeamHeight,
                PatrolMarkerOrbHeight,
                PatrolMarkerOrbScale,
                withHalo: false,
                out _
            );
            _decoyMarker = CreateRuntimeBeacon(
                "DecoyGoalMarker",
                _dynamicMarkersRoot,
                _decoyMarkerMaterial,
                DecoyBeaconWidth,
                DecoyBeaconHeight,
                DecoyOrbHeight,
                DecoyOrbScale,
                withHalo: true,
                out _decoyHaloRing
            );

            UpdateDynamicGoalMarkersVisibility();
        }

        private void UpdateDynamicGoalMarkersVisibility()
        {
            if (_patrolMarkerA != null)
            {
                _patrolMarkerA.gameObject.SetActive(_multiGoalEnabled);
            }

            if (_patrolMarkerB != null)
            {
                _patrolMarkerB.gameObject.SetActive(_multiGoalEnabled);
            }

            if (_decoyMarker != null)
            {
                _decoyMarker.gameObject.SetActive(_decoyActive);
            }
        }

        private void UpdatePatrolGoalPositions(float deltaTime)
        {
            _patrolPhaseRadians += deltaTime * PathfindingDemoConstants.PatrolAngularSpeedRadPerSec;
            var radius = PathfindingDemoConstants.PatrolRadiusMeters;

            var rawA =
                PathfindingDemoConstants.PatrolCenterA
                + new Vector3(Mathf.Cos(_patrolPhaseRadians) * radius, 0f, Mathf.Sin(_patrolPhaseRadians) * radius);
            var rawB =
                PathfindingDemoConstants.PatrolCenterB
                + new Vector3(
                    Mathf.Cos(-_patrolPhaseRadians * 1.15f) * (radius * 0.7f),
                    0f,
                    Mathf.Sin(-_patrolPhaseRadians * 1.15f) * (radius * 0.55f)
                );

            _patrolGoalAPosition = ResolveWalkablePatrolPosition(rawA, PathfindingDemoConstants.PatrolCenterA);
            _patrolGoalBPosition = ResolveWalkablePatrolPosition(rawB, PathfindingDemoConstants.PatrolCenterB);

            if (_patrolMarkerA != null)
            {
                _patrolMarkerA.position = _patrolGoalAPosition;
            }

            if (_patrolMarkerB != null)
            {
                _patrolMarkerB.position = _patrolGoalBPosition;
            }
        }

        private Vector3 ResolveWalkablePatrolPosition(Vector3 desired, Vector3 fallback)
        {
            if (
                _crowdWorld != null
                && _crowdWorld.TryResolveGoalForMode(
                    LocomotionMode.Ground,
                    desired.ToNavVec3(),
                    GetStartCenter(LocomotionMode.Ground).ToNavVec3(),
                    out var resolved,
                    out _,
                    PathfindingDemoConstants.GoalSnapSearchRadiusCells,
                    PathfindingDemoConstants.GroundGoalSnapMaxVerticalCells
                )
            )
            {
                return resolved.ToVector3();
            }

            return fallback;
        }

        private void UpdateDecoyMarkerVisuals()
        {
            if (_decoyMarker == null)
            {
                return;
            }

            _decoyMarker.position = _activeDecoyPosition;
            if (_decoyHaloRing != null)
            {
                var remainingRatio = Mathf.Clamp01(
                    _decoyRemainingSeconds / PathfindingDemoConstants.DecoyDurationSeconds
                );
                var pulse = 1f + Mathf.Sin(_decoyRemainingSeconds * DecoyPulseFrequencyRadPerSec) * DecoyPulseAmplitude;
                var scaleXZ = DecoyBaseHaloRadius * Mathf.Lerp(DecoyMinHaloScale, 1f, remainingRatio) * pulse;
                _decoyHaloRing.localScale = new Vector3(scaleXZ, DecoyHaloThickness, scaleXZ);
            }
        }

        private static Material CreateRuntimeMarkerMaterial(Color color)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null)
            {
                shader = Shader.Find("Universal Render Pipeline/Simple Lit");
            }

            if (shader == null)
            {
                shader = Shader.Find("Standard");
            }

            if (shader == null)
            {
                shader = Shader.Find("Sprites/Default");
            }

            var mat = new Material(shader);
            if (mat.HasProperty("_BaseColor"))
            {
                mat.SetColor("_BaseColor", color);
            }

            if (mat.HasProperty("_Color"))
            {
                mat.SetColor("_Color", color);
            }

            return mat;
        }

        private static Transform CreateRuntimeBeacon(
            string name,
            Transform parent,
            Material material,
            float beamWidth,
            float beamHeight,
            float orbHeight,
            float orbScale,
            bool withHalo,
            out Transform haloTransform
        )
        {
            haloTransform = null;
            var root = new GameObject(name).transform;
            root.SetParent(parent, false);

            var beam = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            beam.name = "Beam";
            beam.transform.SetParent(root, false);
            beam.transform.localPosition = new Vector3(0f, beamHeight * 0.5f, 0f);
            beam.transform.localScale = new Vector3(beamWidth, beamHeight * 0.5f, beamWidth);
            RemoveColliderSafe(beam);
            beam.GetComponent<MeshRenderer>().sharedMaterial = material;

            var orb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            orb.name = "Orb";
            orb.transform.SetParent(root, false);
            orb.transform.localPosition = new Vector3(0f, orbHeight, 0f);
            orb.transform.localScale = new Vector3(orbScale, orbScale, orbScale);
            RemoveColliderSafe(orb);
            orb.GetComponent<MeshRenderer>().sharedMaterial = material;

            if (withHalo)
            {
                var halo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                halo.name = "HaloRing";
                halo.transform.SetParent(root, false);
                halo.transform.localPosition = new Vector3(0f, DecoyHaloHeight, 0f);
                halo.transform.localScale = new Vector3(DecoyBaseHaloRadius, DecoyHaloThickness, DecoyBaseHaloRadius);
                RemoveColliderSafe(halo);
                halo.GetComponent<MeshRenderer>().sharedMaterial = material;
                haloTransform = halo.transform;
            }

            return root;
        }

        private static void RemoveColliderSafe(GameObject go)
        {
            if (go.TryGetComponent<Collider>(out var col))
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

        private void SyncAllVisuals(float deltaTime)
        {
            if (_crowdWorld == null)
            {
                return;
            }

            CrowdTransformSyncUtility.SyncModeTransforms(
                _crowdWorld,
                LocomotionMode.Ground,
                _groundTransformAccess,
                deltaTime
            );
            CrowdTransformSyncUtility.SyncModeTransforms(
                _crowdWorld,
                LocomotionMode.Surface,
                _surfaceTransformAccess,
                deltaTime
            );
            CrowdTransformSyncUtility.SyncModeTransforms(
                _crowdWorld,
                LocomotionMode.Air,
                _airTransformAccess,
                deltaTime
            );
            RefreshArrivedCounts();
        }

        private void RefreshArrivedCounts()
        {
            _groundArrived = CountArrived(LocomotionMode.Ground);
            _surfaceArrived = CountArrived(LocomotionMode.Surface);
            _airArrived = CountArrived(LocomotionMode.Air);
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

        private int GetTargetCount(LocomotionMode mode)
        {
            return mode switch
            {
                LocomotionMode.Ground => _groundTargetCount,
                LocomotionMode.Surface => _surfaceTargetCount,
                LocomotionMode.Air => _airTargetCount,
                _ => PathfindingDemoConstants.AgentsPerMode,
            };
        }

        private AgentProfile GetProfile(LocomotionMode mode)
        {
            return mode switch
            {
                LocomotionMode.Ground => _groundProfile,
                LocomotionMode.Surface => _surfaceProfile,
                LocomotionMode.Air => _airProfile,
                _ => _groundProfile,
            };
        }

        private static float GetBaseSpeed(LocomotionMode mode)
        {
            return mode switch
            {
                LocomotionMode.Ground => PathfindingDemoConstants.GroundSpeed,
                LocomotionMode.Surface => PathfindingDemoConstants.SurfaceSpeed,
                LocomotionMode.Air => PathfindingDemoConstants.AirSpeed,
                _ => PathfindingDemoConstants.GroundSpeed,
            };
        }

        private List<CrowdAgentHandle> GetHandleList(LocomotionMode mode)
        {
            return mode switch
            {
                LocomotionMode.Ground => _groundHandles,
                LocomotionMode.Surface => _surfaceHandles,
                LocomotionMode.Air => _airHandles,
                _ => _groundHandles,
            };
        }

        private static void DisposeTransformAccess(ref TransformAccessArray array)
        {
            if (array.isCreated)
            {
                array.Dispose();
            }
        }

        private static void DestroyObjectSafe(ref Transform target)
        {
            if (target == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Destroy(target.gameObject);
            }
            else
            {
                DestroyImmediate(target.gameObject);
            }

            target = null;
        }

        private static void DestroyMaterialSafe(ref Material material)
        {
            if (material == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Destroy(material);
            }
            else
            {
                DestroyImmediate(material);
            }

            material = null;
        }
    }
}
