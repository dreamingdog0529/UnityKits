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
        public const float VoxelSize = 0.5f;
        public const int AgentsPerMode = 12;

        public const float GroundSpeed = 4.6f;
        public const float SurfaceSpeed = 4.2f;
        public const float AirSpeed = 5.4f;

        public const float GroundAgentRadius = 0.25f;
        public const float GroundAgentHeight = 1.6f;
        public const float GroundMaxSlopeDegrees = 45f;
        public const float GroundMaxStepHeight = 0.6f;
        public const float GroundMaxDropHeight = 2.0f;

        public const float SurfaceAgentRadius = 0.3f;
        public const float SurfaceMaxAngleDeltaDegrees = 95f;
        public const float SurfaceWallCostMultiplier = 1.0f;

        public const float AirAgentRadius = 0.25f;
        public const float AirPreferredWallClearance = 0.75f;
        public const float AirVerticalCostMultiplier = 1.1f;
        public const float AirTurnRadius = 0.5f;

        public const float CrowdAgentRadius = 0.35f;
        public const float ArrivalDistance = 1.5f;
        public const float StoppingDistance = 0.6f;
        public const float MaxStepDeltaTime = 0.05f;
        public const int GoalSnapSearchRadiusCells = 4;
        public const float RaycastGoalOffset = 0.25f;

        public const float GuiPanelWidth = 336f;
        public const float GuiPanelHeight = 388f;
        public const float GuiPanelMargin = 16f;
        public const float GuiHitPadding = 8f;

        public const float PathLineWidth = 0.14f;
        public const float PathLineLiftOffset = 0.18f;
        public const float CameraMinVerticalFov = 48f;
        public const float CameraMinHorizontalFov = 72f;
        public const float CameraMaxVerticalFov = 110f;
        public const float SeparationCellSize = 1.5f;
        public const float SeparationRadius = 0.7f;
        public const float SeparationWeight = 1.2f;
        public const float FlowWeight = 1.0f;
        public const float SnapNoteThresholdMultiplier = 1.5f;
        public const float AirSpawnLayerOffsetY = 0.5f;
        public const int FieldVisualizationModeCount = 4;

        public static readonly Bounds VolumeBounds = new Bounds(new Vector3(0f, 5.5f, 0f), new Vector3(32f, 13f, 28f));

        public static readonly Vector3 GroundStartCenter = new Vector3(-11.0f, 0.25f, -10.5f);
        public static readonly Vector3 SurfaceStartCenter = new Vector3(0.0f, 0.25f, -10.0f);
        public static readonly Vector3 AirStartCenter = new Vector3(9.5f, 2.25f, -10.0f);
        public static readonly Vector3 DefaultGoalPosition = new Vector3(2.0f, 4.25f, 9.5f);

        public static readonly Color GroundColor = new Color(0.18f, 0.53f, 0.87f, 1f);
        public static readonly Color SurfaceColor = new Color(0.95f, 0.61f, 0.07f, 1f);
        public static readonly Color AirColor = new Color(0.10f, 0.74f, 0.61f, 1f);
        public static readonly Color GoalColor = new Color(0.91f, 0.30f, 0.24f, 1f);

        public static readonly Vector3 AirTowerCenter = new Vector3(6.5f, 6.0f, -1.5f);
        public static readonly Vector3 AirTowerSize = new Vector3(3.0f, 12.0f, 3.0f);
        public const float UpperWallZ = 5.0f;
        public const float UpperTerraceTopY = 4.0f;
        public const float LowerFloorTopY = 0.0f;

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
