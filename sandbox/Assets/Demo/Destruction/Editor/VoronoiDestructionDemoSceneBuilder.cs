using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityKits.Destruction;
using UnityKits.Sandbox.DemoCommon;
using UnityKits.Sandbox.DestructionDemo;

namespace UnityKits.Sandbox.DestructionDemo.Editor
{
    public static class VoronoiDestructionDemoSceneBuilder
    {
        public const string DefaultScenePath = DemoSceneCatalog.VoronoiDestructionScenePath;

        private const float LightIntensity = 1.2f;
        private const float CameraNearClipPlane = 0.3f;
        private const float CameraFarClipPlane = 1000f;
        private const float CameraFieldOfView = 60f;

        private static readonly Vector3 _cameraPosition = new Vector3(0f, 3.6f, -6.8f);
        private static readonly Vector3 _cameraEulerAngles = new Vector3(16f, 0f, 0f);
        private static readonly Vector3 _lightPosition = new Vector3(0f, 8f, 0f);
        private static readonly Vector3 _lightEulerAngles = new Vector3(50f, -30f, 0f);

        [MenuItem("UnityKits.Destruction/Voronoi Demo/Build Demo Scene")]
        public static void BuildDemoSceneMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return;
            }

            BuildDemoScene();
        }

        public static void BuildDemoSceneBatch()
        {
            try
            {
                BuildDemoScene();
                Debug.Log($"[VoronoiDestructionDemoSceneBuilder] Built scene at '{DefaultScenePath}'.");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                EditorApplication.Exit(1);
            }
        }

        public static void BuildDemoScene()
        {
            VoronoiFractureGenerator.GenerateOrLoadAllMethodAssets();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            var methods = VoronoiFractureGenerator.AllDemoMethods;
            var loadedAssets = new FracturedMeshAsset[methods.Length];
            for (var i = 0; i < methods.Length; i++)
            {
                var path = VoronoiFractureGenerator.GetDefaultAssetPath(methods[i]);
                var asset = AssetDatabase.LoadAssetAtPath<FracturedMeshAsset>(path);
                if (asset == null)
                {
                    throw new InvalidOperationException($"Failed to load baked asset at '{path}'.");
                }

                loadedAssets[i] = asset;
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var lightObject = new GameObject("Directional Light");
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = LightIntensity;
            light.shadows = LightShadows.Soft;
            lightObject.transform.SetPositionAndRotation(_lightPosition, Quaternion.Euler(_lightEulerAngles));

            var cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
            var camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.nearClipPlane = CameraNearClipPlane;
            camera.farClipPlane = CameraFarClipPlane;
            camera.fieldOfView = CameraFieldOfView;
            cameraObject.AddComponent<AudioListener>();
            cameraObject.transform.SetPositionAndRotation(_cameraPosition, Quaternion.Euler(_cameraEulerAngles));

            var demoObject = new GameObject("VoronoiBuildingDestructionDemo");
            var demoComponent = demoObject.AddComponent<VoronoiBuildingDestructionDemo>();
            demoComponent.SetFractureAssets(loadedAssets);
            EditorUtility.SetDirty(demoComponent);
            EditorSceneManager.MarkSceneDirty(scene);

            EditorSceneManager.SaveScene(scene, DefaultScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }
    }
}
