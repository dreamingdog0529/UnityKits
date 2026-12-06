using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityKits.Debug.UI
{
    internal sealed class DebugPanelControlBuilder
    {
        private readonly DebugPanelUiFactory _uiFactory;
        private readonly DebugPanelModel _model;
        private readonly VisualElement _controlList;
        private readonly Action<DebugControlResult, bool> _applyResult;

        public DebugPanelControlBuilder(DebugPanelUiFactory uiFactory, DebugPanelModel model, VisualElement controlList, Action<DebugControlResult, bool> applyResult)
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
            var row = new VisualElement { name = "Control_" + snapshot.Id };
            row.AddToClassList("unitykits-debug-panel__control-row");
            row.style.flexDirection = FlexDirection.Row;
            row.style.alignItems = Align.Center;
            row.style.minHeight = DebugPanelUiFactory.ControlRowPreferredHeight;
            row.style.marginBottom = 8f;
            _controlList.Add(row);

            var nameLabel = _uiFactory.CreateLabel("Name", snapshot.Label, DebugPanelUiFactory.BodyFontSize, FontStyle.Normal, TextAnchor.MiddleLeft);
            nameLabel.style.flexGrow = 1f;
            nameLabel.style.marginRight = DebugPanelUiFactory.ControlRowSpacing;
            row.Add(nameLabel);

            switch (snapshot.Kind)
            {
                case DebugControlKind.Button when snapshot.CanInvoke:
                    BuildButton(row, snapshot);
                    break;
                case DebugControlKind.Toggle when snapshot.CanSetValue:
                    BuildToggle(row, snapshot);
                    break;
                case DebugControlKind.Slider when snapshot.CanSetValue && snapshot.Range is { } range:
                    BuildSlider(row, snapshot, range);
                    break;
                case DebugControlKind.Select when snapshot.CanSetValue && snapshot.Options is { Count: > 0 } options:
                    BuildSelect(row, snapshot, options);
                    break;
                case DebugControlKind.Input when snapshot.CanSetValue:
                    BuildInput(row, snapshot);
                    break;
                default:
                    BuildCustom(row, snapshot);
                    break;
            }
        }

        private void BuildButton(VisualElement parent, DebugControlSnapshot snapshot)
        {
            var button = _uiFactory.CreateButton("実行", () => _applyResult(_model.Invoke(snapshot.Id), true));
            button.SetEnabled(snapshot.IsInteractable);
            parent.Add(button);
        }

        private void BuildToggle(VisualElement parent, DebugControlSnapshot snapshot)
        {
            var toggle = new Toggle { name = "Toggle" };
            toggle.AddToClassList("unitykits-debug-panel__toggle");
            toggle.style.width = DebugPanelUiFactory.TogglePreferredWidth;
            toggle.style.height = DebugPanelUiFactory.WidgetPreferredHeight;
            toggle.SetValueWithoutNotify(snapshot.Value is { ValueKind: JsonValueKind.True });
            toggle.SetEnabled(snapshot.IsInteractable);
            toggle.RegisterValueChangedCallback(evt => _applyResult(_model.SetValue(snapshot.Id, JsonSerializer.SerializeToElement(evt.newValue)), true));
            parent.Add(toggle);
        }

        private void BuildSlider(VisualElement parent, DebugControlSnapshot snapshot, DebugRange range)
        {
            var slider = new Slider((float)range.Min, (float)range.Max) { name = "Slider" };
            slider.AddToClassList("unitykits-debug-panel__slider");
            slider.style.flexGrow = 1f;
            slider.style.height = DebugPanelUiFactory.WidgetPreferredHeight;
            slider.style.marginRight = DebugPanelUiFactory.ControlRowSpacing;
            slider.SetValueWithoutNotify((float)CurrentNumber(snapshot, range.Min));
            slider.SetEnabled(snapshot.IsInteractable);
            parent.Add(slider);

            var valueLabel = _uiFactory.CreateLabel("Value", DebugPanelFormatter.FormatControlValue(snapshot.Value), DebugPanelUiFactory.BodyFontSize, FontStyle.Normal, TextAnchor.MiddleCenter);
            valueLabel.style.width = DebugPanelUiFactory.SliderValuePreferredWidth;
            parent.Add(valueLabel);

            // ドラッグ中に行を作り直すと操作が途切れるため、スライダーだけは再描画せず値ラベルだけを追従させる
            slider.RegisterValueChangedCallback(evt =>
            {
                _applyResult(_model.SetValue(snapshot.Id, JsonSerializer.SerializeToElement((double)evt.newValue)), false);
                valueLabel.text = evt.newValue.ToString(CultureInfo.InvariantCulture);
            });
        }

        private void BuildSelect(VisualElement parent, DebugControlSnapshot snapshot, IReadOnlyList<string> options)
        {
            var current = DebugPanelFormatter.FormatControlValue(snapshot.Value);
            var button = _uiFactory.CreateButton(current, () =>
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
            });
            button.SetEnabled(snapshot.IsInteractable);
            parent.Add(button);
        }

        private void BuildInput(VisualElement parent, DebugControlSnapshot snapshot)
        {
            var input = _uiFactory.CreateTextField(DebugPanelFormatter.FormatControlValue(snapshot.Value), snapshot.IsInteractable);
            input.RegisterValueChangedCallback(evt => _applyResult(_model.SetValue(snapshot.Id, JsonSerializer.SerializeToElement(evt.newValue)), true));
            parent.Add(input);
        }

        private void BuildCustom(VisualElement parent, DebugControlSnapshot snapshot)
        {
            if (snapshot.CanSetValue)
            {
                var input = _uiFactory.CreateTextField(DebugPanelFormatter.FormatRawJson(snapshot.Value), snapshot.IsInteractable);
                input.style.marginRight = DebugPanelUiFactory.ControlRowSpacing;
                input.RegisterValueChangedCallback(evt => ApplyCustomJson(snapshot.Id, evt.newValue));
                parent.Add(input);
            }
            else if (snapshot.Value is not null)
            {
                var valueLabel = _uiFactory.CreateLabel("Value", DebugPanelFormatter.FormatControlValue(snapshot.Value), DebugPanelUiFactory.BodyFontSize, FontStyle.Normal, TextAnchor.MiddleRight);
                parent.Add(valueLabel);
            }

            if (snapshot.CanInvoke)
            {
                BuildButton(parent, snapshot);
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
            return snapshot.Value is { ValueKind: JsonValueKind.Number } value && value.TryGetDouble(out var number) ? number : fallback;
        }
    }
}
