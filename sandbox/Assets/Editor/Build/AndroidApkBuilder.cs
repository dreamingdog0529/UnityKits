using System;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityKits.Sandbox.DemoCommon;

namespace UnityKits.Sandbox.Editor
{
    public static class AndroidApkBuilder
    {
        private const int ExitCodeSuccess = 0;
        private const int ExitCodeFailure = 1;
        private const int MinAndroidVersionCode = 1;
        private const int MaxAndroidVersionCode = 2_100_000_000;
        private const string DefaultApplicationId = "dev.wanwanland.unitykits.demo";
        private const string OutputPathEnvVar = "UNITYKITS_APK_OUTPUT_PATH";
        private const string ApplicationIdEnvVar = "UNITYKITS_ANDROID_APP_ID";
        private const string VersionNameEnvVar = "UNITYKITS_ANDROID_VERSION_NAME";
        private const string VersionCodeEnvVar = "UNITYKITS_ANDROID_VERSION_CODE";
        private const string KeystorePathEnvVar = "UNITYKITS_ANDROID_KEYSTORE_PATH";
        private const string KeystorePassEnvVar = "UNITYKITS_ANDROID_KEYSTORE_PASS";
        private const string KeyaliasNameEnvVar = "UNITYKITS_ANDROID_KEYALIAS_NAME";
        private const string KeyaliasPassEnvVar = "UNITYKITS_ANDROID_KEYALIAS_PASS";

        public static void Build()
        {
            var previousAppId = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
            var previousBundleVersion = PlayerSettings.bundleVersion;
            var previousBundleVersionCode = PlayerSettings.Android.bundleVersionCode;
            var previousScriptingBackend = PlayerSettings.GetScriptingBackend(NamedBuildTarget.Android);
            var previousTargetArchitectures = PlayerSettings.Android.targetArchitectures;
            var previousBuildAppBundle = EditorUserBuildSettings.buildAppBundle;
            var exitCode = ExitCodeFailure;
            try
            {
                exitCode = RunBuild();
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogError($"[AndroidApkBuilder] 例外によりビルドを中断: {ex}");
                exitCode = ExitCodeFailure;
            }
            finally
            {
                RestorePlayerSettings(
                    previousAppId,
                    previousBundleVersion,
                    previousBundleVersionCode,
                    previousScriptingBackend,
                    previousTargetArchitectures,
                    previousBuildAppBundle
                );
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
                return ExitCodeFailure;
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
                return ExitCodeFailure;
            }

            if (!File.Exists(keystorePath))
            {
                UnityEngine.Debug.LogError($"[AndroidApkBuilder] keystore ファイルが存在しない: {keystorePath}");
                return ExitCodeFailure;
            }

            var appId = Environment.GetEnvironmentVariable(ApplicationIdEnvVar);
            if (string.IsNullOrWhiteSpace(appId))
            {
                appId = DefaultApplicationId;
            }

            var versionNameEnv = Environment.GetEnvironmentVariable(VersionNameEnvVar);
            var versionCodeEnv = Environment.GetEnvironmentVariable(VersionCodeEnvVar);
            var hasVersionName = !string.IsNullOrWhiteSpace(versionNameEnv);
            var hasVersionCode = !string.IsNullOrWhiteSpace(versionCodeEnv);
            if (hasVersionName != hasVersionCode)
            {
                UnityEngine.Debug.LogError(
                    $"[AndroidApkBuilder] バージョン環境変数が片方のみ指定されている: {VersionNameEnvVar} と {VersionCodeEnvVar} は両方指定するか両方未指定にすること"
                );
                return ExitCodeFailure;
            }

            var resolvedVersionName = PlayerSettings.bundleVersion;
            var resolvedVersionCode = PlayerSettings.Android.bundleVersionCode;
            if (hasVersionName && hasVersionCode)
            {
                var trimmedVersionName = versionNameEnv.Trim();
                var trimmedVersionCode = versionCodeEnv.Trim();
                if (
                    !int.TryParse(
                        trimmedVersionCode,
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out var parsedVersionCode
                    )
                    || parsedVersionCode < MinAndroidVersionCode
                    || parsedVersionCode > MaxAndroidVersionCode
                )
                {
                    UnityEngine.Debug.LogError(
                        $"[AndroidApkBuilder] {VersionCodeEnvVar} は {MinAndroidVersionCode}..{MaxAndroidVersionCode} の整数で指定すること: {versionCodeEnv}"
                    );
                    return ExitCodeFailure;
                }

                resolvedVersionName = trimmedVersionName;
                resolvedVersionCode = parsedVersionCode;
            }

            var scenes = DemoSceneCatalog.BuildScenePaths.ToArray();
            foreach (var scenePath in scenes)
            {
                var fullScenePath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", scenePath));
                if (!File.Exists(fullScenePath))
                {
                    UnityEngine.Debug.LogError($"[AndroidApkBuilder] 必須シーンが存在しない: {scenePath}");
                    return ExitCodeFailure;
                }
            }

            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, appId);
            if (hasVersionName && hasVersionCode)
            {
                PlayerSettings.bundleVersion = resolvedVersionName;
                PlayerSettings.Android.bundleVersionCode = resolvedVersionCode;
            }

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
                $"[AndroidApkBuilder] Android APK ビルド開始: appId={appId} versionName={resolvedVersionName} versionCode={resolvedVersionCode} output={outputPath} scenes={scenes.Length}"
            );

            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != BuildResult.Succeeded)
            {
                UnityEngine.Debug.LogError(
                    $"[AndroidApkBuilder] Android APK ビルド失敗: result={report.summary.result} errors={report.summary.totalErrors} warnings={report.summary.totalWarnings}"
                );
                return ExitCodeFailure;
            }

            UnityEngine.Debug.Log(
                $"[AndroidApkBuilder] Android APK ビルド成功: output={outputPath} size={report.summary.totalSize} warnings={report.summary.totalWarnings}"
            );
            return ExitCodeSuccess;
        }

        private static void RestorePlayerSettings(
            string previousAppId,
            string previousBundleVersion,
            int previousBundleVersionCode,
            ScriptingImplementation previousScriptingBackend,
            AndroidArchitecture previousTargetArchitectures,
            bool previousBuildAppBundle
        )
        {
            // ProjectSettings.asset へ鍵パスや一時設定が残留する事故を防ぐため、ビルド終了時に復元して保存
            if (!string.IsNullOrWhiteSpace(previousAppId))
            {
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, previousAppId);
            }

            if (previousBundleVersion != null)
            {
                PlayerSettings.bundleVersion = previousBundleVersion;
            }

            PlayerSettings.Android.bundleVersionCode = previousBundleVersionCode;
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, previousScriptingBackend);
            PlayerSettings.Android.targetArchitectures = previousTargetArchitectures;
            EditorUserBuildSettings.buildAppBundle = previousBuildAppBundle;

            PlayerSettings.Android.useCustomKeystore = false;
            PlayerSettings.Android.keystoreName = string.Empty;
            PlayerSettings.Android.keystorePass = string.Empty;
            PlayerSettings.Android.keyaliasName = string.Empty;
            PlayerSettings.Android.keyaliasPass = string.Empty;
            AssetDatabase.SaveAssets();
        }
    }
}
