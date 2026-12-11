using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace UnityKits.Sandbox.Editor.UiCapture
{
    internal readonly struct UiCaptureRunArguments
    {
        public UiCaptureRunArguments(string outputDir, string rawTargets, string rawResolutions, string reportPath)
        {
            OutputDir = outputDir;
            RawTargets = rawTargets;
            RawResolutions = rawResolutions;
            ReportPath = reportPath;
        }

        public string OutputDir { get; }
        public string RawTargets { get; }
        public string RawResolutions { get; }
        public string ReportPath { get; }
    }

    internal static class UiCaptureOptions
    {
        public const string SessionActiveKey = "UnityKits.UiCapture.Active";
        public const string SessionDoneKey = "UnityKits.UiCapture.Done";
        public const string SessionOutputDirKey = "UnityKits.UiCapture.OutputDir";
        public const string SessionTargetsKey = "UnityKits.UiCapture.Targets";
        public const string SessionResolutionsKey = "UnityKits.UiCapture.Resolutions";
        public const string SessionReportPathKey = "UnityKits.UiCapture.ReportPath";
        public const string SessionFailuresKey = "UnityKits.UiCapture.Failures";

        public const int ExitCodeSuccess = 0;
        public const int ExitCodeFailure = 1;
        public const int ExitCodeInvalidArgs = 2;

        public const string TargetLogViewer = "LogViewer";
        public const string TargetDebugPanel = "DebugPanel";
        public const string TargetUiShowcase = "UiShowcase";

        private const string AllToken = "all";
        private const string OutputDirArg = "-uiCaptureDir";
        private const string TargetsArg = "-uiCaptureTargets";
        private const string ResolutionsArg = "-uiCaptureResolutions";
        private const string ReportArg = "-uiCaptureReport";
        private const string DefaultOutputDirName = "ui-captures";

        private static readonly string[] _defaultTargets = { TargetLogViewer, TargetDebugPanel, TargetUiShowcase };

        private static readonly Vector2Int[] _defaultResolutions =
        {
            new Vector2Int(1920, 1080),
            new Vector2Int(1280, 720),
            new Vector2Int(1080, 1920),
            new Vector2Int(2560, 1080),
        };

        public static UiCaptureRunArguments ParseCommandLineArgs(string[] args)
        {
            string outputDir = DefaultOutputDir();
            string rawTargets = string.Empty;
            string rawResolutions = string.Empty;
            string reportPath = string.Empty;

            for (int i = 0; i + 1 < args.Length; i++)
            {
                switch (args[i])
                {
                    case OutputDirArg:
                        outputDir = args[i + 1];
                        break;
                    case TargetsArg:
                        rawTargets = args[i + 1];
                        break;
                    case ResolutionsArg:
                        rawResolutions = args[i + 1];
                        break;
                    case ReportArg:
                        reportPath = args[i + 1];
                        break;
                }
            }

            return new UiCaptureRunArguments(outputDir, rawTargets, rawResolutions, reportPath);
        }

        public static string DefaultOutputDir()
        {
            string workDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
            return Path.Combine(workDir, DefaultOutputDirName);
        }

        public static bool TryParseTargets(string raw, out List<string> targets, out string error)
        {
            targets = new List<string>();
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(raw))
            {
                targets.AddRange(_defaultTargets);
                return true;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            string[] tokens = raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string token in tokens)
            {
                string trimmed = token.Trim();
                if (trimmed.Length == 0)
                    continue;

                if (string.Equals(trimmed, AllToken, StringComparison.OrdinalIgnoreCase))
                {
                    foreach (string name in _defaultTargets)
                    {
                        if (seen.Add(name))
                            targets.Add(name);
                    }
                    continue;
                }

                string matched = null;
                foreach (string name in _defaultTargets)
                {
                    if (string.Equals(trimmed, name, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = name;
                        break;
                    }
                }

                if (matched == null)
                {
                    error =
                        $"未知の対象が指定された: '{trimmed}'（指定可能: {string.Join(", ", _defaultTargets)}, {AllToken}）";
                    return false;
                }

                if (seen.Add(matched))
                    targets.Add(matched);
            }

            if (targets.Count == 0)
            {
                error = $"対象が空だった（指定可能: {string.Join(", ", _defaultTargets)}, {AllToken}）";
                return false;
            }

            return true;
        }

        public static bool TryParseResolutions(string raw, out List<Vector2Int> resolutions, out string error)
        {
            resolutions = new List<Vector2Int>();
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(raw))
            {
                resolutions.AddRange(_defaultResolutions);
                return true;
            }

            var seen = new HashSet<Vector2Int>();
            string[] tokens = raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string token in tokens)
            {
                string trimmed = token.Trim();
                if (trimmed.Length == 0)
                    continue;

                if (string.Equals(trimmed, AllToken, StringComparison.OrdinalIgnoreCase))
                {
                    foreach (Vector2Int preset in _defaultResolutions)
                    {
                        if (seen.Add(preset))
                            resolutions.Add(preset);
                    }
                    continue;
                }

                int separator = trimmed.IndexOf('x');
                if (separator < 0)
                    separator = trimmed.IndexOf('X');
                if (
                    separator <= 0
                    || separator >= trimmed.Length - 1
                    || !int.TryParse(
                        trimmed.Substring(0, separator),
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out int width
                    )
                    || !int.TryParse(
                        trimmed.Substring(separator + 1),
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out int height
                    )
                    || width <= 0
                    || height <= 0
                )
                {
                    error = $"解像度の形式が不正: '{trimmed}'（例: 1920x1080, 1280x720, 1080x1920, 2560x1080, all）";
                    return false;
                }

                var value = new Vector2Int(width, height);
                if (seen.Add(value))
                    resolutions.Add(value);
            }

            if (resolutions.Count == 0)
            {
                error = "解像度が空だった（例: 1920x1080, all）";
                return false;
            }

            return true;
        }

        public static string FormatResolutionsCsv(List<Vector2Int> resolutions)
        {
            var parts = new string[resolutions.Count];
            for (int i = 0; i < resolutions.Count; i++)
                parts[i] = $"{resolutions[i].x}x{resolutions[i].y}";
            return string.Join(",", parts);
        }

        public static void InitializeReportFile(string reportPath)
        {
            if (string.IsNullOrWhiteSpace(reportPath))
                return;
            string dir = Path.GetDirectoryName(reportPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(reportPath, string.Empty);
        }

        public static void AppendReport(
            string reportPath,
            string status,
            string target,
            string resolution,
            string stage,
            string detail
        )
        {
            if (string.IsNullOrWhiteSpace(reportPath))
                return;
            string sanitized = (detail ?? string.Empty).Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
            File.AppendAllText(reportPath, $"{status}\t{target}\t{resolution}\t{stage}\t{sanitized}\n");
        }
    }
}
