using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace UnityKits.Sandbox.Editor
{
    public static class PlayerBuildCheck
    {
        private const int ExitCodeSuccess = 0;
        private const int ExitCodeFailure = 1;

        public static void Run()
        {
            string[] scenes = EditorBuildSettings
                .scenes.Where(scene => scene.enabled)
                .Select(scene => scene.path)
                .ToArray();
            if (scenes.Length == 0)
            {
                UnityEngine.Debug.LogError(
                    "[PlayerBuildCheck] Build Settings に有効なシーンが無いためプレイヤービルドを確認できない"
                );
                EditorApplication.Exit(ExitCodeFailure);
                return;
            }

            BuildTarget target =
                Application.platform == RuntimePlatform.LinuxEditor
                    ? BuildTarget.StandaloneLinux64
                    : EditorUserBuildSettings.activeBuildTarget;
            string outputPath = Path.Combine(Application.dataPath, "..", "Temp", "PlayerBuildCheck", "Player");
            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                target = target,
                locationPathName = outputPath,
                options = BuildOptions.None,
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != BuildResult.Succeeded)
            {
                UnityEngine.Debug.LogError(
                    $"[PlayerBuildCheck] プレイヤービルドが失敗した: target={target} errors={report.summary.totalErrors}"
                );
                EditorApplication.Exit(ExitCodeFailure);
                return;
            }

            UnityEngine.Debug.Log(
                $"[PlayerBuildCheck] プレイヤービルドが成功した: target={target} warnings={report.summary.totalWarnings}"
            );
            EditorApplication.Exit(ExitCodeSuccess);
        }
    }
}
