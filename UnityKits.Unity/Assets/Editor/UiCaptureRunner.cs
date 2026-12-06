using System;
using System.Collections.Generic;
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
    [InitializeOnLoad]
    public static class UiCaptureRunner
    {
        private const string SessionActiveKey = "UnityKits.UiCapture.Active";
        private const string SessionDoneKey = "UnityKits.UiCapture.Done";
        private const string SessionOutputDirKey = "UnityKits.UiCapture.OutputDir";
        private const string SessionFailuresKey = "UnityKits.UiCapture.Failures";

        private const int FramesToWaitBeforeCapture = 6;

        private static readonly Vector2Int[] Resolutions = { new Vector2Int(1920, 1080), new Vector2Int(1280, 720), new Vector2Int(1080, 1920), new Vector2Int(2560, 1080) };

        private static readonly List<CaptureJob> Jobs = new List<CaptureJob>();
        private static int _jobIndex = -1;
        private static int _waitUntilFrame;
        private static bool _jobsBuilt;

        static UiCaptureRunner()
        {
            EditorApplication.update += Update;
        }

        public static void Run()
        {
            string outputDir = DefaultOutputDir();
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] == "-uiCaptureDir")
                    outputDir = args[i + 1];
            }

            SessionState.SetBool(SessionActiveKey, true);
            SessionState.SetBool(SessionDoneKey, false);
            SessionState.SetString(SessionOutputDirKey, outputDir);
            SessionState.SetInt(SessionFailuresKey, 0);
            UnityEngine.Debug.Log($"[UiCapture] キャプチャを開始する: outputDir={outputDir}");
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
                BuildJobs();
                _jobsBuilt = true;
                _jobIndex = -1;
                AdvanceJob();
                return;
            }

            if (_jobIndex < 0 || _jobIndex >= Jobs.Count)
                return;

            if (UnityEngine.Time.frameCount < _waitUntilFrame)
                return;

            CaptureJob job = Jobs[_jobIndex];
            try
            {
                int violations = job.RunLayoutScan();
                if (violations > 0)
                    SessionState.SetInt(SessionFailuresKey, SessionState.GetInt(SessionFailuresKey, 0) + violations);

                job.Capture(SessionState.GetString(SessionOutputDirKey, DefaultOutputDir()));
            }
            catch (Exception exception)
            {
                SessionState.SetInt(SessionFailuresKey, SessionState.GetInt(SessionFailuresKey, 0) + 1);
                UnityEngine.Debug.LogError($"[UiCapture] キャプチャに失敗した: target={job.Name} resolution={job.Resolution.x}x{job.Resolution.y}\n{exception}");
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
            try
            {
                job.Setup();
            }
            catch (Exception exception)
            {
                SessionState.SetInt(SessionFailuresKey, SessionState.GetInt(SessionFailuresKey, 0) + 1);
                UnityEngine.Debug.LogError($"[UiCapture] セットアップに失敗した: target={job.Name} resolution={job.Resolution.x}x{job.Resolution.y}\n{exception}");
                AdvanceJob();
                return;
            }

            _waitUntilFrame = UnityEngine.Time.frameCount + FramesToWaitBeforeCapture;
        }

        private static void BuildJobs()
        {
            FontDefinition fontDefinition = CreateJapaneseFontDefinition();
            Jobs.Clear();
            foreach (Vector2Int resolution in Resolutions)
            {
                Jobs.Add(new LogViewerCaptureJob(resolution, fontDefinition));
                Jobs.Add(new DebugPanelCaptureJob(resolution, fontDefinition));
                Jobs.Add(new UiShowcaseCaptureJob(resolution, fontDefinition));
            }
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
                    UnityEngine.Debug.Log($"[UiCapture] レイアウト検査 OK: target={Name} resolution={Resolution.x}x{Resolution.y}");
                    return 0;
                }

                UnityEngine.Debug.LogError($"[UiCapture] {UiLayoutScanner.FormatReport(Name, Resolution.x, Resolution.y, violations)}");
                return violations.Count;
            }

            public void Capture(string outputDir)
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

                string directory = Path.Combine(outputDir, Name);
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, $"{Resolution.x}x{Resolution.y}.png");
                File.WriteAllBytes(path, texture.EncodeToPNG());
                UnityEngine.Object.Destroy(texture);
                UnityEngine.Debug.Log($"[UiCapture] 保存した: {path}");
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

            protected override VisualElement ScanRoot => _host != null ? _host.GetComponent<UIDocument>()?.rootVisualElement : null;

            protected override void SetupPanel(PanelSettings settings)
            {
                _buffer = new LogBuffer();
                _filter = new LogLevelFilter();
                _model = new LogViewerModel(_buffer, _filter);

                DateTimeOffset now = DateTimeOffset.Now;
                _buffer.Add(new LogEntry(now.AddSeconds(-95), LogLevel.Information, "App.Startup", "アプリケーションを起動しました"));
                _buffer.Add(new LogEntry(now.AddSeconds(-90), LogLevel.Debug, "App.Startup", "設定ファイルを読み込みました: settings.json"));
                _buffer.Add(new LogEntry(now.AddSeconds(-84), LogLevel.Information, "Example.Audio", "BGM の再生を開始しました: title_theme"));
                _buffer.Add(new LogEntry(now.AddSeconds(-77), LogLevel.Warning, "Example.Network", "サーバー応答が遅延しています: 842ms"));
                _buffer.Add(new LogEntry(now.AddSeconds(-70), LogLevel.Information, "UnityKits.Movement", "キャラクターをスポーンしました: Player"));
                _buffer.Add(new LogEntry(now.AddSeconds(-63), LogLevel.Trace, "UnityKits.Movement", "接地判定の詳細: slope=12.5, grounded=true"));
                _buffer.Add(new LogEntry(now.AddSeconds(-58), LogLevel.Error, "Example.Network", "接続がタイムアウトしました。再試行します", new InvalidOperationException("サンプルの例外です")));
                _buffer.Add(new LogEntry(now.AddSeconds(-51), LogLevel.Information, "UnityKits.SaveData", "セーブデータを書き込みました: slot_03 (12,408 bytes)"));
                _buffer.Add(new LogEntry(now.AddSeconds(-44), LogLevel.Warning, "Example.Audio", "サウンドプールが上限に近づいています: 118 / 128"));
                _buffer.Add(new LogEntry(now.AddSeconds(-37), LogLevel.Information, "App.Gameplay", "ステージ 3 を開始しました。制限時間は 180 秒で、途中のチェックポイントは 2 箇所あります。長いメッセージの表示確認のために、この行は意図的に長くしています。折り返しと見切れの有無を確認してください。"));
                _buffer.Add(new LogEntry(now.AddSeconds(-30), LogLevel.Debug, "UnityKits.SaveData", "暗号化キーのローテーションを確認しました"));
                _buffer.Add(new LogEntry(now.AddSeconds(-22), LogLevel.Critical, "App.Gameplay", "致命的な状態を検出したため安全モードへ移行しました"));
                _buffer.Add(new LogEntry(now.AddSeconds(-15), LogLevel.Information, "Example.Network", "再接続に成功しました: session=9f31"));
                _buffer.Add(new LogEntry(now.AddSeconds(-8), LogLevel.Information, "App.Startup", "タイトル画面を表示しました"));

                _host = new GameObject("UiCapture.LogViewer");
                var view = _host.AddComponent<LogViewerView>();
                view.Initialize(_model, new LogViewerViewOptions { PanelSettings = settings, FontDefinition = FontDefinition });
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
                _filter?.Dispose();
                _filter = null;
                _buffer?.Dispose();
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

            protected override VisualElement ScanRoot => _host != null ? _host.GetComponent<UIDocument>()?.rootVisualElement : null;

            protected override void SetupPanel(PanelSettings settings)
            {
                var registry = new DebugControlRegistry();
                var toggleValue = true;
                var sliderValue = 3.5;
                var selectValue = "通常";
                var inputValue = "初期値";
                _registrations.Add(registry.Register(new DebugButton("sample.reload", () => { })));
                _registrations.Add(registry.Register(new DebugToggle("sample.godmode", () => toggleValue, value => toggleValue = value)));
                _registrations.Add(registry.Register(new DebugSlider("sample.timescale", 0, 5, () => sliderValue, value => sliderValue = value)));
                _registrations.Add(registry.Register(new DebugSelect("sample.difficulty", new[] { "簡単", "通常", "難しい" }, () => selectValue, value => selectValue = value)));
                _registrations.Add(registry.Register(new DebugInput("sample.playername", () => inputValue, value => inputValue = value)));

                var sections = new IDebugSection[] { new CaptureSection("アプリ状態", new AppState()), new CaptureSection("プレイヤー", new PlayerState()) };
                _model = new DebugPanelModel(sections, registry);
                _model.Refresh();

                _host = new GameObject("UiCapture.DebugPanel");
                var view = _host.AddComponent<DebugPanelView>();
                view.Initialize(_model, new DebugPanelViewOptions { PanelSettings = settings, FontDefinition = FontDefinition });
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
                public string Note { get; set; } = "デバッグパネルの表示確認用サンプルです。長い文字列が途中で見切れないかを確認します。";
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
            private UIDocument _document;
            private UnityKits.UI.UiGroup _group;

            public UiShowcaseCaptureJob(Vector2Int resolution, FontDefinition fontDefinition)
                : base("UiShowcase", resolution, fontDefinition) { }

            protected override bool UseDefaultTheme => true;

            protected override VisualElement ScanRoot => _document != null ? _document.rootVisualElement : null;

            protected override void SetupPanel(PanelSettings settings)
            {
                _host = new GameObject("UiCapture.UiShowcase");
                _document = _host.AddComponent<UIDocument>();
                _document.panelSettings = settings;

                VisualElement root = _document.rootVisualElement;
                root.style.flexGrow = 1;
                root.style.paddingLeft = 24;
                root.style.paddingRight = 24;
                root.style.paddingTop = 24;
                root.style.paddingBottom = 24;

                var title = new Label("UnityKits.UI サンプル");
                title.style.fontSize = 28;
                title.style.marginBottom = 16;
                root.Add(title);

                var controls = new VisualElement();
                controls.style.flexDirection = FlexDirection.Column;
                root.Add(controls);
                _group = new UnityKits.UI.UiGroup(controls);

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
                foreach (VisualElement child in controls.Children())
                    child.style.marginBottom = 12;

                var scroll = new ScrollView(ScrollViewMode.Vertical);
                scroll.style.marginTop = 20;
                scroll.style.flexGrow = 1;
                for (int i = 1; i <= 24; i++)
                {
                    var row = new Label($"行 {i}: スクロールビューの行です。画面サイズを変えても行が重ならないかを確認します。");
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
                _group?.Dispose();
                _group = null;
                if (_host != null)
                {
                    UnityEngine.Object.Destroy(_host);
                    _host = null;
                }
                _document = null;
                base.Teardown();
            }
        }
    }
}
