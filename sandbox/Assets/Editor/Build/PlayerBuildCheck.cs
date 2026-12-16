using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace UnityKits.Sandbox.Editor
{
    public static class PlayerBuildCheck
    {
        private const int ExitCodeSuccess = 0;
        private const int ExitCodeFailure = 1;
        private const string EnvReportPath = "UK_PLAYER_REPORT_PATH";
        private const string EnvRunId = "UK_PLAYER_RUN_ID";
        private const string EnvExpectedTarget = "UK_PLAYER_EXPECTED_TARGET";

        public static void Run()
        {
            string runId = Environment.GetEnvironmentVariable(EnvRunId) ?? string.Empty;
            string reportPath = Environment.GetEnvironmentVariable(EnvReportPath) ?? string.Empty;
            string expectedTargetName = Environment.GetEnvironmentVariable(EnvExpectedTarget) ?? string.Empty;

            BuildTarget target =
                Application.platform == RuntimePlatform.LinuxEditor
                    ? BuildTarget.StandaloneLinux64
                    : EditorUserBuildSettings.activeBuildTarget;

            if (
                !string.IsNullOrEmpty(expectedTargetName)
                && !string.Equals(target.ToString(), expectedTargetName, StringComparison.Ordinal)
            )
            {
                string mismatchMsg =
                    $"[PlayerBuildCheck] BuildTarget 不一致: expected={expectedTargetName} actual={target}";
                UnityEngine.Debug.LogError(mismatchMsg);
                TryWriteReport(reportPath, runId, target.ToString(), "TargetMismatch", 1, 0);
                EditorApplication.Exit(ExitCodeFailure);
                return;
            }

            string[] scenes = EditorBuildSettings
                .scenes.Where(scene => scene.enabled)
                .Select(scene => scene.path)
                .ToArray();
            if (scenes.Length == 0)
            {
                UnityEngine.Debug.LogError(
                    "[PlayerBuildCheck] Build Settings に有効なシーンが無いためプレイヤービルドを確認できない"
                );
                TryWriteReport(reportPath, runId, target.ToString(), "Failed", 1, 0);
                EditorApplication.Exit(ExitCodeFailure);
                return;
            }

            string outputPath = Path.Combine(Application.dataPath, "..", "Temp", "PlayerBuildCheck", "Player");
            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                target = target,
                locationPathName = outputPath,
                options = BuildOptions.None,
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;
            bool reportWritten = TryWriteReport(
                reportPath,
                runId,
                summary.platform.ToString(),
                summary.result.ToString(),
                summary.totalErrors,
                summary.totalWarnings
            );

            if (!reportWritten && !string.IsNullOrEmpty(reportPath))
            {
                UnityEngine.Debug.LogError($"[PlayerBuildCheck] レポート出力に失敗した: path={reportPath}");
                EditorApplication.Exit(ExitCodeFailure);
                return;
            }

            if (summary.result != BuildResult.Succeeded || summary.totalErrors > 0)
            {
                UnityEngine.Debug.LogError(
                    $"[PlayerBuildCheck] プレイヤービルドが失敗した: target={summary.platform} result={summary.result} errors={summary.totalErrors} warnings={summary.totalWarnings}"
                );
                EditorApplication.Exit(ExitCodeFailure);
                return;
            }

            UnityEngine.Debug.Log(
                $"[PlayerBuildCheck] プレイヤービルドが成功した: run={runId} target={summary.platform} warnings={summary.totalWarnings}"
            );
            EditorApplication.Exit(ExitCodeSuccess);
        }

        private static bool TryWriteReport(
            string reportPath,
            string runId,
            string target,
            string result,
            int errors,
            int warnings
        )
        {
            if (string.IsNullOrEmpty(reportPath))
                return true;

            try
            {
                string fullPath = Path.GetFullPath(reportPath);
                string parent = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(parent))
                    Directory.CreateDirectory(parent);

                string json = string.Format(
                    CultureInfo.InvariantCulture,
                    "{{\"run\":\"{0}\",\"target\":\"{1}\",\"result\":\"{2}\",\"errors\":{3},\"warnings\":{4}}}\n",
                    EscapeJson(runId),
                    EscapeJson(target),
                    EscapeJson(result),
                    errors,
                    warnings
                );

                string tempPath = fullPath + ".tmp." + Guid.NewGuid().ToString("N");
                File.WriteAllText(tempPath, json, new UTF8Encoding(false));
                if (File.Exists(fullPath))
                    File.Delete(fullPath);
                File.Move(tempPath, fullPath);
                return true;
            }
            catch (Exception ex)
            {
                UnityEngine.Debug.LogError($"[PlayerBuildCheck] レポート書き込み例外: {ex.Message}");
                return false;
            }
        }

        private static string EscapeJson(string value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;

            var sb = new StringBuilder(value.Length);
            foreach (char ch in value)
            {
                switch (ch)
                {
                    case '\\':
                        sb.Append("\\\\");
                        break;
                    case '"':
                        sb.Append("\\\"");
                        break;
                    case '\r':
                        sb.Append("\\r");
                        break;
                    case '\n':
                        sb.Append("\\n");
                        break;
                    case '\t':
                        sb.Append("\\t");
                        break;
                    default:
                        if (ch < 0x20)
                            sb.AppendFormat(CultureInfo.InvariantCulture, "\\u{0:x4}", (int)ch);
                        else
                            sb.Append(ch);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
