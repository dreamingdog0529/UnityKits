using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityKits.Sandbox.DemoCommon;

namespace UnityKits.Sandbox.PathfindingDemo.Editor
{
    public static class PathfindingDemoCaptureTool
    {
        private const string OutputDirArg = "-captureOutputDir";
        private const string DefaultOutputDir = "../pathfinding-captures";
        private const float SimulationStepSeconds = 0.05f;
        private const int WarmupSteps = 90;
        private const int OverlayWidth = 1920;
        private const int OverlayHeight = 1080;
        private const int RenderTextureDepthBits = 24;

        private static readonly (int Width, int Height, string Label)[] _resolutions =
        {
            (1920, 1080, "1920x1080"),
            (1280, 720, "1280x720"),
            (1080, 1920, "1080x1920"),
        };

        public static void CaptureBatch()
        {
            PathfindingDemoController controller = null;
            try
            {
                var outputDir = ParseOutputDir();
                Directory.CreateDirectory(outputDir);

                EditorSceneManager.OpenScene(DemoSceneCatalog.PathfindingScenePath, OpenSceneMode.Single);

                controller = UnityEngine.Object.FindAnyObjectByType<PathfindingDemoController>();
                if (controller == null)
                {
                    throw new InvalidOperationException("PathfindingDemoController not found in scene.");
                }

                var camera = Camera.main;
                if (camera == null)
                {
                    throw new InvalidOperationException("Main Camera not found in scene.");
                }

                controller.InitializeIfNeeded();
                for (var i = 0; i < WarmupSteps; i++)
                {
                    controller.StepSimulation(SimulationStepSeconds);
                }

                foreach (var (width, height, label) in _resolutions)
                {
                    controller.SetFieldVisualization(FieldVisualizationMode.Off);
                    controller.ApplyCameraFraming(camera, (float)width / height);
                    RenderCameraToPng(camera, width, height, Path.Combine(outputDir, $"pathfinding-{label}.png"));
                }

                controller.ApplyCameraFraming(camera, (float)OverlayWidth / OverlayHeight);
                controller.SetFieldVisualization(FieldVisualizationMode.Surface);
                RenderCameraToPng(
                    camera,
                    OverlayWidth,
                    OverlayHeight,
                    Path.Combine(outputDir, $"pathfinding-{OverlayWidth}x{OverlayHeight}-field-surface.png")
                );

                controller.SetFieldVisualization(FieldVisualizationMode.Ground);
                RenderCameraToPng(
                    camera,
                    OverlayWidth,
                    OverlayHeight,
                    Path.Combine(outputDir, $"pathfinding-{OverlayWidth}x{OverlayHeight}-field-ground.png")
                );

                Debug.Log($"[PathfindingDemoCaptureTool] Captured screenshots to '{outputDir}'.");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                EditorApplication.Exit(1);
            }
            finally
            {
                if (controller != null)
                {
                    UnityEngine.Object.DestroyImmediate(controller.gameObject);
                }
            }
        }

        private static string ParseOutputDir()
        {
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], OutputDirArg, StringComparison.Ordinal))
                {
                    return args[i + 1];
                }
            }

            return Path.GetFullPath(DefaultOutputDir);
        }

        private static void RenderCameraToPng(Camera camera, int width, int height, string filePath)
        {
            var previousTarget = camera.targetTexture;
            var previousActive = RenderTexture.active;
            RenderTexture rt = null;
            Texture2D tex = null;

            try
            {
                rt = new RenderTexture(width, height, RenderTextureDepthBits, RenderTextureFormat.ARGB32);
                tex = new Texture2D(width, height, TextureFormat.RGB24, false);

                camera.targetTexture = rt;
                camera.Render();
                camera.Render();

                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();

                var pngBytes = tex.EncodeToPNG();
                File.WriteAllBytes(filePath, pngBytes);
            }
            finally
            {
                camera.targetTexture = previousTarget;
                RenderTexture.active = previousActive;
                if (rt != null)
                {
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }

                if (tex != null)
                {
                    UnityEngine.Object.DestroyImmediate(tex);
                }
            }
        }
    }
}
