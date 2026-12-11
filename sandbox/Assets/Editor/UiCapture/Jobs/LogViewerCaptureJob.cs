using System;
using Microsoft.Extensions.Logging;
using UnityEngine;
using UnityEngine.UIElements;
using UnityKits.Logging;
using UnityKits.Logging.UI;

namespace UnityKits.Sandbox.Editor.UiCapture
{
    internal sealed class LogViewerCaptureJob : UiCaptureJob
    {
        private GameObject _host;
        private LogBuffer _buffer;
        private LogLevelFilter _filter;
        private LogViewerModel _model;

        public LogViewerCaptureJob(Vector2Int resolution, FontDefinition fontDefinition)
            : base(UiCaptureOptions.TargetLogViewer, resolution, fontDefinition) { }

        protected override VisualElement ScanRoot =>
            _host != null && _host.TryGetComponent<UIDocument>(out var doc) ? doc.rootVisualElement : null;

        protected override void SetupPanel(PanelSettings settings)
        {
            _buffer = new LogBuffer();
            _filter = new LogLevelFilter();
            _model = new LogViewerModel(_buffer, _filter);

            DateTimeOffset now = DateTimeOffset.Now;
            _buffer.Add(
                new LogEntry(now.AddSeconds(-95), LogLevel.Information, "App.Startup", "アプリケーションを起動しました")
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
}
