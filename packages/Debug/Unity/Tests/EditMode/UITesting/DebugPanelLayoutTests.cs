using NUnit.Framework;
using UnityEngine;
using UnityKits.Debug.Signals;
using UnityKits.UI.Testing;

namespace UnityKits.Debug.UI.Tests
{
    public sealed class DebugPanelLayoutTests
    {
        [Test]
        public void BuildInto_HasZeroLayoutViolationsAcrossStandardResolutions()
        {
            var toggleValue = true;
            var sliderValue = 3.5;
            var selectValue = "通常";
            var inputValue = "初期値";

            using var host = SignalHost.Create().Build();
            using var reg = host.Scope()
                .AddButton("sample.reload", static () => { })
                .AddToggle("sample.godmode", () => toggleValue, v => toggleValue = v)
                .AddSlider("sample.timescale", 0, 5, () => sliderValue, v => sliderValue = v)
                .AddSelect(
                    "sample.difficulty",
                    new[] { "簡単", "通常", "難しい" },
                    () => selectValue,
                    v => selectValue = v
                )
                .AddInput("sample.playername", () => inputValue, v => inputValue = v)
                .AddSection("アプリ状態", () =>
                    new SampleState
                    {
                        Message =
                            "デバッグパネルの表示確認用サンプルです。長い文字列が途中で見切れないかを確認します。",
                    }
                )
                .AddSection("プレイヤー", () => new SampleState { Message = "テストプレイヤー" })
                .Build();

            var model = new DebugPanelModel(host);
            model.Refresh();

            foreach (Vector2Int resolution in UiLayoutTestHarness.StandardResolutions)
            {
                using var harness = new UiLayoutTestHarness(resolution);
                using var tree = DebugPanelVisualTree.BuildInto(
                    harness.Root,
                    model,
                    static () => { },
                    UiLayoutTestHarness.TryGetOsFontDefinition()
                );
                tree.SetVisible(true);

                var violations = harness.Scan();
                Assert.That(
                    violations,
                    Is.Empty,
                    UiLayoutScanner.FormatReport("DebugPanel", resolution.x, resolution.y, violations)
                );
            }
        }

        private sealed class SampleState
        {
            public string Message { get; set; } = string.Empty;
        }
    }
}
