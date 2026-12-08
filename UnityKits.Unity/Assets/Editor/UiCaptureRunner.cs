using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.Logging;
using UnityKits.Logging.UI;
using UnityKits.UI.Testing;
using DebugButton = UnityKits.Debug.DebugButton;
using DebugControlRegistry = UnityKits.Debug.DebugControlRegistry;
using DebugInput = UnityKits.Debug.DebugInput;
using DebugPanelModel = UnityKits.Debug.UI.DebugPanelModel;
using DebugPanelView = UnityKits.Debug.UI.DebugPanelView;
using DebugPanelViewOptions = UnityKits.Debug.UI.DebugPanelViewOptions;
using DebugSelect = UnityKits.Debug.DebugSelect;
using DebugSlider = UnityKits.Debug.DebugSlider;
using DebugToggle = UnityKits.Debug.DebugToggle;
using IDebugSection = UnityKits.Debug.IDebugSection;

namespace UnityKits
{
    public static partial class UiCaptureRunner
    {
        private const string SessionActiveKey = "UnityKits.UiCapture.Active";
        private const string SessionDoneKey = "UnityKits.UiCapture.Done";
        private const string SessionOutputDirKey = "UnityKits.UiCapture.OutputDir";
        private const string SessionTargetsKey = "UnityKits.UiCapture.Targets";
        private const string SessionResolutionsKey = "UnityKits.UiCapture.Resolutions";
        private const string SessionReportPathKey = "UnityKits.UiCapture.ReportPath";
        private const string SessionFailuresKey = "UnityKits.UiCapture.Failures";

        private const int FramesToWaitBeforeCapture = 6;

        private static readonly string[] DefaultTargets = { "LogViewer", "DebugPanel", "UiShowcase" };

        private static readonly Vector2Int[] DefaultResolutions =
        {
            new Vector2Int(1920, 1080),
            new Vector2Int(1280, 720),
            new Vector2Int(1080, 1920),
            new Vector2Int(2560, 1080),
        };

        private static readonly List<CaptureJob> Jobs = new List<CaptureJob>();
        private static int _jobIndex = -1;
        private static int _waitUntilFrame;
        private static bool _jobsBuilt;

        [Unity.Scripting.LifecycleManagement.OnCodeLoaded]
        private static void OnCodeLoaded()
        {
            EditorApplication.update += Update;
        }

        [Unity.Scripting.LifecycleManagement.OnCodeUnloading]
        private static void OnCodeUnloading()
        {
            EditorApplication.update -= Update;
            Jobs.Clear();
            _jobIndex = -1;
            _waitUntilFrame = 0;
            _jobsBuilt = false;
            _defaultTheme = null;
            _themeResolved = false;
        }

        public static void Run()
        {
            string outputDir = DefaultOutputDir();
            string rawTargets = string.Empty;
            string rawResolutions = string.Empty;
            string reportPath = string.Empty;

            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-uiCaptureDir":
                        outputDir = args[i + 1];
                        break;
                    case "-uiCaptureTargets":
                        rawTargets = args[i + 1];
                        break;
                    case "-uiCaptureResolutions":
                        rawResolutions = args[i + 1];
                        break;
                    case "-uiCaptureReport":
                        reportPath = args[i + 1];
                        break;
                }
            }

            InitializeReportFile(reportPath);

            if (!TryParseTargets(rawTargets, out List<string> targets, out string targetError))
            {
                UnityEngine.Debug.LogError($"[UiCapture] 引数エラー: {targetError}");
                AppendReport(reportPath, "ERROR", "-", "-", "args", targetError);
                EditorApplication.Exit(2);
                return;
            }

            if (!TryParseResolutions(rawResolutions, out List<Vector2Int> resolutions, out string resolutionError))
            {
                UnityEngine.Debug.LogError($"[UiCapture] 引数エラー: {resolutionError}");
                AppendReport(reportPath, "ERROR", "-", "-", "args", resolutionError);
                EditorApplication.Exit(2);
                return;
            }

            string normalizedTargets = string.Join(",", targets);
            string normalizedResolutions = FormatResolutionsCsv(resolutions);

            SessionState.SetBool(SessionActiveKey, true);
            SessionState.SetBool(SessionDoneKey, false);
            SessionState.SetString(SessionOutputDirKey, outputDir);
            SessionState.SetString(SessionTargetsKey, normalizedTargets);
            SessionState.SetString(SessionResolutionsKey, normalizedResolutions);
            SessionState.SetString(SessionReportPathKey, reportPath);
            SessionState.SetInt(SessionFailuresKey, 0);
            UnityEngine.Debug.Log(
                $"[UiCapture] キャプチャを開始する: targets={normalizedTargets} resolutions={normalizedResolutions} outputDir={outputDir}"
            );
            EditorApplication.EnterPlaymode();
        }

        private static string DefaultOutputDir()
        {
            string workDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
            return Path.Combine(workDir, "ui-captures");
        }

        private static void Update()
        {
            if (!SessionState.GetBool(SessionActiveKey, false))
                return;

            if (!EditorApplication.isPlaying)
            {
                if (SessionState.GetBool(SessionDoneKey, false))
                {
                    int failures = SessionState.GetInt(SessionFailuresKey, 0);
                    SessionState.SetBool(SessionActiveKey, false);
                    UnityEngine.Debug.Log($"[UiCapture] キャプチャを終了する: failures={failures}");
                    EditorApplication.Exit(failures == 0 ? 0 : 1);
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
                    string reportPath = SessionState.GetString(SessionReportPathKey, string.Empty);
                    RecordFailure();
                    string reason = $"{exception.GetType().Name}: {exception.Message}";
                    UnityEngine.Debug.LogError($"[UiCapture] 初期化に失敗した: {reason}\n{exception}");
                    AppendReport(reportPath, "ERROR", "-", "-", "init", reason);
                    SessionState.SetBool(SessionDoneKey, true);
                    EditorApplication.ExitPlaymode();
                    return;
                }

                _jobIndex = -1;
                AdvanceJob();
                return;
            }

            if (_jobIndex < 0 || _jobIndex >= Jobs.Count)
                return;

            if (UnityEngine.Time.frameCount < _waitUntilFrame)
                return;

            CaptureJob job = Jobs[_jobIndex];
            string resText = $"{job.Resolution.x}x{job.Resolution.y}";
            string outputDir = SessionState.GetString(SessionOutputDirKey, DefaultOutputDir());
            string currentReportPath = SessionState.GetString(SessionReportPathKey, string.Empty);
            try
            {
                int violations = job.RunLayoutScan();
                CaptureResult result = job.Capture(outputDir);
                if (violations > 0)
                {
                    RecordFailure();
                    string reason = $"レイアウト違反 {violations} 件 ({result.Path})";
                    UnityEngine.Debug.LogError(
                        $"[UiCapture] FAIL target={job.Name} resolution={resText} stage=layout reason={reason}"
                    );
                    AppendReport(currentReportPath, "FAIL", job.Name, resText, "layout", reason);
                }
                else if (result.IsUniform)
                {
                    RecordFailure();
                    string reason = $"描画結果が単一色（未描画）だった ({result.Path})";
                    UnityEngine.Debug.LogError(
                        $"[UiCapture] FAIL target={job.Name} resolution={resText} stage=render reason={reason}"
                    );
                    AppendReport(currentReportPath, "FAIL", job.Name, resText, "render", reason);
                }
                else
                {
                    UnityEngine.Debug.Log($"[UiCapture] OK target={job.Name} resolution={resText} path={result.Path}");
                    AppendReport(currentReportPath, "OK", job.Name, resText, "ok", result.Path);
                }
            }
            catch (Exception exception)
            {
                RecordFailure();
                string reason = $"{exception.GetType().Name}: {exception.Message}";
                UnityEngine.Debug.LogError(
                    $"[UiCapture] FAIL target={job.Name} resolution={resText} stage=capture reason={reason}\n{exception}"
                );
                AppendReport(currentReportPath, "FAIL", job.Name, resText, "capture", reason);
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
            if (_jobIndex >= Jobs.Count)
            {
                SessionState.SetBool(SessionDoneKey, true);
                EditorApplication.ExitPlaymode();
                return;
            }

            CaptureJob job = Jobs[_jobIndex];
            string resText = $"{job.Resolution.x}x{job.Resolution.y}";
            string reportPath = SessionState.GetString(SessionReportPathKey, string.Empty);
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
                AppendReport(reportPath, "FAIL", job.Name, resText, "setup", reason);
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
            SessionState.SetInt(SessionFailuresKey, SessionState.GetInt(SessionFailuresKey, 0) + 1);
        }

        private static void BuildJobs()
        {
            string rawTargets = SessionState.GetString(SessionTargetsKey, string.Empty);
            string rawResolutions = SessionState.GetString(SessionResolutionsKey, string.Empty);
            if (!TryParseTargets(rawTargets, out List<string> targets, out string targetError))
                throw new InvalidOperationException(targetError);
            if (!TryParseResolutions(rawResolutions, out List<Vector2Int> resolutions, out string resolutionError))
                throw new InvalidOperationException(resolutionError);

            FontDefinition fontDefinition = CreateJapaneseFontDefinition();
            Jobs.Clear();
            foreach (string target in targets)
            {
                foreach (Vector2Int resolution in resolutions)
                {
                    Jobs.Add(CreateJob(target, resolution, fontDefinition));
                }
            }
        }

        private static CaptureJob CreateJob(string targetName, Vector2Int resolution, FontDefinition fontDefinition)
        {
            return targetName switch
            {
                "LogViewer" => new LogViewerCaptureJob(resolution, fontDefinition),
                "DebugPanel" => new DebugPanelCaptureJob(resolution, fontDefinition),
                "UiShowcase" => new UiShowcaseCaptureJob(resolution, fontDefinition),
                _ => throw new ArgumentOutOfRangeException(nameof(targetName), targetName, "未知のキャプチャ対象"),
            };
        }

        private static bool TryParseTargets(string raw, out List<string> targets, out string error)
        {
            targets = new List<string>();
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(raw))
            {
                targets.AddRange(DefaultTargets);
                return true;
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            string[] tokens = raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string token in tokens)
            {
                string trimmed = token.Trim();
                if (trimmed.Length == 0)
                    continue;

                if (string.Equals(trimmed, "all", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (string name in DefaultTargets)
                    {
                        if (seen.Add(name))
                            targets.Add(name);
                    }
                    continue;
                }

                string matched = null;
                foreach (string name in DefaultTargets)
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
                        $"未知の対象が指定された: '{trimmed}'（指定可能: {string.Join(", ", DefaultTargets)}, all）";
                    return false;
                }

                if (seen.Add(matched))
                    targets.Add(matched);
            }

            if (targets.Count == 0)
            {
                error = $"対象が空だった（指定可能: {string.Join(", ", DefaultTargets)}, all）";
                return false;
            }

            return true;
        }

        private static bool TryParseResolutions(string raw, out List<Vector2Int> resolutions, out string error)
        {
            resolutions = new List<Vector2Int>();
            error = string.Empty;

            if (string.IsNullOrWhiteSpace(raw))
            {
                resolutions.AddRange(DefaultResolutions);
                return true;
            }

            var seen = new HashSet<Vector2Int>();
            string[] tokens = raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string token in tokens)
            {
                string trimmed = token.Trim();
                if (trimmed.Length == 0)
                    continue;

                if (string.Equals(trimmed, "all", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (Vector2Int preset in DefaultResolutions)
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

        private static string FormatResolutionsCsv(List<Vector2Int> resolutions)
        {
            var parts = new string[resolutions.Count];
            for (int i = 0; i < resolutions.Count; i++)
                parts[i] = $"{resolutions[i].x}x{resolutions[i].y}";
            return string.Join(",", parts);
        }

        private static void InitializeReportFile(string reportPath)
        {
            if (string.IsNullOrWhiteSpace(reportPath))
                return;
            string dir = Path.GetDirectoryName(reportPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(reportPath, string.Empty);
        }

        private static void AppendReport(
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

        private readonly struct CaptureResult
        {
            public CaptureResult(string path, bool isUniform)
            {
                Path = path;
                IsUniform = isUniform;
            }

            public string Path { get; }
            public bool IsUniform { get; }
        }

        private static FontDefinition CreateJapaneseFontDefinition()
        {
            Font font = Font.CreateDynamicFontFromOSFont(new[] { "IPAGothic", "VL Gothic", "Droid Sans Fallback" }, 16);
            if (font == null)
                throw new InvalidOperationException("日本語フォントを OS から読み込めなかった");
            return FontDefinition.FromFont(font);
        }

        private static PanelSettings CreateCapturePanelSettings(RenderTexture target, int sortingOrder)
        {
            var settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(1920, 1080);
            settings.match = 0.5f;
            settings.sortingOrder = sortingOrder;
            settings.targetTexture = target;
            settings.clearColor = true;
            settings.colorClearValue = new Color(0.13f, 0.14f, 0.16f, 1f);
            return settings;
        }

        private static ThemeStyleSheet _defaultTheme;
        private static bool _themeResolved;

        private static ThemeStyleSheet LoadDefaultTheme()
        {
            if (_themeResolved)
                return _defaultTheme!;
            _themeResolved = true;
            _defaultTheme = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>("Assets/Editor/UiCaptureDefaultTheme.tss");
            if (_defaultTheme == null)
                UnityEngine.Debug.LogWarning("[UiCapture] Assets/Editor/UiCaptureDefaultTheme.tss を読み込めなかった");
            return _defaultTheme!;
        }

        private abstract class CaptureJob
        {
            protected CaptureJob(string name, Vector2Int resolution, FontDefinition fontDefinition)
            {
                Name = name;
                Resolution = resolution;
                FontDefinition = fontDefinition;
            }

            public string Name { get; }
            public Vector2Int Resolution { get; }
            protected FontDefinition FontDefinition { get; }
            protected RenderTexture Target { get; private set; }
            protected PanelSettings Settings { get; private set; }
            protected virtual bool UseDefaultTheme => false;

            public void Setup()
            {
                Target = new RenderTexture(Resolution.x, Resolution.y, 24);
                Settings = CreateCapturePanelSettings(Target, 2000);
                if (UseDefaultTheme)
                    Settings.themeStyleSheet = LoadDefaultTheme();
                SetupPanel(Settings);
            }

            protected abstract void SetupPanel(PanelSettings settings);

            protected abstract VisualElement ScanRoot { get; }

            public int RunLayoutScan()
            {
                VisualElement root = ScanRoot;
                if (root == null)
                    return 0;

                IReadOnlyList<UiLayoutViolation> violations = UiLayoutScanner.Scan(root);
                if (violations.Count == 0)
                {
                    UnityEngine.Debug.Log(
                        $"[UiCapture] レイアウト検査 OK: target={Name} resolution={Resolution.x}x{Resolution.y}"
                    );
                    return 0;
                }

                UnityEngine.Debug.LogError(
                    $"[UiCapture] {UiLayoutScanner.FormatReport(Name, Resolution.x, Resolution.y, violations)}"
                );
                return violations.Count;
            }

            public CaptureResult Capture(string outputDir)
            {
                var texture = new Texture2D(Resolution.x, Resolution.y, TextureFormat.RGBA32, false);
                RenderTexture previous = RenderTexture.active;
                try
                {
                    RenderTexture.active = Target;
                    texture.ReadPixels(new Rect(0, 0, Resolution.x, Resolution.y), 0, 0);
                    texture.Apply();
                }
                finally
                {
                    RenderTexture.active = previous;
                }

                bool isUniform = IsUniformImage(texture);
                string directory = Path.Combine(outputDir, Name);
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, $"{Resolution.x}x{Resolution.y}.png");
                File.WriteAllBytes(path, texture.EncodeToPNG());
                UnityEngine.Object.Destroy(texture);
                UnityEngine.Debug.Log($"[UiCapture] 保存した: {path}");
                return new CaptureResult(path, isUniform);
            }

            private static bool IsUniformImage(Texture2D texture)
            {
                Color32[] pixels = texture.GetPixels32();
                if (pixels.Length == 0)
                    return true;
                Color32 first = pixels[0];
                for (int i = 1; i < pixels.Length; i++)
                {
                    Color32 pixel = pixels[i];
                    if (pixel.r != first.r || pixel.g != first.g || pixel.b != first.b || pixel.a != first.a)
                        return false;
                }
                return true;
            }

            public virtual void Teardown()
            {
                if (Settings != null)
                {
                    UnityEngine.Object.Destroy(Settings);
                    Settings = null;
                }
                if (Target != null)
                {
                    Target.Release();
                    UnityEngine.Object.Destroy(Target);
                    Target = null;
                }
            }
        }

        private sealed class LogViewerCaptureJob : CaptureJob
        {
            private GameObject _host;
            private LogBuffer _buffer;
            private LogLevelFilter _filter;
            private LogViewerModel _model;

            public LogViewerCaptureJob(Vector2Int resolution, FontDefinition fontDefinition)
                : base("LogViewer", resolution, fontDefinition) { }

            protected override VisualElement ScanRoot =>
                _host != null && _host.TryGetComponent<UIDocument>(out var doc) ? doc.rootVisualElement : null;

            protected override void SetupPanel(PanelSettings settings)
            {
                _buffer = new LogBuffer();
                _filter = new LogLevelFilter();
                _model = new LogViewerModel(_buffer, _filter);

                DateTimeOffset now = DateTimeOffset.Now;
                _buffer.Add(
                    new LogEntry(
                        now.AddSeconds(-95),
                        LogLevel.Information,
                        "App.Startup",
                        "アプリケーションを起動しました"
                    )
                );
                _buffer.Add(
                    new LogEntry(
                        now.AddSeconds(-90),
                        LogLevel.Debug,
                        "App.Startup",
                        "設定ファイルを読み込みました: settings.json"
                    )
                );
                _buffer.Add(
                    new LogEntry(
                        now.AddSeconds(-84),
                        LogLevel.Information,
                        "Example.Audio",
                        "BGM の再生を開始しました: title_theme"
                    )
                );
                _buffer.Add(
                    new LogEntry(
                        now.AddSeconds(-77),
                        LogLevel.Warning,
                        "Example.Network",
                        "サーバー応答が遅延しています: 842ms"
                    )
                );
                _buffer.Add(
                    new LogEntry(
                        now.AddSeconds(-70),
                        LogLevel.Information,
                        "UnityKits.Movement",
                        "キャラクターをスポーンしました: Player"
                    )
                );
                _buffer.Add(
                    new LogEntry(
                        now.AddSeconds(-63),
                        LogLevel.Trace,
                        "UnityKits.Movement",
                        "接地判定の詳細: slope=12.5, grounded=true"
                    )
                );
                _buffer.Add(
                    new LogEntry(
                        now.AddSeconds(-58),
                        LogLevel.Error,
                        "Example.Network",
                        "接続がタイムアウトしました。再試行します",
                        new InvalidOperationException("サンプルの例外です")
                    )
                );
                _buffer.Add(
                    new LogEntry(
                        now.AddSeconds(-51),
                        LogLevel.Information,
                        "UnityKits.SaveData",
                        "セーブデータを書き込みました: slot_03 (12,408 bytes)"
                    )
                );
                _buffer.Add(
                    new LogEntry(
                        now.AddSeconds(-44),
                        LogLevel.Warning,
                        "Example.Audio",
                        "サウンドプールが上限に近づいています: 118 / 128"
                    )
                );
                _buffer.Add(
                    new LogEntry(
                        now.AddSeconds(-37),
                        LogLevel.Information,
                        "App.Gameplay",
                        "ステージ 3 を開始しました。制限時間は 180 秒で、途中のチェックポイントは 2 箇所あります。長いメッセージの表示確認のために、この行は意図的に長くしています。折り返しと見切れの有無を確認してください。"
                    )
                );
                _buffer.Add(
                    new LogEntry(
                        now.AddSeconds(-30),
                        LogLevel.Debug,
                        "UnityKits.SaveData",
                        "暗号化キーのローテーションを確認しました"
                    )
                );
                _buffer.Add(
                    new LogEntry(
                        now.AddSeconds(-22),
                        LogLevel.Critical,
                        "App.Gameplay",
                        "致命的な状態を検出したため安全モードへ移行しました"
                    )
                );
                _buffer.Add(
                    new LogEntry(
                        now.AddSeconds(-15),
                        LogLevel.Information,
                        "Example.Network",
                        "再接続に成功しました: session=9f31"
                    )
                );
                _buffer.Add(
                    new LogEntry(now.AddSeconds(-8), LogLevel.Information, "App.Startup", "タイトル画面を表示しました")
                );

                _host = new GameObject("UiCapture.LogViewer");
                var view = _host.AddComponent<LogViewerView>();
                view.Initialize(
                    _model,
                    new LogViewerViewOptions { PanelSettings = settings, FontDefinition = FontDefinition }
                );
                view.Show();
            }

            public override void Teardown()
            {
                if (_host != null)
                {
                    UnityEngine.Object.Destroy(_host);
                    _host = null;
                }
                _model?.Dispose();
                _model = null;
                _filter = null;
                _buffer = null;
                base.Teardown();
            }
        }

        private sealed class DebugPanelCaptureJob : CaptureJob
        {
            private GameObject _host;
            private DebugPanelModel _model;
            private readonly List<IDisposable> _registrations = new List<IDisposable>();

            public DebugPanelCaptureJob(Vector2Int resolution, FontDefinition fontDefinition)
                : base("DebugPanel", resolution, fontDefinition) { }

            protected override VisualElement ScanRoot =>
                _host != null && _host.TryGetComponent<UIDocument>(out var doc) ? doc.rootVisualElement : null;

            protected override void SetupPanel(PanelSettings settings)
            {
                var registry = new DebugControlRegistry();
                var toggleValue = true;
                var sliderValue = 3.5;
                var selectValue = "通常";
                var inputValue = "初期値";
                _registrations.Add(registry.Register(new DebugButton("sample.reload", () => { })));
                _registrations.Add(
                    registry.Register(
                        new DebugToggle("sample.godmode", () => toggleValue, value => toggleValue = value)
                    )
                );
                _registrations.Add(
                    registry.Register(
                        new DebugSlider("sample.timescale", 0, 5, () => sliderValue, value => sliderValue = value)
                    )
                );
                _registrations.Add(
                    registry.Register(
                        new DebugSelect(
                            "sample.difficulty",
                            new[] { "簡単", "通常", "難しい" },
                            () => selectValue,
                            value => selectValue = value
                        )
                    )
                );
                _registrations.Add(
                    registry.Register(
                        new DebugInput("sample.playername", () => inputValue, value => inputValue = value)
                    )
                );

                var sections = new IDebugSection[]
                {
                    new CaptureSection("アプリ状態", new AppState()),
                    new CaptureSection("プレイヤー", new PlayerState()),
                };
                _model = new DebugPanelModel(sections, registry);
                _model.Refresh();

                _host = new GameObject("UiCapture.DebugPanel");
                var view = _host.AddComponent<DebugPanelView>();
                view.Initialize(
                    _model,
                    new DebugPanelViewOptions { PanelSettings = settings, FontDefinition = FontDefinition }
                );
                view.Show();
            }

            public override void Teardown()
            {
                if (_host != null)
                {
                    UnityEngine.Object.Destroy(_host);
                    _host = null;
                }
                _model = null;
                foreach (IDisposable registration in _registrations)
                    registration.Dispose();
                _registrations.Clear();
                base.Teardown();
            }

            private sealed class AppState
            {
                public string Version { get; set; } = "1.2.3";
                public int FrameRate { get; set; } = 60;
                public bool IsOnline { get; set; } = true;
                public string Note { get; set; } =
                    "デバッグパネルの表示確認用サンプルです。長い文字列が途中で見切れないかを確認します。";
            }

            private sealed class PlayerState
            {
                public string Name { get; set; } = "テストプレイヤー";
                public int Level { get; set; } = 12;
                public string Position { get; set; } = "(123.4, 0.0, -56.7)";
            }

            private sealed class CaptureSection : IDebugSection
            {
                private readonly object _state;

                public CaptureSection(string name, object state)
                {
                    Name = name;
                    _state = state;
                }

                public string Name { get; }

                public JsonElement CaptureSnapshot() => JsonSerializer.SerializeToElement(_state);
            }
        }

        private sealed class UiShowcaseCaptureJob : CaptureJob
        {
            private GameObject _host;
            private PanelRenderer _panelRenderer;
            private VisualElement _root;
            private IDisposable _reloadBinding;
            private UnityKits.UI.UiInputBlocker _inputBlocker;

            public UiShowcaseCaptureJob(Vector2Int resolution, FontDefinition fontDefinition)
                : base("UiShowcase", resolution, fontDefinition) { }

            protected override bool UseDefaultTheme => true;

            protected override VisualElement ScanRoot => _root;

            protected override void SetupPanel(PanelSettings settings)
            {
                _host = new GameObject("UiCapture.UiShowcase");
                _panelRenderer = _host.AddComponent<PanelRenderer>();
                _panelRenderer.panelSettings = settings;
                _reloadBinding = UnityKits.UI.UiPanelLifecycle.BindReload(_panelRenderer, BuildShowcase);
            }

            private void BuildShowcase(VisualElement root)
            {
                _inputBlocker?.Dispose();
                _inputBlocker = null;
                _root = root;
                root.Clear();
                root.style.flexGrow = 1;
                root.style.paddingLeft = 24;
                root.style.paddingRight = 24;
                root.style.paddingTop = 24;
                root.style.paddingBottom = 24;

                var title = new Label("UnityKits.UI 0.5.0 サンプル");
                title.style.fontSize = 28;
                title.style.marginBottom = 16;
                root.Add(title);

                var controls = new VisualElement();
                controls.style.flexDirection = FlexDirection.Column;
                controls.AddManipulator(new UnityKits.UI.FocusScopeManipulator(wrapAround: true));
                root.Add(controls);
                _inputBlocker = new UnityKits.UI.UiInputBlocker(controls);

                controls.Add(new Button(() => { }) { text = "ボタン" });
                controls.Add(new Toggle("トグル") { value = true });
                var slider = new Slider("スライダー", 0, 100) { value = 40 };
                controls.Add(slider);
                controls.Add(new TextField("テキスト入力") { value = "あいうえお" });
                var dropdown = new DropdownField("選択肢", new List<string> { "選択肢 1", "選択肢 2", "選択肢 3" }, 0);
                controls.Add(dropdown);
                var radio = new RadioButtonGroup("ラジオ", new List<string> { "案 A", "案 B", "案 C" });
                radio.value = 1;
                controls.Add(radio);
                var toggleGroup = new ToggleButtonGroup("切替グループ");
                toggleGroup.Add(new Button { text = "タブ 1" });
                toggleGroup.Add(new Button { text = "タブ 2" });
                toggleGroup.Add(new Button { text = "タブ 3" });
                var groupState = new ToggleButtonGroupState(0UL, 3);
                groupState[1] = true;
                toggleGroup.value = groupState;
                controls.Add(toggleGroup);
                foreach (VisualElement child in controls.Children())
                    child.style.marginBottom = 12;

                var scroll = new ScrollView(ScrollViewMode.Vertical);
                scroll.style.marginTop = 20;
                scroll.style.flexGrow = 1;
                for (int i = 1; i <= 24; i++)
                {
                    var row = new Label(
                        $"行 {i}: スクロールビューの行です。画面サイズを変えても行が重ならないかを確認します。"
                    );
                    row.style.marginBottom = 6;
                    scroll.Add(row);
                }
                root.Add(scroll);

                foreach (VisualElement element in root.Query<VisualElement>().Build())
                {
                    if (element is TextElement textElement)
                        textElement.style.unityFontDefinition = FontDefinition;
                }
            }

            public override void Teardown()
            {
                _reloadBinding?.Dispose();
                _reloadBinding = null;
                _inputBlocker?.Dispose();
                _inputBlocker = null;
                if (_host != null)
                {
                    UnityEngine.Object.Destroy(_host);
                    _host = null;
                }
                _panelRenderer = null;
                _root = null;
                base.Teardown();
            }
        }
    }
}
