using System.Text.Json;
using NUnit.Framework;
using UnityEngine;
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

            var registry = new DebugControlRegistry();
            using var buttonReg = registry.Register(new DebugButton("sample.reload", static () => { }));
            using var toggleReg = registry.Register(
                new DebugToggle("sample.godmode", () => toggleValue, v => toggleValue = v)
            );
            using var sliderReg = registry.Register(
                new DebugSlider("sample.timescale", 0, 5, () => sliderValue, v => sliderValue = v)
            );
            using var selectReg = registry.Register(
                new DebugSelect(
                    "sample.difficulty",
                    new[] { "簡単", "通常", "難しい" },
                    () => selectValue,
                    v => selectValue = v
                )
            );
            using var inputReg = registry.Register(
                new DebugInput("sample.playername", () => inputValue, v => inputValue = v)
            );

            var model = new DebugPanelModel(
                new IDebugSection[]
                {
                    new StubSection(
                        "アプリ状態",
                        new SampleState
                        {
                            Message =
                                "デバッグパネルの表示確認用サンプルです。長い文字列が途中で見切れないかを確認します。",
                        }
                    ),
                    new StubSection("プレイヤー", new SampleState { Message = "テストプレイヤー" }),
                },
                registry
            );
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

        private sealed class StubSection : IDebugSection
        {
            private readonly object _state;

            public StubSection(string name, object state)
            {
                Name = name;
                _state = state;
            }

            public string Name { get; }

            public JsonElement CaptureSnapshot() => JsonSerializer.SerializeToElement(_state);
        }
    }
}
