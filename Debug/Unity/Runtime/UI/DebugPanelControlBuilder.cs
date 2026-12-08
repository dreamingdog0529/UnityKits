using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using UnityEngine.UIElements;

namespace UnityKits.Debug.UI
{
    internal sealed class DebugPanelControlBuilder
    {
        private const string HiddenClassName = "unitykits-debug-panel__hidden";

        private readonly DebugPanelUiFactory _uiFactory;
        private readonly DebugPanelModel _model;
        private readonly VisualElement _controlList;
        private readonly Action<DebugControlResult, bool> _applyResult;

        public DebugPanelControlBuilder(
            DebugPanelUiFactory uiFactory,
            DebugPanelModel model,
            VisualElement controlList,
            Action<DebugControlResult, bool> applyResult
        )
        {
            _uiFactory = uiFactory;
            _model = model;
            _controlList = controlList;
            _applyResult = applyResult;
        }

        public int DisplayedCount => _controlList.childCount;

        public void Render(IReadOnlyList<DebugControlSnapshot> controls)
        {
            _controlList.Clear();

            for (var i = 0; i < controls.Count; i++)
            {
                BuildControlRow(controls[i]);
            }
        }

        private void BuildControlRow(DebugControlSnapshot snapshot)
        {
            switch (snapshot.Kind)
            {
                case DebugControlKind.Button when snapshot.CanInvoke:
                    BuildButtonRow(snapshot);
                    break;
                case DebugControlKind.Toggle when snapshot.CanSetValue:
                    BuildToggleRow(snapshot);
                    break;
                case DebugControlKind.Slider when snapshot.CanSetValue && snapshot.Range is { } range:
                    BuildSliderRow(snapshot, range);
                    break;
                case DebugControlKind.Select when snapshot.CanSetValue && snapshot.Options is { Count: > 0 } options:
                    BuildSelectRow(snapshot, options);
                    break;
                case DebugControlKind.Input when snapshot.CanSetValue:
                    BuildInputRow(snapshot);
                    break;
                default:
                    BuildCustomRow(snapshot);
                    break;
            }
        }

        private VisualElement InstantiateRow(VisualTreeAsset template, DebugControlSnapshot snapshot)
        {
            var row = DebugPanelUiFactory.CloneInto(template, _controlList);
            row.name = "Control_" + snapshot.Id;
            var nameLabel = row.Q<Label>("Name")
                ?? throw new InvalidOperationException($"Missing required Label 'Name' in '{template.name}'.");
            nameLabel.text = snapshot.Label;
            return row;
        }

        private void BuildButtonRow(DebugControlSnapshot snapshot)
        {
            var row = InstantiateRow(_uiFactory.ButtonRowTemplate, snapshot);
            var button = row.Q<Button>("Button_実行")
                ?? throw new InvalidOperationException("Missing required Button 'Button_実行' in button row template.");
            button.clicked += () => _applyResult(_model.Invoke(snapshot.Id), true);
            button.SetEnabled(snapshot.IsInteractable);
        }

        private void BuildToggleRow(DebugControlSnapshot snapshot)
        {
            var row = InstantiateRow(_uiFactory.ToggleRowTemplate, snapshot);
            var toggle = row.Q<Toggle>("Toggle")
                ?? throw new InvalidOperationException("Missing required Toggle 'Toggle' in toggle row template.");
            toggle.SetValueWithoutNotify(snapshot.Value is { ValueKind: JsonValueKind.True });
            toggle.SetEnabled(snapshot.IsInteractable);
            toggle.RegisterValueChangedCallback(evt =>
                _applyResult(_model.SetValue(snapshot.Id, JsonSerializer.SerializeToElement(evt.newValue)), true)
            );
        }

        private void BuildSliderRow(DebugControlSnapshot snapshot, DebugRange range)
        {
            var row = InstantiateRow(_uiFactory.SliderRowTemplate, snapshot);
            var slider = row.Q<Slider>("Slider")
                ?? throw new InvalidOperationException("Missing required Slider 'Slider' in slider row template.");
            var valueLabel = row.Q<Label>("Value")
                ?? throw new InvalidOperationException("Missing required Label 'Value' in slider row template.");

            slider.lowValue = (float)range.Min;
            slider.highValue = (float)range.Max;
            slider.SetValueWithoutNotify((float)CurrentNumber(snapshot, range.Min));
            slider.SetEnabled(snapshot.IsInteractable);
            valueLabel.text = DebugPanelFormatter.FormatControlValue(snapshot.Value);

            // ドラッグ中に行を作り直すと操作が途切れるため、スライダーだけは再描画せず値ラベルだけを追従させる
            slider.RegisterValueChangedCallback(evt =>
            {
                var result = _model.SetValue(snapshot.Id, JsonSerializer.SerializeToElement((double)evt.newValue));
                _applyResult(result, false);
                if (result.IsSuccess)
                {
                    var displayed = SnapToRange(evt.newValue, range);
                    valueLabel.text = displayed.ToString("0.##", CultureInfo.InvariantCulture);
                }
            });
        }

        private void BuildSelectRow(DebugControlSnapshot snapshot, IReadOnlyList<string> options)
        {
            var row = InstantiateRow(_uiFactory.SelectRowTemplate, snapshot);
            var button = row.Q<Button>("SelectButton")
                ?? throw new InvalidOperationException(
                    "Missing required Button 'SelectButton' in select row template."
                );
            var current = DebugPanelFormatter.FormatControlValue(snapshot.Value);
            button.name = "Button_" + current;
            button.text = current;
            button.clicked += () =>
            {
                var index = -1;
                for (var i = 0; i < options.Count; i++)
                {
                    if (string.Equals(options[i], current, StringComparison.Ordinal))
                    {
                        index = i;
                        break;
                    }
                }

                var next = options[(index + 1) % options.Count];
                _applyResult(_model.SetValue(snapshot.Id, JsonSerializer.SerializeToElement(next)), true);
            };
            button.SetEnabled(snapshot.IsInteractable);
        }

        private void BuildInputRow(DebugControlSnapshot snapshot)
        {
            var row = InstantiateRow(_uiFactory.InputRowTemplate, snapshot);
            var input = row.Q<TextField>("Input")
                ?? throw new InvalidOperationException("Missing required TextField 'Input' in input row template.");
            input.SetValueWithoutNotify(DebugPanelFormatter.FormatControlValue(snapshot.Value));
            input.SetEnabled(snapshot.IsInteractable);
            input.RegisterValueChangedCallback(evt =>
                _applyResult(_model.SetValue(snapshot.Id, JsonSerializer.SerializeToElement(evt.newValue)), true)
            );
        }

        private void BuildCustomRow(DebugControlSnapshot snapshot)
        {
            var row = InstantiateRow(_uiFactory.CustomRowTemplate, snapshot);
            var input = row.Q<TextField>("Input")
                ?? throw new InvalidOperationException("Missing required TextField 'Input' in custom row template.");
            var valueLabel = row.Q<Label>("Value")
                ?? throw new InvalidOperationException("Missing required Label 'Value' in custom row template.");
            var button = row.Q<Button>("Button_実行")
                ?? throw new InvalidOperationException("Missing required Button 'Button_実行' in custom row template.");

            if (snapshot.CanSetValue)
            {
                input.SetValueWithoutNotify(DebugPanelFormatter.FormatRawJson(snapshot.Value));
                input.SetEnabled(snapshot.IsInteractable);
                input.RegisterValueChangedCallback(evt => ApplyCustomJson(snapshot.Id, evt.newValue));
                valueLabel.AddToClassList(HiddenClassName);
            }
            else if (snapshot.Value is not null)
            {
                input.AddToClassList(HiddenClassName);
                valueLabel.text = DebugPanelFormatter.FormatControlValue(snapshot.Value);
            }
            else
            {
                input.AddToClassList(HiddenClassName);
                valueLabel.AddToClassList(HiddenClassName);
            }

            if (snapshot.CanInvoke)
            {
                button.clicked += () => _applyResult(_model.Invoke(snapshot.Id), true);
                button.SetEnabled(snapshot.IsInteractable);
            }
            else
            {
                button.AddToClassList(HiddenClassName);
            }
        }

        private void ApplyCustomJson(string id, string rawJson)
        {
            JsonElement parsed;
            try
            {
                using var document = JsonDocument.Parse(rawJson);
                parsed = document.RootElement.Clone();
            }
            catch (JsonException exception)
            {
                _applyResult(DebugControlResult.Fail(DebugControlError.InvalidValue, exception.Message), false);
                return;
            }

            _applyResult(_model.SetValue(id, parsed), true);
        }

        private static double CurrentNumber(DebugControlSnapshot snapshot, double fallback)
        {
            return snapshot.Value is { ValueKind: JsonValueKind.Number } value && value.TryGetDouble(out var number)
                ? number
                : fallback;
        }

        private static double SnapToRange(double value, DebugRange range)
        {
            if (range.Step is > 0d)
            {
                var step = range.Step.Value;
                var rawSteps = (value - range.Min) / step;
                if (!double.IsNaN(rawSteps) && !double.IsInfinity(rawSteps))
                {
                    var steps = Math.Round(rawSteps, MidpointRounding.AwayFromZero);
                    var snapped = range.Min + steps * step;
                    if (!double.IsNaN(snapped) && !double.IsInfinity(snapped))
                        value = snapped;
                }
            }

            if (value < range.Min)
                return range.Min;
            if (value > range.Max)
                return range.Max;

            return value;
        }
    }
}
