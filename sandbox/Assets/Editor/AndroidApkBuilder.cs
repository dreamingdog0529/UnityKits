using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityKits.Sandbox.DemoCommon;

namespace UnityKits
{
    public static class AndroidApkBuilder
    {
        private const string DefaultApplicationId = "dev.wanwanland.unitykits.demo";
        private const string OutputPathEnvVar = "UNITYKITS_APK_OUTPUT_PATH";
        private const string ApplicationIdEnvVar = "UNITYKITS_ANDROID_APP_ID";
        private const string KeystorePathEnvVar = "UNITYKITS_ANDROID_KEYSTORE_PATH";
        private const string KeystorePassEnvVar = "UNITYKITS_ANDROID_KEYSTORE_PASS";
        private const string KeyaliasNameEnvVar = "UNITYKITS_ANDROID_KEYALIAS_NAME";
        private const string KeyaliasPassEnvVar = "UNITYKITS_ANDROID_KEYALIAS_PASS";

        public static void Build()
        {
            var previousAppId = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
            var exitCode = 1;
            try
            {
                exitCode = RunBuild();
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogError($"[AndroidApkBuilder] 例外によりビルドを中断: {ex}");
                exitCode = 1;
            }
            finally
            {
                RestorePlayerSettings(previousAppId);
            }

            EditorApplication.Exit(exitCode);
        }

        private static int RunBuild()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            {
                UnityEngine.Debug.LogError(
                    $"[AndroidApkBuilder] activeBuildTarget が Android ではない: {EditorUserBuildSettings.activeBuildTarget} (-buildTarget android を指定すること)"
                );
                return 1;
            }

            var outputPath = Environment.GetEnvironmentVariable(OutputPathEnvVar);
            if (string.IsNullOrWhiteSpace(outputPath))
            {
                outputPath = Path.GetFullPath(
                    Path.Combine(Application.dataPath, "..", "Build", "Android", "unitykits-demo.apk")
                );
            }
            else
            {
                outputPath = Path.GetFullPath(outputPath);
            }

            var outputDir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(outputDir))
            {
                Directory.CreateDirectory(outputDir);
            }

            var keystorePath = Environment.GetEnvironmentVariable(KeystorePathEnvVar);
            var keystorePass = Environment.GetEnvironmentVariable(KeystorePassEnvVar);
            var keyaliasName = Environment.GetEnvironmentVariable(KeyaliasNameEnvVar);
            var keyaliasPass = Environment.GetEnvironmentVariable(KeyaliasPassEnvVar);

            if (
                string.IsNullOrWhiteSpace(keystorePath)
                || string.IsNullOrWhiteSpace(keystorePass)
                || string.IsNullOrWhiteSpace(keyaliasName)
                || string.IsNullOrWhiteSpace(keyaliasPass)
            )
            {
                UnityEngine.Debug.LogError(
                    "[AndroidApkBuilder] 署名用の環境変数が不足している: UNITYKITS_ANDROID_KEYSTORE_PATH / KEYSTORE_PASS / KEYALIAS_NAME / KEYALIAS_PASS"
                );
                return 1;
            }

            if (!File.Exists(keystorePath))
            {
                UnityEngine.Debug.LogError($"[AndroidApkBuilder] keystore ファイルが存在しない: {keystorePath}");
                return 1;
            }

            var appId = Environment.GetEnvironmentVariable(ApplicationIdEnvVar);
            if (string.IsNullOrWhiteSpace(appId))
            {
                appId = DefaultApplicationId;
            }

            var scenes = DemoSceneCatalog.BuildScenePaths.ToArray();
            foreach (var scenePath in scenes)
            {
                var fullScenePath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", scenePath));
                if (!File.Exists(fullScenePath))
                {
                    UnityEngine.Debug.LogError($"[AndroidApkBuilder] 必須シーンが存在しない: {scenePath}");
                    return 1;
                }
            }

            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, appId);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            EditorUserBuildSettings.buildAppBundle = false;

            PlayerSettings.Android.useCustomKeystore = true;
            PlayerSettings.Android.keystoreName = keystorePath;
            PlayerSettings.Android.keystorePass = keystorePass;
            PlayerSettings.Android.keyaliasName = keyaliasName;
            PlayerSettings.Android.keyaliasPass = keyaliasPass;

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                target = BuildTarget.Android,
                locationPathName = outputPath,
                options = BuildOptions.None,
            };

            UnityEngine.Debug.Log(
                $"[AndroidApkBuilder] Android APK ビルド開始: appId={appId} output={outputPath} scenes={scenes.Length}"
            );

            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != BuildResult.Succeeded)
            {
                UnityEngine.Debug.LogError(
                    $"[AndroidApkBuilder] Android APK ビルド失敗: result={report.summary.result} errors={report.summary.totalErrors} warnings={report.summary.totalWarnings}"
                );
                return 1;
            }

            UnityEngine.Debug.Log(
                $"[AndroidApkBuilder] Android APK ビルド成功: output={outputPath} size={report.summary.totalSize} warnings={report.summary.totalWarnings}"
            );
            return 0;
        }

        private static void RestorePlayerSettings(string previousAppId)
        {
            // ProjectSettings.asset へ鍵パスや一時 appId が残留する事故を防ぐため、ビルド終了時にメモリ上の設定を復元
            if (!string.IsNullOrWhiteSpace(previousAppId))
            {
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, previousAppId);
            }

            PlayerSettings.Android.useCustomKeystore = false;
            PlayerSettings.Android.keystoreName = string.Empty;
            PlayerSettings.Android.keystorePass = string.Empty;
            PlayerSettings.Android.keyaliasName = string.Empty;
            PlayerSettings.Android.keyaliasPass = string.Empty;
        }
    }
}
