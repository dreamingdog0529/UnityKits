using UnityEngine;
using UnityKits.Pathfinding;

namespace UnityKits.Sandbox.PathfindingDemo
{
    public enum FieldVisualizationMode
    {
        Off = 0,
        Ground = 1,
        Surface = 2,
        Air = 3,
    }

    public static class PathfindingDemoConstants
    {
        public const float LegacyTerrainWidthX = 30.0f;
        public const float LegacyTerrainDepthZ = 26.0f;
        public const float MinRequiredTerrainWidthX = 68.0f;
        public const float MinRequiredTerrainDepthZ = 60.0f;
        public const float TerrainWidthX = 72.0f;
        public const float TerrainDepthZ = 60.0f;

        public const float VoxelSize = 0.75f;
        public const int AgentsPerMode = 12;

        public const int PresetSmallTotal = 36;
        public const int PresetMediumTotal = 300;
        public const int PresetLargeTotal = 1000;

        public const int PresetMediumGround = 180;
        public const int PresetMediumSurface = 75;
        public const int PresetMediumAir = 45;

        public const int PresetLargeGround = 600;
        public const int PresetLargeSurface = 250;
        public const int PresetLargeAir = 150;

        public const int PrimaryGoalId = 1;
        public const int PatrolGoalAId = 2;
        public const int PatrolGoalBId = 3;
        public const int DecoyGoalId = 99;
        public const byte PrimaryGoalPriority = 200;
        public const byte PatrolGoalPriority = 180;
        public const byte DecoyGoalPriority = 250;
        public const float DecoyDurationSeconds = 8.0f;
        public const float PatrolRadiusMeters = 8.0f;
        public const float PatrolAngularSpeedRadPerSec = 0.65f;

        public const float GroundSpeed = 6.2f;
        public const float SurfaceSpeed = 5.6f;
        public const float AirSpeed = 7.2f;

        public const float GroundAgentRadius = 0.35f;
        public const float GroundAgentHeight = 1.6f;
        public const float GroundMaxSlopeDegrees = 45f;
        public const float GroundMaxStepHeight = 0.8f;
        public const float GroundMaxDropHeight = 2.0f;

        public const float SurfaceAgentRadius = 0.35f;
        public const float SurfaceMaxAngleDeltaDegrees = 95f;
        public const float SurfaceWallCostMultiplier = 1.0f;

        public const float AirAgentRadius = 0.35f;
        public const float AirPreferredWallClearance = 1.125f;
        public const float AirVerticalCostMultiplier = 1.1f;
        public const float AirTurnRadius = 0.75f;

        public const float CrowdAgentRadius = 0.42f;
        public const float ArrivalDistance = 3.8f;
        public const float StoppingDistance = 3.2f;
        public const float MaxStepDeltaTime = 0.05f;
        public const int GoalSnapSearchRadiusCells = 3;
        public const int GroundGoalSnapMaxVerticalCells = 1;
        public const int SurfaceGoalSnapMaxVerticalCells = 2;
        public const int AirGoalSnapMaxVerticalCells = 2;
        public const float RaycastGoalOffset = VoxelSize * 0.5f;

        public const float GuiHitPadding = 8f;
        public const float HudReferenceWidth = 1920f;
        public const float HudReferenceHeight = 1080f;
        public const float HudScreenMatch = 0.5f;

        public const float PathLineWidth = 0.28f;
        public const float CandidatePathLineWidth = 0.12f;
        public const float PathLineLiftOffset = 0.24f;
        public const float CandidatePathLineLiftOffset = 0.14f;

        public const float CameraMinVerticalFov = 46f;
        public const float CameraMinHorizontalFov = 68f;
        public const float CameraMaxVerticalFov = 105f;
        public const float CameraNearClipPlane = 0.3f;
        public const float CameraFarClipPlane = 300f;

        public const float CameraDefaultYawDegrees = 0f;
        public const float CameraDefaultPitchDegrees = 48f;
        public const float CameraDefaultDistance = 72f;
        public const float CameraMinDistance = 14f;
        public const float CameraMaxDistance = 100f;
        public const float CameraMinPitchDegrees = 15f;
        public const float CameraMaxPitchDegrees = 80f;
        public const float CameraTargetMinX = -34f;
        public const float CameraTargetMaxX = 34f;
        public const float CameraTargetMinZ = -28f;
        public const float CameraTargetMaxZ = 28f;
        public const float CameraOrbitSensitivityDegPerPixel = 0.28f;
        public const float CameraPanSpeedFactor = 0.0016f;
        public const float CameraWheelZoomSpeed = 4.5f;
        public const float CameraPinchZoomSensitivity = 0.08f;

        public const float TapMaxDurationSeconds = 0.35f;
        public const float TapMaxMoveInches = 0.18f;
        public const float TapMinMovePixels = 12f;
        public const float TapMaxMovePixels = 48f;
        public const float DefaultScreenDpi = 96f;

        public const float SeparationCellSize = 2.6f;
        public const float SeparationRadius = 2.5f;
        public const float SeparationWeight = 3.5f;
        public const float FlowWeight = 1.0f;
        public const float SpawnHorizontalSpacing = 1.8f;
        public const float SpawnVerticalSpacing = 1.8f;
        public const float AgentSpeedVariationMin = 0.90f;
        public const float AgentSpeedVariationMax = 1.10f;
        public const float SnapNoteThresholdMultiplier = 1.5f;
        public const float AirSpawnLayerOffsetY = 0.75f;
        public const int FieldVisualizationModeCount = 4;

        public const int CandidateRouteCount = 3;

        public const float CandidateShortestToleranceMeters = VoxelSize * 4.0f;
        public const float CandidateMinExtraLengthMeters = 10.0f;

        public const int GradeSeparatedInterchangeCount = 3;

        public static readonly Bounds VolumeBounds = new Bounds(
            new Vector3(0f, 8.25f, 0f),
            new Vector3(76.5f, 18.0f, 64.5f)
        );

        public static readonly Vector3 CameraDefaultTarget = new Vector3(0f, 2.0f, 0f);

        public static readonly Vector3 GroundStartCenter = new Vector3(-15.0f, 0.375f, -22.5f);
        public static readonly Vector3 SurfaceStartCenter = new Vector3(0.0f, 0.375f, -22.5f);
        public static readonly Vector3 AirStartCenter = new Vector3(12.0f, 3.0f, -22.5f);
        public static readonly Vector3 DefaultGoalPosition = new Vector3(0.0f, 4.875f, 21.0f);
        public static readonly Vector3 PatrolCenterA = new Vector3(-16.0f, 0.375f, 0.0f);
        public static readonly Vector3 PatrolCenterB = new Vector3(16.0f, 4.875f, 16.0f);
        public static readonly Vector3 DefaultDecoyPosition = new Vector3(0.0f, 0.375f, -4.0f);

        public static readonly Color GroundColor = new Color(0.18f, 0.53f, 0.87f, 1f);
        public static readonly Color SurfaceColor = new Color(0.95f, 0.61f, 0.07f, 1f);
        public static readonly Color AirColor = new Color(0.10f, 0.74f, 0.61f, 1f);
        public static readonly Color GoalColor = new Color(0.91f, 0.30f, 0.24f, 1f);
        public static readonly Color PatrolGoalColor = new Color(0.95f, 0.80f, 0.20f, 1f);
        public static readonly Color DecoyGoalColor = new Color(0.92f, 0.25f, 0.85f, 1f);

        public static readonly Color CandidateOverpassOverColor = new Color(0.45f, 0.78f, 0.96f, 0.82f);
        public static readonly Color CandidateOverpassUnderColor = new Color(0.69f, 0.55f, 0.92f, 0.82f);
        public static readonly Color CandidateEastRampColor = new Color(0.88f, 0.56f, 0.52f, 0.82f);

        public static readonly Vector3 AirTowerCenter = new Vector3(4.5f, 7.125f, -1.5f);
        public static readonly Vector3 AirTowerSize = new Vector3(4.5f, 14.25f, 4.5f);

        public static readonly Vector3 WestArchBeamCenter = new Vector3(-21.0f, 4.125f, -9.75f);
        public static readonly Vector3 WestArchBeamSize = new Vector3(9.0f, 0.75f, 4.5f);
        public const float WestArchDeckTopY = 4.5f;

        public static readonly Vector3 HighSkybridgeCenter = new Vector3(-15.0f, 6.375f, 14.25f);
        public static readonly Vector3 HighSkybridgeSize = new Vector3(12.0f, 0.75f, 6.0f);
        public const float HighSkybridgeDeckTopY = 6.75f;
        public const float HighSkybridgeUnderpassClearanceY = 6.0f;

        public static readonly Vector3 EastArchBeamCenter = new Vector3(21.0f, 4.125f, -9.75f);
        public static readonly Vector3 EastArchBeamSize = new Vector3(9.0f, 0.75f, 4.5f);
        public const float EastArchDeckTopY = 4.5f;

        public const float UpperWallZ = 13.5f;
        public const float UpperTerraceTopY = 4.5f;
        public const float LowerFloorTopY = 0.0f;

        public static readonly Vector3 CandidateSkybridgeViaWestDeck = new Vector3(-28.5f, 4.875f, -9.0f);
        public static readonly Vector3 CandidateSkybridgeViaHighBridge = new Vector3(-15.0f, 7.125f, 14.25f);

        public static readonly Vector3 CandidateUnderpassViaWestArch = new Vector3(-21.0f, 0.375f, -9.75f);
        public static readonly Vector3 CandidateUnderpassViaHighBridgeUnder = new Vector3(-15.0f, 0.375f, 14.25f);

        public static readonly Vector3 CandidateEastViaArchDeck = new Vector3(21.0f, 4.875f, -9.75f);
        public static readonly Vector3 CandidateEastViaViaduct = new Vector3(28.5f, 4.875f, 15.0f);

        public static AgentProfile CreateGroundProfile()
        {
            return AgentProfile.Ground(
                radius: GroundAgentRadius,
                height: GroundAgentHeight,
                maxSlopeAngleDegrees: GroundMaxSlopeDegrees,
                maxStepHeight: GroundMaxStepHeight,
                maxDropHeight: GroundMaxDropHeight
            );
        }

        public static AgentProfile CreateSurfaceProfile()
        {
            return AgentProfile.Surface(
                radius: SurfaceAgentRadius,
                maxSurfaceAngleDeltaDegrees: SurfaceMaxAngleDeltaDegrees,
                wallCostMultiplier: SurfaceWallCostMultiplier
            );
        }

        public static AgentProfile CreateAirProfile()
        {
            return AgentProfile.Air(
                radius: AirAgentRadius,
                preferredWallClearance: AirPreferredWallClearance,
                verticalCostMultiplier: AirVerticalCostMultiplier,
                turnRadius: AirTurnRadius
            );
        }
    }
}
