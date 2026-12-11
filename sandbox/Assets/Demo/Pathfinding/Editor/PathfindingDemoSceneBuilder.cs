using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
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

        private const float LightIntensity = 1.25f;
        private const float FillLightIntensity = 0.35f;
        private const float CameraNearClipPlane = 0.3f;
        private const float CameraFarClipPlane = 200f;
        private const float CameraFieldOfView = 48f;

        private static readonly Vector3 _cameraPosition = new Vector3(-0.5f, 25.0f, -24.5f);
        private static readonly Vector3 _cameraEulerAngles = new Vector3(45f, 0f, 0f);
        private static readonly Vector3 _lightPosition = new Vector3(0f, 18f, 0f);
        private static readonly Vector3 _lightEulerAngles = new Vector3(52f, -32f, 0f);
        private static readonly Vector3 _fillLightPosition = new Vector3(0f, 12f, 0f);
        private static readonly Vector3 _fillLightEulerAngles = new Vector3(35f, 145f, 0f);
        private static readonly Color _cameraBackgroundColor = new Color(0.14f, 0.16f, 0.20f, 1f);

        private static readonly Color _lowerFloorColor = new Color(0.76f, 0.78f, 0.80f, 1f);
        private static readonly Color _upperTerraceColor = new Color(0.64f, 0.67f, 0.71f, 1f);
        private static readonly Color _stairsRampColor = new Color(0.56f, 0.60f, 0.65f, 1f);
        private static readonly Color _bridgeArchColor = new Color(0.49f, 0.53f, 0.59f, 1f);
        private static readonly Color _obstacleColor = new Color(0.42f, 0.45f, 0.50f, 1f);
        private static readonly Color _towerColor = new Color(0.34f, 0.37f, 0.42f, 1f);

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

            var floorMat = CreateOrUpdateLitMaterial(GeneratedRootFolder + "/Mat_TerrainLower.mat", _lowerFloorColor);
            var upperMat = CreateOrUpdateLitMaterial(GeneratedRootFolder + "/Mat_TerrainUpper.mat", _upperTerraceColor);
            var stairsMat = CreateOrUpdateLitMaterial(
                GeneratedRootFolder + "/Mat_TerrainStairsRamp.mat",
                _stairsRampColor
            );
            var bridgeMat = CreateOrUpdateLitMaterial(
                GeneratedRootFolder + "/Mat_TerrainBridgeArch.mat",
                _bridgeArchColor
            );
            var obstacleMat = CreateOrUpdateLitMaterial(
                GeneratedRootFolder + "/Mat_TerrainObstacle.mat",
                _obstacleColor
            );
            var towerMat = CreateOrUpdateLitMaterial(GeneratedRootFolder + "/Mat_TerrainTower.mat", _towerColor);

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
                new Vector3(0.48f, 0.45f, 0.48f),
                groundMat
            );
            var surfacePrefab = CreateOrUpdateAgentPrefab(
                GeneratedRootFolder + "/SurfaceAgent.prefab",
                PrimitiveType.Cube,
                new Vector3(0.46f, 0.30f, 0.56f),
                surfaceMat
            );
            var airPrefab = CreateOrUpdateAgentPrefab(
                GeneratedRootFolder + "/AirAgent.prefab",
                PrimitiveType.Sphere,
                new Vector3(0.48f, 0.32f, 0.62f),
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
                PathfindingDemoConstants.GroundColor
            );
            var surfaceLine = CreatePathLine(
                "SurfacePathLine",
                demoRoot.transform,
                lineMat,
                PathfindingDemoConstants.SurfaceColor
            );
            var airLine = CreatePathLine("AirPathLine", demoRoot.transform, lineMat, PathfindingDemoConstants.AirColor);

            var fieldOverlayGo = new GameObject("FieldOverlay");
            fieldOverlayGo.transform.SetParent(demoRoot.transform, false);
            fieldOverlayGo.AddComponent<MeshFilter>();
            var overlayRenderer = fieldOverlayGo.AddComponent<MeshRenderer>();
            overlayRenderer.sharedMaterial = lineMat;
            overlayRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            overlayRenderer.receiveShadows = false;
            var fieldVisualizer = fieldOverlayGo.AddComponent<PathfindingFieldVisualizer>();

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
                fieldVisualizer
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
            camera.nearClipPlane = CameraNearClipPlane;
            camera.farClipPlane = CameraFarClipPlane;
            camera.fieldOfView = CameraFieldOfView;
            cameraObject.AddComponent<AudioListener>();
            cameraObject.transform.SetPositionAndRotation(_cameraPosition, Quaternion.Euler(_cameraEulerAngles));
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

            CreateBox("LowerFloor", root, new Vector3(0f, -0.5f, 0f), new Vector3(30f, 1f, 26f), floorMat);
            CreateBox("UpperTerrace", root, new Vector3(4f, 2f, 9f), new Vector3(20f, 4f, 8f), upperMat);

            var archRoot = new GameObject("WestArch").transform;
            archRoot.SetParent(root, false);
            CreateBox(
                "ArchPillarLeft",
                archRoot,
                new Vector3(-13.5f, 1.75f, -6.5f),
                new Vector3(1f, 3.5f, 1.5f),
                bridgeMat
            );
            CreateBox(
                "ArchPillarRight",
                archRoot,
                new Vector3(-8.5f, 1.75f, -6.5f),
                new Vector3(1f, 3.5f, 1.5f),
                bridgeMat
            );
            CreateBox("ArchBeam", archRoot, new Vector3(-11f, 3.75f, -6.5f), new Vector3(6f, 0.5f, 1.5f), bridgeMat);

            var stairsRoot = new GameObject("WestStairs").transform;
            stairsRoot.SetParent(root, false);
            for (var i = 0; i < 4; i++)
            {
                var stepHeight = (i + 1) * 0.5f;
                var z = -4.0f + i * 1.0f;
                CreateBox(
                    $"StairStep_{i + 1}",
                    stairsRoot,
                    new Vector3(-12f, stepHeight * 0.5f, z),
                    new Vector3(4f, stepHeight, 1f),
                    stairsMat
                );
            }

            CreateBox("WestMidTerrace", root, new Vector3(-12f, 1f, 0.75f), new Vector3(4f, 2f, 2.5f), stairsMat);

            var rampRoot = new GameObject("WestRamp").transform;
            rampRoot.SetParent(root, false);
            var rampSlope = CreateBox(
                "RampSurface",
                rampRoot,
                new Vector3(-12f, 2.78f, 4.0f),
                new Vector3(4f, 0.5f, 4.5f),
                stairsMat
            );
            rampSlope.transform.rotation = Quaternion.Euler(-26.565f, 0f, 0f);
            CreateBox("RampBase", rampRoot, new Vector3(-12f, 1f, 4.0f), new Vector3(4f, 2f, 4f), stairsMat);

            CreateBox("WestUpperLanding", root, new Vector3(-12f, 2f, 8.0f), new Vector3(4f, 4f, 4f), upperMat);

            // Overpass bridge spanning over lower floor tunnel (x: -10..-6, clearance y: 0..3.5)
            CreateBox("OverpassBridge", root, new Vector3(-8f, 3.75f, 8.0f), new Vector3(4.2f, 0.5f, 3.0f), bridgeMat);

            // Scattered cylinder obstacles on lower floor
            var cylindersRoot = new GameObject("CylinderObstacles").transform;
            cylindersRoot.SetParent(root, false);
            CreateCylinder("Cylinder_01", cylindersRoot, new Vector3(-4.5f, 1.5f, -5.0f), 1.0f, 3.0f, obstacleMat);
            CreateCylinder("Cylinder_02", cylindersRoot, new Vector3(-1.5f, 1.5f, -3.0f), 1.0f, 3.0f, obstacleMat);
            CreateCylinder("Cylinder_03", cylindersRoot, new Vector3(1.5f, 1.5f, -1.0f), 1.0f, 3.0f, obstacleMat);
            CreateCylinder("Cylinder_04", cylindersRoot, new Vector3(-3.5f, 1.5f, 1.0f), 1.0f, 3.0f, obstacleMat);
            CreateCylinder("Cylinder_05", cylindersRoot, new Vector3(2.5f, 1.5f, 2.0f), 1.0f, 3.0f, obstacleMat);

            // Tall tower forcing Air agents to detour laterally rather than flying straight through
            CreateBox(
                "AirTower",
                root,
                PathfindingDemoConstants.AirTowerCenter,
                PathfindingDemoConstants.AirTowerSize,
                towerMat
            );
        }

        private static GameObject CreateBox(
            string name,
            Transform parent,
            Vector3 position,
            Vector3 scale,
            Material material
        )
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = position;
            go.transform.localScale = scale;
            go.isStatic = true;
            if (go.TryGetComponent<MeshRenderer>(out var renderer))
            {
                renderer.sharedMaterial = material;
            }

            return go;
        }

        private static GameObject CreateCylinder(
            string name,
            Transform parent,
            Vector3 position,
            float radius,
            float height,
            Material material
        )
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.position = position;
            go.transform.localScale = new Vector3(radius * 2f, height * 0.5f, radius * 2f);
            go.isStatic = true;
            if (go.TryGetComponent<MeshRenderer>(out var renderer))
            {
                renderer.sharedMaterial = material;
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
            disc.transform.localScale = new Vector3(2.4f, 0.12f, 2.4f);
            UnityEngine.Object.DestroyImmediate(disc.GetComponent<Collider>());
            disc.GetComponent<MeshRenderer>().sharedMaterial = material;

            var beacon = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            beacon.name = "Beacon";
            beacon.transform.SetParent(markerRoot, false);
            beacon.transform.localPosition = new Vector3(0f, 1.3f, 0f);
            beacon.transform.localScale = new Vector3(0.42f, 1.35f, 0.42f);
            UnityEngine.Object.DestroyImmediate(beacon.GetComponent<Collider>());
            beacon.GetComponent<MeshRenderer>().sharedMaterial = material;

            var orb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            orb.name = "BeaconOrb";
            orb.transform.SetParent(markerRoot, false);
            orb.transform.localPosition = new Vector3(0f, 2.85f, 0f);
            orb.transform.localScale = new Vector3(0.95f, 0.95f, 0.95f);
            UnityEngine.Object.DestroyImmediate(orb.GetComponent<Collider>());
            orb.GetComponent<MeshRenderer>().sharedMaterial = material;

            return markerRoot;
        }

        private static LineRenderer CreatePathLine(string name, Transform parent, Material material, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var line = go.AddComponent<LineRenderer>();
            line.sharedMaterial = material;
            line.startWidth = PathfindingDemoConstants.PathLineWidth;
            line.endWidth = PathfindingDemoConstants.PathLineWidth;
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

        private static Material CreateOrUpdateLitMaterial(string assetPath, Color color)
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
