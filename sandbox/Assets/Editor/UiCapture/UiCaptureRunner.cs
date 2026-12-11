using System;
using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.Sandbox.Editor.UiCapture;

namespace UnityKits.Sandbox.Editor
{
    // Unity.Scripting.LifecycleManagement のソース生成要件により partial を維持
    public static partial class UiCaptureRunner
    {
        private const int FramesToWaitBeforeCapture = 6;

        private static readonly List<UiCaptureJob> _jobs = new List<UiCaptureJob>();
        private static int _jobIndex = -1;
        private static int _waitUntilFrame;
        private static bool _jobsBuilt;

        [OnCodeLoaded]
        private static void OnCodeLoaded()
        {
            EditorApplication.update += Update;
        }

        [OnCodeUnloading]
        private static void OnCodeUnloading()
        {
            EditorApplication.update -= Update;
            if (_jobIndex >= 0 && _jobIndex < _jobs.Count)
            {
                _jobs[_jobIndex].Teardown();
            }
            _jobs.Clear();
            _jobIndex = -1;
            _waitUntilFrame = 0;
            _jobsBuilt = false;
            UiCaptureJob.ResetSharedState();
        }

        public static void Run()
        {
            UiCaptureRunArguments args = UiCaptureOptions.ParseCommandLineArgs(Environment.GetCommandLineArgs());
            UiCaptureOptions.InitializeReportFile(args.ReportPath);

            if (!UiCaptureOptions.TryParseTargets(args.RawTargets, out List<string> targets, out string targetError))
            {
                UnityEngine.Debug.LogError($"[UiCapture] 引数エラー: {targetError}");
                UiCaptureOptions.AppendReport(args.ReportPath, "ERROR", "-", "-", "args", targetError);
                EditorApplication.Exit(UiCaptureOptions.ExitCodeInvalidArgs);
                return;
            }

            if (
                !UiCaptureOptions.TryParseResolutions(
                    args.RawResolutions,
                    out List<Vector2Int> resolutions,
                    out string resolutionError
                )
            )
            {
                UnityEngine.Debug.LogError($"[UiCapture] 引数エラー: {resolutionError}");
                UiCaptureOptions.AppendReport(args.ReportPath, "ERROR", "-", "-", "args", resolutionError);
                EditorApplication.Exit(UiCaptureOptions.ExitCodeInvalidArgs);
                return;
            }

            string normalizedTargets = string.Join(",", targets);
            string normalizedResolutions = UiCaptureOptions.FormatResolutionsCsv(resolutions);

            SessionState.SetBool(UiCaptureOptions.SessionActiveKey, true);
            SessionState.SetBool(UiCaptureOptions.SessionDoneKey, false);
            SessionState.SetString(UiCaptureOptions.SessionOutputDirKey, args.OutputDir);
            SessionState.SetString(UiCaptureOptions.SessionTargetsKey, normalizedTargets);
            SessionState.SetString(UiCaptureOptions.SessionResolutionsKey, normalizedResolutions);
            SessionState.SetString(UiCaptureOptions.SessionReportPathKey, args.ReportPath);
            SessionState.SetInt(UiCaptureOptions.SessionFailuresKey, 0);
            UnityEngine.Debug.Log(
                $"[UiCapture] キャプチャを開始する: targets={normalizedTargets} resolutions={normalizedResolutions} outputDir={args.OutputDir}"
            );
            EditorApplication.EnterPlaymode();
        }

        private static void Update()
        {
            if (!SessionState.GetBool(UiCaptureOptions.SessionActiveKey, false))
                return;

            if (!EditorApplication.isPlaying)
            {
                if (SessionState.GetBool(UiCaptureOptions.SessionDoneKey, false))
                {
                    int failures = SessionState.GetInt(UiCaptureOptions.SessionFailuresKey, 0);
                    SessionState.SetBool(UiCaptureOptions.SessionActiveKey, false);
                    UnityEngine.Debug.Log($"[UiCapture] キャプチャを終了する: failures={failures}");
                    EditorApplication.Exit(
                        failures == 0 ? UiCaptureOptions.ExitCodeSuccess : UiCaptureOptions.ExitCodeFailure
                    );
                }
                return;
            }

            if (!_jobsBuilt)
            {
                _jobsBuilt = true;
                try
                {
                    BuildJobs();
                }
                catch (Exception exception)
                {
                    string reportPath = SessionState.GetString(UiCaptureOptions.SessionReportPathKey, string.Empty);
                    RecordFailure();
                    string reason = $"{exception.GetType().Name}: {exception.Message}";
                    UnityEngine.Debug.LogError($"[UiCapture] 初期化に失敗した: {reason}\n{exception}");
                    UiCaptureOptions.AppendReport(reportPath, "ERROR", "-", "-", "init", reason);
                    SessionState.SetBool(UiCaptureOptions.SessionDoneKey, true);
                    EditorApplication.ExitPlaymode();
                    return;
                }

                _jobIndex = -1;
                AdvanceJob();
                return;
            }

            if (_jobIndex < 0 || _jobIndex >= _jobs.Count)
                return;

            if (UnityEngine.Time.frameCount < _waitUntilFrame)
                return;

            UiCaptureJob job = _jobs[_jobIndex];
            string resText = $"{job.Resolution.x}x{job.Resolution.y}";
            string outputDir = SessionState.GetString(
                UiCaptureOptions.SessionOutputDirKey,
                UiCaptureOptions.DefaultOutputDir()
            );
            string currentReportPath = SessionState.GetString(UiCaptureOptions.SessionReportPathKey, string.Empty);
            try
            {
                int violations = job.RunLayoutScan();
                UiCaptureResult result = job.Capture(outputDir);
                if (violations > 0)
                {
                    RecordFailure();
                    string reason = $"レイアウト違反 {violations} 件 ({result.Path})";
                    UnityEngine.Debug.LogError(
                        $"[UiCapture] FAIL target={job.Name} resolution={resText} stage=layout reason={reason}"
                    );
                    UiCaptureOptions.AppendReport(currentReportPath, "FAIL", job.Name, resText, "layout", reason);
                }
                else if (result.IsUniform)
                {
                    RecordFailure();
                    string reason = $"描画結果が単一色（未描画）だった ({result.Path})";
                    UnityEngine.Debug.LogError(
                        $"[UiCapture] FAIL target={job.Name} resolution={resText} stage=render reason={reason}"
                    );
                    UiCaptureOptions.AppendReport(currentReportPath, "FAIL", job.Name, resText, "render", reason);
                }
                else
                {
                    UnityEngine.Debug.Log($"[UiCapture] OK target={job.Name} resolution={resText} path={result.Path}");
                    UiCaptureOptions.AppendReport(currentReportPath, "OK", job.Name, resText, "ok", result.Path);
                }
            }
            catch (Exception exception)
            {
                RecordFailure();
                string reason = $"{exception.GetType().Name}: {exception.Message}";
                UnityEngine.Debug.LogError(
                    $"[UiCapture] FAIL target={job.Name} resolution={resText} stage=capture reason={reason}\n{exception}"
                );
                UiCaptureOptions.AppendReport(currentReportPath, "FAIL", job.Name, resText, "capture", reason);
            }
            finally
            {
                job.Teardown();
            }

            AdvanceJob();
        }

        private static void AdvanceJob()
        {
            _jobIndex++;
            if (_jobIndex >= _jobs.Count)
            {
                SessionState.SetBool(UiCaptureOptions.SessionDoneKey, true);
                EditorApplication.ExitPlaymode();
                return;
            }

            UiCaptureJob job = _jobs[_jobIndex];
            string resText = $"{job.Resolution.x}x{job.Resolution.y}";
            string reportPath = SessionState.GetString(UiCaptureOptions.SessionReportPathKey, string.Empty);
            try
            {
                job.Setup();
            }
            catch (Exception exception)
            {
                RecordFailure();
                string reason = $"{exception.GetType().Name}: {exception.Message}";
                UnityEngine.Debug.LogError(
                    $"[UiCapture] FAIL target={job.Name} resolution={resText} stage=setup reason={reason}\n{exception}"
                );
                UiCaptureOptions.AppendReport(reportPath, "FAIL", job.Name, resText, "setup", reason);
                try
                {
                    job.Teardown();
                }
                catch
                {
                    // 後始末の二次例外は元の失敗理由を覆い隠さないように無視する
                }
                AdvanceJob();
                return;
            }

            _waitUntilFrame = UnityEngine.Time.frameCount + FramesToWaitBeforeCapture;
        }

        private static void RecordFailure()
        {
            SessionState.SetInt(
                UiCaptureOptions.SessionFailuresKey,
                SessionState.GetInt(UiCaptureOptions.SessionFailuresKey, 0) + 1
            );
        }

        private static void BuildJobs()
        {
            string rawTargets = SessionState.GetString(UiCaptureOptions.SessionTargetsKey, string.Empty);
            string rawResolutions = SessionState.GetString(UiCaptureOptions.SessionResolutionsKey, string.Empty);
            if (!UiCaptureOptions.TryParseTargets(rawTargets, out List<string> targets, out string targetError))
                throw new InvalidOperationException(targetError);
            if (
                !UiCaptureOptions.TryParseResolutions(
                    rawResolutions,
                    out List<Vector2Int> resolutions,
                    out string resolutionError
                )
            )
                throw new InvalidOperationException(resolutionError);

            FontDefinition fontDefinition = UiCaptureJob.CreateJapaneseFontDefinition();
            _jobs.Clear();
            foreach (string target in targets)
            {
                foreach (Vector2Int resolution in resolutions)
                {
                    _jobs.Add(CreateJob(target, resolution, fontDefinition));
                }
            }
        }

        private static UiCaptureJob CreateJob(string targetName, Vector2Int resolution, FontDefinition fontDefinition)
        {
            return targetName switch
            {
                UiCaptureOptions.TargetLogViewer => new LogViewerCaptureJob(resolution, fontDefinition),
                UiCaptureOptions.TargetDebugPanel => new DebugPanelCaptureJob(resolution, fontDefinition),
                UiCaptureOptions.TargetUiShowcase => new UiShowcaseCaptureJob(resolution, fontDefinition),
                _ => throw new ArgumentOutOfRangeException(nameof(targetName), targetName, "未知のキャプチャ対象"),
            };
        }
    }
}
