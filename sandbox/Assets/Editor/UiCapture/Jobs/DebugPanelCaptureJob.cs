using System;
using System.Collections.Generic;
using System.Text.Json;
using UnityEngine;
using UnityEngine.UIElements;
using DebugPanelModel = UnityKits.Debug.UI.DebugPanelModel;
using DebugPanelView = UnityKits.Debug.UI.DebugPanelView;
using DebugPanelViewOptions = UnityKits.Debug.UI.DebugPanelViewOptions;
using ISignalSection = UnityKits.Debug.Signals.ISignalSection;
using SignalHost = UnityKits.Debug.Signals.SignalHost;
using SignalNode = UnityKits.Debug.Signals.SignalNode;

namespace UnityKits.Sandbox.Editor.UiCapture
{
    internal sealed class DebugPanelCaptureJob : UiCaptureJob
    {
        private const double SliderMinValue = 0;
        private const double SliderMaxValue = 5;
        private const double DefaultSliderValue = 3.5;

        private GameObject _host;
        private SignalHost _signalHost;
        private DebugPanelModel _model;
        private readonly List<IDisposable> _registrations = new List<IDisposable>();

        public DebugPanelCaptureJob(Vector2Int resolution, FontDefinition fontDefinition)
            : base(UiCaptureOptions.TargetDebugPanel, resolution, fontDefinition) { }

        protected override VisualElement ScanRoot =>
            _host != null && _host.TryGetComponent<UIDocument>(out var doc) ? doc.rootVisualElement : null;

        protected override void SetupPanel(PanelSettings settings)
        {
            _signalHost = SignalHost.Create().WithImmediateExecution().Build();
            var toggleValue = true;
            var sliderValue = DefaultSliderValue;
            var selectValue = "通常";
            var inputValue = "初期値";
            _registrations.Add(_signalHost.RegisterNode(SignalNode.Button("sample.reload", () => { })));
            _registrations.Add(
                _signalHost.RegisterNode(
                    SignalNode.Toggle("sample.godmode", () => toggleValue, value => toggleValue = value)
                )
            );
            _registrations.Add(
                _signalHost.RegisterNode(
                    SignalNode.Slider(
                        "sample.timescale",
                        SliderMinValue,
                        SliderMaxValue,
                        () => sliderValue,
                        value => sliderValue = value
                    )
                )
            );
            _registrations.Add(
                _signalHost.RegisterNode(
                    SignalNode.Select(
                        "sample.difficulty",
                        new[] { "簡単", "通常", "難しい" },
                        () => selectValue,
                        value => selectValue = value
                    )
                )
            );
            _registrations.Add(
                _signalHost.RegisterNode(
                    SignalNode.Input("sample.playername", () => inputValue, value => inputValue = value)
                )
            );

            _registrations.Add(_signalHost.RegisterSection(new CaptureSection("アプリ状態", new AppState())));
            _registrations.Add(_signalHost.RegisterSection(new CaptureSection("プレイヤー", new PlayerState())));

            _model = new DebugPanelModel(_signalHost);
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
            _signalHost?.Dispose();
            _signalHost = null;
            base.Teardown();
        }

        private sealed class AppState
        {
            private const int SampleFrameRate = 60;

            public string Version { get; set; } = "1.2.3";
            public int FrameRate { get; set; } = SampleFrameRate;
            public bool IsOnline { get; set; } = true;
            public string Note { get; set; } =
                "デバッグパネルの表示確認用サンプルです。長い文字列が途中で見切れないかを確認します。";
        }

        private sealed class PlayerState
        {
            private const int SamplePlayerLevel = 12;

            public string Name { get; set; } = "テストプレイヤー";
            public int Level { get; set; } = SamplePlayerLevel;
            public string Position { get; set; } = "(123.4, 0.0, -56.7)";
        }

        private sealed class CaptureSection : ISignalSection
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
}
