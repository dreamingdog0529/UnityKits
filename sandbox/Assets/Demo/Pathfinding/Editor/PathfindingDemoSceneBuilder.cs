using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.ProBuilder;
using UnityEngine.UIElements;
using UnityKits.Pathfinding;
using UnityKits.Pathfinding.Editor;
using UnityKits.Sandbox.DemoCommon;

namespace UnityKits.Sandbox.PathfindingDemo.Editor
{
    public static class PathfindingDemoSceneBuilder
    {
        public const string DefaultScenePath = DemoSceneCatalog.PathfindingScenePath;
        public const string GeneratedRootFolder = "Assets/Demo/Pathfinding/Generated";
        public const string VolumeAssetPath = GeneratedRootFolder + "/PathfindingDemoVolume.asset";
        public const string UiRootFolder = "Assets/Demo/Pathfinding/UI";
        public const string HudUxmlPath = UiRootFolder + "/PathfindingDemoHud.uxml";
        public const string HudThemePath = UiRootFolder + "/PathfindingDemoTheme.tss";
        public const string HudPanelSettingsPath = UiRootFolder + "/PathfindingDemoPanelSettings.asset";

        private const string PrototypeTexturesRoot = "Assets/ThirdParty/Kenney/PrototypeTextures/PNG";
        private const string LowerFloorTexturePath = PrototypeTexturesRoot + "/Light/texture_07.png";
        private const string UpperTerraceTexturePath = PrototypeTexturesRoot + "/Light/texture_08.png";
        private const string StairsRampTexturePath = PrototypeTexturesRoot + "/Orange/texture_09.png";
        private const string BridgeArchTexturePath = PrototypeTexturesRoot + "/Dark/texture_08.png";
        private const string ObstacleTexturePath = PrototypeTexturesRoot + "/Red/texture_09.png";
        private const string TowerTexturePath = PrototypeTexturesRoot + "/Purple/texture_09.png";

        private const float HudSortingOrder = 10f;
        private const float TerrainTextureScale = 0.5f;

        private const int TerrainLayer = 0;
        private const int CylinderAxisDivisions = 16;
        private const float CylinderRadius = 1.5f;
        private const float CylinderHeight = 3.75f;
        private const int CylinderHeightCuts = 0;

        private const float LightIntensity = 1.25f;
        private const float FillLightIntensity = 0.35f;

        private static readonly Vector3 _lightPosition = new Vector3(0f, 36f, 0f);
        private static readonly Vector3 _lightEulerAngles = new Vector3(52f, -32f, 0f);
        private static readonly Vector3 _fillLightPosition = new Vector3(0f, 24f, 0f);
        private static readonly Vector3 _fillLightEulerAngles = new Vector3(35f, 145f, 0f);
        private static readonly Color _cameraBackgroundColor = new Color(0.14f, 0.16f, 0.20f, 1f);

        private static readonly Color _lowerFloorColor = new Color(0.86f, 0.88f, 0.90f, 1f);
        private static readonly Color _upperTerraceColor = new Color(0.76f, 0.79f, 0.84f, 1f);
        private static readonly Color _stairsRampColor = new Color(0.88f, 0.84f, 0.80f, 1f);
        private static readonly Color _bridgeArchColor = new Color(0.84f, 0.88f, 0.94f, 1f);
        private static readonly Color _obstacleColor = new Color(0.84f, 0.78f, 0.80f, 1f);
        private static readonly Color _towerColor = new Color(0.82f, 0.82f, 0.90f, 1f);

        [MenuItem("UnityKits/Demo/Build Pathfinding Demo Scene")]
        public static void BuildDemoSceneMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }

            BuildDemoScene();
        }

        [MenuItem("UnityKits/Demo/Rebake Pathfinding Demo Volume")]
        public static void RebakeCurrentSceneVolumeMenu()
        {
            var activeScene = EditorSceneManager.GetActiveScene();
            if (!string.Equals(activeScene.path, DefaultScenePath, StringComparison.Ordinal))
            {
                Debug.LogError(
                    $"[PathfindingDemoSceneBuilder] Open '{DefaultScenePath}' before rebaking (active: '{activeScene.path}')."
                );
                return;
            }

            RebakeVolumeIntoAsset(VolumeAssetPath);
        }

        public static void BuildDemoSceneBatch()
        {
            try
            {
                BuildDemoScene();
                Debug.Log($"[PathfindingDemoSceneBuilder] Built scene at '{DefaultScenePath}'.");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                EditorApplication.Exit(1);
            }
        }

        public static void RebakeVolumeIntoAsset(string assetPath = VolumeAssetPath)
        {
            EnsureFolderPath(GeneratedRootFolder);
            var volumeAsset = AssetDatabase.LoadAssetAtPath<NavigationVolumeAsset>(assetPath);
            if (volumeAsset == null)
            {
                volumeAsset = ScriptableObject.CreateInstance<NavigationVolumeAsset>();
                AssetDatabase.CreateAsset(volumeAsset, assetPath);
            }

            Physics.SyncTransforms();
            NavigationVolumeBakerWindow.BakeIntoAsset(
                volumeAsset,
                PathfindingDemoConstants.VolumeBounds,
                PathfindingDemoConstants.VoxelSize,
                ~0
            );
            EditorUtility.SetDirty(volumeAsset);
            AssetDatabase.SaveAssets();
        }

        public static void BuildDemoScene()
        {
            EnsureFolderPath(GeneratedRootFolder);
            EnsureFolderPath(UiRootFolder);

            var terrainTiling = new Vector2(TerrainTextureScale, TerrainTextureScale);
            var floorMat = CreateOrUpdateLitMaterial(
                GeneratedRootFolder + "/Mat_TerrainLower.mat",
                _lowerFloorColor,
                LoadRequiredTexture(LowerFloorTexturePath),
                terrainTiling
            );
            var upperMat = CreateOrUpdateLitMaterial(
                GeneratedRootFolder + "/Mat_TerrainUpper.mat",
                _upperTerraceColor,
                LoadRequiredTexture(UpperTerraceTexturePath),
                terrainTiling
            );
            var stairsMat = CreateOrUpdateLitMaterial(
                GeneratedRootFolder + "/Mat_TerrainStairsRamp.mat",
                _stairsRampColor,
                LoadRequiredTexture(StairsRampTexturePath),
                terrainTiling
            );
            var bridgeMat = CreateOrUpdateLitMaterial(
                GeneratedRootFolder + "/Mat_TerrainBridgeArch.mat",
                _bridgeArchColor,
                LoadRequiredTexture(BridgeArchTexturePath),
                terrainTiling
            );
            var obstacleMat = CreateOrUpdateLitMaterial(
                GeneratedRootFolder + "/Mat_TerrainObstacle.mat",
                _obstacleColor,
                LoadRequiredTexture(ObstacleTexturePath),
                terrainTiling
            );
            var towerMat = CreateOrUpdateLitMaterial(
                GeneratedRootFolder + "/Mat_TerrainTower.mat",
                _towerColor,
                LoadRequiredTexture(TowerTexturePath),
                terrainTiling
            );

            var groundMat = CreateOrUpdateLitMaterial(
                GeneratedRootFolder + "/Mat_AgentGround.mat",
                PathfindingDemoConstants.GroundColor
            );
            var surfaceMat = CreateOrUpdateLitMaterial(
                GeneratedRootFolder + "/Mat_AgentSurface.mat",
                PathfindingDemoConstants.SurfaceColor
            );
            var airMat = CreateOrUpdateLitMaterial(
                GeneratedRootFolder + "/Mat_AgentAir.mat",
                PathfindingDemoConstants.AirColor
            );
            var goalMat = CreateOrUpdateLitMaterial(
                GeneratedRootFolder + "/Mat_GoalMarker.mat",
                PathfindingDemoConstants.GoalColor
            );
            var lineMat = CreateOrUpdateUnlitLineMaterial(GeneratedRootFolder + "/Mat_PathLine.mat");

            var groundPrefab = CreateOrUpdateAgentPrefab(
                GeneratedRootFolder + "/GroundAgent.prefab",
                PrimitiveType.Capsule,
                new Vector3(0.75f, 0.72f, 0.75f),
                groundMat
            );
            var surfacePrefab = CreateOrUpdateAgentPrefab(
                GeneratedRootFolder + "/SurfaceAgent.prefab",
                PrimitiveType.Cube,
                new Vector3(0.72f, 0.48f, 0.84f),
                surfaceMat
            );
            var airPrefab = CreateOrUpdateAgentPrefab(
                GeneratedRootFolder + "/AirAgent.prefab",
                PrimitiveType.Sphere,
                new Vector3(0.75f, 0.50f, 0.92f),
                airMat
            );

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            CreateLightingAndCamera();
            BuildTerrainHierarchy(floorMat, upperMat, stairsMat, bridgeMat, obstacleMat, towerMat);

            RebakeVolumeIntoAsset(VolumeAssetPath);
            var volumeAsset = AssetDatabase.LoadAssetAtPath<NavigationVolumeAsset>(VolumeAssetPath);
            if (volumeAsset == null || !volumeAsset.HasBakedData)
            {
                throw new InvalidOperationException($"Failed to bake NavigationVolumeAsset at '{VolumeAssetPath}'.");
            }

            var demoRoot = new GameObject("PathfindingDemo");
            var controller = demoRoot.AddComponent<PathfindingDemoController>();

            var anchorsRoot = new GameObject("Anchors").transform;
            anchorsRoot.SetParent(demoRoot.transform, false);
            var groundAnchor = CreateAnchor("GroundStart", PathfindingDemoConstants.GroundStartCenter, anchorsRoot);
            var surfaceAnchor = CreateAnchor("SurfaceStart", PathfindingDemoConstants.SurfaceStartCenter, anchorsRoot);
            var airAnchor = CreateAnchor("AirStart", PathfindingDemoConstants.AirStartCenter, anchorsRoot);
            var goalAnchor = CreateAnchor("DefaultGoal", PathfindingDemoConstants.DefaultGoalPosition, anchorsRoot);

            var goalMarker = CreateGoalMarker(
                demoRoot.transform,
                PathfindingDemoConstants.DefaultGoalPosition,
                goalMat
            );

            var groundLine = CreatePathLine(
                "GroundPathLine",
                demoRoot.transform,
                lineMat,
                PathfindingDemoConstants.GroundColor,
                PathfindingDemoConstants.PathLineWidth
            );
            var surfaceLine = CreatePathLine(
                "SurfacePathLine",
                demoRoot.transform,
                lineMat,
                PathfindingDemoConstants.SurfaceColor,
                PathfindingDemoConstants.PathLineWidth
            );
            var airLine = CreatePathLine(
                "AirPathLine",
                demoRoot.transform,
                lineMat,
                PathfindingDemoConstants.AirColor,
                PathfindingDemoConstants.PathLineWidth
            );

            var candidateLines = new[]
            {
                CreatePathLine(
                    "CandidateOverpassOverLine",
                    demoRoot.transform,
                    lineMat,
                    PathfindingDemoConstants.CandidateOverpassOverColor,
                    PathfindingDemoConstants.CandidatePathLineWidth
                ),
                CreatePathLine(
                    "CandidateOverpassUnderLine",
                    demoRoot.transform,
                    lineMat,
                    PathfindingDemoConstants.CandidateOverpassUnderColor,
                    PathfindingDemoConstants.CandidatePathLineWidth
                ),
                CreatePathLine(
                    "CandidateEastRampLine",
                    demoRoot.transform,
                    lineMat,
                    PathfindingDemoConstants.CandidateEastRampColor,
                    PathfindingDemoConstants.CandidatePathLineWidth
                ),
            };

            var fieldOverlayGo = new GameObject("FieldOverlay");
            fieldOverlayGo.transform.SetParent(demoRoot.transform, false);
            fieldOverlayGo.AddComponent<MeshFilter>();
            var overlayRenderer = fieldOverlayGo.AddComponent<MeshRenderer>();
            overlayRenderer.sharedMaterial = lineMat;
            overlayRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            overlayRenderer.receiveShadows = false;
            var fieldVisualizer = fieldOverlayGo.AddComponent<PathfindingFieldVisualizer>();

            var hudDocument = CreateHudDocument(demoRoot.transform);

            controller.ConfigureSceneReferences(
                volumeAsset,
                groundAnchor,
                surfaceAnchor,
                airAnchor,
                goalAnchor,
                goalMarker,
                groundPrefab,
                surfacePrefab,
                airPrefab,
                groundLine,
                surfaceLine,
                airLine,
                fieldVisualizer,
                candidateLines,
                hudDocument
            );

            EditorUtility.SetDirty(controller);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, DefaultScenePath);

            RegisterDemoScenesInBuildSettings();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        private static void CreateLightingAndCamera()
        {
            var lightObject = new GameObject("Directional Light");
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = LightIntensity;
            light.shadows = LightShadows.Soft;
            lightObject.transform.SetPositionAndRotation(_lightPosition, Quaternion.Euler(_lightEulerAngles));

            var fillLightObject = new GameObject("Fill Light");
            var fillLight = fillLightObject.AddComponent<Light>();
            fillLight.type = LightType.Directional;
            fillLight.intensity = FillLightIntensity;
            fillLight.shadows = LightShadows.None;
            fillLightObject.transform.SetPositionAndRotation(
                _fillLightPosition,
                Quaternion.Euler(_fillLightEulerAngles)
            );

            var cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = _cameraBackgroundColor;
            camera.nearClipPlane = PathfindingDemoConstants.CameraNearClipPlane;
            camera.farClipPlane = PathfindingDemoConstants.CameraFarClipPlane;
            camera.fieldOfView = PathfindingDemoConstants.CameraMinVerticalFov;
            cameraObject.AddComponent<AudioListener>();
            new PathfindingDemoCameraRig().ApplyToCamera(camera);
        }

        private static void BuildTerrainHierarchy(
            Material floorMat,
            Material upperMat,
            Material stairsMat,
            Material bridgeMat,
            Material obstacleMat,
            Material towerMat
        )
        {
            var root = new GameObject("TerrainRoot").transform;

            CreateProBuilderCube(
                "LowerFloor",
                root,
                new Vector3(0f, -0.5f, 0f),
                new Vector3(PathfindingDemoConstants.TerrainWidthX, 1f, PathfindingDemoConstants.TerrainDepthZ),
                floorMat
            );

            CreateProBuilderCube(
                "UpperTerrace",
                root,
                new Vector3(6f, 2.25f, 20.25f),
                new Vector3(30f, 4.5f, 13.5f),
                upperMat
            );

            var westApproachStairsRoot = new GameObject("WestApproachStairs").transform;
            westApproachStairsRoot.SetParent(root, false);
            for (var i = 0; i < 6; i++)
            {
                var stepHeight = (i + 1) * 0.75f;
                var z = -20.25f + i * 1.5f;
                CreateProBuilderCube(
                    $"WestApproachStep_{i + 1}",
                    westApproachStairsRoot,
                    new Vector3(-28.5f, stepHeight * 0.5f, z),
                    new Vector3(6.0f, stepHeight, 1.5f),
                    stairsMat
                );
            }

            CreateProBuilderCube(
                "WestArchWestLanding",
                root,
                new Vector3(-28.5f, 2.25f, -9.0f),
                new Vector3(6.0f, 4.5f, 6.0f),
                upperMat
            );

            var westArchRoot = new GameObject("WestArchOverpass").transform;
            westArchRoot.SetParent(root, false);
            CreateProBuilderCube(
                "WestArchPillarWest",
                westArchRoot,
                new Vector3(-24.75f, 1.875f, -9.75f),
                new Vector3(1.5f, 3.75f, 4.5f),
                bridgeMat
            );
            CreateProBuilderCube(
                "WestArchPillarEast",
                westArchRoot,
                new Vector3(-17.25f, 1.875f, -9.75f),
                new Vector3(1.5f, 3.75f, 4.5f),
                bridgeMat
            );
            CreateProBuilderCube(
                "WestArchBeam",
                westArchRoot,
                PathfindingDemoConstants.WestArchBeamCenter,
                PathfindingDemoConstants.WestArchBeamSize,
                bridgeMat
            );

            CreateProBuilderCube(
                "WestArchEastLanding",
                root,
                new Vector3(-13.5f, 2.25f, -9.0f),
                new Vector3(6.0f, 4.5f, 6.0f),
                upperMat
            );

            var westArchEastRampRoot = new GameObject("WestArchEastRamp").transform;
            westArchEastRampRoot.SetParent(root, false);
            CreateProBuilderCube(
                "WestArchEastRampSurface",
                westArchEastRampRoot,
                new Vector3(-4.5f, 1.90f, -9.75f),
                new Vector3(12.85f, 0.75f, 4.5f),
                stairsMat,
                Quaternion.Euler(0f, 0f, -20.556f)
            );
            CreateProBuilderCube(
                "WestArchEastRampBase_1",
                westArchEastRampRoot,
                new Vector3(-9.0f, 1.55f, -9.75f),
                new Vector3(3.0f, 3.1f, 4.5f),
                stairsMat
            );
            CreateProBuilderCube(
                "WestArchEastRampBase_2",
                westArchEastRampRoot,
                new Vector3(-6.0f, 1.0f, -9.75f),
                new Vector3(3.0f, 2.0f, 4.5f),
                stairsMat
            );
            CreateProBuilderCube(
                "WestArchEastRampBase_3",
                westArchEastRampRoot,
                new Vector3(-3.0f, 0.45f, -9.75f),
                new Vector3(3.0f, 0.9f, 4.5f),
                stairsMat
            );

            CreateProBuilderCube(
                "WestMidGallery",
                root,
                new Vector3(-28.5f, 2.25f, 0.375f),
                new Vector3(6.0f, 4.5f, 12.75f),
                upperMat
            );

            var westHighStairsRoot = new GameObject("WestHighStairs").transform;
            westHighStairsRoot.SetParent(root, false);
            for (var i = 0; i < 3; i++)
            {
                var stepTop = 4.5f + (i + 1) * 0.75f;
                var z = 7.5f + i * 1.5f;
                CreateProBuilderCube(
                    $"WestHighStep_{i + 1}",
                    westHighStairsRoot,
                    new Vector3(-28.5f, stepTop * 0.5f, z),
                    new Vector3(6.0f, stepTop, 1.5f),
                    stairsMat
                );
            }

            CreateProBuilderCube(
                "WestHighLanding",
                root,
                new Vector3(-26.25f, 3.375f, 14.25f),
                new Vector3(10.5f, 6.75f, 6.0f),
                upperMat
            );

            CreateProBuilderCube(
                "HighSkybridge",
                root,
                PathfindingDemoConstants.HighSkybridgeCenter,
                PathfindingDemoConstants.HighSkybridgeSize,
                bridgeMat
            );

            CreateProBuilderCube(
                "HighOutlookDeck",
                root,
                new Vector3(-6.0f, 3.375f, 14.25f),
                new Vector3(6.0f, 6.75f, 6.0f),
                upperMat
            );

            var highOutlookStairsRoot = new GameObject("HighOutlookStairs").transform;
            highOutlookStairsRoot.SetParent(root, false);
            CreateProBuilderCube(
                "HighOutlookStep_1",
                highOutlookStairsRoot,
                new Vector3(-6.0f, 5.25f, 18.0f),
                new Vector3(6.0f, 1.5f, 1.5f),
                stairsMat
            );
            CreateProBuilderCube(
                "HighOutlookStep_2",
                highOutlookStairsRoot,
                new Vector3(-6.0f, 4.875f, 19.5f),
                new Vector3(6.0f, 0.75f, 1.5f),
                stairsMat
            );

            var northRampRoot = new GameObject("NorthUnderpassRamp").transform;
            northRampRoot.SetParent(root, false);
            CreateProBuilderCube(
                "NorthRampSurface",
                northRampRoot,
                new Vector3(-15.0f, 1.90f, 24.75f),
                new Vector3(12.85f, 0.75f, 4.5f),
                stairsMat,
                Quaternion.Euler(0f, 0f, 20.556f)
            );
            CreateProBuilderCube(
                "NorthRampBase_1",
                northRampRoot,
                new Vector3(-16.5f, 0.45f, 24.75f),
                new Vector3(3.0f, 0.9f, 4.5f),
                stairsMat
            );
            CreateProBuilderCube(
                "NorthRampBase_2",
                northRampRoot,
                new Vector3(-13.5f, 1.0f, 24.75f),
                new Vector3(3.0f, 2.0f, 4.5f),
                stairsMat
            );
            CreateProBuilderCube(
                "NorthRampBase_3",
                northRampRoot,
                new Vector3(-10.5f, 1.55f, 24.75f),
                new Vector3(3.0f, 3.1f, 4.5f),
                stairsMat
            );

            var southEastRampRoot = new GameObject("SouthEastRamp").transform;
            southEastRampRoot.SetParent(root, false);
            CreateProBuilderCube(
                "SouthEastRampSurface",
                southEastRampRoot,
                new Vector3(13.5f, 1.90f, -18.0f),
                new Vector3(6.0f, 0.75f, 12.85f),
                stairsMat,
                Quaternion.Euler(-20.556f, 0f, 0f)
            );
            CreateProBuilderCube(
                "SouthEastRampBase_1",
                southEastRampRoot,
                new Vector3(13.5f, 0.45f, -19.5f),
                new Vector3(6.0f, 0.9f, 3.0f),
                stairsMat
            );
            CreateProBuilderCube(
                "SouthEastRampBase_2",
                southEastRampRoot,
                new Vector3(13.5f, 1.0f, -16.5f),
                new Vector3(6.0f, 2.0f, 3.0f),
                stairsMat
            );
            CreateProBuilderCube(
                "SouthEastRampBase_3",
                southEastRampRoot,
                new Vector3(13.5f, 1.55f, -13.5f),
                new Vector3(6.0f, 3.1f, 3.0f),
                stairsMat
            );

            CreateProBuilderCube(
                "EastArchWestLanding",
                root,
                new Vector3(13.5f, 2.25f, -9.0f),
                new Vector3(6.0f, 4.5f, 6.0f),
                upperMat
            );

            var eastArchRoot = new GameObject("EastArchOverpass").transform;
            eastArchRoot.SetParent(root, false);
            CreateProBuilderCube(
                "EastArchPillarWest",
                eastArchRoot,
                new Vector3(17.25f, 1.875f, -9.75f),
                new Vector3(1.5f, 3.75f, 4.5f),
                bridgeMat
            );
            CreateProBuilderCube(
                "EastArchPillarEast",
                eastArchRoot,
                new Vector3(24.75f, 1.875f, -9.75f),
                new Vector3(1.5f, 3.75f, 4.5f),
                bridgeMat
            );
            CreateProBuilderCube(
                "EastArchBeam",
                eastArchRoot,
                PathfindingDemoConstants.EastArchBeamCenter,
                PathfindingDemoConstants.EastArchBeamSize,
                bridgeMat
            );

            CreateProBuilderCube(
                "EastArchEastLanding",
                root,
                new Vector3(28.5f, 2.25f, -9.0f),
                new Vector3(6.0f, 4.5f, 6.0f),
                upperMat
            );

            CreateProBuilderCube(
                "EastViaduct",
                root,
                new Vector3(28.5f, 2.25f, 9.0f),
                new Vector3(6.0f, 4.5f, 30.0f),
                upperMat
            );

            CreateProBuilderCube(
                "EastNorthConnector",
                root,
                new Vector3(23.25f, 2.25f, 19.5f),
                new Vector3(4.5f, 4.5f, 12.0f),
                upperMat
            );

            var eastInnerRampRoot = new GameObject("EastInnerRamp").transform;
            eastInnerRampRoot.SetParent(root, false);
            CreateProBuilderCube(
                "EastInnerRampSurface",
                eastInnerRampRoot,
                new Vector3(21.0f, 1.89f, 6.0f),
                new Vector3(6.0f, 0.75f, 15.66f),
                stairsMat,
                Quaternion.Euler(-16.699f, 0f, 0f)
            );
            CreateProBuilderCube(
                "EastInnerRampBase_1",
                eastInnerRampRoot,
                new Vector3(21.0f, 0.35f, 3.5f),
                new Vector3(6.0f, 0.7f, 4.0f),
                stairsMat
            );
            CreateProBuilderCube(
                "EastInnerRampBase_2",
                eastInnerRampRoot,
                new Vector3(21.0f, 0.95f, 7.5f),
                new Vector3(6.0f, 1.9f, 4.0f),
                stairsMat
            );
            CreateProBuilderCube(
                "EastInnerRampBase_3",
                eastInnerRampRoot,
                new Vector3(21.0f, 1.55f, 11.5f),
                new Vector3(6.0f, 3.1f, 4.0f),
                stairsMat
            );

            var cylindersRoot = new GameObject("CylinderObstacles").transform;
            cylindersRoot.SetParent(root, false);
            CreateProBuilderCylinder("Cylinder_01", cylindersRoot, new Vector3(-7.5f, 1.875f, -18.0f), obstacleMat);
            CreateProBuilderCylinder("Cylinder_02", cylindersRoot, new Vector3(-3.0f, 1.875f, -3.0f), obstacleMat);
            CreateProBuilderCylinder("Cylinder_03", cylindersRoot, new Vector3(3.0f, 1.875f, -15.0f), obstacleMat);
            CreateProBuilderCylinder("Cylinder_04", cylindersRoot, new Vector3(-4.5f, 1.875f, 3.0f), obstacleMat);
            CreateProBuilderCylinder("Cylinder_05", cylindersRoot, new Vector3(1.5f, 1.875f, 6.0f), obstacleMat);
            CreateProBuilderCylinder("Cylinder_06", cylindersRoot, new Vector3(10.5f, 1.875f, 3.0f), obstacleMat);

            CreateProBuilderCube(
                "AirTower",
                root,
                PathfindingDemoConstants.AirTowerCenter,
                PathfindingDemoConstants.AirTowerSize,
                towerMat
            );
        }

        private static GameObject CreateProBuilderCube(
            string name,
            Transform parent,
            Vector3 center,
            Vector3 size,
            Material material,
            Quaternion? rotation = null
        )
        {
            var pb = ShapeGenerator.GenerateCube(PivotLocation.Center, size);
            return ConfigureProBuilderTerrain(pb, name, parent, center, rotation ?? Quaternion.identity, material);
        }

        private static GameObject CreateProBuilderCylinder(
            string name,
            Transform parent,
            Vector3 center,
            Material material
        )
        {
            var pb = ShapeGenerator.GenerateCylinder(
                PivotLocation.Center,
                CylinderAxisDivisions,
                CylinderRadius,
                CylinderHeight,
                CylinderHeightCuts
            );
            return ConfigureProBuilderTerrain(pb, name, parent, center, Quaternion.identity, material);
        }

        private static GameObject ConfigureProBuilderTerrain(
            ProBuilderMesh pb,
            string name,
            Transform parent,
            Vector3 position,
            Quaternion rotation,
            Material material
        )
        {
            var go = pb.gameObject;
            go.name = name;
            go.layer = TerrainLayer;
            go.isStatic = true;

            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(position, rotation);
            go.transform.localScale = Vector3.one;

            pb.ToMesh();
            pb.Refresh();

            if (go.TryGetComponent<MeshRenderer>(out var renderer))
            {
                renderer.sharedMaterial = material;
            }

            if (go.TryGetComponent<BoxCollider>(out var boxCollider))
            {
                UnityEngine.Object.DestroyImmediate(boxCollider);
            }

            if (!go.TryGetComponent<MeshCollider>(out var meshCollider))
            {
                meshCollider = go.AddComponent<MeshCollider>();
            }

            if (go.TryGetComponent<MeshFilter>(out var meshFilter))
            {
                meshCollider.sharedMesh = meshFilter.sharedMesh;
            }

            // 非凸 MeshCollider は Physics.OverlapBox による内部ボクセル判定をすり抜けるため凸化する
            meshCollider.convex = true;
            if (!meshCollider.convex || meshCollider.sharedMesh == null)
            {
                throw new InvalidOperationException(
                    $"Terrain '{name}' must have a convex MeshCollider with a mesh for volume baking."
                );
            }

            return go;
        }

        private static Transform CreateAnchor(string name, Vector3 position, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = position;
            return go.transform;
        }

        private static Transform CreateGoalMarker(Transform parent, Vector3 position, Material material)
        {
            var markerRoot = new GameObject("GoalMarker").transform;
            markerRoot.SetParent(parent, false);
            markerRoot.position = position;

            var disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            disc.name = "BaseDisc";
            disc.transform.SetParent(markerRoot, false);
            disc.transform.localPosition = new Vector3(0f, -0.18f, 0f);
            disc.transform.localScale = new Vector3(3.4f, 0.16f, 3.4f);
            UnityEngine.Object.DestroyImmediate(disc.GetComponent<Collider>());
            disc.GetComponent<MeshRenderer>().sharedMaterial = material;

            var beacon = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            beacon.name = "Beacon";
            beacon.transform.SetParent(markerRoot, false);
            beacon.transform.localPosition = new Vector3(0f, 1.85f, 0f);
            beacon.transform.localScale = new Vector3(0.58f, 1.85f, 0.58f);
            UnityEngine.Object.DestroyImmediate(beacon.GetComponent<Collider>());
            beacon.GetComponent<MeshRenderer>().sharedMaterial = material;

            var orb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            orb.name = "BeaconOrb";
            orb.transform.SetParent(markerRoot, false);
            orb.transform.localPosition = new Vector3(0f, 4.0f, 0f);
            orb.transform.localScale = new Vector3(1.35f, 1.35f, 1.35f);
            UnityEngine.Object.DestroyImmediate(orb.GetComponent<Collider>());
            orb.GetComponent<MeshRenderer>().sharedMaterial = material;

            return markerRoot;
        }

        private static LineRenderer CreatePathLine(
            string name,
            Transform parent,
            Material material,
            Color color,
            float width
        )
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var line = go.AddComponent<LineRenderer>();
            line.sharedMaterial = material;
            line.startWidth = width;
            line.endWidth = width;
            line.startColor = color;
            line.endColor = color;
            line.useWorldSpace = true;
            line.numCornerVertices = 2;
            line.numCapVertices = 2;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            return line;
        }

        private static GameObject CreateOrUpdateAgentPrefab(
            string prefabPath,
            PrimitiveType primitive,
            Vector3 scale,
            Material material
        )
        {
            var temp = GameObject.CreatePrimitive(primitive);
            try
            {
                temp.transform.localScale = scale;
                UnityEngine.Object.DestroyImmediate(temp.GetComponent<Collider>());
                if (temp.TryGetComponent<MeshRenderer>(out var renderer))
                {
                    renderer.sharedMaterial = material;
                }

                return PrefabUtility.SaveAsPrefabAsset(temp, prefabPath);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(temp);
            }
        }

        private static UIDocument CreateHudDocument(Transform parent)
        {
            var uxml = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(HudUxmlPath);
            if (uxml == null)
            {
                throw new InvalidOperationException($"Missing Pathfinding HUD UXML at '{HudUxmlPath}'.");
            }

            var theme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(HudThemePath);
            if (theme == null)
            {
                throw new InvalidOperationException($"Missing Pathfinding HUD ThemeStyleSheet at '{HudThemePath}'.");
            }

            var panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>(HudPanelSettingsPath);
            if (panelSettings == null)
            {
                panelSettings = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(panelSettings, HudPanelSettingsPath);
            }

            panelSettings.themeStyleSheet = theme;
            panelSettings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panelSettings.referenceResolution = new Vector2Int(
                Mathf.RoundToInt(PathfindingDemoConstants.HudReferenceWidth),
                Mathf.RoundToInt(PathfindingDemoConstants.HudReferenceHeight)
            );
            panelSettings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panelSettings.match = PathfindingDemoConstants.HudScreenMatch;
            panelSettings.sortingOrder = HudSortingOrder;
            panelSettings.clearColor = false;
            panelSettings.clearDepthStencil = true;
            EditorUtility.SetDirty(panelSettings);

            var hudGo = new GameObject("HudDocument");
            hudGo.transform.SetParent(parent, false);
            var document = hudGo.AddComponent<UIDocument>();
            document.panelSettings = panelSettings;
            document.visualTreeAsset = uxml;
            document.sortingOrder = HudSortingOrder;
            return document;
        }

        private static Texture2D LoadRequiredTexture(string assetPath)
        {
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            if (texture == null)
            {
                throw new InvalidOperationException($"Required Kenney texture not found at '{assetPath}'.");
            }

            return texture;
        }

        private static Material CreateOrUpdateLitMaterial(
            string assetPath,
            Color color,
            Texture2D baseMap = null,
            Vector2? textureScale = null
        )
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
                throw new InvalidOperationException($"No compatible Lit shader found for '{assetPath}'.");
            }

            var mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (mat == null)
            {
                mat = new Material(shader) { enableInstancing = true };
                AssetDatabase.CreateAsset(mat, assetPath);
            }
            else if (shader != null && mat.shader != shader)
            {
                mat.shader = shader;
            }

            if (mat.HasProperty("_BaseColor"))
            {
                mat.SetColor("_BaseColor", color);
            }

            if (mat.HasProperty("_Color"))
            {
                mat.SetColor("_Color", color);
            }

            if (mat.HasProperty("_BaseMap"))
            {
                mat.SetTexture("_BaseMap", baseMap);
                if (textureScale.HasValue)
                {
                    mat.SetTextureScale("_BaseMap", textureScale.Value);
                }
            }

            if (mat.HasProperty("_MainTex"))
            {
                mat.SetTexture("_MainTex", baseMap);
                if (textureScale.HasValue)
                {
                    mat.SetTextureScale("_MainTex", textureScale.Value);
                }
            }

            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Material CreateOrUpdateUnlitLineMaterial(string assetPath)
        {
            var shader = Shader.Find("Sprites/Default");
            if (shader == null)
            {
                shader = Shader.Find("Universal Render Pipeline/Unlit");
            }

            if (shader == null)
            {
                throw new InvalidOperationException($"No compatible Unlit shader found for '{assetPath}'.");
            }

            var mat = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, assetPath);
            }
            else if (shader != null && mat.shader != shader)
            {
                mat.shader = shader;
            }

            if (mat.HasProperty("_Color"))
            {
                mat.SetColor("_Color", Color.white);
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static void RegisterDemoScenesInBuildSettings()
        {
            var demoPaths = DemoSceneCatalog.BuildScenePaths;
            var demoSet = new HashSet<string>(demoPaths);
            var ordered = new List<EditorBuildSettingsScene>();

            foreach (var path in demoPaths)
            {
                ordered.Add(new EditorBuildSettingsScene(path, true));
            }

            foreach (var existing in EditorBuildSettings.scenes)
            {
                if (!demoSet.Contains(existing.path))
                {
                    ordered.Add(existing);
                }
            }

            EditorBuildSettings.scenes = ordered.ToArray();
        }

        private static void EnsureFolderPath(string folderPath)
        {
            var parts = folderPath.Split('/');
            var current = parts[0];
            for (var i = 1; i < parts.Length; i++)
            {
                var next = current + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                {
                    AssetDatabase.CreateFolder(current, parts[i]);
                }

                current = next;
            }
        }
    }
}
