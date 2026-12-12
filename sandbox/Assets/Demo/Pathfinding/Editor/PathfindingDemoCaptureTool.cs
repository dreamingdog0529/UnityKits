using System;
using System.Collections;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityKits.Sandbox.DemoCommon;

namespace UnityKits.Sandbox.PathfindingDemo.Editor
{
    [InitializeOnLoad]
    public static class PathfindingDemoCaptureTool
    {
        private const string OutputDirArg = "-captureOutputDir";
        private const string DefaultOutputDir = "../pathfinding-captures";
        private const string SessionActiveKey = "UnityKits.PathfindingDemoCaptureTool.Active";
        private const string SessionOutputDirKey = "UnityKits.PathfindingDemoCaptureTool.OutputDir";

        private const float SimulationStepSeconds = 0.05f;
        private const int WarmupSteps = 120;
        private const int FramesToWaitAfterResize = 6;
        private const int FramesToWaitBeforeCapture = 3;
        private const float OverpassCloseupCameraYaw = 34f;
        private const float OverpassCloseupCameraPitch = 24f;
        private const float OverpassCloseupCameraDistance = 26f;
        private const float RotatedCameraYaw = 140f;
        private const float RotatedCameraPitch = 36f;
        private const float RotatedCameraDistance = 64f;
        private const float CandidatesCameraYaw = -16f;
        private const float CandidatesCameraPitch = 52f;
        private const float CandidatesCameraDistance = 68f;
        private const float FieldCloseupCameraYaw = 34f;
        private const float FieldCloseupCameraPitch = 30f;
        private const float FieldCloseupCameraDistance = 28f;

        private static readonly Vector3 _overpassCloseupTarget = new Vector3(
            PathfindingDemoConstants.HighSkybridgeCenter.x,
            (PathfindingDemoConstants.LowerFloorTopY + PathfindingDemoConstants.HighSkybridgeDeckTopY) * 0.5f,
            PathfindingDemoConstants.HighSkybridgeCenter.z
        );
        private static readonly Vector3 _candidatesCameraTarget = new Vector3(0f, 2.0f, 1.0f);

        private readonly struct CaptureShot
        {
            public readonly string FileName;
            public readonly int Width;
            public readonly int Height;
            public readonly Vector3 CameraTarget;
            public readonly float CameraYaw;
            public readonly float CameraPitch;
            public readonly float CameraDistance;
            public readonly bool UiExpanded;
            public readonly bool ShowCandidateRoutes;
            public readonly FieldVisualizationMode FieldMode;

            public CaptureShot(
                string fileName,
                int width,
                int height,
                Vector3 cameraTarget,
                float cameraYaw,
                float cameraPitch,
                float cameraDistance,
                bool uiExpanded,
                bool showCandidateRoutes,
                FieldVisualizationMode fieldMode = FieldVisualizationMode.Off
            )
            {
                FileName = fileName;
                Width = width;
                Height = height;
                CameraTarget = cameraTarget;
                CameraYaw = cameraYaw;
                CameraPitch = cameraPitch;
                CameraDistance = cameraDistance;
                UiExpanded = uiExpanded;
                ShowCandidateRoutes = showCandidateRoutes;
                FieldMode = fieldMode;
            }
        }

        private static readonly CaptureShot[] _shots =
        {
            new CaptureShot(
                "pathfinding-1920x1080-overview.png",
                1920,
                1080,
                PathfindingDemoConstants.CameraDefaultTarget,
                PathfindingDemoConstants.CameraDefaultYawDegrees,
                PathfindingDemoConstants.CameraDefaultPitchDegrees,
                PathfindingDemoConstants.CameraDefaultDistance,
                uiExpanded: true,
                showCandidateRoutes: true
            ),
            new CaptureShot(
                "pathfinding-1280x720-overview.png",
                1280,
                720,
                PathfindingDemoConstants.CameraDefaultTarget,
                PathfindingDemoConstants.CameraDefaultYawDegrees,
                PathfindingDemoConstants.CameraDefaultPitchDegrees,
                PathfindingDemoConstants.CameraDefaultDistance,
                uiExpanded: true,
                showCandidateRoutes: true
            ),
            new CaptureShot(
                "pathfinding-1080x1920-overview.png",
                1080,
                1920,
                PathfindingDemoConstants.CameraDefaultTarget,
                PathfindingDemoConstants.CameraDefaultYawDegrees,
                PathfindingDemoConstants.CameraDefaultPitchDegrees,
                PathfindingDemoConstants.CameraDefaultDistance,
                uiExpanded: true,
                showCandidateRoutes: true
            ),
            new CaptureShot(
                "pathfinding-1920x1080-overpass-closeup.png",
                1920,
                1080,
                _overpassCloseupTarget,
                cameraYaw: OverpassCloseupCameraYaw,
                cameraPitch: OverpassCloseupCameraPitch,
                cameraDistance: OverpassCloseupCameraDistance,
                uiExpanded: false,
                showCandidateRoutes: true
            ),
            new CaptureShot(
                "pathfinding-1920x1080-rotated.png",
                1920,
                1080,
                PathfindingDemoConstants.CameraDefaultTarget,
                cameraYaw: RotatedCameraYaw,
                cameraPitch: RotatedCameraPitch,
                cameraDistance: RotatedCameraDistance,
                uiExpanded: true,
                showCandidateRoutes: true
            ),
            new CaptureShot(
                "pathfinding-1920x1080-candidates.png",
                1920,
                1080,
                _candidatesCameraTarget,
                cameraYaw: CandidatesCameraYaw,
                cameraPitch: CandidatesCameraPitch,
                cameraDistance: CandidatesCameraDistance,
                uiExpanded: true,
                showCandidateRoutes: true
            ),
            new CaptureShot(
                "pathfinding-1920x1080-field-ground-overview.png",
                1920,
                1080,
                PathfindingDemoConstants.CameraDefaultTarget,
                PathfindingDemoConstants.CameraDefaultYawDegrees,
                PathfindingDemoConstants.CameraDefaultPitchDegrees,
                PathfindingDemoConstants.CameraDefaultDistance,
                uiExpanded: false,
                showCandidateRoutes: false,
                fieldMode: FieldVisualizationMode.Ground
            ),
            new CaptureShot(
                "pathfinding-1280x720-field-ground-overview.png",
                1280,
                720,
                PathfindingDemoConstants.CameraDefaultTarget,
                PathfindingDemoConstants.CameraDefaultYawDegrees,
                PathfindingDemoConstants.CameraDefaultPitchDegrees,
                PathfindingDemoConstants.CameraDefaultDistance,
                uiExpanded: false,
                showCandidateRoutes: false,
                fieldMode: FieldVisualizationMode.Ground
            ),
            new CaptureShot(
                "pathfinding-1080x1920-field-ground-overview.png",
                1080,
                1920,
                PathfindingDemoConstants.CameraDefaultTarget,
                PathfindingDemoConstants.CameraDefaultYawDegrees,
                PathfindingDemoConstants.CameraDefaultPitchDegrees,
                PathfindingDemoConstants.CameraDefaultDistance,
                uiExpanded: false,
                showCandidateRoutes: false,
                fieldMode: FieldVisualizationMode.Ground
            ),
            new CaptureShot(
                "pathfinding-1920x1080-field-ground-closeup.png",
                1920,
                1080,
                _overpassCloseupTarget,
                cameraYaw: FieldCloseupCameraYaw,
                cameraPitch: FieldCloseupCameraPitch,
                cameraDistance: FieldCloseupCameraDistance,
                uiExpanded: false,
                showCandidateRoutes: false,
                fieldMode: FieldVisualizationMode.Ground
            ),
            new CaptureShot(
                "pathfinding-1920x1080-field-surface-overview.png",
                1920,
                1080,
                PathfindingDemoConstants.CameraDefaultTarget,
                PathfindingDemoConstants.CameraDefaultYawDegrees,
                PathfindingDemoConstants.CameraDefaultPitchDegrees,
                PathfindingDemoConstants.CameraDefaultDistance,
                uiExpanded: false,
                showCandidateRoutes: false,
                fieldMode: FieldVisualizationMode.Surface
            ),
            new CaptureShot(
                "pathfinding-1920x1080-field-air-overview.png",
                1920,
                1080,
                PathfindingDemoConstants.CameraDefaultTarget,
                PathfindingDemoConstants.CameraDefaultYawDegrees,
                PathfindingDemoConstants.CameraDefaultPitchDegrees,
                PathfindingDemoConstants.CameraDefaultDistance,
                uiExpanded: false,
                showCandidateRoutes: false,
                fieldMode: FieldVisualizationMode.Air
            ),
        };

        static PathfindingDemoCaptureTool()
        {
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
        }

        public static void CaptureBatch()
        {
            try
            {
                var outputDir = ParseOutputDir();
                Directory.CreateDirectory(outputDir);

                EditorSceneManager.OpenScene(DemoSceneCatalog.PathfindingScenePath, OpenSceneMode.Single);
                EnsureGameViewOpen();

                SessionState.SetString(SessionOutputDirKey, outputDir);
                SessionState.SetBool(SessionActiveKey, true);

                if (EditorApplication.isPlaying)
                {
                    StartCaptureRunner(outputDir);
                }
                else
                {
                    EditorApplication.EnterPlaymode();
                }
            }
            catch (Exception ex)
            {
                ClearSessionState();
                Debug.LogException(ex);
                ExitIfBatchMode(1);
            }
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingPlayMode || state == PlayModeStateChange.EnteredEditMode)
            {
                ClearSessionState();
                return;
            }

            if (state != PlayModeStateChange.EnteredPlayMode)
            {
                return;
            }

            if (!SessionState.GetBool(SessionActiveKey, false))
            {
                return;
            }

            var outputDir = SessionState.GetString(SessionOutputDirKey, Path.GetFullPath(DefaultOutputDir));
            StartCaptureRunner(outputDir);
        }

        private static void ExitIfBatchMode(int code)
        {
            if (Application.isBatchMode)
            {
                EditorApplication.Exit(code);
            }
        }

        private static void StartCaptureRunner(string outputDir)
        {
            var existing = UnityEngine.Object.FindAnyObjectByType<CaptureRunner>();
            if (existing != null)
            {
                return;
            }

            var runnerGo = new GameObject("PathfindingDemoCaptureRunner");
            UnityEngine.Object.DontDestroyOnLoad(runnerGo);
            var runner = runnerGo.AddComponent<CaptureRunner>();
            runner.Begin(outputDir);
        }

        private static void ClearSessionState()
        {
            SessionState.SetBool(SessionActiveKey, false);
            SessionState.EraseString(SessionOutputDirKey);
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

        private static EditorWindow EnsureGameViewOpen()
        {
            var gameViewType = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            if (gameViewType == null)
            {
                throw new InvalidOperationException("Could not resolve UnityEditor.GameView type.");
            }

            var gameView = EditorWindow.GetWindow(gameViewType, false, "Game", true);
            gameView.Show();
            gameView.Focus();
            gameView.Repaint();
            return gameView;
        }

        private static void SetGameViewResolution(int width, int height)
        {
            var editorAssembly = typeof(EditorWindow).Assembly;
            var gameViewType = editorAssembly.GetType("UnityEditor.GameView");
            var gameViewSizesType = editorAssembly.GetType("UnityEditor.GameViewSizes");
            var gameViewSizeType = editorAssembly.GetType("UnityEditor.GameViewSize");
            var gameViewSizeTypeEnum = editorAssembly.GetType("UnityEditor.GameViewSizeType");

            if (
                gameViewType == null
                || gameViewSizesType == null
                || gameViewSizeType == null
                || gameViewSizeTypeEnum == null
            )
            {
                throw new InvalidOperationException("Failed to resolve UnityEditor GameView reflection types.");
            }

            var gameView = EnsureGameViewOpen();
            var singletonGenericType = typeof(ScriptableSingleton<>).MakeGenericType(gameViewSizesType);
            var instanceProperty = singletonGenericType.GetProperty(
                "instance",
                BindingFlags.Public | BindingFlags.Static
            );
            var sizesInstance = instanceProperty?.GetValue(null);
            if (sizesInstance == null)
            {
                throw new InvalidOperationException("Failed to acquire UnityEditor.GameViewSizes singleton.");
            }

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var groupTypeProp = gameViewType.GetProperty("currentSizeGroupType", flags)
                ?? gameViewSizesType.GetProperty("currentGroupType", flags);
            var groupTypeTarget = groupTypeProp?.DeclaringType == gameViewType ? (object)gameView : sizesInstance;
            var groupType = groupTypeProp?.GetValue(groupTypeTarget);
            if (groupType == null)
            {
                throw new InvalidOperationException("Failed to read GameViewSizeGroupType.");
            }

            var getGroupMethod = gameViewSizesType.GetMethod("GetGroup", flags);
            var group = getGroupMethod?.Invoke(sizesInstance, new[] { groupType });
            if (group == null)
            {
                throw new InvalidOperationException("Failed to acquire GameViewSizeGroup.");
            }

            var groupClass = group.GetType();
            var getTotalCountMethod = groupClass.GetMethod("GetTotalCount", flags);
            var getGameViewSizeMethod = groupClass.GetMethod("GetGameViewSize", flags);
            var addCustomSizeMethod = groupClass.GetMethod("AddCustomSize", flags);
            var widthProp = gameViewSizeType.GetProperty("width", flags);
            var heightProp = gameViewSizeType.GetProperty("height", flags);
            var sizeTypeProp = gameViewSizeType.GetProperty("sizeType", flags);

            if (
                getTotalCountMethod == null
                || getGameViewSizeMethod == null
                || addCustomSizeMethod == null
                || widthProp == null
                || heightProp == null
            )
            {
                throw new InvalidOperationException("Failed to resolve GameViewSizeGroup methods.");
            }

            var fixedResolutionEnum = Enum.Parse(gameViewSizeTypeEnum, "FixedResolution");
            var totalCount = (int)getTotalCountMethod.Invoke(group, null);
            var targetIndex = -1;

            for (var i = 0; i < totalCount; i++)
            {
                var sizeObj = getGameViewSizeMethod.Invoke(group, new object[] { i });
                if (sizeObj == null)
                {
                    continue;
                }

                var w = (int)widthProp.GetValue(sizeObj);
                var h = (int)heightProp.GetValue(sizeObj);
                var isFixed = sizeTypeProp == null || Equals(sizeTypeProp.GetValue(sizeObj), fixedResolutionEnum);
                if (isFixed && w == width && h == height)
                {
                    targetIndex = i;
                    break;
                }
            }

            if (targetIndex < 0)
            {
                var customSize = Activator.CreateInstance(
                    gameViewSizeType,
                    new[] { fixedResolutionEnum, width, height, $"{width}x{height}" }
                );
                addCustomSizeMethod.Invoke(group, new[] { customSize });
                targetIndex = (int)getTotalCountMethod.Invoke(group, null) - 1;
            }

            var sizeSelectionCallback = gameViewType.GetMethod("SizeSelectionCallback", flags);
            if (sizeSelectionCallback != null)
            {
                sizeSelectionCallback.Invoke(gameView, new object[] { targetIndex, null });
            }
            else
            {
                var selectedSizeIndexProp = gameViewType.GetProperty("selectedSizeIndex", flags);
                if (selectedSizeIndexProp == null)
                {
                    throw new InvalidOperationException("Failed to select GameView resolution index.");
                }

                selectedSizeIndexProp.SetValue(gameView, targetIndex);
            }

            gameView.Repaint();
        }

        private static void ApplyControllerCaptureState(
            PathfindingDemoController controller,
            Camera mainCamera,
            in CaptureShot shot
        )
        {
            controller.SetFieldVisualization(shot.FieldMode);
            controller.SetGuiCollapsed(!shot.UiExpanded);
            controller.SetCandidateRoutesVisible(shot.ShowCandidateRoutes);
            controller.SetCameraPose(shot.CameraTarget, shot.CameraYaw, shot.CameraPitch, shot.CameraDistance);
            controller.ApplyCameraFraming(mainCamera, (float)shot.Width / shot.Height);
        }

        private sealed class CaptureRunner : MonoBehaviour
        {
            public void Begin(string outputDir)
            {
                StartCoroutine(RunGuarded(CaptureSequence(outputDir)));
            }

            private IEnumerator RunGuarded(IEnumerator routine)
            {
                while (true)
                {
                    bool hasNext;
                    try
                    {
                        hasNext = routine.MoveNext();
                    }
                    catch (Exception ex)
                    {
                        ClearSessionState();
                        Debug.LogException(ex);
                        ExitIfBatchMode(1);
                        yield break;
                    }

                    if (!hasNext)
                    {
                        yield break;
                    }

                    yield return routine.Current;
                }
            }

            private static IEnumerator CaptureSequence(string outputDir)
            {
                yield return null;
                yield return null;

                var controller = UnityEngine.Object.FindAnyObjectByType<PathfindingDemoController>();
                if (controller == null)
                {
                    throw new InvalidOperationException("PathfindingDemoController not found in PlayMode scene.");
                }

                var mainCamera = Camera.main;
                if (mainCamera == null)
                {
                    throw new InvalidOperationException("Main Camera not found in PlayMode scene.");
                }

                controller.InitializeIfNeeded();
                for (var i = 0; i < WarmupSteps; i++)
                {
                    controller.StepSimulation(SimulationStepSeconds);
                }

                for (var shotIndex = 0; shotIndex < _shots.Length; shotIndex++)
                {
                    var shot = _shots[shotIndex];
                    SetGameViewResolution(shot.Width, shot.Height);

                    for (var frame = 0; frame < FramesToWaitAfterResize; frame++)
                    {
                        yield return null;
                    }

                    ApplyControllerCaptureState(controller, mainCamera, in shot);

                    for (var frame = 0; frame < FramesToWaitBeforeCapture; frame++)
                    {
                        yield return null;
                    }

                    yield return new WaitForEndOfFrame();

                    var tex = ScreenCapture.CaptureScreenshotAsTexture();
                    if (tex == null)
                    {
                        throw new InvalidOperationException(
                            $"ScreenCapture.CaptureScreenshotAsTexture returned null for '{shot.FileName}'."
                        );
                    }

                    try
                    {
                        var filePath = Path.Combine(outputDir, shot.FileName);
                        File.WriteAllBytes(filePath, tex.EncodeToPNG());
                        Debug.Log(
                            $"[PathfindingDemoCaptureTool] Saved '{shot.FileName}' ({tex.width}x{tex.height}) to '{filePath}'."
                        );
                    }
                    finally
                    {
                        UnityEngine.Object.Destroy(tex);
                    }
                }

                ClearSessionState();
                Debug.Log($"[PathfindingDemoCaptureTool] Captured {_shots.Length} screenshots to '{outputDir}'.");
                ExitIfBatchMode(0);
            }
        }
    }
}
