using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace UnityKits.Debug.UI
{
    internal sealed class DebugPanelControlBuilder
    {
        private readonly DebugPanelUiFactory _uiFactory;
        private readonly DebugPanelModel _model;
        private readonly Transform _controlList;
        private readonly Action<DebugControlResult, bool> _applyResult;

        public DebugPanelControlBuilder(DebugPanelUiFactory uiFactory, DebugPanelModel model, Transform controlList, Action<DebugControlResult, bool> applyResult)
        {
            _uiFactory = uiFactory;
            _model = model;
            _controlList = controlList;
            _applyResult = applyResult;
        }

        public int DisplayedCount => _controlList != null ? _controlList.childCount : 0;

        public void Render(IReadOnlyList<DebugControlSnapshot> controls)
        {
            DebugPanelUiFactory.ClearChildren(_controlList);

            for (var i = 0; i < controls.Count; i++)
            {
                BuildControlRow(controls[i]);
            }
        }

        private void BuildControlRow(DebugControlSnapshot snapshot)
        {
            var row = _uiFactory.CreateUiObject("Control_" + snapshot.Id, _controlList);
            var layout = row.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = DebugPanelUiFactory.ControlRowSpacing;
            layout.childAlignment = TextAnchor.MiddleLeft;
            layout.childControlWidth = true;
            layout.childForceExpandWidth = false;
            layout.childControlHeight = true;
            layout.childForceExpandHeight = false;
            var rowLayout = row.AddComponent<LayoutElement>();
            rowLayout.preferredHeight = DebugPanelUiFactory.ControlRowPreferredHeight;

            var nameText = _uiFactory.CreateText("Name", row.transform, DebugPanelUiFactory.BodyFontSize, FontStyles.Normal);
            nameText.text = snapshot.Label;
            nameText.alignment = TextAlignmentOptions.Left;
            var nameLayout = nameText.gameObject.AddComponent<LayoutElement>();
            nameLayout.flexibleWidth = DebugPanelUiFactory.FlexibleWeight;

            switch (snapshot.Kind)
            {
                case DebugControlKind.Button when snapshot.CanInvoke:
                    BuildButton(row.transform, snapshot);
                    break;
                case DebugControlKind.Toggle when snapshot.CanSetValue:
                    BuildToggle(row.transform, snapshot);
                    break;
                case DebugControlKind.Slider when snapshot.CanSetValue && snapshot.Range is { } range:
                    BuildSlider(row.transform, snapshot, range);
                    break;
                case DebugControlKind.Select when snapshot.CanSetValue && snapshot.Options is { Count: > 0 } options:
                    BuildSelect(row.transform, snapshot, options);
                    break;
                case DebugControlKind.Input when snapshot.CanSetValue:
                    BuildInput(row.transform, snapshot);
                    break;
                default:
                    BuildCustom(row.transform, snapshot);
                    break;
            }
        }

        private void BuildButton(Transform parent, DebugControlSnapshot snapshot)
        {
            var (button, _) = _uiFactory.CreateButton(parent, "実行", () => _applyResult(_model.Invoke(snapshot.Id), true));
            button.interactable = snapshot.IsInteractable;
        }

        private void BuildToggle(Transform parent, DebugControlSnapshot snapshot)
        {
            var gameObject = _uiFactory.CreateUiObject("Toggle", parent);
            var image = gameObject.AddComponent<Image>();
            image.color = DebugPanelUiFactory.ButtonBackgroundColor;
            var toggle = gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = image;

            var checkmarkObject = _uiFactory.CreateUiObject("Checkmark", gameObject.transform);
            var checkmark = checkmarkObject.AddComponent<Image>();
            checkmark.color = DebugPanelUiFactory.ToggleCheckmarkColor;
            DebugPanelUiFactory.Stretch(checkmarkObject.GetComponent<RectTransform>());
            toggle.graphic = checkmark;

            var layout = gameObject.AddComponent<LayoutElement>();
            layout.preferredWidth = DebugPanelUiFactory.TogglePreferredWidth;
            layout.preferredHeight = DebugPanelUiFactory.WidgetPreferredHeight;

            toggle.SetIsOnWithoutNotify(snapshot.Value is { ValueKind: JsonValueKind.True });
            toggle.interactable = snapshot.IsInteractable;
            toggle.onValueChanged.AddListener(isOn => _applyResult(_model.SetValue(snapshot.Id, JsonSerializer.SerializeToElement(isOn)), true));
        }

        private void BuildSlider(Transform parent, DebugControlSnapshot snapshot, DebugRange range)
        {
            var gameObject = _uiFactory.CreateUiObject("Slider", parent);
            var layout = gameObject.AddComponent<LayoutElement>();
            layout.flexibleWidth = DebugPanelUiFactory.FlexibleWeight;
            layout.preferredHeight = DebugPanelUiFactory.WidgetPreferredHeight;

            var background = _uiFactory.CreateUiObject("Background", gameObject.transform);
            background.AddComponent<Image>().color = DebugPanelUiFactory.ButtonBackgroundColor;
            var backgroundRect = background.GetComponent<RectTransform>();
            backgroundRect.anchorMin = new Vector2(0f, DebugPanelUiFactory.SliderBackgroundAnchorMinY);
            backgroundRect.anchorMax = new Vector2(1f, DebugPanelUiFactory.SliderBackgroundAnchorMaxY);
            backgroundRect.offsetMin = Vector2.zero;
            backgroundRect.offsetMax = Vector2.zero;

            var fillArea = _uiFactory.CreateUiObject("Fill Area", gameObject.transform);
            DebugPanelUiFactory.Stretch(fillArea.GetComponent<RectTransform>());
            var fill = _uiFactory.CreateUiObject("Fill", fillArea.transform);
            fill.AddComponent<Image>().color = DebugPanelUiFactory.SliderFillColor;
            var fillRect = fill.GetComponent<RectTransform>();
            DebugPanelUiFactory.Stretch(fillRect);

            var handleArea = _uiFactory.CreateUiObject("Handle Slide Area", gameObject.transform);
            DebugPanelUiFactory.Stretch(handleArea.GetComponent<RectTransform>());
            var handle = _uiFactory.CreateUiObject("Handle", handleArea.transform);
            handle.AddComponent<Image>().color = Color.white;
            var handleRect = handle.GetComponent<RectTransform>();
            handleRect.anchorMin = new Vector2(0f, 0f);
            handleRect.anchorMax = new Vector2(0f, 1f);
            handleRect.pivot = new Vector2(DebugPanelUiFactory.CenterPivot, DebugPanelUiFactory.CenterPivot);
            handleRect.sizeDelta = new Vector2(DebugPanelUiFactory.SliderHandleWidth, 0f);

            var slider = gameObject.AddComponent<Slider>();
            slider.fillRect = fillRect;
            slider.handleRect = handleRect;
            slider.minValue = (float)range.Min;
            slider.maxValue = (float)range.Max;
            slider.SetValueWithoutNotify((float)CurrentNumber(snapshot, range.Min));
            slider.interactable = snapshot.IsInteractable;

            var valueLabel = _uiFactory.CreateText("Value", parent, DebugPanelUiFactory.BodyFontSize, FontStyles.Normal);
            valueLabel.text = DebugPanelFormatter.FormatControlValue(snapshot.Value);
            var valueLayout = valueLabel.gameObject.AddComponent<LayoutElement>();
            valueLayout.preferredWidth = DebugPanelUiFactory.SliderValuePreferredWidth;

            // ドラッグ中に行を作り直すと操作が途切れるため、スライダーだけは再描画せず値ラベルだけを追従させる
            slider.onValueChanged.AddListener(value =>
            {
                _applyResult(_model.SetValue(snapshot.Id, JsonSerializer.SerializeToElement((double)value)), false);
                valueLabel.text = value.ToString(CultureInfo.InvariantCulture);
            });
        }

        private void BuildSelect(Transform parent, DebugControlSnapshot snapshot, IReadOnlyList<string> options)
        {
            var current = DebugPanelFormatter.FormatControlValue(snapshot.Value);
            var (button, _) = _uiFactory.CreateButton(parent, current, () =>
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
            button.interactable = snapshot.IsInteractable;
        }

        private void BuildInput(Transform parent, DebugControlSnapshot snapshot)
        {
            var input = CreateInputField(parent, DebugPanelFormatter.FormatControlValue(snapshot.Value), snapshot.IsInteractable);
            input.onEndEdit.AddListener(value => _applyResult(_model.SetValue(snapshot.Id, JsonSerializer.SerializeToElement(value)), true));
        }

        private void BuildCustom(Transform parent, DebugControlSnapshot snapshot)
        {
            if (snapshot.CanSetValue)
            {
                var input = CreateInputField(parent, DebugPanelFormatter.FormatRawJson(snapshot.Value), snapshot.IsInteractable);
                input.onEndEdit.AddListener(text => ApplyCustomJson(snapshot.Id, text));
            }
            else if (snapshot.Value is not null)
            {
                BuildValueDisplay(parent, snapshot);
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

        private TMP_InputField CreateInputField(Transform parent, string initialText, bool isInteractable)
        {
            var gameObject = _uiFactory.CreateUiObject("Input", parent);
            var image = gameObject.AddComponent<Image>();
            image.color = DebugPanelUiFactory.InputBackgroundColor;
            var layout = gameObject.AddComponent<LayoutElement>();
            layout.flexibleWidth = DebugPanelUiFactory.FlexibleWeight;
            layout.preferredHeight = DebugPanelUiFactory.WidgetPreferredHeight;

            var textArea = _uiFactory.CreateUiObject("Text Area", gameObject.transform);
            textArea.AddComponent<RectMask2D>();
            var textAreaRect = textArea.GetComponent<RectTransform>();
            DebugPanelUiFactory.Stretch(textAreaRect);

            var text = _uiFactory.CreateText("Text", textArea.transform, DebugPanelUiFactory.BodyFontSize, FontStyles.Normal);
            text.alignment = TextAlignmentOptions.Left;
            text.raycastTarget = true;
            DebugPanelUiFactory.Stretch(text.rectTransform);

            var input = gameObject.AddComponent<TMP_InputField>();
            input.targetGraphic = image;
            input.textViewport = textAreaRect;
            input.textComponent = text;
            input.text = initialText;
            input.interactable = isInteractable;
            return input;
        }

        private void BuildValueDisplay(Transform parent, DebugControlSnapshot snapshot)
        {
            var valueText = _uiFactory.CreateText("Value", parent, DebugPanelUiFactory.BodyFontSize, FontStyles.Normal);
            valueText.text = DebugPanelFormatter.FormatControlValue(snapshot.Value);
            valueText.alignment = TextAlignmentOptions.Right;
        }

        private static double CurrentNumber(DebugControlSnapshot snapshot, double fallback)
        {
            return snapshot.Value is { ValueKind: JsonValueKind.Number } value && value.TryGetDouble(out var number) ? number : fallback;
        }
    }
}
